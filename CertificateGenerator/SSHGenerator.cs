using System;
using System.Reflection;
using HEAppE.CertificateGenerator.Configuration;
using HEAppE.CertificateGenerator.Generators;
using HEAppE.CertificateGenerator.Generators.v2;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.FileTransfer;
using HEAppE.DomainObjects.Management;
using Microsoft.Extensions.Logging;

namespace HEAppE.CertificateGenerator;

/// <summary>
///     Generator
/// </summary>
public class SSHGenerator
{
    #region Constructors

    /// <summary>
    ///     Construcotr
    /// </summary>
    /// <exception cref="NotImplementedException"></exception>
    public SSHGenerator(ILogger logger)
    {
        _logger = logger;

        CipherType = CipherGeneratorConfiguration.Type;
        if (CipherGeneratorConfiguration.Type == FileTransferCipherType.Unknown)
        {
            _logger.LogWarning(
                "Wrong fill \"TypeName\" or \"Size\" in \"appsetting.json\" config file. HEAppE uses default algorithm for generating temporary keys RSA (4096)!");
            CipherType = FileTransferCipherType.RSA4096;
        }

        _key = CipherGeneratorConfiguration.Type switch
        {
            FileTransferCipherType.RSA3072 => new RSACertGenerator(3072),
            FileTransferCipherType.RSA4096 => new RSACertGenerator(4096),
            FileTransferCipherType.nistP256 => new ECDsaCertGenerator("nistP256"),
            FileTransferCipherType.nistP521 => new ECDsaCertGenerator("nistP521"),
            FileTransferCipherType.Ed25519 => new EdDSACertGenerator(),
            _ => new RSACertGenerator(4096)
        };

        _certGeneratorV2 = CipherGeneratorConfiguration.Type switch
        {
            FileTransferCipherType.RSA3072 => new RSACertGeneratorV2(3072),
            FileTransferCipherType.RSA4096 => new RSACertGeneratorV2(4096),
            FileTransferCipherType.nistP256 => new ECDsaCertGeneratorV2(256),
            FileTransferCipherType.nistP521 => new ECDsaCertGeneratorV2(521),
            FileTransferCipherType.Ed25519 => new EdDSACertGeneratorV2(),
            _ => new RSACertGeneratorV2(4096)
        };
    }

    #endregion

    #region Properties

    /// <summary>
    ///     File transfer cipher type
    /// </summary>
    public FileTransferCipherType CipherType { get; init; }

    #endregion

    #region Instances

    /// <summary>
    ///     Cipher key
    /// </summary>
    private readonly GenericCertGenerator _key;

    private readonly GenericCertGeneratorV2 _certGeneratorV2;

    /// <summary>
    ///     _logger
    /// </summary>
    private readonly ILogger _logger;

    #endregion

    #region Methods

    public SecureShellKey GetEncryptedSecureShellKey(string username, string? passphrase)
    {
        var key = new SecureShellKey
        {
            Username = username,
            Passphrase = passphrase,
            CipherType = CipherGeneratorConfiguration.Type,
            // private key for Ed25519 have to be in not encrypted OPENSSH format due to Renci.SSH missing support
            PrivateKeyPEM = CipherGeneratorConfiguration.Type == FileTransferCipherType.Ed25519 ? _certGeneratorV2.ToPrivateKeyInPEM()
                : _certGeneratorV2.ToEncryptedPrivateKeyInPEM(passphrase),
            // public key in PEM for Ed25519 is not generated (it could not be constructed from OPENSSH format)
            PublicKeyPEM = CipherGeneratorConfiguration.Type == FileTransferCipherType.Ed25519 ? null
                : _certGeneratorV2.ToPublicKeyInPEM(),
            PublicKeyInAuthorizedKeysFormat = _certGeneratorV2.ToPublicKeyInAuthorizedKeysFormat(username),
            PublicKeyFingerprint = _certGeneratorV2.GetPublicKeyFingerprint()
        };
        return key;
    }

