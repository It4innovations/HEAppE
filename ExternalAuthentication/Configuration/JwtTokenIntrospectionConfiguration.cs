using System.Collections.Generic;

namespace HEAppE.ExternalAuthentication.Configuration;

/// <summary>
/// Configuration for JWT token introspection
/// </summary>
public class JwtTokenIntrospectionConfiguration
{
    public static LexisTokenFlowConfiguration LexisTokenFlowConfiguration { get; set; } = new();
    public static bool IsEnabled { get; set; } = false;
    public static string Authority { get; set; } = string.Empty;
    public static string ClientId { get; set; } = string.Empty;
    public static string ClientSecret { get; set; } = string.Empty;
    public static bool RequireHttps { get; set; } = true;
    public static bool ValidateIssuerName { get; set; } = false;
    public static bool ValidateEndpoints { get; set; } = true;

    /// <summary>
    ///     Client identifiers whose tokens are accepted. A token passes when its <c>azp</c>, <c>client_id</c>
    ///     or one of its <c>aud</c> values is in the list. An empty list accepts every active token of the
    ///     identity provider, as in previous versions.
    /// </summary>
    public static List<string> AllowedClientIds { get; set; } = new();
    public static TokenExchangeConfiguration TokenExchangeConfiguration { get; set; } = new();
}