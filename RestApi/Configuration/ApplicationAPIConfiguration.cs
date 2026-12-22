namespace HEAppE.RestApi.Configuration;

/// <summary>
///     Application API configuration
/// </summary>
public sealed class ApplicationAPIConfiguration
{
    #region Properties

    /// <summary>
    ///     Allowed hosts
    /// </summary>
    public static string[] AllowedHosts { get; set; }

    /// <summary>
    ///     Addresses or CIDR ranges of the reverse proxies whose client-address header
    ///     (IpRateLimiting:RealIpHeader) is believed. When empty, only a proxy that connects from
    ///     a loopback or private address is believed.
    /// </summary>
    public static string[] TrustedProxyNetworks { get; set; }

    /// <summary>
    ///     Deployment settings
    /// </summary>
    public static DeploymentInformationsConfiguration DeploymentSettings { get; } = new();

    /// <summary>
    ///     Swagger documentation settings
    /// </summary>
    public static SwaggerConfiguration SwaggerDocSettings { get; } = new();

    #endregion
}