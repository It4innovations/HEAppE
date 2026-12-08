#pragma warning disable CS0618, CS1998
using System;
using HEAppE.Utils.Security;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.BusinessLogicTier.Factory;
using HEAppE.DataAccessTier.Factory.UnitOfWork;
using HEAppE.DataAccessTier.UnitOfWork;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Authentication;
using HEAppE.Utils;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SshCaAPI;

public class LocalAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private const string ApiKeyHeaderName = "X-API-Key";
    
    private readonly ISshCertificateAuthorityService _sshCaService;
    private readonly IHttpContextKeys _httpContextKeys;
    private readonly ILogger _logger;
    private readonly IMemoryCache _cache;

    public LocalAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ISystemClock clock,
        ISshCertificateAuthorityService sshCaService,
        IHttpContextKeys httpContextKeys,
        IMemoryCache cache)
        : base(options, logger, encoder, clock)
    {
        _sshCaService = sshCaService;
        _httpContextKeys = httpContextKeys;
        _logger = this.Logger;
        _cache = cache;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.ContainsKey(ApiKeyHeaderName))
        {
            _logger.LogDebug("[LocalAuth] No {HeaderName} header found. Path: {Path}", ApiKeyHeaderName, JwtIntrospectionExtensions.SanitizeLogValue(Request.Path));
            // Create claims based on the authenticated service user
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "InternalUser"),
                new Claim(ClaimTypes.Name, "Internal User"),
                new Claim(ClaimTypes.Role, "InternalRole"),
                new Claim("auth_method", "Internal")
            };
            var identity = new ClaimsIdentity(claims, Scheme.Name);
            var principal = new ClaimsPrincipal(identity);
            var ticket = new AuthenticationTicket(principal, Scheme.Name);
            
            this.Logger.LogDebug("[LocalAuth] Proceeding with InternalUser identity.");
            return AuthenticateResult.Success(ticket);
        }
        
        if (!Request.Headers.TryGetValue(ApiKeyHeaderName, out var extractedApiKey))
        {
            _logger.LogInformation($"[LocalAuth] {ApiKeyHeaderName} present but empty. Path: {LogSanitizer.Sanitize(Request.Path.Value)}");
            return AuthenticateResult.Fail("Missing API Key");
        }

        try
        {
            using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
            {
                _logger.LogDebug("[LocalAuth] Attempting Service API Key authentication.");
                var match = Regex.Match(extractedApiKey, @"^([^:]+):(.+)$");
                if (!match.Success) 
                {
                    _logger.LogWarning("[LocalAuth] API Key format is invalid (expected 'user:key'). IP: {ClientIp}, Method: {Method}, Path: {Path}",
                        JwtIntrospectionExtensions.GetClientIp(Context), JwtIntrospectionExtensions.SanitizeLogValue(Request.Method), JwtIntrospectionExtensions.SanitizeLogValue(Request.Path));
                    return AuthenticateResult.Fail("Invalid API Key format");
                }

                string username = match.Groups[1].Value;
                string rawApiKey = match.Groups[2].Value;

                _logger.LogDebug($"[LocalAuth] Looking up user: {username}");
                
                string userCacheKey = HEAppE.Utils.CacheUtils.GetUserByNameCacheKey(username);
                if (!_cache.TryGetValue(userCacheKey, out AdaptorUser user))
                {
                    user = unitOfWork.AdaptorUserRepository.GetByName(username);
                    if (user != null)
                    {
                        _cache.Set(userCacheKey, user, TimeSpan.FromSeconds(10));
                    }
                }
                
                if (user == null)
                {
                    _logger.LogInformation("[LocalAuth] User '{Username}' not found in database. IP: {ClientIp}, Method: {Method}, Path: {Path}",
                        JwtIntrospectionExtensions.SanitizeLogValue(username), JwtIntrospectionExtensions.GetClientIp(Context), JwtIntrospectionExtensions.SanitizeLogValue(Request.Method), JwtIntrospectionExtensions.SanitizeLogValue(Request.Path));
                    return AuthenticateResult.Fail("Invalid Service API Key");
                }

                if (!VerifyApiKey(user, rawApiKey, unitOfWork))
                {
                    _logger.LogInformation("[LocalAuth] API Key hash mismatch for user '{Username}'. IP: {ClientIp}, Method: {Method}, Path: {Path}",
                        JwtIntrospectionExtensions.SanitizeLogValue(username), JwtIntrospectionExtensions.GetClientIp(Context), JwtIntrospectionExtensions.SanitizeLogValue(Request.Method), JwtIntrospectionExtensions.SanitizeLogValue(Request.Path));
                    return AuthenticateResult.Fail("Invalid Service API Key");
                }
                
                var claims = new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, user.Username ?? "service-account"),
                    new Claim(ClaimTypes.Name, "Service API User"),
                    new Claim(ClaimTypes.Role, "ServiceRole"),
                    new Claim("auth_method", "ApiKey")
                };
             
                var identity = new ClaimsIdentity(claims, Scheme.Name);
                var principal = new ClaimsPrincipal(identity);
                var ticket = new AuthenticationTicket(principal, Scheme.Name);
                
                _httpContextKeys.Context.AdaptorUserId = user.Id; 
                _httpContextKeys.Context.UserName = user.Username;
                _httpContextKeys.Context.Email = user.Email;
                _httpContextKeys.Context.CurrentUser = user;
                
                // Add to LogContext early so Auth logs also get the user
                HEAppE.Utils.LoggingUtils.AddUserPropertiesToLogThreadContext(user.Id, user.Username, user.Email, user.IdpSid);
                
                var isAnonymousEndpoint = Context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() != null;
                if (isAnonymousEndpoint)
                {
                    _logger.LogDebug("[LocalAuth] Success for user {userID}({username}). Path: {path}", user.Id, JwtIntrospectionExtensions.SanitizeLogValue(user.Username), JwtIntrospectionExtensions.SanitizeLogValue(Request.Path));
                }
                else
                {
                    _logger.LogInformation("[LocalAuth] Success for user {userID}({username}). Path: {path}", user.Id, JwtIntrospectionExtensions.SanitizeLogValue(user.Username), JwtIntrospectionExtensions.SanitizeLogValue(Request.Path));
                }

                return AuthenticateResult.Success(ticket);
            }
        }
        catch (System.Exception ex)
        {
            _logger.LogError(ex, "[LocalAuth] Exception during authentication process.");
            return AuthenticateResult.Fail("Authentication process failed");
        }
    }

    /// <summary>
    ///     Verifies the API key against the stored (PBKDF2 or legacy) hash. A successful verification is cached
    ///     briefly, keyed by a digest of the stored hash and the presented key, so the slow hash is not
    ///     recomputed on every request. Legacy hashes are upgraded to PBKDF2.
    /// </summary>
    private bool VerifyApiKey(AdaptorUser user, string rawApiKey, IUnitOfWork unitOfWork)
    {
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{user.Id}\n{user.Password}\n{rawApiKey}")));
        var cacheKey = $"LocalAuth:ApiKeyOk:{digest}";
        if (_cache.TryGetValue(cacheKey, out _)) return true;

        if (!PasswordHasher.Verify(rawApiKey, user.Password, PasswordHasher.LegacySalt(user.CreatedAt), out var needsRehash))
            return false;

        if (needsRehash)
        {
            var tracked = unitOfWork.AdaptorUserRepository.GetById(user.Id);
            if (tracked != null)
            {
                tracked.Password = PasswordHasher.Hash(rawApiKey);
                tracked.ModifiedAt = DateTime.UtcNow;
                unitOfWork.AdaptorUserRepository.Update(tracked);
                unitOfWork.Save();
                _cache.Remove(HEAppE.Utils.CacheUtils.GetUserByNameCacheKey(user.Username));
                user = tracked;
                digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes($"{user.Id}\n{user.Password}\n{rawApiKey}")));
                cacheKey = $"LocalAuth:ApiKeyOk:{digest}";
            }
        }

        _cache.Set(cacheKey, true, TimeSpan.FromMinutes(5));
        return true;
    }
}