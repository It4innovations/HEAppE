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
                    var body = await ReadRequestBodyForLogAsync(context.Request);
                    var safePath = context.Request.Path.Value?.Replace("\r", string.Empty).Replace("\n", string.Empty);
                    var safeBody = SensitiveDataRedactor.RedactBody(body).Replace("\r", string.Empty).Replace("\n", string.Empty);
                    _logger.LogDebug($"[HEAppE Request] Path: {safePath}, Body: {safeBody}");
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
                if (context.Response.Body is CappedCaptureStream responseBody)
                {
                    try
                    {
                        var responseText = responseBody.GetCapturedText();
                        var safePath = context.Request.Path.Value?.Replace("\r", string.Empty).Replace("\n", string.Empty);
                        var safeResponse = SensitiveDataRedactor.RedactBody(responseText).Replace("\r", string.Empty).Replace("\n", string.Empty);
                        _logger.LogDebug(
                            $"[HEAppE Response] Path: {safePath}, Status: {context.Response.StatusCode}, Body: {safeResponse}");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to read response body log context, connection might be aborted.");
                    }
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

            // Buffer the request only when its body is small enough to be logged; a large or
            // unsized body is never read for the log
            if (IsRequestBodyLoggable(context.Request))
                context.Request.EnableBuffering();

            // The response is written straight to the client; only its beginning is kept for the log
            var originalBodyStream = context.Response.Body;
            var responseBodyStream = new CappedCaptureStream(originalBodyStream, MaxLoggedBodyBytes);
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

            // If the late middleware executed, it already logged everything.
            if (context.Items.ContainsKey("LateLogging_Executed"))
            {
                context.Response.Body = originalBodyStream;
                return;
            }

            // Fallback request body logging (under SYSTEM context) for requests that failed before late logging ran
            try
            {
                var body = await ReadRequestBodyForLogAsync(context.Request);
                var safePath = context.Request.Path.Value?.Replace("\r", string.Empty).Replace("\n", string.Empty);
                var safeBody = SensitiveDataRedactor.RedactBody(body).Replace("\r", string.Empty).Replace("\n", string.Empty);
                _logger.LogDebug($"[HEAppE Request] Path: {safePath}, Body: {safeBody}");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read request body for logging.");
            }

            // Response body logging
            try
            {
                var responseText = responseBodyStream.GetCapturedText();
                var safePath = context.Request.Path.Value?.Replace("\r", string.Empty).Replace("\n", string.Empty);
                var safeResponse = SensitiveDataRedactor.RedactBody(responseText).Replace("\r", string.Empty).Replace("\n", string.Empty);
                _logger.LogDebug(
                    $"[HEAppE Response] Path: {safePath}, Status: {context.Response.StatusCode}, Body: {safeResponse}");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read response body log context, connection might be aborted.");
            }

            context.Response.Body = originalBodyStream;
        }

        /// <summary>
        ///     Largest request or response body that is written to the debug log.
        /// </summary>
        internal const int MaxLoggedBodyBytes = 16 * 1024;

        private static bool IsRequestBodyLoggable(HttpRequest request)
        {
            return request.ContentLength is >= 0 and <= MaxLoggedBodyBytes;
        }

        /// <summary>
        ///     Returns the request body for the debug log. Only a body with a known, small size is read,
        ///     so logging can never pull an upload of arbitrary size into memory.
        /// </summary>
        private static async Task<string> ReadRequestBodyForLogAsync(HttpRequest request)
        {
            if (!IsRequestBodyLoggable(request))
                return request.ContentLength.HasValue
                    ? $"[body of {request.ContentLength.Value} bytes not logged]"
                    : "[body of unknown size not logged]";

            if (!request.Body.CanSeek) return "[body not buffered]";

            request.Body.Position = 0;
            using var reader = new StreamReader(request.Body, Encoding.UTF8, true, 1024, true);
            var body = await reader.ReadToEndAsync();
            request.Body.Position = 0;
            return body;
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

    /// <summary>
    ///     Response stream that passes every write to the real response and keeps a copy of at most
    ///     the first <c>limit</c> bytes for the debug log.
    /// </summary>
    internal sealed class CappedCaptureStream : Stream
    {
        private readonly Stream _inner;
        private readonly int _limit;
        private readonly MemoryStream _captured = new();
        private long _written;

        public CappedCaptureStream(Stream inner, int limit)
        {
            _inner = inner;
            _limit = limit;
        }

        public string GetCapturedText()
        {
            var text = Encoding.UTF8.GetString(_captured.GetBuffer(), 0, (int)_captured.Length);
            return _written > _captured.Length ? $"{text}... [{_written} bytes in total, truncated]" : text;
        }

        private void Capture(ReadOnlySpan<byte> buffer)
        {
            _written += buffer.Length;
            var free = _limit - (int)_captured.Length;
            if (free > 0) _captured.Write(buffer[..Math.Min(free, buffer.Length)]);
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();
        public override Task FlushAsync(System.Threading.CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            Capture(buffer.AsSpan(offset, count));
            _inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Capture(buffer);
            _inner.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, System.Threading.CancellationToken cancellationToken)
        {
            Capture(buffer.AsSpan(offset, count));
            return _inner.WriteAsync(buffer, offset, count, cancellationToken);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, System.Threading.CancellationToken cancellationToken = default)
        {
            Capture(buffer.Span);
            return _inner.WriteAsync(buffer, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _captured.Dispose();
            base.Dispose(disposing);
        }
    }
}
