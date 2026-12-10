using System;
using log4net.Core;
using log4net.Layout.Pattern;
using System.IO;
using HEAppE.Utils;

namespace HEAppE.RestApi.Logging;

/// <summary>
///     Custom pattern layout converter to output user context in single string. Every line carries the token
///     claims as <c>sub:&lt;value&gt; sid:&lt;value&gt;</c>; a value that is not known is written as "-".
/// </summary>
public class UserContextPropertyConverter : PatternLayoutConverter
{
    protected override void Convert(TextWriter writer, LoggingEvent loggingEvent)
    {
        var requestId = loggingEvent.LookupProperty("requestId");
        if (requestId != null)
        {
            writer.Write($"[{requestId}] ");
        }

        var userId = loggingEvent.LookupProperty("userId");
        var userName = loggingEvent.LookupProperty("userName");
        var userSub = loggingEvent.LookupProperty("userSub");
        var userSid = loggingEvent.LookupProperty("userSid");
        var jobId = loggingEvent.LookupProperty("jobId");

        var isUserAction = loggingEvent.LookupProperty("isUserAction");
        bool isUser = isUserAction != null && isUserAction.ToString().Equals("true", StringComparison.OrdinalIgnoreCase);

        if (userId != null || userName != null || userSub != null)
        {
            // Authenticated user; a missing value is written as "-"
            string uId = userId?.ToString() ?? "0";
            string uName = userName?.ToString() ?? "-";

            writer.Write($"{uId} {uName}");
        }
        else if (isUser)
        {
            writer.Write("0 ANONYMOUS");
        }
        else
        {
            writer.Write("SYSTEM");
        }

        // Local and API key users, anonymous requests and system events have no token claims
        writer.Write($" sub:{ClaimValue(userSub)} sid:{ClaimValue(userSid)}");

        if (jobId != null)
        {
            writer.Write($" #{jobId}");
        }
    }

    private static string ClaimValue(object value)
    {
        var text = LogSanitizer.Sanitize(value);
        return text.Length == 0 ? "-" : text;
    }
}
