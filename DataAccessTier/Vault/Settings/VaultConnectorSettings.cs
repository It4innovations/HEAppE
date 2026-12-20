using System;
using SshCaAPI.Configuration;

namespace HEAppE.DataAccessTier.Vault.Settings;

public class VaultConnectorSettings
{
    #region Properties
    /// <summary>
    /// When false, HEAppE runs without Vault: no secret is read from it or written to it. Requires
    /// SSH CA authentication with ephemeral keys (SshCaSettings).
    /// </summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>
    /// Vault base address for the connection (with port)
    /// </summary>
    public static string VaultBaseAddress { get; set; } = "http://vaultagent:8100";
    
    /// <summary>
    /// Cluster authentication credentials path
    /// </summary>
    public static string ClusterAuthenticationCredentialsPath { get; set; } = "v1/HEAppE/data/ClusterAuthenticationCredentials";

    /// <summary>
    /// Vault connection timeout in seconds
    /// </summary>
    public static double ConnectionTimeoutInSeconds { get; set; } = 15;
    
    #endregion

    #region Methods
    /// <summary>
    /// Stops the start on a combination of settings that would leave HEAppE without a way to
    /// authenticate to a cluster.
    /// </summary>
    public static void ValidateDeploymentMode()
    {
        if (SshCaSettings.UseEphemeralKeys && !SshCaSettings.UseCertificateAuthorityForAuthentication)
            throw new InvalidOperationException(
                "SshCaSettings:UseEphemeralKeys requires SshCaSettings:UseCertificateAuthorityForAuthentication to be true.");

        if (!Enabled && !SshCaSettings.UseEphemeralKeys)
            throw new InvalidOperationException(
                "VaultConnectorSettings:Enabled is false, so no password or private key can be stored. Set SshCaSettings:UseCertificateAuthorityForAuthentication and SshCaSettings:UseEphemeralKeys to true, or enable Vault.");
    }
    #endregion
}