using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.HpcConnectionFramework.Configuration;
using HEAppE.HpcConnectionFramework.SchedulerAdapters;
using HEAppE.HpcConnectionFramework.SystemConnectors.SSH;
using HEAppE.Utils.Security;
using HEAppE.Utils.Validation;
using Xunit;

namespace HEAppE.Tests.BusinessLogicTier;

public class RemotePathGuardTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("results/out.txt")]
    [InlineData("/12/34/out.txt")]
    [InlineData("./a/./b")]
    [InlineData("a..b/c")]
    public void IsSafeRelativePath_AcceptsPathsInsideBase(string path)
    {
        RemotePathGuard.IsSafeRelativePath(path).Should().BeTrue();
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../etc/passwd")]
    [InlineData("12/../../other/secret")]
    [InlineData("12\\..\\..\\secret")]
    [InlineData("~/.ssh/id_ed25519")]
    [InlineData("$HOME/.ssh")]
    [InlineData("a\nb")]
    public void IsSafeRelativePath_RejectsEscapes(string path)
    {
        RemotePathGuard.IsSafeRelativePath(path).Should().BeFalse();
    }

    [Fact]
    public void NormalizeRelativePath_CollapsesSlashesAndDots()
    {
        RemotePathGuard.NormalizeRelativePath("//12/./34//out.txt").Should().Be("12/34/out.txt");
    }

    [Fact]
    public void IsUnder_RequiresDirectoryBoundary()
    {
        RemotePathGuard.IsUnder("12/out.txt", "12").Should().BeTrue();
        RemotePathGuard.IsUnder("123/out.txt", "12").Should().BeFalse();
        RemotePathGuard.IsUnder("12", "12").Should().BeFalse();
    }

    [Theory]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("x; touch /tmp/pwned")]
    [InlineData("$(id)")]
    [InlineData("`id`")]
    [InlineData("../other")]
    public void TempDirectoryName_IsDerivedFromCodeAndShellSafe(string code)
    {
        var name = RemotePathGuard.BuildTempDirectoryName(7, code);

        RemotePathGuard.IsTempDirectoryName(name).Should().BeTrue();
        name.Should().NotContain(code);
        // The same code selects the same directory regardless of the user (as with the former session-code name)
        RemotePathGuard.BuildTempDirectoryName(8, code).Should().Be(name);
        RemotePathGuard.BuildTempDirectoryName(7, code + "x").Should().NotBe(name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void TempDirectoryName_WithoutCodeIsBoundToUser(string code)
    {
        var name = RemotePathGuard.BuildTempDirectoryName(7, code);

        RemotePathGuard.IsTempDirectoryName(name).Should().BeTrue();
        RemotePathGuard.BuildTempDirectoryName(8, code).Should().NotBe(name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("x; touch /tmp/pwned")]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("../other")]
    public void IsTempDirectoryName_RejectsRawClientValues(string value)
    {
        RemotePathGuard.IsTempDirectoryName(value).Should().BeFalse();
    }
}

public class ShellQuotingTests
{
    [Theory]
    [InlineData("a b", "'a b'")]
    [InlineData("$(id)", "'$(id)'")]
    [InlineData("`id`", "'`id`'")]
    [InlineData("it's", "'it'\\''s'")]
    public void ShellEscape_SingleQuotesEverything(string input, string expected)
    {
        SchedulerDataConvertor.ShellEscape(input).Should().Be(expected);
    }

    [Theory]
    [InlineData("~/scripts/run.sh", "\"$HOME\"/'scripts/run.sh'")]
    [InlineData("$HOME/scripts/run.sh", "\"$HOME\"/'scripts/run.sh'")]
    [InlineData("/opt/x;id", "'/opt/x;id'")]
    [InlineData("~/$(id)", "\"$HOME\"/'$(id)'")]
    public void ShellQuotePath_KeepsHomeExpansionOnly(string input, string expected)
    {
        SchedulerDataConvertor.ShellQuotePath(input).Should().Be(expected);
    }

    [Theory]
    [InlineData("$(id)")]
    [InlineData("`id`")]
    [InlineData("a\nb")]
    public void EscapeEnvironmentValue_RejectsCommandSubstitution(string value)
    {
        var act = () => SchedulerDataConvertor.EscapeEnvironmentValueForDoubleQuotes(value);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void EscapeEnvironmentValue_EscapesQuotesAndBackslashes()
    {
        SchedulerDataConvertor.EscapeEnvironmentValueForDoubleQuotes("a\"b\\c $HOME")
            .Should().Be("\"a\\\"b\\\\c $HOME\"");
    }
}

public class PasswordHasherTests
{
    [Fact]
    public void Hash_ProducesVerifiableSaltedPbkdf2()
    {
        var first = PasswordHasher.Hash("secret", 1000);
        var second = PasswordHasher.Hash("secret", 1000);

        first.Should().StartWith("PBKDF2$1000$");
        first.Should().NotBe(second);
        first.Length.Should().BeLessThanOrEqualTo(128);
        PasswordHasher.Verify("secret", first, null, out _).Should().BeTrue();
        PasswordHasher.Verify("wrong", first, null, out _).Should().BeFalse();
    }

    [Fact]
    public void Verify_AcceptsLegacyHashAndRequestsRehash()
    {
        var createdAt = new DateTime(2024, 1, 2, 3, 4, 5);
        var salt = PasswordHasher.LegacySalt(createdAt);
        var legacy = Convert.ToHexString(SHA512.HashData(Encoding.UTF8.GetBytes("secret" + salt)));

        PasswordHasher.Verify("secret", legacy, salt, out var needsRehash).Should().BeTrue();
        needsRehash.Should().BeTrue();
        PasswordHasher.Verify("wrong", legacy, salt, out _).Should().BeFalse();
    }
}

public class SshHostKeyVerifierTests
{
    private static SshClientConfiguration Settings(bool require, params (string Host, string Fp)[] pins)
    {
        var settings = new SshClientConfiguration { RequireHostKeyPinning = require };
        foreach (var (host, fp) in pins) settings.HostKeyFingerprints[host] = new[] { fp };
        return settings;
    }

    [Fact]
    public void PinnedHost_AcceptsMatchingFingerprintOnly()
    {
        var settings = Settings(false, ("login.cluster", "SHA256:abcDEF123"));
        SshHostKeyVerifier.IsTrusted("login.cluster", "abcDEF123", settings).Should().BeTrue();
        SshHostKeyVerifier.IsTrusted("LOGIN.cluster", "abcDEF123=", settings).Should().BeTrue();
        SshHostKeyVerifier.IsTrusted("login.cluster", "other", settings).Should().BeFalse();
    }

    [Fact]
    public void UnpinnedHost_DependsOnRequirePinning()
    {
        SshHostKeyVerifier.IsTrusted("other.cluster", "abc", Settings(false)).Should().BeTrue();
        SshHostKeyVerifier.IsTrusted("other.cluster", "abc", Settings(true)).Should().BeFalse();
    }
}

public class ExternalIdentityLinkerTests
{
    [Fact]
    public void CanLink_NeverTakesOverLinkedOrLocalAccounts()
    {
        ExternalIdentityLinker.CanLink(new AdaptorUser { UserType = AdaptorUserType.OpenId, IdpSid = null }).Should().BeTrue();
        ExternalIdentityLinker.CanLink(new AdaptorUser { UserType = AdaptorUserType.OpenId, IdpSid = "other-sub" }).Should().BeFalse();
        ExternalIdentityLinker.CanLink(new AdaptorUser { UserType = AdaptorUserType.Default, IdpSid = null }).Should().BeFalse();
    }
}
