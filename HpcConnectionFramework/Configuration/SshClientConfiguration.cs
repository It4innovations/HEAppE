using System;
using System.Collections.Generic;

namespace HEAppE.HpcConnectionFramework.Configuration;

/// <summary>
///     Cluster connection pool configuration
/// </summary>
public sealed class SshClientConfiguration
{
    #region Properties
    /// <summary>
    ///     Connection retry attempts
    /// </summary>
    public int ConnectionRetryAttempts { get; set; } = 3;

    /// <summary>
    ///     Connection retry attempts (value in ms)
    /// </summary>
    public int ConnectionTimeout { get; set; } = 30000;

    /// <summary>
    ///     Expected SSH host-key fingerprints per host name (as used in the cluster's MasterNodeName,
    ///     ServerHostname or proxy host). Values are SHA256 fingerprints as printed by
    ///     <c>ssh-keygen -lf</c>, e.g. "SHA256:abc...". A host may list several keys.
    /// </summary>
    public Dictionary<string, string[]> HostKeyFingerprints { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     When true, connections to hosts without a configured fingerprint are refused.
    ///     When false, such hosts are accepted and their fingerprint is logged as a warning.
    /// </summary>
    public bool RequireHostKeyPinning { get; set; } = false;

    /// <summary>
    ///     Optional known_hosts file used by OpenSSH-based clients (ssh-agent mode). When set, or when
    ///     <see cref="RequireHostKeyPinning" /> is true, unknown host keys are refused; otherwise the
    ///     first key seen is accepted and later changes are refused (accept-new).
    /// </summary>
    public string KnownHostsFile { get; set; }

    #endregion
}