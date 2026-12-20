#nullable enable
using System;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Utilities;
using Org.BouncyCastle.Security;

namespace HEAppE.Utils;

/// <summary>
///     Copy of an SSH key pair handed to a connector. The private key is wiped when the copy is disposed.
/// </summary>
public sealed class SshKeyMaterial : IDisposable
{
    public SshKeyMaterial(string publicKey, byte[] privateKey, bool isEphemeral)
    {
        PublicKey = publicKey;
        PrivateKey = privateKey;
        IsEphemeral = isEphemeral;
    }

    /// <summary>Public key in the authorized_keys format.</summary>
    public string PublicKey { get; }

    /// <summary>Private key in the OpenSSH PEM format (UTF-8).</summary>
    public byte[] PrivateKey { get; }

    /// <summary>True when the key exists only in memory and is not stored anywhere.</summary>
    public bool IsEphemeral { get; }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(PrivateKey);
    }
}

/// <summary>
///     Ed25519 key pair that exists only in the memory of the process.
/// </summary>
public sealed class EphemeralSshKey : IDisposable
{
    private const int PemLineLength = 64;
    // Kept apart from the BEGIN/END markers: the complete marker in the source is reported as a leaked
    // private key by the secret scanner.
    private const string PemLabel = "OPENSSH PRIVATE KEY";
    private readonly object _lock = new();
    private byte[]? _privateKeyPem;
    private long _lastUsedTicks = DateTime.UtcNow.Ticks;

    private EphemeralSshKey(string publicKey, byte[] privateKeyPem)
    {
        PublicKey = publicKey;
        _privateKeyPem = privateKeyPem;
    }

    /// <summary>Public key in the authorized_keys format.</summary>
    public string PublicKey { get; }

    internal DateTime LastUsedUtc => new(System.Threading.Interlocked.Read(ref _lastUsedTicks), DateTimeKind.Utc);

    public static EphemeralSshKey Generate(string comment = "heappe-ephemeral")
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var keyPair = generator.GenerateKeyPair();

        var publicBlob = OpenSshPublicKeyUtilities.EncodePublicKey(keyPair.Public);
        var publicKey = $"ssh-ed25519 {Convert.ToBase64String(publicBlob)} {comment}";

        var privateBlob = OpenSshPrivateKeyUtilities.EncodePrivateKey(keyPair.Private);
        try
        {
            return new EphemeralSshKey(publicKey, ToPem(privateBlob));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateBlob);
        }
    }

    /// <summary>
    ///     Returns a copy of the key pair. The caller disposes the copy as soon as the key is loaded.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The key was already discarded.</exception>
    public SshKeyMaterial CreateCopy()
    {
        lock (_lock)
        {
            if (_privateKeyPem == null) throw new ObjectDisposedException(nameof(EphemeralSshKey));
            System.Threading.Interlocked.Exchange(ref _lastUsedTicks, DateTime.UtcNow.Ticks);
            return new SshKeyMaterial(PublicKey, (byte[])_privateKeyPem.Clone(), true);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_privateKeyPem == null) return;
            CryptographicOperations.ZeroMemory(_privateKeyPem);
            _privateKeyPem = null;
        }
    }

    // The PEM text is built as bytes: a string could not be wiped from memory.
    private static byte[] ToPem(byte[] blob)
    {
        var header = Encoding.ASCII.GetBytes("-----BEGIN " + PemLabel + "-----\n");
        var footer = Encoding.ASCII.GetBytes("-----END " + PemLabel + "-----\n");
        var base64 = new byte[Base64.GetMaxEncodedToUtf8Length(blob.Length)];
        try
        {
            Base64.EncodeToUtf8(blob, base64, out _, out var written);
            var lineCount = (written + PemLineLength - 1) / PemLineLength;
            var pem = new byte[header.Length + written + lineCount + footer.Length];
            var position = 0;
            header.CopyTo(pem, position);
            position += header.Length;
            for (var offset = 0; offset < written; offset += PemLineLength)
            {
                var length = Math.Min(PemLineLength, written - offset);
                Buffer.BlockCopy(base64, offset, pem, position, length);
                position += length;
                pem[position++] = (byte)'\n';
            }

            footer.CopyTo(pem, position);
            return pem;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(base64);
        }
    }
}

/// <summary>
///     Keeps the ephemeral SSH keys of the users. A key is created with the first connection of a user and
///     removed when the connection pool closes the last connection of that user. Nothing is written to a
///     disk, a database or a vault, so a restart discards all keys.
/// </summary>
public static class EphemeralSshKeyStore
{
    private static readonly ConcurrentDictionary<string, EphemeralSshKey> Keys = new();
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(10);
    private static long _lastSweepTicks = DateTime.UtcNow.Ticks;

    /// <summary>
    ///     A key that no pool removed (a connection made outside of a pool) is discarded after this time
    ///     without use.
    /// </summary>
    public static TimeSpan MaxIdleTime { get; set; } = TimeSpan.FromHours(12);

    public static int Count => Keys.Count;

    /// <summary>
    ///     Identifies the user the SSH CA token belongs to. Two tokens of one user give the same value,
    ///     tokens of two users never do.
    /// </summary>
    /// <exception cref="InvalidOperationException">No token is available.</exception>
    public static string GetUserPartition(string? sshCaToken)
    {
        if (string.IsNullOrWhiteSpace(sshCaToken))
            throw new InvalidOperationException(
                "An ephemeral SSH key needs the SSH CA token of the user, and no token is available.");

        string identity = "token:" + sshCaToken;
        try
        {
            var handler = new JwtSecurityTokenHandler();
            if (handler.CanReadToken(sshCaToken))
            {
                var jwt = handler.ReadJwtToken(sshCaToken);
                if (!string.IsNullOrEmpty(jwt.Subject))
                    identity = $"sub:{jwt.Issuer}|{jwt.Subject}";
            }
        }
        catch (Exception)
        {
            // Not a JWT: the token itself identifies the user.
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)), 0, 16);
    }

    public static string BuildScope(string host, long credentialsId, string userPartition)
    {
        return $"{host}|{credentialsId}|{userPartition}";
    }

    /// <summary>
    ///     Returns a copy of the key of the scope; the key is generated when the scope has none.
    /// </summary>
    public static SshKeyMaterial Acquire(string scope)
    {
        SweepIdleKeys();
        while (true)
        {
            var key = Keys.GetOrAdd(scope, _ => EphemeralSshKey.Generate());
            try
            {
                return key.CreateCopy();
            }
            catch (ObjectDisposedException)
            {
                // Removed by the pool in the meantime: drop the dead entry and generate a new key.
                Keys.TryRemove(new System.Collections.Generic.KeyValuePair<string, EphemeralSshKey>(scope, key));
            }
        }
    }

    /// <summary>Discards the key of the scope.</summary>
    public static bool Remove(string scope)
    {
        if (!Keys.TryRemove(scope, out var key)) return false;
        key.Dispose();
        return true;
    }

    /// <summary>Discards all keys.</summary>
    public static void Clear()
    {
        foreach (var scope in Keys.Keys) Remove(scope);
    }

    private static void SweepIdleKeys()
    {
        var now = DateTime.UtcNow;
        var lastSweep = System.Threading.Interlocked.Read(ref _lastSweepTicks);
        if (now.Ticks - lastSweep < SweepInterval.Ticks) return;
        if (System.Threading.Interlocked.CompareExchange(ref _lastSweepTicks, now.Ticks, lastSweep) != lastSweep) return;

        foreach (var entry in Keys)
            if (now - entry.Value.LastUsedUtc > MaxIdleTime)
                Remove(entry.Key);
    }
}