    public static string? ComputeFingerprintFromAuthorizedKeys(string? authorizedKeys)
    {
        if (string.IsNullOrWhiteSpace(authorizedKeys) || authorizedKeys == "Unable to convert")
            return null;

        try
        {
            var parts = authorizedKeys.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var pubBlob = Convert.FromBase64String(parts[1]);
                var hash = System.Security.Cryptography.SHA256.HashData(pubBlob);
                if (parts[0] == "ssh-ed25519")
                {
                    var b64 = Convert.ToBase64String(hash).TrimEnd('=');
                    return $"SHA256:{b64}";
                }
                else
                {
                    return BitConverter.ToString(hash).Replace("-", string.Empty).ToLower();
                }
            }
        }
        catch
        {
            // ignore
        }

        return null;
    }

    public static SecureShellKey GetPublicKeyFromPrivateKey(ClusterAuthenticationCredentials existingKey)
    {
        var cipherType = existingKey.CipherType != FileTransferCipherType.Unknown
            ? existingKey.CipherType
            : CipherGeneratorConfiguration.Type;

        SecureShellKey key;
        switch (existingKey.CipherType)
        {
            case FileTransferCipherType.nistP256:
            case FileTransferCipherType.nistP521:
                key = new SecureShellKey
                {
                    Username = existingKey.Username,
                    CipherType = cipherType,
                    PublicKeyPEM = GenericCertGeneratorV2.ToPublicKeyInPEMFromPrivateKey(existingKey.PrivateKey,
                        existingKey.PrivateKeyPassphrase) ?? "Unable to convert",
                    PublicKeyInAuthorizedKeysFormat =
                        ECDsaCertGeneratorV2.ToPublicKeyInAuthorizedKeysFormatFromPrivateKey(existingKey.PrivateKey,
                            existingKey.PrivateKeyPassphrase, existingKey.Username)
                };
                break;
            case FileTransferCipherType.Ed25519:
                key = new SecureShellKey
                {
                    Username = existingKey.Username,
                    CipherType = cipherType,
                    PublicKeyPEM = null,
                    PublicKeyInAuthorizedKeysFormat =
                        EdDSACertGeneratorV2.ToPublicKeyInAuthorizedKeysFormatFromPrivateKey(existingKey.PrivateKey,
                            existingKey.PrivateKeyPassphrase, existingKey.Username)
                };
                break;
            case FileTransferCipherType.RSA3072:
            case FileTransferCipherType.RSA4096:
            default:
                key = new SecureShellKey
                {
                    Username = existingKey.Username,
                    CipherType = cipherType,
                    PublicKeyPEM = GenericCertGeneratorV2.ToPublicKeyInPEMFromPrivateKey(existingKey.PrivateKey,
                        existingKey.PrivateKeyPassphrase),
                    PublicKeyInAuthorizedKeysFormat =
                        RSACertGeneratorV2.ToPublicKeyInAuthorizedKeysFormatFromPrivateKey(existingKey.PrivateKey,
                            existingKey.PrivateKeyPassphrase, existingKey.Username)
                };
                break;
        }

        key.PublicKeyFingerprint = ComputeFingerprintFromAuthorizedKeys(key.PublicKeyInAuthorizedKeysFormat);
        return key;
    }

    /// <summary>
    ///     Re-Generate key
    /// </summary>
    public void Regenerate()
    {
        _key.Regenerate();
    }

    /// <summary>
    ///     Returns the SSH private key
    /// </summary>
    /// <returns></returns>
    public string ToPrivateKey()
    {
        return _key.ToPrivateKey();
    }
    
    public string ToPrivateKeyInPEM(string passphrase = "")
    {
        return CipherGeneratorConfiguration.Type == FileTransferCipherType.Ed25519
            ? _certGeneratorV2.ToPrivateKeyInPEM()
            : _certGeneratorV2.ToEncryptedPrivateKeyInPEM(passphrase);
    }

    /// <summary>
    ///     Returns the SSH public key
    /// </summary>
    /// <returns></returns>
    public string ToPublicKey()
    {
        return _key.ToPublicKey();
    }

    /// <summary>
    ///     Returns the SSH public key in PuTTY format
    /// </summary>
    /// <returns></returns>
    public string ToPuTTYPublicKey(string comment)
    {
        if (CipherGeneratorConfiguration.Type == FileTransferCipherType.Ed25519)
            return _certGeneratorV2.ToPublicKeyInAuthorizedKeysFormat(comment);
        
        return _key.ToPuTTYPublicKey();
    }

    #endregion
}