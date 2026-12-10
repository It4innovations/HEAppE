using System.Security.Cryptography;
using System.Text;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.DataStagingAPI.Configuration;
using Microsoft.Extensions.Options;

namespace HEAppE.DataStagingAPI;

/// <summary>
///     Authorization filter
/// </summary>
public class AuthorizationKeyFilter : IEndpointFilter
{
    /// <summary>
    ///     options
    /// </summary>
    private readonly ApplicationAPIOptions _options;

    public AuthorizationKeyFilter(IOptions<ApplicationAPIOptions> options)
    {
        _options = options.Value;
    }

    /// <summary>
    ///     Apply filter
    /// </summary>
    /// <param name="context">Context</param>
    /// <param name="next">Next</param>
    /// <returns></returns>
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (!ClientNetworkGuard.IsAllowed(context.HttpContext, _options.AllowedClientNetworks, _options.TrustedProxyNetworks))
            return TypedResults.StatusCode(StatusCodes.Status403Forbidden);

        // A request without the API key is allowed only when its bearer token was actually validated
        // by the authentication middleware. The mere presence of an Authorization header is not enough.
        if (IsAuthenticatedByBearer(context.HttpContext)) return await next(context);

        if (string.IsNullOrEmpty(_options.AuthenticationToken) ||
            !context.HttpContext.Request.Headers.TryGetValue(_options.AuthenticationParamHeaderName, out var authKey) ||
            !IsMatchingKey(authKey.ToString(), _options.AuthenticationToken))
            return TypedResults.Unauthorized();

        return await next(context);
    }

    /// <summary>
    ///     Name of the local fallback scheme. It authenticates every request without X-API-Key as an internal
    ///     identity, so an identity from this scheme never proves that a bearer token was validated.
    /// </summary>
    internal const string LocalSchemeName = "LocalScheme";

    internal static bool IsAuthenticatedByBearer(HttpContext httpContext)
    {
        var authHeader = httpContext.Request.Headers.Authorization.ToString();
        if (!authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;

        // Without introspection or LEXIS bearer auth the token is ignored by the pipeline.
        if (!JwtTokenIntrospectionConfiguration.IsEnabled && !LexisAuthenticationConfiguration.UseBearerAuth)
            return false;

        return httpContext.User?.Identities.Any(i =>
            i.IsAuthenticated &&
            !string.Equals(i.AuthenticationType, LocalSchemeName, StringComparison.Ordinal)) == true;
    }

    private static bool IsMatchingKey(string provided, string expected)
    {
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided ?? string.Empty));
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(providedHash, expectedHash);
    }
}