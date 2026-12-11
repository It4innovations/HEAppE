using HEAppE.DomainObjects.UserAndLimitationManagement.Extensions;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using HEAppE.BusinessLogicTier.Factory;
using HEAppE.DataAccessTier.Factory.UnitOfWork;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Authentication;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.Exceptions.AbstractTypes;
using HEAppE.Exceptions.External; // Důležité pro vyhazování známých výjimek
using HEAppE.ExternalAuthentication;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using HEAppE.Utils;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using SshCaAPI;

namespace HEAppE.BusinessLogicTier.AuthMiddleware;

public interface IRequestContext
{
    public AdaptorUser? CurrentUser { get; set; }
    public long AdaptorUserId { get; set; } 
    public string UserName { get; set; }
    public string Email { get; set; }
    public string UserInfo { get; set; }
    public string SshCaToken { get; set; } 
    public string IdpToken { get; set; }
    public string LEXISToken { get; set; }

    /// <summary>
    /// UserOrg token – backed by ExchangedTokens["userorg"].
    /// </summary>
    public string? UserOrgToken { get; set; }

    /// <summary>
    /// Expirio token – backed by ExchangedTokens["expirio"], falling back to LEXISToken or IdpToken.
    /// </summary>
    public string? ExpirioToken { get; set; }

    /// <summary>
    /// Authenticated claims principal (if Bearer token was validated via introspection or JWT).
    /// </summary>
    public System.Security.Claims.ClaimsPrincipal? ClaimsPrincipal { get; set; }

    /// <summary>
    /// Dictionary of all exchanged tokens, keyed by target name.
    /// Used by the unified token exchange system.
    /// </summary>
    Dictionary<string, string> ExchangedTokens { get; }

    /// <summary>
    /// Get an exchanged token by target name.
    /// </summary>
    string? GetExchangedToken(string targetName);
}

public class RequestContext : IRequestContext
{
    private string _sshCaToken;
    private string _idpToken;
    private string? _userOrgToken;
    private string? _expirioToken;

    [JsonIgnore]
    public AdaptorUser? CurrentUser { get; set; }
    public long AdaptorUserId { get; set; } 
    public string UserName { get; set; }
    public string Email { get; set; }
    public string UserInfo { get; set; }

    /// <summary>
    /// SSH CA token – backed by ExchangedTokens["sshca"] for backward compatibility.
    /// </summary>
    [JsonIgnore]
    public string SshCaToken
    {
        get => GetExchangedToken("sshca") ?? _sshCaToken;
        set { _sshCaToken = value; if (value != null) ExchangedTokens["sshca"] = value; }
    }

    /// <summary>
    /// IdP / FIP token – backed by ExchangedTokens["idp"] or ExchangedTokens["fip"] for backward compatibility.
    /// </summary>
    [JsonIgnore]
    public string IdpToken
    {
        get => GetExchangedToken("idp") ?? GetExchangedToken("fip") ?? _idpToken;
        set { _idpToken = value; if (value != null) ExchangedTokens["idp"] = value; }
    }

    /// <summary>
    /// UserOrg token – backed by ExchangedTokens["userorg"] if present.
    /// </summary>
    [JsonIgnore]
    public string? UserOrgToken
    {
        get => GetExchangedToken("userorg") ?? _userOrgToken;
        set { _userOrgToken = value; if (value != null) ExchangedTokens["userorg"] = value; }
    }

    /// <summary>
    /// Expirio token – backed by ExchangedTokens["expirio"] if present, otherwise falls back to LEXISToken or IdpToken.
    /// </summary>
    [JsonIgnore]
    public string? ExpirioToken
    {
        get => GetExchangedToken("expirio") ?? _expirioToken ?? (!string.IsNullOrEmpty(LEXISToken) ? LEXISToken : IdpToken);
        set { _expirioToken = value; if (value != null) ExchangedTokens["expirio"] = value; }
    }

    [JsonIgnore]
    public string LEXISToken { get; set; }

    /// <inheritdoc />
    [JsonIgnore]
    public System.Security.Claims.ClaimsPrincipal? ClaimsPrincipal { get; set; }

    /// <inheritdoc />
    [JsonIgnore]
    public Dictionary<string, string> ExchangedTokens { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public string? GetExchangedToken(string targetName)
        => ExchangedTokens.TryGetValue(targetName, out var token) ? token : null;
}

public interface IHttpContextKeys
{
    Task<AdaptorUser> Authorize(ISshCertificateAuthorityService sshCertificateAuthorityService, IUserOrgService userOrgService, IExpirioService expirioService);
    Task<string> ExchangeSshCaToken(string tokenExchangeAddress, HttpClient httpClient);
    
    IRequestContext Context { get;  }
}

public class HttpContextKeys : IHttpContextKeys
{
    private readonly IRequestContext _context;
    public IRequestContext Context => _context;
    private readonly ILogger _logger;
    private readonly IMemoryCache? _memoryCache;

    public HttpContextKeys(IRequestContext context, ILoggerFactory loggerFactory, IMemoryCache? memoryCache = null)
    {
        _context = context;
        _logger = loggerFactory.CreateLogger("HEAppE.BusinessLogicTier.AuthMiddleware.HttpContextKeys");
        _memoryCache = memoryCache;
    }

