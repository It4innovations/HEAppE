using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.IO;
using System.Text;
using HEAppE.DomainObjects.FileTransfer;
using HEAppE.DomainObjects.JobManagement;

namespace HEAppE.DomainObjects.ClusterInformation;

[Table("ClusterAuthenticationCredentials")]
public class ClusterAuthenticationCredentials : IdentifiableDbEntity, ISoftDeletableEntity
{
    #region Properties

    [Required] [StringLength(300)] public string Username { get; set; }

    //VAULT

    private ClusterProjectCredentialVaultPart _vaultData = ClusterProjectCredentialVaultPart.Empty;

    public bool IsVaultDataLoaded => _vaultData != ClusterProjectCredentialVaultPart.Empty;

    [StringLength(300)]
    public string Password
    {
        get => _vaultData.Password;
        set => _vaultData = _vaultData with { Password = value };
    }

    public string PrivateKey
    {
        get => _vaultData.PrivateKey;
        set => _vaultData = _vaultData with { PrivateKey = value };
    }

    public string PrivateKeyCertificate
    {
        get => _vaultData.PrivateKeyCertificate;
        set => _vaultData = _vaultData with { PrivateKeyCertificate = value };
    }

    [StringLength(300)]
    public string PrivateKeyPassphrase
    {
        get => _vaultData.PrivateKeyPassword;
        set => _vaultData = _vaultData with { PrivateKeyPassword = value };
    }

    //VAULT
    [Required] public ClusterAuthenticationCredentialsAuthType AuthenticationType { get; set; }


    [Required] public FileTransferCipherType CipherType { get; set; }


    [StringLength(200)] public string PublicKeyFingerprint { get; set; }

    [StringLength(200)] public string PublicKey { get; set; }

    [NotMapped]
    public long? SessionUserId { get; set; }

    [Required] public bool IsGenerated { get; set; } = false;

    [Required] public bool IsDeleted { get; set; } = false;

    public virtual List<ClusterProjectCredential> ClusterProjectCredentials { get; set; } = new();

    #endregion

    #region Override Methods

    public override string ToString()
    {
        return
            $"ClusterAuthenticationCredentials: Username={Username}, AuthenticationType={AuthenticationType}, CipherType={CipherType}";
    }

    public void ImportVaultData(ClusterProjectCredentialVaultPart data)
    {
        var fromBase64PK = Encoding.UTF8.GetString(Convert.FromBase64String(data.PrivateKey));
        var fromBase64PKCert = Encoding.UTF8.GetString(Convert.FromBase64String(data.PrivateKeyCertificate));
        var passphrase = data.PrivateKeyPassword;
        var password = data.Password;
        _vaultData = data with
        {
            PrivateKey = fromBase64PK,
            PrivateKeyCertificate = fromBase64PKCert,
            PrivateKeyPassword = passphrase,
            Password = password
        };
    }

    /// <param name="withPrivateKeyEncode">Encode the key material for the vault.</param>
    /// <param name="privateKeyMayBeFilePath">
    ///     When true, a private key value that is the path of an existing file is replaced with the content
    ///     of that file. Only the seeding of the database may use it; a value received through the API is
    ///     never treated as a path on the server.
    /// </param>
    public ClusterProjectCredentialVaultPart ExportVaultData(bool withPrivateKeyEncode = true, bool privateKeyMayBeFilePath = false)
    {
        if (_vaultData.Id != Id) _vaultData = _vaultData with { Id = Id };

        if (privateKeyMayBeFilePath && PrivateKey != null && Path.Exists(PrivateKey)) PrivateKey = File.ReadAllText(PrivateKey);

        var base64PK = (PrivateKey == null) ? null :
            Convert.ToBase64String(Encoding.UTF8.GetBytes(PrivateKey.Replace("\r\n", "\n"))); // Replace CRLF with LF
        var base64PKCert = (PrivateKeyCertificate == null) ? null :
            Convert.ToBase64String(
                Encoding.UTF8.GetBytes(PrivateKeyCertificate.Replace("\r\n", "\n"))); // Replace CRLF with LF
        var passphrase = PrivateKeyPassphrase;
        var password = Password;

        return withPrivateKeyEncode
            ? _vaultData with
            {
                PrivateKey = base64PK,
                PrivateKeyCertificate = base64PKCert,
                PrivateKeyPassword = passphrase,
                Password = password
            }
            : _vaultData;
    }

    #endregion
}
