using System;
using System.Security.Cryptography;
using System.Text;

namespace HEAppE.Utils.Security;

/// <summary>
///     Hashing of local account passwords and API keys.
///     New hashes use PBKDF2-HMAC-SHA256 with a random salt:
///     <c>PBKDF2$&lt;iterations&gt;$&lt;base64 salt&gt;$&lt;base64 hash&gt;</c>.
///     Legacy hashes (hex SHA-512 over password + creation-time salt) are still accepted and should be
///     replaced with a new hash after a successful verification.
/// </summary>
public static class PasswordHasher
{
    private const string Prefix = "PBKDF2$";
    private const int SaltSize = 16;
    private const int HashSize = 32;
    public const int DefaultIterations = 210_000;

    /// <summary>
    ///     Creates a new salted PBKDF2 hash.
    /// </summary>
    public static string Hash(string password, int iterations = DefaultIterations)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password ?? string.Empty), salt, iterations,
            HashAlgorithmName.SHA256, HashSize);
        return $"{Prefix}{iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>
    ///     Verifies a password against a stored hash. <paramref name="needsRehash" /> is true when the stored
    ///     hash uses the legacy format or fewer iterations than the default.
    /// </summary>
    /// <param name="legacySalt">Salt used by the legacy format (account creation time, "yyyy-MM-dd HH:mm:ss").</param>
    public static bool Verify(string password, string storedHash, string legacySalt, out bool needsRehash)
    {
        needsRehash = false;
        if (string.IsNullOrEmpty(storedHash) || password == null) return false;

        if (storedHash.StartsWith(Prefix, StringComparison.Ordinal))
        {
            var parts = storedHash.Split('$');
            if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations) || iterations <= 0) return false;
            byte[] salt, expected;
            try
            {
                salt = Convert.FromBase64String(parts[2]);
                expected = Convert.FromBase64String(parts[3]);
            }
            catch (FormatException)
            {
                return false;
            }

            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations,
                HashAlgorithmName.SHA256, expected.Length);
            var ok = CryptographicOperations.FixedTimeEquals(actual, expected);
            needsRehash = ok && iterations < DefaultIterations;
            return ok;
        }

        // Legacy: upper-case hex SHA-512 of password + creation-time salt
        var legacy = SHA512.HashData(Encoding.UTF8.GetBytes(password + (legacySalt ?? string.Empty)));
        byte[] storedBytes;
        try
        {
            storedBytes = Convert.FromHexString(storedHash);
        }
        catch (FormatException)
        {
            return false;
        }

        var legacyOk = CryptographicOperations.FixedTimeEquals(legacy, storedBytes);
        needsRehash = legacyOk;
        return legacyOk;
    }

    /// <summary>
    ///     Legacy salt derived from the account creation time.
    /// </summary>
    public static string LegacySalt(DateTime createdAt) => createdAt.ToString("yyyy-MM-dd HH:mm:ss");
}
