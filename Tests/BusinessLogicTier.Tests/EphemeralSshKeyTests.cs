using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using HEAppE.ConnectionPool;
using HEAppE.DataAccessTier.Vault.Settings;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using Renci.SshNet;
using SshCaAPI.Configuration;
using Xunit;

namespace HEAppE.BusinessLogicTier.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public class StaticSettingsCollection
{
    public const string Name = "Static settings";
}

/// <summary>
///     Tests of the SSH keys that exist only in memory. They change static settings, so they do not run
///     in parallel with other tests.
/// </summary>
[Trait("Category", "Unit")]
[Collection(StaticSettingsCollection.Name)]
public class EphemeralSshKeyTests : IDisposable
{
    private readonly bool _useEphemeralKeys = SshCaSettings.UseEphemeralKeys;
    private readonly bool _useCertificateAuthority = SshCaSettings.UseCertificateAuthorityForAuthentication;
    private readonly bool _vaultEnabled = VaultConnectorSettings.Enabled;

    public EphemeralSshKeyTests()
    {
        EphemeralSshKeyStore.Clear();
        SshCaSettings.UseCertificateAuthorityForAuthentication = true;
        SshCaSettings.UseEphemeralKeys = true;
        VaultConnectorSettings.Enabled = false;
    }

    public void Dispose()
    {
        EphemeralSshKeyStore.Clear();
        SshCaSettings.UseEphemeralKeys = _useEphemeralKeys;
        SshCaSettings.UseCertificateAuthorityForAuthentication = _useCertificateAuthority;
        VaultConnectorSettings.Enabled = _vaultEnabled;
    }

