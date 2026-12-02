using System;
using log4net.Core;
using log4net.Layout.Pattern;
using System.IO;

namespace HEAppE.RestApi.Logging;

/// <summary>
///     Custom pattern layout converter to output user context in single string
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
        var jobId = loggingEvent.LookupProperty("jobId");

        var isUserAction = loggingEvent.LookupProperty("isUserAction");
        bool isUser = isUserAction != null && isUserAction.ToString().Equals("true", StringComparison.OrdinalIgnoreCase);

        if (userId != null || userName != null || userSub != null)
        {
            // Authenticated user; a missing value (e.g. no IdP sub for local or API key users) is written as "-"
            string uId = userId?.ToString() ?? "0";
            string uName = userName?.ToString() ?? "-";
            string uSub = userSub?.ToString() ?? "-";

            writer.Write($"{uId} {uName} {uSub}");
        }
        else if (isUser)
        {
            writer.Write("0 ANONYMOUS ANONYMOUS");
        }
        else
        {
            writer.Write("SYSTEM");
        }

        if (jobId != null)
        {
            writer.Write($" #{jobId}");
        }
    }
}
