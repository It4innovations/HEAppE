using HEAppE.DomainObjects.UserAndLimitationManagement.Extensions;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.BusinessLogicTier.Factory;
using HEAppE.DataAccessTier.Factory.UnitOfWork;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using HEAppE.Utils;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Caching.Memory;
using SshCaAPI;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace HEAppE.RestApi.Logging
{
    public class LogUserContextMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<LogUserContextMiddleware> _logger;
        private readonly ISshCertificateAuthorityService _sshCertificateAuthorityService;
        private readonly IMemoryCache _cache;

        public LogUserContextMiddleware(RequestDelegate next, ILogger<LogUserContextMiddleware> logger,
            ISshCertificateAuthorityService sshCertificateAuthorityService, IMemoryCache cache)
        {
            _next = next;
            _logger = logger;
            _sshCertificateAuthorityService = sshCertificateAuthorityService;
            _cache = cache;
        }

        public async Task Invoke(HttpContext context, IHttpContextKeys httpContextKeys, IUserOrgService userOrgService, IExpirioService expirioService)
        {
            var traceId = System.Diagnostics.Activity.Current?.TraceId.ToHexString() ?? context.TraceIdentifier;
            log4net.LogicalThreadContext.Properties["requestId"] = traceId;

            ApplyRequestSizeLimit(context);

            var (userId, userName, email) = await ExtractUserInfo(context, httpContextKeys, userOrgService, expirioService);
            var userSub = httpContextKeys.Context.ClaimsPrincipal?.FindFirst("sub")?.Value ?? httpContextKeys.Context.CurrentUser?.IdpSub;
            var userSid = httpContextKeys.Context.ClaimsPrincipal?.FindFirst("sid")?.Value;
            var jobId = await ExtractJobId(context);

            if (userId <= 0 && string.IsNullOrEmpty(userName))
            {
                userName = await ExtractUserNameFromContent(context);
            }

            if (userId > 0) context.Items["UserId"] = userId;
            if (!string.IsNullOrEmpty(userName)) context.Items["UserName"] = userName;
            if (!string.IsNullOrEmpty(email)) context.Items["UserEmail"] = email;
            if (!string.IsNullOrEmpty(userSub)) context.Items["UserSub"] = userSub;
            if (!string.IsNullOrEmpty(userSid)) context.Items["UserSid"] = userSid;
            if (jobId.HasValue) context.Items["JobId"] = jobId.Value;

            LoggingUtils.AddUserPropertiesToLogThreadContext(userId, userName, email, userSub, userSid);
            if (jobId.HasValue)
            {
                LoggingUtils.AddJobIdToLogThreadContext(jobId.Value);
            }
            
            log4net.LogicalThreadContext.Properties["isUserAction"] = true;

            using (JobExecutionContext.BeginScope(jobId: jobId, requestId: traceId))
            {
                try
                {
                    await _next(context);
                }
                finally
                {
                    LoggingUtils.RemoveUserPropertiesFromLogThreadContext();
                    LoggingUtils.RemoveJobIdFromLogThreadContext();
                    log4net.LogicalThreadContext.Properties.Remove("isUserAction");
                    log4net.LogicalThreadContext.Properties.Remove("requestId");
                }
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (bool isSizeLimit, bool isAllowLargeBody)> _sizeLimitMetadataTypeCache = new();
        private static volatile System.Reflection.PropertyInfo? _featureIsReadOnlyProp;
        private static volatile System.Reflection.PropertyInfo? _featureMaxRequestBodySizeProp;
        private static volatile System.Reflection.PropertyInfo? _sizeLimitMaxRequestBodySizeProp;

        private static void ApplyRequestSizeLimit(HttpContext context)
        {
            var endpoint = context.GetEndpoint();
            if (endpoint == null) return;

            object? sizeLimitMetadata = null;
            object? allowLargeBodyMetadata = null;

            foreach (var m in endpoint.Metadata)
            {
                var mType = m.GetType();
                if (!_sizeLimitMetadataTypeCache.TryGetValue(mType, out var flags))
                {
                    flags = (mType.GetInterface("IRequestSizeLimitMetadata") != null,
                             mType.GetInterface("IAllowLargeRequestBodyMetadata") != null);
                    _sizeLimitMetadataTypeCache[mType] = flags;
                }

                if (flags.isAllowLargeBody) allowLargeBodyMetadata = m;
                if (flags.isSizeLimit) sizeLimitMetadata = m;
            }

            if (sizeLimitMetadata == null && allowLargeBodyMetadata == null) return;

            var feature = context.Features.FirstOrDefault(f => f.Key.Name == "IHttpRequestBodySizeFeature").Value;
            if (feature == null) return;

            var featureType = feature.GetType();
            var isReadOnlyProp = _featureIsReadOnlyProp ??= featureType.GetProperty("IsReadOnly");
            if (isReadOnlyProp != null && (bool)isReadOnlyProp.GetValue(feature)!) return;

            var maxRequestBodySizeProp = _featureMaxRequestBodySizeProp ??= featureType.GetProperty("MaxRequestBodySize");
            if (maxRequestBodySizeProp == null) return;

            if (allowLargeBodyMetadata != null)
            {
                maxRequestBodySizeProp.SetValue(feature, null);
            }
            else if (sizeLimitMetadata != null)
            {
                var limitProp = _sizeLimitMaxRequestBodySizeProp ??= sizeLimitMetadata.GetType().GetProperty("MaxRequestBodySize");
                if (limitProp != null)
                {
                    maxRequestBodySizeProp.SetValue(feature, limitProp.GetValue(sizeLimitMetadata));
                }
            }
        }

        private async Task<(long userId, string userName, string email)> ExtractUserInfo(HttpContext context, IHttpContextKeys keys, IUserOrgService userOrg, IExpirioService expirioService)
        {
            var sessionCode = await ExtractSessionCode(context);

            long userId = 0;
            string userName = null;
            string email = null;

            if (string.IsNullOrEmpty(sessionCode) || string.Equals(sessionCode, "HEADER-AUTH-NEEDED", StringComparison.OrdinalIgnoreCase))
            {
                // get user from http context keys
                // they are filled by LocalAuthenticationHandler or LexisAuthMiddleware depends on authentication type
                userId = keys.Context.AdaptorUserId;
                userName = keys.Context.CurrentUser?.LogName();
                email = keys.Context.Email;
            }
            else
            {
                string cacheKey = $"SessionUserInfo_{sessionCode}";
                if (!_cache.TryGetValue(cacheKey, out (long userId, string userName, string email) userInfo))
                {
                    userInfo = await Task.Run(() => GetUserInfo(sessionCode, keys, userOrg, expirioService));
                    var cacheDuration = userInfo.userId > 0 ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(30);
                    _cache.Set(cacheKey, userInfo, cacheDuration);
                }
                userId = userInfo.userId;
                userName = userInfo.userName;
                email = userInfo.email;
            }

            return (userId, userName, email);
        }

        private const int MaxMetadataPayloadBytes = 128 * 1024; // 128 KB
        private const string RequestBodyCacheKey = "CachedRequestBody";
        private const string ParsedJsonCacheKey = "CachedParsedJson";

        private static bool IsJsonRequest(HttpContext context)
        {
            var contentType = context.Request.ContentType;
            return contentType != null && contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<string?> GetRequestBodyAsync(HttpContext context)
        {
            if (context.Items.TryGetValue(RequestBodyCacheKey, out var cached) && cached is string body)
            {
                return body;
            }

            // Only buffer JSON requests with reasonable payload size to avoid huge memory allocations on file transfers
            if (IsJsonRequest(context) && context.Request.ContentLength > 0 && context.Request.ContentLength <= MaxMetadataPayloadBytes)
            {
                context.Request.EnableBuffering();
                var position = context.Request.Body.Position;
                context.Request.Body.Position = 0;

                using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true))
                {
                    var readBody = await reader.ReadToEndAsync();
                    context.Request.Body.Position = position;
                    context.Items[RequestBodyCacheKey] = readBody;
                    return readBody;
                }
            }

            return null;
        }

        private static async Task<JsonDocument?> GetParsedJsonAsync(HttpContext context)
        {
            if (context.Items.TryGetValue(ParsedJsonCacheKey, out var cached) && cached is JsonDocument doc)
            {
                return doc;
            }

            var body = await GetRequestBodyAsync(context);
            if (!string.IsNullOrEmpty(body))
            {
                try
                {
                    var parsed = JsonDocument.Parse(body);
                    context.Items[ParsedJsonCacheKey] = parsed;
                    context.Response.RegisterForDispose(parsed);
                    return parsed;
                }
                catch
                {
                    return null;
                }
            }

            return null;
        }

        private static bool IsValidSessionCode(string? sessionCode)
        {
            return !string.IsNullOrWhiteSpace(sessionCode) && !string.Equals(sessionCode, "HEADER-AUTH-NEEDED", StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<string?> ExtractSessionCode(HttpContext context)
        {
            var sessionCode = context.Request.Query["SessionCode"].FirstOrDefault() ?? context.Request.Query["sessionCode"].FirstOrDefault();
            if (IsValidSessionCode(sessionCode))
                return sessionCode;

            var json = await GetParsedJsonAsync(context);
            if (json != null)
            {
                try
                {
                    if (json.RootElement.TryGetProperty("SessionCode", out var prop) || json.RootElement.TryGetProperty("sessionCode", out prop))
                    {
                        var code = prop.GetString();
                        if (IsValidSessionCode(code))
                            return code;
                    }
                }
                catch { }
            }

            return null;
        }

        private static async Task<long?> ExtractJobId(HttpContext context)
        {
            var possibleKeys = new[] { "JobId", "SubmittedJobInfoId", "CreatedJobInfoId", "jobId", "submittedJobInfoId", "createdJobInfoId" };
            foreach (var key in possibleKeys)
            {
                if (context.Request.Query.TryGetValue(key, out var queryValues) && long.TryParse(queryValues.FirstOrDefault(), out var id))
                {
                    return id;
                }
            }
            
            foreach (var key in possibleKeys)
            {
                if (context.Request.RouteValues.TryGetValue(key, out var routeVal) && routeVal != null)
                {
                    if (long.TryParse(routeVal.ToString(), out var id))
                    {
                        return id;
                    }
                }
            }
            
            if (IsJsonRequest(context))
            {
                var json = await GetParsedJsonAsync(context);
                if (json != null)
                {
                    try
                    {
                        foreach (var key in possibleKeys)
                        {
                            if (json.RootElement.TryGetProperty(key, out var prop))
                            {
                                if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var id))
                                {
                                    return id;
                                }
                                if (prop.ValueKind == JsonValueKind.String && long.TryParse(prop.GetString(), out var strId))
                                {
                                    return strId;
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            return null;
        }

        private (long userId, string userName, string email) GetUserInfo(string sessionCode, IHttpContextKeys keys, IUserOrgService userOrg, IExpirioService expirioService)
        {
            try
            {
                using var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger);
                var logic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(
                    unitOfWork, userOrg, _sshCertificateAuthorityService, keys, expirioService, _logger);

                var loggedUser = logic.GetUserForSessionCode(sessionCode);

                return (loggedUser?.Id ?? -1, loggedUser?.LogName(), loggedUser?.Email ?? null);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to retrieve user information for session code");
                return (-1, null, null);
            }
        }

        private static async Task<string> ExtractUserNameFromContent(HttpContext context)
        {
            if (IsJsonRequest(context))
            {
                var json = await GetParsedJsonAsync(context);
                if (json != null)
                {
                    try
                    {
                        // Only a password login is a login to a local account; the name sent with a token of an
                        // identity provider stays out of the log
                        if ((json.RootElement.TryGetProperty("Credentials", out var creds) || json.RootElement.TryGetProperty("credentials", out creds))
                            && (creds.TryGetProperty("Password", out _) || creds.TryGetProperty("password", out _)))
                        {
                            if (creds.TryGetProperty("Username", out var user) || creds.TryGetProperty("username", out user))
                                return user.GetString();
                        }
                    }
                    catch { }
                }
            }
            return null;
        }
    }
}