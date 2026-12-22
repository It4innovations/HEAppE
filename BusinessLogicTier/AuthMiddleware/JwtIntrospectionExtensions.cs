using HEAppE.DomainObjects.UserAndLimitationManagement.Extensions;
using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.HpcConnectionFramework.Configuration;
using HEAppE.Utils;
using HEAppE.Services.UserOrg;
using IdentityModel.AspNetCore.OAuth2Introspection;
using IdentityModel.Client;
using log4net;
using SshCaAPI;
using SshCaAPI.Configuration;
using HEAppE.Services.Expirio;
using HEAppE.Services.TokenExchange;
using HEAppE.Exceptions.AbstractTypes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using HEAppE.Authentication;
using HEAppE.RestUtils;

namespace HEAppE.BusinessLogicTier.AuthMiddleware;

public static class JwtIntrospectionExtensions
{
    private static readonly System.Collections.Generic.HashSet<string> SafeDiagnosticClaimTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "sub", "iss", "azp", "client_id", "scope", "exp", "groups", "roles", "role"
    };

    internal static string SanitizeLogValue(string? value)
        => string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\r", string.Empty).Replace("\n", string.Empty);

    internal static string GetClientIp(HttpContext context)
    {
        var forwardedFor = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwardedFor))
        {
            var firstIp = forwardedFor.Split(',')[0].Trim();
            if (!string.IsNullOrEmpty(firstIp))
                return SanitizeLogValue(firstIp);
        }

        var realIp = context.Request.Headers["X-Real-IP"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(realIp))
            return SanitizeLogValue(realIp.Trim());

        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    /// <summary>
    ///     True when no client restriction is configured, or the token names an allowed client in its
    ///     <c>azp</c>, <c>client_id</c> or <c>aud</c> claim.
    /// </summary>
    internal static bool IsTokenForAllowedClient(System.Security.Claims.ClaimsPrincipal principal)
    {
        var allowed = JwtTokenIntrospectionConfiguration.AllowedClientIds;
        if (allowed == null || allowed.Count == 0) return true;
        if (principal == null) return false;

        return principal.Claims.Any(c =>
            (c.Type == "azp" || c.Type == "client_id" || c.Type == "aud") &&
            allowed.Contains(c.Value, StringComparer.Ordinal));
    }

    public static IServiceCollection AddSmartAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        if (true)
        {
            services.AddAuthentication(options =>
            {
                options.DefaultScheme = "SmartScheme";
                options.DefaultAuthenticateScheme = "SmartScheme";
                options.DefaultChallengeScheme = "SmartScheme";
            })
            .AddPolicyScheme("SmartScheme", "Local or JWT", options =>
            {
                options.ForwardDefaultSelector = context =>
                {
                    var log = context.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger(nameof(JwtIntrospectionExtensions));
                    var endpoint = context.GetEndpoint();
                    if (endpoint?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() != null)
                    {
                        log.LogDebug("[SmartScheme] Path: {Path} (Anonymous) -> LocalScheme", LogSanitizer.Sanitize(context.Request.Path.Value));
                        return "LocalScheme";
                    }
                    var authHeader = context.Request.Headers["Authorization"].FirstOrDefault();
                    if (JwtTokenIntrospectionConfiguration.IsEnabled && !string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    {
                        log.LogDebug("[SmartScheme] Path: {Path} -> OAuth2Introspection", LogSanitizer.Sanitize(context.Request.Path.Value));
                        return OAuth2IntrospectionDefaults.AuthenticationScheme;
                    }
                    log.LogDebug("[SmartScheme] Path: {Path} -> LocalScheme", LogSanitizer.Sanitize(context.Request.Path.Value));
                    return "LocalScheme";
                };
            })
            .AddScheme<AuthenticationSchemeOptions, LocalAuthenticationHandler>("LocalScheme", null);

            services.AddAuthentication()
                .AddOAuth2Introspection(OAuth2IntrospectionDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = JwtTokenIntrospectionConfiguration.Authority;
                    options.ClientId = JwtTokenIntrospectionConfiguration.ClientId;
                    options.ClientSecret = JwtTokenIntrospectionConfiguration.ClientSecret;
                    options.EnableCaching = false;
                    options.DiscoveryPolicy = new DiscoveryPolicy
                    {
                        ValidateIssuerName = JwtTokenIntrospectionConfiguration.ValidateIssuerName,
                        RequireHttps = JwtTokenIntrospectionConfiguration.RequireHttps,
                        ValidateEndpoints = JwtTokenIntrospectionConfiguration.ValidateEndpoints
                    };

                    options.TokenRetriever = request =>
                    {
                        var authHeader = request.Headers["Authorization"].FirstOrDefault();
                        return authHeader?.StartsWith("Bearer ") == true ? authHeader["Bearer ".Length..].Trim() : null;
                    };

                    options.Events = new OAuth2IntrospectionEvents
                    {
                        OnAuthenticationFailed = context =>
                        {
                            var log = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                                .CreateLogger(nameof(JwtIntrospectionExtensions));
                            log.LogError("[Introspection] Auth Failed (Keycloak). Error: {Error}. IP: {ClientIp}, Method: {Method}, Path: {Path}",
                                SanitizeLogValue(context.Error), GetClientIp(context.HttpContext), SanitizeLogValue(context.HttpContext.Request.Method), SanitizeLogValue(context.HttpContext.Request.Path));
                            context.HttpContext.Items["IntrospectionError"] = context.Error;
                            context.Fail($"Authentication failed (Keycloak): {context.Error}");
                            return Task.CompletedTask;
                        },
                        OnTokenValidated = async context =>
                        {
                            var log = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                                .CreateLogger(nameof(JwtIntrospectionExtensions));
                            var sub = context.Principal?.FindFirst("sub")?.Value;
                            var sid = context.Principal?.FindFirst("sid")?.Value;
                            log.LogDebug("[Introspection] Token Validated. Sub: {Sub}", sub);

                            if (!IsTokenForAllowedClient(context.Principal))
                            {
                                log.LogWarning("[Introspection] Token of sub {Sub} was not issued for an allowed client (azp/client_id/aud). IP: {ClientIp}",
                                    SanitizeLogValue(sub), GetClientIp(context.HttpContext));
                                context.Fail("The token was not issued for this service.");
                                return;
                            }
                            HEAppE.Utils.LoggingUtils.AddUserPropertiesToLogThreadContext(
                                0, null, null, sub, sid);

                            if (log.IsEnabled(LogLevel.Debug))
                            {
                                var safeClaims = context.Principal?.Claims
                                    .Where(c => SafeDiagnosticClaimTypes.Contains(c.Type))
                                    .Select(c => $"{c.Type}={c.Value}");
                                log.LogDebug("[Introspection] Safe diagnostic claims: {Claims}",
                                    safeClaims != null ? string.Join(", ", safeClaims) : string.Empty);
                            }

                            // === PostAuth token exchanges (unified service) ===
                            var tokenExchangeService = context.HttpContext.RequestServices.GetRequiredService<ITokenExchangeService>();
                            var requestContext = context.HttpContext.RequestServices.GetRequiredService<IHttpContextKeys>();

                            requestContext.Context.ClaimsPrincipal = context.Principal;
                            if (string.IsNullOrEmpty(requestContext.Context.IdpToken))
                            {
                                var authHeader = context.HttpContext.Request.Headers["Authorization"].FirstOrDefault();
                                if (authHeader?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true)
                                {
                                    var rawBearer = authHeader["Bearer ".Length..].Trim();
                                    requestContext.Context.IdpToken = rawBearer;
                                    if (string.IsNullOrEmpty(requestContext.Context.LEXISToken))
                                    {
                                        requestContext.Context.LEXISToken = rawBearer;
                                    }
                                }
                            }

                            if (tokenExchangeService.HasAutoExchangeTargets("PostAuth"))
                            {
                                try
                                {
                                    if (!string.IsNullOrEmpty(requestContext.Context.IdpToken) &&
                                        !requestContext.Context.ExchangedTokens.ContainsKey("idp"))
                                    {
                                        requestContext.Context.ExchangedTokens["idp"] = requestContext.Context.IdpToken;
                                    }

                                    var postAuthResults = await tokenExchangeService.ExecuteAutoExchangesAsync(
                                        "PostAuth",
                                        requestContext.Context.LEXISToken ?? requestContext.Context.IdpToken,
                                        requestContext.Context.ExchangedTokens);

                                    // A target that is configured must deliver its token; continuing with the
                                    // incoming token instead would hide a broken exchange configuration.
                                    var failedExchange = postAuthResults.Values.FirstOrDefault(r => !r.Success);
                                    if (failedExchange != null)
                                    {
                                        log.LogError("[Introspection] PostAuth token exchange failed for target '{Target}'. IP: {ClientIp}, Method: {Method}, Path: {Path}, Error: {Error}",
                                            failedExchange.TargetName, GetClientIp(context.HttpContext), SanitizeLogValue(context.HttpContext.Request.Method), SanitizeLogValue(context.HttpContext.Request.Path), SanitizeLogValue(failedExchange.Error));

                                        var failedResponse = context.HttpContext.Response;
                                        failedResponse.ContentType = "application/json";
                                        failedResponse.StatusCode = StatusCodes.Status401Unauthorized;
                                        await failedResponse.WriteAsJsonAsync(new ProblemDetails
                                        {
                                            Status = StatusCodes.Status401Unauthorized,
                                            Title = $"Token Exchange Failed ({failedExchange.TargetName})",
                                            Detail = AuthErrorDetail.WithTraceId(AuthErrorDetail.TokenExchange, context.HttpContext.TraceIdentifier)
                                        });

                                        context.HttpContext.Items["AuthErrorHandled"] = true;
                                        context.Fail($"Token exchange failed for target '{failedExchange.TargetName}'.");
                                        return;
                                    }
                                }
                                catch (Exception ex)
                                {
                                                                        AuthErrorDetail.LogDetails(log, ex, context.HttpContext.TraceIdentifier);
log.LogError(ex, "[Introspection] PostAuth token exchange failed. IP: {ClientIp}, Method: {Method}, Path: {Path}, Error: {Message}",
                                        GetClientIp(context.HttpContext), SanitizeLogValue(context.HttpContext.Request.Method), SanitizeLogValue(context.HttpContext.Request.Path), SanitizeLogValue(ex.Message));

                                    var problem = new ProblemDetails
                                    {
                                        Status = StatusCodes.Status502BadGateway,
                                        Title = "Token Exchange Failed",
                                        Detail = AuthErrorDetail.For(ex, AuthErrorDetail.TokenExchange, context.HttpContext.TraceIdentifier)
                                    };

                                    if (ex is ExternalException externalEx)
                                    {
                                        problem.Title = !string.IsNullOrEmpty(externalEx.ServiceName)
                                            ? $"Token Exchange External Problem ({externalEx.ServiceName})"
                                            : "Token Exchange External Problem";
                                        problem.Detail = AuthErrorDetail.For(externalEx, AuthErrorDetail.ExternalService, context.HttpContext.TraceIdentifier);
                                    }

                                    var response = context.HttpContext.Response;
                                    response.ContentType = "application/json";
                                    response.StatusCode = problem.Status.Value;
                                    await response.WriteAsJsonAsync(problem);

                                    context.HttpContext.Items["AuthErrorHandled"] = true;
                                    context.Fail(ex);
                                    return;
                                }
                            }

                            var sshCaService = context.HttpContext.RequestServices.GetRequiredService<ISshCertificateAuthorityService>();
                            var userOrgService = context.HttpContext.RequestServices.GetRequiredService<IUserOrgService>();
                            var expirioService = context.HttpContext.RequestServices.GetRequiredService<IExpirioService>();

                            try
                            {
                                await requestContext.Authorize(sshCaService, userOrgService, expirioService);
                                log.LogDebug("[Introspection] Internal Authorization Success");

                                HEAppE.Utils.LoggingUtils.AddUserPropertiesToLogThreadContext(
                                    requestContext.Context.AdaptorUserId,
                                    requestContext.Context.CurrentUser?.LogName(),
                                    requestContext.Context.Email,
                                    sub ?? requestContext.Context.CurrentUser?.IdpSub, sid);
                            }
                            catch (Exception ex)
                            {
                                                                AuthErrorDetail.LogDetails(log, ex, context.HttpContext.TraceIdentifier);
string serviceInfo = ex is HEAppE.Exceptions.AbstractTypes.ExternalException ee && !string.IsNullOrEmpty(ee.ServiceName) ? $" ({ee.ServiceName})" : "";
                                log.LogError("[Introspection] Internal Authorization Failed{ServiceInfo}. IP: {ClientIp}, Method: {Method}, Path: {Path}, Error: {Message}",
                                    serviceInfo, GetClientIp(context.HttpContext), SanitizeLogValue(context.HttpContext.Request.Method), SanitizeLogValue(context.HttpContext.Request.Path), SanitizeLogValue(ex.Message));

                                var problem = new ProblemDetails
                                {
                                    Status = StatusCodes.Status401Unauthorized,
                                    Title = "Unauthorized Access",
                                    Detail = AuthErrorDetail.For(ex, AuthErrorDetail.Unauthorized, context.HttpContext.TraceIdentifier)
                                };

                                if (ex is HEAppE.Exceptions.External.AuthenticationTypeException authEx)
                                {
                                    problem.Title = authEx.ServiceName != null ? $"Unauthorized Access ({authEx.ServiceName})" : "Unauthorized Access";
                                    problem.Detail = AuthErrorDetail.For(authEx, AuthErrorDetail.Unauthorized, context.HttpContext.TraceIdentifier);
                                }
                                else if (ex is ExternalException externalEx)
                                {
                                    problem.Status = StatusCodes.Status502BadGateway;
                                    problem.Title = !string.IsNullOrEmpty(externalEx.ServiceName) ? $"External Problem ({externalEx.ServiceName})" : "External Problem";
                                    problem.Detail = AuthErrorDetail.For(externalEx, AuthErrorDetail.ExternalService, context.HttpContext.TraceIdentifier);
                                }

                                var response = context.HttpContext.Response;
                                response.ContentType = "application/json";
                                response.StatusCode = problem.Status.Value;
                                await response.WriteAsJsonAsync(problem);
                                context.HttpContext.Items["AuthErrorHandled"] = true;
                                context.Fail(ex);
                                return;
                            }

                            // === Legacy SSH CA fallback (when no PostAuth targets configured) ===
                            if (!requestContext.Context.ExchangedTokens.ContainsKey("sshca") &&
                                JwtTokenIntrospectionConfiguration.IsEnabled &&
                                SshCaSettings.UseCertificateAuthorityForAuthentication)
                            {
                                var httpClientFactory = context.HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>();
                                var client = httpClientFactory.CreateClient();
                         
                                string rawVersion = (GlobalContext.Properties["instanceVersion"] ?? "unknown").ToString();
                                string sanitizedVersion = string.IsNullOrWhiteSpace(rawVersion) ? "unknown" : rawVersion.Replace('/', '-');
                                string rawInstanceId = HPCConnectionFrameworkConfiguration.ScriptsSettings.InstanceIdentifier;
                                string sanitizedInstanceId = string.IsNullOrWhiteSpace(rawInstanceId) ? "unknown" : rawInstanceId.Replace('/', '-');
                                //add user agent
                                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"HEAppE-{sanitizedInstanceId}/{sanitizedVersion}");
                                //get token endpoint from discovery document
                                var disco = await client.GetDiscoveryDocumentAsync(JwtTokenIntrospectionConfiguration.Authority);
                                if (disco.IsError)
                                {
                                    log.LogError("[Introspection] Discovery document retrieval failed (Keycloak): {Error}", disco.Error);

                                    var problem = new ProblemDetails
                                    {
                                        Status = StatusCodes.Status502BadGateway,
                                        Title = "External Problem (Keycloak)",
                                        Detail = AuthErrorDetail.WithTraceId(AuthErrorDetail.ExternalService, context.HttpContext.TraceIdentifier)
                                    };

                                    var response = context.HttpContext.Response;
                                    response.ContentType = "application/json";
                                    response.StatusCode = problem.Status.Value;
                                    await response.WriteAsJsonAsync(problem);
                                    context.HttpContext.Items["AuthErrorHandled"] = true;
                                    context.Fail($"Token exchange failed (Keycloak discovery error): {disco.Error}");
                                    return;
                                }
                                else
                                {
                                    log.LogDebug("[Introspection] Discovery document retrieved successfully. Token endpoint: {TokenEndpoint}", disco.TokenEndpoint);
                                }
                                try
                                {
                                    await requestContext.ExchangeSshCaToken(disco.TokenEndpoint, client);
                                }
                                catch (Exception ex)
                                {
                                                                        AuthErrorDetail.LogDetails(log, ex, context.HttpContext.TraceIdentifier);
log.LogError(ex, "[Introspection] SSH CA token exchange failed: {Message}", ex.Message);

                                    var problem = new ProblemDetails
                                    {
                                        Status = StatusCodes.Status401Unauthorized,
                                        Title = "SSH CA Token Exchange Failed",
                                        Detail = AuthErrorDetail.For(ex, AuthErrorDetail.TokenExchange, context.HttpContext.TraceIdentifier)
                                    };

                                    if (ex is ExternalException externalEx)
                                    {
                                        problem.Status = StatusCodes.Status502BadGateway;
                                        problem.Title = !string.IsNullOrEmpty(externalEx.ServiceName) ? $"SSH CA Token Exchange External Problem ({externalEx.ServiceName})" : "SSH CA Token Exchange External Problem";
                                        problem.Detail = AuthErrorDetail.For(externalEx, AuthErrorDetail.ExternalService, context.HttpContext.TraceIdentifier);
                                    }

                                    var response = context.HttpContext.Response;
                                    response.ContentType = "application/json";
                                    response.StatusCode = problem.Status.Value;
                                    await response.WriteAsJsonAsync(problem);
                                    context.HttpContext.Items["AuthErrorHandled"] = true;
                                    context.Fail(ex);
                                    return;
                                }
                            }
                        }
                    };
                });

            services.AddTransient<LoggingHandler>();
            services.AddHttpClient(OAuth2IntrospectionDefaults.BackChannelHttpClientName)
                .ConfigureHighThroughputSocketsHandler()
                .AddHttpMessageHandler<LoggingHandler>()
                .ConfigureHttpClient(client =>
                {
                    var rawVersion = (GlobalContext.Properties["instanceVersion"] ?? "unknown").ToString();
                    var sanitizedVersion = string.IsNullOrWhiteSpace(rawVersion) ? "unknown" : rawVersion.Replace('/', '-');
                    var rawInstanceId = HPCConnectionFrameworkConfiguration.ScriptsSettings.InstanceIdentifier;
                    var sanitizedInstanceId = string.IsNullOrWhiteSpace(rawInstanceId) ? "unknown" : rawInstanceId.Replace('/', '-');
                    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"HEAppE-{sanitizedInstanceId}/{sanitizedVersion}");
                });

            services.AddHttpClient<IJwtTokenIntrospectionService, HEAppE.Authentication.JwtTokenIntrospectionService>(client =>
            {
                if (!string.IsNullOrEmpty(JwtTokenIntrospectionConfiguration.Authority))
                {
                    client.BaseAddress = new Uri(JwtTokenIntrospectionConfiguration.Authority);
                }
                var rawVersion = (GlobalContext.Properties["instanceVersion"] ?? "unknown").ToString();
                var sanitizedVersion = string.IsNullOrWhiteSpace(rawVersion) ? "unknown" : rawVersion.Replace('/', '-');
                var rawInstanceId = HPCConnectionFrameworkConfiguration.ScriptsSettings.InstanceIdentifier;
                var sanitizedInstanceId = string.IsNullOrWhiteSpace(rawInstanceId) ? "unknown" : rawInstanceId.Replace('/', '-');
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"HEAppE-{sanitizedInstanceId}/{sanitizedVersion}");
                client.Timeout = TimeSpan.FromSeconds(30);
            })
            .ConfigureHighThroughputSocketsHandler()
            .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.TransientRetryPolicy)
            .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);
        }
        return services;
    }
}

public class LoggingHandler : DelegatingHandler
{
    private readonly ILogger<LoggingHandler> _log;

    public LoggingHandler(ILogger<LoggingHandler> logger)
    {
        _log = logger;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, System.Threading.CancellationToken cancellationToken)
    {
        _log.LogDebug("[Introspection Request] {Method} {RequestUri}", request.Method, request.RequestUri);

        var response = await base.SendAsync(request, cancellationToken);

        _log.LogDebug("[Introspection Response] Status: {StatusCode}", response.StatusCode);

        return response;
    }
}