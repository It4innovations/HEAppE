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
    /// <param name="tokenIntrospectionEnabled">
    /// Value of JwtTokenIntrospectionConfiguration:IsEnabled of an application that hands key pairs
    /// to its clients (the REST API): the certificate of such a key is requested only for a user who
    /// signed in through token introspection. Null skips the check.
    /// </param>
    public static void ValidateDeploymentMode(bool? tokenIntrospectionEnabled = null)
    {
        if (SshCaSettings.UseEphemeralKeys && !SshCaSettings.UseCertificateAuthorityForAuthentication)
            throw new InvalidOperationException(
                "SshCaSettings:UseEphemeralKeys requires SshCaSettings:UseCertificateAuthorityForAuthentication to be true.");

        if (SshCaSettings.UseEphemeralKeys && tokenIntrospectionEnabled == false)
            throw new InvalidOperationException(
                "SshCaSettings:UseEphemeralKeys requires JwtTokenIntrospectionConfiguration:IsEnabled to be true: without it the key pair handed to a client for a file transfer would get no certificate from the SSH CA.");

        if (!Enabled && !SshCaSettings.UseEphemeralKeys)
            throw new InvalidOperationException(
                "VaultConnectorSettings:Enabled is false, so no password or private key can be stored. Set SshCaSettings:UseCertificateAuthorityForAuthentication and SshCaSettings:UseEphemeralKeys to true, or enable Vault.");
    }
    #endregion
}