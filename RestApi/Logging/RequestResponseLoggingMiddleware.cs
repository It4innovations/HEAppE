using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using HEAppE.RestUtils;
using HEAppE.Utils;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace HEAppE.RestApi.Logging
{
    public class RequestResponseLoggingMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<RequestResponseLoggingMiddleware> _logger;
        private readonly bool _isLate;

        public RequestResponseLoggingMiddleware(RequestDelegate next, ILogger<RequestResponseLoggingMiddleware> logger, bool isLate = false)
        {
            _next = next;
            _logger = logger;
            _isLate = isLate;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            // Retrieve endpoint logging behavior metadata (null-safe)
            var endpoint = context.GetEndpoint();
            var logAttribute = endpoint?.Metadata.GetMetadata<LogBehaviorAttribute>();
            var behavior = logAttribute?.Behavior ?? LoggingBehavior.Full;

            bool isSwagger = context.Request.Path.Value
                ?.Contains("/swagger", StringComparison.OrdinalIgnoreCase) == true;

            // Behavior: None or Swagger -> completely suppress all logging for this request
            if (behavior == LoggingBehavior.None || isSwagger)
            {
                await _next(context);
                return;
            }

            if (_isLate)
            {
                context.Items["LateLogging_Executed"] = true;

                bool isDebugEnabled = _logger.IsEnabled(LogLevel.Debug);
                bool isStreamingEndpoint = context.Request.Path.Value
                    ?.Contains("HttpPostToJobNodeStream", StringComparison.OrdinalIgnoreCase) == true;
                bool isHeadersOnly = behavior == LoggingBehavior.HeadersOnly;

                if (!isDebugEnabled || isStreamingEndpoint || isHeadersOnly)
                {
                    await _next(context);
                    
                    if (isDebugEnabled && (isStreamingEndpoint || isHeadersOnly))
                    {
                        // Log response status code only, avoiding reading/buffering response body
                        _logger.LogDebug($"[HEAppE Response] Path: {LogSanitizer.Sanitize(context.Request.Path.Value)}, Status: {context.Response.StatusCode}");
                    }
                    return;
                }

                // Request body logging (buffering is already enabled by the early middleware)
                try
                {
                    context.Request.Body.Position = 0;
                    using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, true, 1024, true))
                    {
                        var body = await reader.ReadToEndAsync();
                        context.Request.Body.Position = 0;
                        var safePath = context.Request.Path.Value?.Replace("\r", string.Empty).Replace("\n", string.Empty);
                        var safeBody = SensitiveDataRedactor.RedactBody(body).Replace("\r", string.Empty).Replace("\n", string.Empty);
                        _logger.LogDebug($"[HEAppE Request] Path: {safePath}, Body: {safeBody}");
                    }
                }
                catch (BadHttpRequestException ex) when (ex.Message.Contains("Unexpected end of request content", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("Client disconnected prematurely while sending request body.");
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to read request body for logging.");
                }

                await _next(context);

                // Log response
                if (context.Response.Body is MemoryStream responseBody)
                {
                    responseBody.Seek(0, SeekOrigin.Begin);
                    try
                    {
                        using (var reader = new StreamReader(responseBody, leaveOpen: true))
                        {
                            var responseText = await reader.ReadToEndAsync();
                            var safePath = context.Request.Path.Value?.Replace("\r", string.Empty).Replace("\n", string.Empty);
                            var safeResponse = SensitiveDataRedactor.RedactBody(responseText).Replace("\r", string.Empty).Replace("\n", string.Empty);
                            _logger.LogDebug(
                                $"[HEAppE Response] Path: {safePath}, Status: {context.Response.StatusCode}, Body: {safeResponse}");
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to read response body log context, connection might be aborted.");
                    }
                    responseBody.Seek(0, SeekOrigin.Begin);
                }
                return;
            }

            long startTimestamp = Stopwatch.GetTimestamp();
            var traceId = System.Diagnostics.Activity.Current?.TraceId.ToHexString() ?? context.TraceIdentifier;
            // Set requestId in log4net context so it gets logged properly
            log4net.LogicalThreadContext.Properties["requestId"] = traceId;

            // Add Trace ID/traceparent/Request-ID to Response headers
            if (System.Diagnostics.Activity.Current != null)
            {
                if (!context.Response.Headers.ContainsKey("traceparent"))
                {
                    context.Response.Headers.Append("traceparent", System.Diagnostics.Activity.Current.Id);
                }
            }

            if (!context.Response.Headers.ContainsKey("X-Trace-Id"))
            {
                context.Response.Headers.Append("X-Trace-Id", traceId);
            }

            if (!context.Response.Headers.ContainsKey("X-Request-Id"))
            {
                context.Response.Headers.Append("X-Request-Id", traceId);
            }

            bool isDebug = _logger.IsEnabled(LogLevel.Debug);
            bool isStreaming = context.Request.Path.Value
                ?.Contains("HttpPostToJobNodeStream", StringComparison.OrdinalIgnoreCase) == true;
            bool isHeadersOnlyEarly = behavior == LoggingBehavior.HeadersOnly;

            if (!isDebug || isStreaming || isHeadersOnlyEarly)
            {
                bool failed = false;
                try
                {
                    await _next(context);
                }
                catch
                {
                    failed = true;
                    throw;
                }
                finally
                {
                    // Fallback logging for streaming/headers-only requests that failed before late logging ran
                    if (!context.Items.ContainsKey("LateLogging_Executed") && isDebug && (isStreaming || isHeadersOnlyEarly))
                    {
                        _logger.LogDebug($"[HEAppE Response] Path: {LogSanitizer.Sanitize(context.Request.Path.Value)}, Status: {context.Response.StatusCode}");
                    }
                    LogRequestCompleted(context, startTimestamp, traceId, failed);
                    log4net.LogicalThreadContext.Properties.Remove("requestId");
                }
                return;
            }

            // Enable buffering early in case we need to read body on fallback
            context.Request.EnableBuffering();

            // Wrap response stream
            var originalBodyStream = context.Response.Body;
            using var responseBodyStream = new MemoryStream();
            context.Response.Body = responseBodyStream;

            try
            {
                await _next(context);
            }
            catch (BadHttpRequestException ex) when (ex.Message.Contains("Unexpected end of request content", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Client disconnected prematurely during request processing.");
                context.Response.Body = originalBodyStream;
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                
                if (!context.Items.ContainsKey("LateLogging_Executed"))
                {
                    _logger.LogDebug($"[HEAppE Response] Path: {LogSanitizer.Sanitize(context.Request.Path.Value)}, Status: 400, Body: Client disconnected prematurely.");
                }
                LogRequestCompleted(context, startTimestamp, traceId, failed: false);
                return;
            }
            catch (Exception)
            {
                context.Response.Body = originalBodyStream;
                LogRequestCompleted(context, startTimestamp, traceId, failed: true);
                throw;
            }
            finally
            {
                log4net.LogicalThreadContext.Properties.Remove("requestId");
            }

            LogRequestCompleted(context, startTimestamp, traceId, failed: false);

            // If the late middleware executed, it already logged everything. We just need to copy the buffer back.
            if (context.Items.ContainsKey("LateLogging_Executed"))
            {
                responseBodyStream.Seek(0, SeekOrigin.Begin);
                await responseBodyStream.CopyToAsync(originalBodyStream);
                context.Response.Body = originalBodyStream;
                return;
            }

            // Fallback request body logging (under SYSTEM context) for requests that failed before late logging ran
            try
            {
                context.Request.Body.Position = 0;
                using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, true, 1024, true))
                {
                    var body = await reader.ReadToEndAsync();
                    context.Request.Body.Position = 0;
                    var safePath = context.Request.Path.Value?.Replace("\r", string.Empty).Replace("\n", string.Empty);
                    var safeBody = SensitiveDataRedactor.RedactBody(body).Replace("\r", string.Empty).Replace("\n", string.Empty);
                    _logger.LogDebug($"[HEAppE Request] Path: {safePath}, Body: {safeBody}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read request body for logging.");
            }

            // Response body logging
            responseBodyStream.Seek(0, SeekOrigin.Begin);
            try
            {
                using (var reader = new StreamReader(responseBodyStream, leaveOpen: true))
                {
                    var responseText = await reader.ReadToEndAsync();
                    var safePath = context.Request.Path.Value?.Replace("\r", string.Empty).Replace("\n", string.Empty);
                    var safeResponse = SensitiveDataRedactor.RedactBody(responseText).Replace("\r", string.Empty).Replace("\n", string.Empty);
                    _logger.LogDebug(
                        $"[HEAppE Response] Path: {safePath}, Status: {context.Response.StatusCode}, Body: {safeResponse}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read response body log context, connection might be aborted.");
            }

            // Copy back the response
            responseBodyStream.Seek(0, SeekOrigin.Begin);
            await responseBodyStream.CopyToAsync(originalBodyStream);
            context.Response.Body = originalBodyStream;
        }

        /// <summary>
        ///     Logs a single audit line per request with its outcome (status code and duration).
        ///     Runs in the outermost middleware, so the user context captured by <see cref="LogUserContextMiddleware"/>
        ///     (stored in HttpContext.Items) is re-applied to make the line attributable to the caller.
        /// </summary>
        private void LogRequestCompleted(HttpContext context, long startTimestamp, string traceId, bool failed)
        {
            if (!_logger.IsEnabled(LogLevel.Information))
                return;

            var elapsedMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            var method = LogSanitizer.Sanitize(context.Request.Method);
            var path = LogSanitizer.Sanitize(context.Request.Path.Value);
            var status = failed ? StatusCodes.Status500InternalServerError : context.Response.StatusCode;

            log4net.LogicalThreadContext.Properties["requestId"] = traceId;
            LoggingUtils.AddUserPropertiesToLogThreadContext(
                context.Items.TryGetValue("UserId", out var userId) && userId is long id ? id : 0,
                context.Items.TryGetValue("UserName", out var userName) ? userName as string : null,
                context.Items.TryGetValue("UserEmail", out var userEmail) ? userEmail as string : null,
                context.Items.TryGetValue("UserSub", out var userSub) ? userSub as string : null,
                context.Items.TryGetValue("UserSid", out var userSid) ? userSid as string : null);
            if (context.Items.TryGetValue("JobId", out var jobId) && jobId is long jid)
                LoggingUtils.AddJobIdToLogThreadContext(jid);

            try
            {
                if (failed || status >= StatusCodes.Status500InternalServerError)
                    _logger.LogWarning("[Response] {Method} {Path} -> {Status} in {ElapsedMs:0} ms{Failure}",
                        method, path, status, elapsedMs, failed ? " (unhandled exception)" : string.Empty);
                else
                    _logger.LogInformation("[Response] {Method} {Path} -> {Status} in {ElapsedMs:0} ms",
                        method, path, status, elapsedMs);
            }
            finally
            {
                LoggingUtils.RemoveUserPropertiesFromLogThreadContext();
                LoggingUtils.RemoveJobIdFromLogThreadContext();
                log4net.LogicalThreadContext.Properties.Remove("requestId");
            }
        }
    }
}
