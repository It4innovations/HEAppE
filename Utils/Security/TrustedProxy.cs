using System.Net;
using System.Net.Sockets;

namespace HEAppE.Utils.Security;

/// <summary>
///     Decides whether the direct peer of a connection is a reverse proxy whose client-address
///     header (for example X-Real-IP) may be believed. A header sent by any other peer is set by
///     the client itself and must be dropped before it is used for rate limiting.
/// </summary>
public static class TrustedProxy
{
    private static readonly IPNetwork[] PrivateNetworks =
    {
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("fc00::/7"),
        IPNetwork.Parse("fe80::/10")
    };

    /// <summary>
    ///     True when <paramref name="peer" /> lies in one of <paramref name="trustedNetworks" />
    ///     (addresses or CIDR ranges). When no network is configured, only a loopback or private
    ///     address is trusted, which covers a reverse proxy on the same host or container network.
    /// </summary>
    public static bool IsTrusted(IPAddress peer, string[] trustedNetworks)
    {
        if (peer == null) return false;
        if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();

        var configured = false;
        if (trustedNetworks != null)
        {
            foreach (var entry in trustedNetworks)
            {
                if (string.IsNullOrWhiteSpace(entry)) continue;
                configured = true;
                var value = entry.Trim();
                if (!value.Contains('/') && IPAddress.TryParse(value, out var single))
                    value += single.AddressFamily == AddressFamily.InterNetworkV6 ? "/128" : "/32";
                if (IPNetwork.TryParse(value, out var network) && network.Contains(peer)) return true;
            }
        }

        if (configured) return false;
        if (IPAddress.IsLoopback(peer)) return true;
        foreach (var network in PrivateNetworks)
        {
            if (network.Contains(peer)) return true;
        }

        return false;
    }
}
