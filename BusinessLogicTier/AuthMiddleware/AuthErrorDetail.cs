using System;
using System.Text.RegularExpressions;
using HEAppE.Exceptions.AbstractTypes;
using HEAppE.RestUtils;
using HEAppE.Utils;
using Microsoft.Extensions.Logging;

namespace HEAppE.BusinessLogicTier.AuthMiddleware;

/// <summary>
///     Text of authentication errors that is sent to the client. The message and the details of an
///     exception can carry the response of an identity provider or of another internal service, so
///     they are written to the log only; the client gets a fixed text and the trace ID of the request.
/// </summary>
public static class AuthErrorDetail
{
    public const string Unauthorized = "Authentication failed.";
    public const string TokenExchange = "Token exchange failed.";
    public const string ExternalService = "An external authentication service returned an error.";

    // Message keys that HEAppE itself raises ("NoUserGroup", "InvalidToken", ...) have no upstream content
    private static readonly Regex MessageKey = new(@"^[A-Za-z][A-Za-z0-9_-]{0,63}\z", RegexOptions.Compiled);

    /// <summary>
    ///     Returns the text for the client: the message key of a HEAppE exception, otherwise
    ///     <paramref name="fallback" />. The trace ID lets an operator find the full error in the log.
    /// </summary>
    public static string For(Exception exception, string fallback, string traceId)
    {
        var text = exception is BaseException && exception.Message != null && MessageKey.IsMatch(exception.Message)
            ? exception.Message
            : fallback;
        return WithTraceId(text, traceId);
    }

    /// <summary>
    ///     Appends the trace ID of the request to a fixed text.
    /// </summary>
    public static string WithTraceId(string text, string traceId)
    {
        return string.IsNullOrEmpty(traceId) ? text : $"{text} Trace ID: {traceId}";
    }

    /// <summary>
    ///     Writes the details of an external exception, which are no longer sent to the client, to the log.
    /// </summary>
    public static void LogDetails(ILogger logger, Exception exception, string traceId)
    {
        if (exception is ExternalException { Details: { Length: > 0 } details } external)
            logger.LogError("Authentication error details (trace ID {TraceId}, service {Service}): {Details}",
                traceId, external.ServiceName ?? "-", LogSanitizer.Sanitize(SensitiveDataRedactor.RedactBody(details)));
    }
}