    public async Task<AdaptorUser> Authorize(ISshCertificateAuthorityService sshCertificateAuthorityService, IUserOrgService userOrgService, IExpirioService expirioService)
    {
        _logger.LogDebug("[Authorize] Starting user authorization flow.");

        using var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger);
        AdaptorUser user = null;
        try
        {
            var provider = UserRoleSourceProviderResolver.Resolve(
                null, userOrgService, sshCertificateAuthorityService, this, expirioService);

            var effectiveUserOrgToken = Context.GetExchangedToken("userorg");
            bool useLexisToken = JwtTokenIntrospectionConfiguration.LexisTokenFlowConfiguration.IsEnabled ||
                                 (!string.IsNullOrEmpty(Context.LEXISToken) && Context.LEXISToken != Context.IdpToken);
            string? rawToken = effectiveUserOrgToken ?? (useLexisToken ? Context.LEXISToken : (Context.IdpToken ?? Context.LEXISToken));

            user = await provider.ResolveAndSyncUserAsync(
                Context.ClaimsPrincipal,
                rawToken,
                unitOfWork,
                _logger);
            
            if(user != null)
            {
                _logger.LogInformation($"[Authorize] Success. User: {user.LogLabel()}");
                _context.AdaptorUserId = user.Id;
                _context.UserName = user.Username;
                _context.Email = user.Email;
                _context.UserInfo = $"{user.Username}:{user.Email}";
                _context.CurrentUser = user;
            }
            else
            {
                _logger.LogWarning("[Authorize] Authorization returned null user.");
            }
            
            return user;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Authorize] Exception occurred during authorization.");
            throw;
        }
    }

    public async Task<string> ExchangeSshCaToken(string tokenExchangeAddress, HttpClient httpClient)
    {
        var idpToken = Context.IdpToken;
        var audience = JwtTokenIntrospectionConfiguration.TokenExchangeConfiguration.Audience;
        var cacheKey = $"ssh_ca_token_exchange:{ComputeSha256(idpToken ?? string.Empty)}:{audience}";

        if (_memoryCache != null && !string.IsNullOrEmpty(idpToken) && _memoryCache.TryGetValue(cacheKey, out string? cachedToken) && !string.IsNullOrEmpty(cachedToken))
        {
            _logger.LogDebug("[SshCaExchange] Returning cached SSH CA OTT token.");
            _context.SshCaToken = cachedToken;
            return cachedToken;
        }

        _logger.LogDebug($"[SshCaExchange Request] URL: {tokenExchangeAddress}");
        var clientId = JwtTokenIntrospectionConfiguration.TokenExchangeConfiguration.ClientId;
        var clientSecret = JwtTokenIntrospectionConfiguration.TokenExchangeConfiguration.ClientSecret;

        var authHeaderValue = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"{clientId}:{clientSecret}"));
        httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", authHeaderValue);

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = JwtTokenIntrospectionConfiguration.TokenExchangeConfiguration.GrantType,
            ["subject_token"] = Context.IdpToken,
            ["subject_token_type"] = JwtTokenIntrospectionConfiguration.TokenExchangeConfiguration.SubjectTokenType,
            ["audience"] = JwtTokenIntrospectionConfiguration.TokenExchangeConfiguration.Audience
        };

        LogRequestDetails(tokenExchangeAddress, form);

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, tokenExchangeAddress)
            {
               Content = new FormUrlEncodedContent(form)
            };
            
            var response = await httpClient.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();
            
            if (!response.IsSuccessStatusCode)
            {
               _logger.LogError($"[SshCaExchange Response] Error: {response.StatusCode}");
               throw new ExternalException($"Token exchange service returned {response.StatusCode}.") { ServiceName = "KeycloakTokenExchange" };
            }

            _logger.LogDebug($"[SshCaExchange Response] Success: {response.StatusCode}");

            try
            {
                var tokenResponse = System.Text.Json.JsonSerializer.Deserialize<TokenResponse>(content, new System.Text.Json.JsonSerializerOptions
                {
                  PropertyNameCaseInsensitive = true
                });
                
                _context.SshCaToken = tokenResponse.AccessToken;

                if (_memoryCache != null && !string.IsNullOrEmpty(tokenResponse?.AccessToken))
                {
                    var expiresIn = tokenResponse.ExpiresIn > 0 ? tokenResponse.ExpiresIn : 60;
                    var ttl = HEAppE.Utils.CacheUtils.CalculateAdaptiveTtl(expiresIn);
                    if (ttl > TimeSpan.FromSeconds(5))
                    {
                        _memoryCache.Set(cacheKey, tokenResponse.AccessToken, ttl);
                        _logger.LogDebug("[SshCaExchange] Cached SSH CA OTT token for {TtlSeconds}s.", (int)ttl.TotalSeconds);
                    }
                }

                return tokenResponse.AccessToken;
            }
            catch (System.Text.Json.JsonException ex)
            {
                _logger.LogError(ex, $"[SshCaExchange] Failed to deserialize token response.");
                throw new ExternalException($"Token exchange service returned invalid JSON format: {ex.Message}") { ServiceName = "KeycloakTokenExchange" };
            }
        }
        catch (ExternalException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[SshCaExchange] Failed to exchange SSH CA token.");
            throw new ExternalException("Internal error during SSH CA token exchange.", ex) { ServiceName = "KeycloakTokenExchange" };
        }
    }

    private static string ComputeSha256(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes);
    }

    private void LogRequestDetails(string url, Dictionary<string, string> form)
    {
        _logger.LogDebug($"[SshCaExchange Details] URL: {LogSanitizer.Sanitize(url)}, GrantType: {LogSanitizer.Sanitize(form["grant_type"])}, Audience: {LogSanitizer.Sanitize(form["audience"])}");
    }

    private class TokenResponse
    {
        [JsonPropertyName("access_token")] public string AccessToken { get; set; }
        [JsonPropertyName("token_type")] public string TokenType { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("issued_token_type")] public string IssuedTokenType { get; set; }
        [JsonPropertyName("scope")] public string Scope { get; set; }
    }
}