using System.Reflection;
using log4net;
using log4net.Appender;
using log4net.Repository.Hierarchy;
using Microsoft.Extensions.Configuration;

namespace HEAppE.RestApi.Logging;

/// <summary>
///     Writes the application log to the standard output as JSON, one entry per line, so that the log
///     collector of a container platform picks it up. Switched on with <c>Logging:JsonConsole</c>.
/// </summary>
public static class JsonConsoleLogging
{
    public const string ConfigurationKey = "Logging:JsonConsole";
    private const string AppenderName = "JsonConsoleAppender";

    public static bool IsEnabled(IConfiguration configuration)
    {
        return configuration.GetValue<bool>(ConfigurationKey);
    }

    /// <summary>
    ///     Adds the console appender to the log4net root logger. log4net has to be configured already;
    ///     calling it again changes nothing.
    /// </summary>
    public static void Enable()
    {
        if (LogManager.GetRepository(Assembly.GetEntryAssembly()) is not Hierarchy repository) return;
        if (repository.Root.GetAppender(AppenderName) != null) return;

        var layout = new JsonLayout();
        layout.ActivateOptions();
        var appender = new ConsoleAppender { Name = AppenderName, Layout = layout };
        appender.ActivateOptions();
        repository.Root.AddAppender(appender);
    }
}
