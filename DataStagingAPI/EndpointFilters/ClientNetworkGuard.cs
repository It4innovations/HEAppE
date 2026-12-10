using System.Net;

namespace HEAppE.DataStagingAPI;

/// <summary>
///     Restricts callers to configured IP addresses / CIDR ranges.
/// </summary>
public static class ClientNetworkGuard
{
    /// <summary>
    ///     True when no networks are configured or the client address lies in one of them.
    ///     The X-Forwarded-For header is used only when the direct peer is a trusted proxy;
    ///     then its right-most entry (added by that proxy) is taken as the client address.
    /// </summary>
    public static bool IsAllowed(HttpContext httpContext, string[] allowedNetworks, string[] trustedProxyNetworks)
    {
        if (allowedNetworks == null || allowedNetworks.Length == 0) return true;

        var client = Normalize(httpContext.Connection.RemoteIpAddress);
        if (client == null) return false;

        if (IsInAny(client, trustedProxyNetworks) &&
            httpContext.Request.Headers.TryGetValue("X-Forwarded-For", out var forwarded))
        {
            var last = forwarded.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
            if (!IPAddress.TryParse(last, out var forwardedClient)) return false;
            client = Normalize(forwardedClient);
        }

        return IsInAny(client, allowedNetworks);
    }

    private static bool IsInAny(IPAddress address, string[] networks)
    {
        if (networks == null) return false;
        foreach (var entry in networks)
        {
            if (string.IsNullOrWhiteSpace(entry)) continue;
            var value = entry.Trim();
            if (!value.Contains('/'))
                value += Normalize(IPAddress.TryParse(value, out var single) ? single : null)?.AddressFamily ==
                         System.Net.Sockets.AddressFamily.InterNetworkV6 ? "/128" : "/32";
            if (IPNetwork.TryParse(value, out var network) && network.Contains(address)) return true;
        }

        return false;
    }

    private static IPAddress Normalize(IPAddress address) =>
        address != null && address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
