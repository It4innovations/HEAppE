using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HEAppE.HpcConnectionFramework.Configuration;
using log4net;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace HEAppE.HpcConnectionFramework.SystemConnectors.SSH;

/// <summary>
///     Verifies SSH host keys against the fingerprints configured in
///     <c>HPCConnectionFrameworkSettings:SshClientSettings:HostKeyFingerprints</c>.
/// </summary>
public static class SshHostKeyVerifier
{
    private static readonly ILog Log = LogManager.GetLogger(typeof(SshHostKeyVerifier));
    private static readonly ConcurrentDictionary<string, string> WarnedHosts = new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, string> HostAliases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Remembers that <paramref name="connectHost" /> (for example one resolved address of a host with
    ///     several addresses) stands for <paramref name="configuredHost" />, so that the fingerprints
    ///     configured for the host name are applied to the connection as well.
    /// </summary>
    public static void RegisterHostAlias(string connectHost, string configuredHost)
    {
        if (string.IsNullOrEmpty(connectHost) || string.IsNullOrEmpty(configuredHost)) return;
        if (string.Equals(connectHost, configuredHost, StringComparison.OrdinalIgnoreCase)) return;
        HostAliases[connectHost] = configuredHost;
    }

    /// <summary>
    ///     Handler for <see cref="BaseClient.HostKeyReceived" />.
    /// </summary>
    public static void OnHostKeyReceived(object sender, HostKeyEventArgs e)
    {
        var host = (sender as BaseClient)?.ConnectionInfo?.Host;
        e.CanTrust = IsTrusted(host, e.FingerPrintSHA256, HPCConnectionFrameworkConfiguration.SshClientSettings);
    }

    /// <summary>
    ///     Decides whether a presented host key is trusted for <paramref name="host" />.
    /// </summary>
    public static bool IsTrusted(string host, string presentedSha256Fingerprint, SshClientConfiguration settings)
    {
        var presented = Normalize(presentedSha256Fingerprint);
        if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(presented))
        {
            Log.Error("SSH host key rejected: host name or fingerprint is unknown.");
            return false;
        }

        if (settings?.HostKeyFingerprints != null &&
            !settings.HostKeyFingerprints.ContainsKey(host) &&
            HostAliases.TryGetValue(host, out var configuredHost))
            host = configuredHost;

        if (settings?.HostKeyFingerprints != null &&
            settings.HostKeyFingerprints.TryGetValue(host, out var expected) &&
            expected != null && expected.Length > 0)
        {
            if (expected.Select(Normalize).Any(f => string.Equals(f, presented, StringComparison.Ordinal)))
                return true;

            Log.Error($"SSH host key for \"{host}\" does not match any configured fingerprint (presented SHA256:{presented}). Connection refused.");
            return false;
        }

        if (settings?.RequireHostKeyPinning == true)
        {
            Log.Error($"SSH host \"{host}\" has no configured host-key fingerprint and RequireHostKeyPinning is enabled (presented SHA256:{presented}). Connection refused.");
            return false;
        }

        if (!WarnedHosts.TryGetValue(host, out var warned) || warned != presented)
        {
            WarnedHosts[host] = presented;
            Log.Warn($"SSH host key for \"{host}\" is not pinned; accepting SHA256:{presented}. Add it to SshClientSettings:HostKeyFingerprints.");
        }

        return true;
    }

    /// <summary>
    ///     OpenSSH "-o" options enforcing host-key checking for the ssh/sftp command-line clients.
    /// </summary>
    public static IReadOnlyList<string> GetOpenSshHostKeyOptions()
    {
        var settings = HPCConnectionFrameworkConfiguration.SshClientSettings;
        var options = new List<string>();
        if (!string.IsNullOrWhiteSpace(settings?.KnownHostsFile))
        {
            options.Add("-o");
            options.Add($"UserKnownHostsFile={settings.KnownHostsFile}");
        }

        var strict = !string.IsNullOrWhiteSpace(settings?.KnownHostsFile) || settings?.RequireHostKeyPinning == true;
        options.Add("-o");
        options.Add(strict ? "StrictHostKeyChecking=yes" : "StrictHostKeyChecking=accept-new");
        return options;
    }

    /// <summary>
    ///     Host authentication for Tmds.Ssh clients: keys already in known_hosts are accepted by Tmds.Ssh,
    ///     changed keys are refused, and unknown keys are checked against the configured fingerprints.
    /// </summary>
    public static ValueTask<bool> AuthenticateTmdsHost(Tmds.Ssh.HostAuthenticationContext context, CancellationToken cancellationToken)
    {
        if (context.KnownHostResult == Tmds.Ssh.KnownHostResult.Changed) return ValueTask.FromResult(false);
        var host = context.ConnectionInfo.HostName;
        var fingerprint = context.ConnectionInfo.ServerKey?.Key?.SHA256FingerPrint;
        return ValueTask.FromResult(IsTrusted(host, fingerprint, HPCConnectionFrameworkConfiguration.SshClientSettings));
    }

    private static string Normalize(string fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint)) return null;
        var value = fingerprint.Trim();
        if (value.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase)) value = value.Substring(7);
        return value.TrimEnd('=');
    }
}
