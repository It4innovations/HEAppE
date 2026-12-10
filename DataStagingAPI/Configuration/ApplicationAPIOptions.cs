namespace HEAppE.DataStagingAPI.Configuration;
#nullable disable
public class ApplicationAPIOptions
{
    public string[] AllowedHosts { get; set; } = System.Array.Empty<string>();

    public string AuthenticationParamHeaderName { get; set; } = "AuthKey";

    public string AuthenticationToken { get; set; }

    /// <summary>
    ///     IP addresses or CIDR ranges allowed to call the DataStaging API (e.g. "10.0.0.5", "10.0.0.0/24").
    ///     Empty = no restriction.
    /// </summary>
    public string[] AllowedClientNetworks { get; set; } = System.Array.Empty<string>();

    /// <summary>
    ///     Reverse proxies (IP or CIDR) whose X-Forwarded-For header is trusted to carry the client address.
    /// </summary>
    public string[] TrustedProxyNetworks { get; set; } = System.Array.Empty<string>();

    public DeploymentOptions DeploymentConfiguration { get; set; } = new();

    public SwaggerOptions SwaggerConfiguration { get; set; } = new();
}