using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HEAppE.DataAccessTier.Vault;
using HEAppE.DataAccessTier.Vault.Settings;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.Exceptions.External;
using HEAppE.Exceptions.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using SshCaAPI.Configuration;
using Xunit;

namespace HEAppE.DataAccessTier.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public class StaticSettingsCollection
{
    public const string Name = "Static settings";
}

/// <summary>
///     Tests of the deployment without Vault. They change static settings, so they do not run in parallel
///     with other tests.
/// </summary>
[Trait("Category", "Unit")]
[Collection(StaticSettingsCollection.Name)]
public class VaultDisabledTests : IDisposable
{
    private readonly bool _vaultEnabled = VaultConnectorSettings.Enabled;
    private readonly bool _useEphemeralKeys = SshCaSettings.UseEphemeralKeys;
    private readonly bool _useCertificateAuthority = SshCaSettings.UseCertificateAuthorityForAuthentication;

    public void Dispose()
    {
        VaultConnectorSettings.Enabled = _vaultEnabled;
        SshCaSettings.UseEphemeralKeys = _useEphemeralKeys;
        SshCaSettings.UseCertificateAuthorityForAuthentication = _useCertificateAuthority;
    }

    private sealed class FailingHttpMessageHandler : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            throw new InvalidOperationException($"Vault must not be called, but {request.RequestUri} was requested.");
        }
    }

    private static (VaultConnector Connector, FailingHttpMessageHandler Handler) CreateConnector()
    {
        var handler = new FailingHttpMessageHandler();
        var client = new HttpClient(handler) { BaseAddress = new Uri("http://vault.invalid:8100") };
        return (new VaultConnector(NullLogger.Instance, client), handler);
    }

    [Fact]
    public async Task DisabledVault_ReadsNothingAndCallsNoServer()
    {
        VaultConnectorSettings.Enabled = false;
        var (connector, handler) = CreateConnector();

        (await connector.GetClusterAuthenticationCredentials(5)).Should().Be(ClusterProjectCredentialVaultPart.Empty);
        (await connector.GetClusterSecretAsync(1, "key")).Should().BeNull();
        (await connector.GetClusterSecretsAsync(1)).Should().BeNull();
        (await connector.CreateSnapshot()).Should().BeEmpty();
        await connector.DeleteClusterAuthenticationCredentialsAsync(5);
        await connector.DeleteClusterSecretsAsync(1);

        handler.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task DisabledVault_AcceptsCredentialsWithoutSecrets()
    {
        VaultConnectorSettings.Enabled = false;
        var (connector, handler) = CreateConnector();
        var credentials = new ClusterAuthenticationCredentials { Id = 5, Username = "user" };

        (await connector.SetClusterAuthenticationCredentialsAsync(credentials.ExportVaultData())).Should().BeTrue();
        (await connector.SetClusterSecretsAsync(1, new Dictionary<string, string>())).Should().BeTrue();

        handler.CallCount.Should().Be(0);
    }

    [Theory]
    [InlineData("password", null)]
    [InlineData(null, "private-key")]
    public async Task DisabledVault_RefusesToStoreASecret(string password, string privateKey)
    {
        VaultConnectorSettings.Enabled = false;
        var (connector, handler) = CreateConnector();
        var credentials = new ClusterAuthenticationCredentials
        {
            Id = 5, Username = "user", Password = password, PrivateKey = privateKey
        };

        var act = () => connector.SetClusterAuthenticationCredentialsAsync(credentials.ExportVaultData());

        await act.Should().ThrowAsync<SecureVaultException>();
        handler.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task DisabledVault_RefusesToStoreClusterSecrets()
    {
        VaultConnectorSettings.Enabled = false;
        var (connector, handler) = CreateConnector();

        var setOne = () => connector.SetClusterSecretAsync(1, "key", "value");
        var setAll = () => connector.SetClusterSecretsAsync(1, new Dictionary<string, string> { ["key"] = "value" });

        await setOne.Should().ThrowAsync<SecureVaultException>();
        await setAll.Should().ThrowAsync<SecureVaultException>();
        handler.CallCount.Should().Be(0);
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, false, true, false)]
    public void ValidateDeploymentMode_AllowsOnlyWorkingCombinations(bool vaultEnabled, bool certificateAuthority,
        bool ephemeralKeys, bool valid)
    {
        VaultConnectorSettings.Enabled = vaultEnabled;
        SshCaSettings.UseCertificateAuthorityForAuthentication = certificateAuthority;
        SshCaSettings.UseEphemeralKeys = ephemeralKeys;

        Action act = () => VaultConnectorSettings.ValidateDeploymentMode(tokenIntrospectionEnabled: true);

        if (valid) act.Should().NotThrow();
        else act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ValidateDeploymentMode_EphemeralKeysNeedTokenIntrospection(bool vaultEnabled)
    {
        VaultConnectorSettings.Enabled = vaultEnabled;
        SshCaSettings.UseCertificateAuthorityForAuthentication = true;
        SshCaSettings.UseEphemeralKeys = true;

        Action act = () => VaultConnectorSettings.ValidateDeploymentMode(tokenIntrospectionEnabled: false);

        act.Should().Throw<InvalidOperationException>().WithMessage("*JwtTokenIntrospectionConfiguration:IsEnabled*");
    }

    [Fact]
    public void ValidateDeploymentMode_WithoutTheIntrospectionValue_SkipsThatCheck()
    {
        VaultConnectorSettings.Enabled = false;
        SshCaSettings.UseCertificateAuthorityForAuthentication = true;
        SshCaSettings.UseEphemeralKeys = true;

        Action act = () => VaultConnectorSettings.ValidateDeploymentMode();

        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateDeploymentMode_StoredKeysWorkWithoutTokenIntrospection()
    {
        VaultConnectorSettings.Enabled = true;
        SshCaSettings.UseCertificateAuthorityForAuthentication = false;
        SshCaSettings.UseEphemeralKeys = false;

        Action act = () => VaultConnectorSettings.ValidateDeploymentMode(tokenIntrospectionEnabled: false);

        act.Should().NotThrow();
    }

    [Fact]
    public void SeedWithASecret_StopsTheStartWithoutVault()
    {
        VaultConnectorSettings.Enabled = false;
        var seed = new[]
        {
            new ClusterAuthenticationCredentials { Id = 1, Username = "ok" },
            new ClusterAuthenticationCredentials { Id = 2, Username = "with-key", PrivateKey = "/opt/heappe/keys/key_01" }
        };

        Action act = () => MiddlewareContext.ValidateSeedCredentialsWithoutVault(seed);

        act.Should().Throw<DbContextException>();
    }

    [Fact]
    public void SeedWithoutSecrets_IsAcceptedWithoutVault()
    {
        VaultConnectorSettings.Enabled = false;
        var seed = new[] { new ClusterAuthenticationCredentials { Id = 1, Username = "ok" } };

        Action act = () => MiddlewareContext.ValidateSeedCredentialsWithoutVault(seed);

        act.Should().NotThrow();
    }

    [Fact]
    public void SeedWithASecret_IsAcceptedWithVault()
    {
        VaultConnectorSettings.Enabled = true;
        var seed = new[] { new ClusterAuthenticationCredentials { Id = 2, Username = "with-key", PrivateKey = "key" } };

        Action act = () => MiddlewareContext.ValidateSeedCredentialsWithoutVault(seed);

        act.Should().NotThrow();
    }
}