    private static string Token(string subject, string issuer = "https://idp.example.com", string id = "1")
    {
        static string Encode(string json) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}") + "." +
               Encode($"{{\"iss\":\"{issuer}\",\"sub\":\"{subject}\",\"jti\":\"{id}\"}}") + ".";
    }

    private static ClusterAuthenticationCredentials Credentials(long id = 7) => new()
    {
        Id = id,
        Username = "shared-account",
        AuthenticationType = ClusterAuthenticationCredentialsAuthType.SshCertificate
    };

    [Fact]
    public void Generate_ProducesEd25519KeyThatTheSshClientCanLoad()
    {
        using var key = EphemeralSshKey.Generate();
        using var copy = key.CreateCopy();

        copy.IsEphemeral.Should().BeTrue();
        copy.PublicKey.Should().StartWith("ssh-ed25519 ");
        Encoding.ASCII.GetString(copy.PrivateKey).Should().StartWith("-----BEGIN OPENSSH PRIVATE KEY-----\n");

        using var stream = new MemoryStream(copy.PrivateKey);
        using var privateKeyFile = new PrivateKeyFile(stream);
        privateKeyFile.HostKeyAlgorithms.Select(a => a.Name).Should().Contain("ssh-ed25519");
    }

    [Fact]
    public void Generate_NeverRepeatsAKey()
    {
        using var first = EphemeralSshKey.Generate();
        using var second = EphemeralSshKey.Generate();

        first.PublicKey.Should().NotBe(second.PublicKey);
    }

    [Fact]
    public void Dispose_WipesTheCopyAndTheKey()
    {
        var key = EphemeralSshKey.Generate();
        var copy = key.CreateCopy();

        copy.Dispose();
        key.Dispose();

        copy.PrivateKey.Should().OnlyContain(b => b == 0);
        key.Invoking(k => k.CreateCopy()).Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void GetUserPartition_IsTheSameForTwoTokensOfOneUser()
    {
        EphemeralSshKeyStore.GetUserPartition(Token("alice", id: "1"))
            .Should().Be(EphemeralSshKeyStore.GetUserPartition(Token("alice", id: "2")));
    }

    [Fact]
    public void GetUserPartition_DiffersBetweenUsersAndIssuers()
    {
        var alice = EphemeralSshKeyStore.GetUserPartition(Token("alice"));

        alice.Should().NotBe(EphemeralSshKeyStore.GetUserPartition(Token("bob")));
        alice.Should().NotBe(EphemeralSshKeyStore.GetUserPartition(Token("alice", "https://other.example.com")));
        EphemeralSshKeyStore.GetUserPartition("opaque-token-1")
            .Should().NotBe(EphemeralSshKeyStore.GetUserPartition("opaque-token-2"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void GetUserPartition_WithoutToken_Throws(string token)
    {
        Action act = () => EphemeralSshKeyStore.GetUserPartition(token);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GetSshCaKeyMaterial_GivesEachUserAnOwnKeyAndKeepsItForTheSession()
    {
        var credentials = Credentials();

        using var alice = ClusterAuthenticationCredentialsUtils.GetSshCaKeyMaterial(credentials, "login.example.com", Token("alice", id: "1"));
        using var aliceAgain = ClusterAuthenticationCredentialsUtils.GetSshCaKeyMaterial(credentials, "login.example.com", Token("alice", id: "2"));
        using var bob = ClusterAuthenticationCredentialsUtils.GetSshCaKeyMaterial(credentials, "login.example.com", Token("bob"));

        aliceAgain.PublicKey.Should().Be(alice.PublicKey);
        aliceAgain.PrivateKey.Should().Equal(alice.PrivateKey);
        bob.PublicKey.Should().NotBe(alice.PublicKey);
        EphemeralSshKeyStore.Count.Should().Be(2);
    }

    [Fact]
    public void GetSshCaKeyMaterial_LeavesTheCredentialsWithoutAnyKey()
    {
        var credentials = Credentials();

        using var key = ClusterAuthenticationCredentialsUtils.GetSshCaKeyMaterial(credentials, "login.example.com", Token("alice"));

        credentials.PrivateKey.Should().BeNullOrEmpty();
        credentials.PublicKey.Should().BeNullOrEmpty();
        credentials.IsVaultDataLoaded.Should().BeFalse();
    }

    [Fact]
    public void GetPublicKeyForUsernameLookup_LeavesTheCredentialsAndTheStoreUntouched()
    {
        var credentials = Credentials();

        var publicKey = ClusterAuthenticationCredentialsUtils.GetPublicKeyForUsernameLookup(credentials);

        publicKey.Should().StartWith("ssh-ed25519 ");
        credentials.IsVaultDataLoaded.Should().BeFalse();
        EphemeralSshKeyStore.Count.Should().Be(0);
    }

    [Fact]
    public void Remove_DiscardsTheKeySoTheNextSessionGetsANewOne()
    {
        var scope = EphemeralSshKeyStore.BuildScope("login.example.com", 7, EphemeralSshKeyStore.GetUserPartition(Token("alice")));
        string firstPublicKey;
        using (var first = EphemeralSshKeyStore.Acquire(scope)) firstPublicKey = first.PublicKey;

        EphemeralSshKeyStore.Remove(scope).Should().BeTrue();
        EphemeralSshKeyStore.Count.Should().Be(0);

        using var second = EphemeralSshKeyStore.Acquire(scope);
        second.PublicKey.Should().NotBe(firstPublicKey);
    }

    private sealed class KeyRecordingAdapter : IPoolableAdapter
    {
        public Task<object> CreateConnectionObjectAsync(string masterNodeName,
            ClusterAuthenticationCredentials clusterCredentials, Cluster cluster, string sshCaToken, string lexisToken,
            int? port)
        {
            using var key = ClusterAuthenticationCredentialsUtils.GetSshCaKeyMaterial(clusterCredentials, masterNodeName, sshCaToken);
            return Task.FromResult<object>(key.PublicKey);
        }

        public Task ConnectAsync(object connection) => Task.CompletedTask;
        public Task DisconnectAsync(object connection) => Task.CompletedTask;
        public bool IsConnected(object connection) => true;
        public bool HasActiveForwardedPorts(object connection) => false;
    }

    private static ConnectionPool.ConnectionPool CreatePool() => new(
        "login.example.com", "UTC", 0, 2, 4, 0, 0, new KeyRecordingAdapter(), 0, 1000, null,
        NullLogger.Instance);

    [Fact]
    public async Task Pool_NeverSharesAConnectionBetweenUsersOfOneAccount()
    {
        using var pool = CreatePool();
        var cluster = new Cluster();

        // The callers leave SessionUserId empty, as most of the code does.
        var alice = await pool.GetConnectionForUserAsync(Credentials(), cluster, Token("alice", id: "1"), null);
        var aliceAgain = await pool.GetConnectionForUserAsync(Credentials(), cluster, Token("alice", id: "2"), null);
        var bob = await pool.GetConnectionForUserAsync(Credentials(), cluster, Token("bob"), null);

        aliceAgain.Should().BeSameAs(alice);
        bob.Should().NotBeSameAs(alice);
        bob.Connection.Should().NotBe(alice.Connection, "each user connects with an own key");
        bob.UserPartition.Should().NotBe(alice.UserPartition);

        await pool.ReturnConnectionAsync(alice);
        await pool.ReturnConnectionAsync(aliceAgain);
        await pool.ReturnConnectionAsync(bob);
    }

    [Fact]
    public async Task Pool_DiscardsTheKeysWhenItIsDisposed()
    {
        var pool = CreatePool();
        var cluster = new Cluster();
        await pool.ReturnConnectionAsync(await pool.GetConnectionForUserAsync(Credentials(), cluster, Token("alice"), null));
        await pool.ReturnConnectionAsync(await pool.GetConnectionForUserAsync(Credentials(), cluster, Token("bob"), null));
        EphemeralSshKeyStore.Count.Should().Be(2);

        pool.Dispose();

        EphemeralSshKeyStore.Count.Should().Be(0);
    }

    [Fact]
    public void GetSshCaKeyMaterial_WithEphemeralKeysOff_UsesTheStoredKey()
    {
        SshCaSettings.UseEphemeralKeys = false;
        using var stored = EphemeralSshKey.Generate();
        using var storedCopy = stored.CreateCopy();
        var credentials = Credentials();
        credentials.PrivateKey = Encoding.UTF8.GetString(storedCopy.PrivateKey);

        using var key = ClusterAuthenticationCredentialsUtils.GetSshCaKeyMaterial(credentials, "login.example.com", Token("alice"));

        key.IsEphemeral.Should().BeFalse();
        key.PublicKey.Split(' ')[1].Should().Be(storedCopy.PublicKey.Split(' ')[1]);
        EphemeralSshKeyStore.Count.Should().Be(0);
    }
}
