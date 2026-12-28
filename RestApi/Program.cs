using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using HEAppE.BusinessLogicTier.Configuration;
using HEAppE.DataAccessTier.UnitOfWork;
using HEAppE.RestApi.Logging;
using log4net;
using MicroKnights.Log4NetHelper;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Newtonsoft.Json.Linq;
using HEAppE.Utils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HEAppE.RestApi;

public class Program
{
    public static void Main(string[] args)
    {
        System.Threading.ThreadPool.SetMinThreads(100, 100);
        var host = CreateWebHostBuilder(args).Build();

        using (var scope = host.Services.CreateScope())
        {
            var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();

            // Configure log4net early so that seeding logs are captured in the log output.
            // Normally log4net is added in Startup.Configure(), which runs during host.Run() —
            // too late to capture InitializeDatabase logs.
            var localRunEnv = Environment.GetEnvironmentVariable("ASPNETCORE_RUNTYPE_ENVIRONMENT");
            loggerFactory.AddLog4Net(localRunEnv == "Docker"
                ? "Logging/log4netDocker.config"
                : "Logging/log4net.config");

            if (JsonConsoleLogging.IsEnabled(host.Services.GetRequiredService<IConfiguration>()))
            {
                JsonConsoleLogging.Enable();
            }

            var rawLoggingConnString = host.Services.GetRequiredService<IConfiguration>().GetConnectionString("Logging");
            var loggingConnString = HEAppE.DataAccessTier.MiddlewareContextSettings.NormalizeConnectionString(rawLoggingConnString, defaultMaxPoolSize: 100);
            AdoNetAppenderHelper.SetConnectionString(loggingConnString);

            var logger = loggerFactory.CreateLogger("HEAppE.DatabaseInitialization");

            if (!string.IsNullOrEmpty(loggingConnString))
            {
                // Run in a background thread so it doesn't block application startup
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        logger.LogInformation("Performing startup logging database maintenance...");
                        using (var conn = new Microsoft.Data.SqlClient.SqlConnection(loggingConnString))
                        {
                            conn.Open();
                            var dbName = conn.Database;
                            var cmdBuilder = new Microsoft.Data.SqlClient.SqlCommandBuilder();
                            var safeDbName = cmdBuilder.QuoteIdentifier(dbName);

                            using (var cmd = conn.CreateCommand())
                            {
                                cmd.CommandText = $"ALTER DATABASE {safeDbName} SET RECOVERY SIMPLE;";
                                cmd.ExecuteNonQuery();
                            }

                            bool tableExists;
                            using (var cmd = conn.CreateCommand())
                            {
                                cmd.CommandText = "SELECT OBJECT_ID('Log', 'U')";
                                var res = cmd.ExecuteScalar();
                                tableExists = res != null && res != DBNull.Value;
                            }

                            if (tableExists)
                            {
                                var totalDeleted = 0;
                                var deletedInBatch = 1;
                                while (deletedInBatch > 0)
                                {
                                    using (var cmd = conn.CreateCommand())
                                    {
                                        cmd.CommandTimeout = 120;
                                        cmd.CommandText = "DELETE TOP (10000) FROM Log WHERE [Date] < DATEADD(day, -30, GETUTCDATE());";
                                        deletedInBatch = cmd.ExecuteNonQuery();
                                    }
                                    if (deletedInBatch > 0)
                                    {
                                        totalDeleted += deletedInBatch;
                                        logger.LogInformation($"Deleted {totalDeleted} log records from database so far...");
                                    }
                                }
                            }
                        }
                        logger.LogInformation("Startup logging database maintenance completed successfully.");
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning($"Could not configure logging database on startup: {ex.Message}");
                    }
                });
            }

            try
            {
                logger.LogInformation("Checking database compatibility, migrations and seeding...");
                HEAppE.DataAccessTier.MiddlewareContext.InitializeDatabase(logger);

                logger.LogInformation("Loading dynamic system role assignments from database...");
                using (IUnitOfWork uow = new DatabaseUnitOfWork(logger))
                {
                    var dynamicAssignments = uow.SystemRoleAssignmentRepository.GetAll();
                    RoleAssignmentConfiguration.LoadDynamicRoleAssignments(dynamicAssignments);
                    logger.LogInformation($"Loaded {dynamicAssignments?.Count ?? 0} dynamic system role assignments from database.");
                }
            }
            catch (Exception ex)
            {
                logger.LogCritical(ex, "An error occurred during database initialization.");
                throw;
            }
        }

        host.Run();
    }

    public static IWebHostBuilder CreateWebHostBuilder(string[] args)
    {
        var builder = CreateConfiguredWebHostBuilder();

        // With the JSON console log the default console provider would write every entry a second time
        return builder.ConfigureLogging((hostingContext, logging) =>
        {
            if (JsonConsoleLogging.IsEnabled(hostingContext.Configuration))
            {
                logging.ClearProviders();
            }
        });
    }

    private static IWebHostBuilder CreateConfiguredWebHostBuilder()
    {
        IWebHostBuilder builder;
        var localRunEnv = Environment.GetEnvironmentVariable("ASPNETCORE_RUNTYPE_ENVIRONMENT");
        if (localRunEnv == "Docker")
        {
            var port = Environment.GetEnvironmentVariable("PORT")
                       ?? Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")
                       ?? "8080";
            var urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS")
                       ?? $"http://*:{port}";
            builder = WebHost.CreateDefaultBuilder()
                .UseUrls(urls)
                .ConfigureAppConfiguration((hostingContext, config) =>
                {
                    config.AddJsonFile("/opt/heappe/confs/appsettings.json", false, false);
                    if (File.Exists("/opt/heappe/confs/seed.njson"))
                    {
                        config.AddNotJson("/opt/heappe/confs/seed.njson");
                    }
                })
                .UseKestrel(options =>
                {
                    // Default for endpoints without their own limit; it equals the largest limit set
                    // on an endpoint. The default minimum request data rate of Kestrel stays in force.
                    options.Limits.MaxRequestBodySize = 2_200_000_000;
                    options.Limits.MinResponseDataRate = null;
                })
                .UseStartup<Startup>();
        }
        else
            builder = WebHost.CreateDefaultBuilder()
                .UseUrls("http://*:5005")
                .ConfigureAppConfiguration((hostingContext, config) =>
                {
                    if (!FileSystemUtils.AddConfigurationFiles(
                        confsDirs: [
                            Directory.GetCurrentDirectory(),
                            "/opt/heappe/confs",
                            "P:\\source\\localHEAppE\\confs"
                        ],
                        confFiles: [
                            ("appsettings.json", true),
                            ("seed.njson", true)
                        ],
                        addJsonFile: confPath => config.AddJsonFile(confPath, false, false),
                        addNotJson: confPath => config.AddNotJson(confPath))
                    )
                        throw new Exception("Configuration files not found!");
                })
                .UseKestrel(options =>
                {
                    // Default for endpoints without their own limit; it equals the largest limit set
                    // on an endpoint. The default minimum request data rate of Kestrel stays in force.
                    options.Limits.MaxRequestBodySize = 2_200_000_000;
                    options.Limits.MinResponseDataRate = null;
                })
                .UseStartup<Startup>();
        return builder;
    }
}

#region NJSON Parser Methods

public static class ConfigurationExtensionMethods
{
    public static IConfigurationBuilder AddNotJson(this IConfigurationBuilder builder, string path)
    {
        var releaseConfigJson = File.ReadAllText(path);
        releaseConfigJson = releaseConfigJson.Replace(@"\", @"\\");

        var dictionary = JsonConfigurationParser.Parse(releaseConfigJson);
        return builder.AddInMemoryCollection(dictionary);
    }
}

public class JsonConfigurationParser
{
    private JsonConfigurationParser()
    {
    }

    private readonly IDictionary<string, string> _data =
        new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private readonly Stack<string> _context = new();
    private string _currentPath;

    public static IDictionary<string, string> Parse(string json)
    {
        return new JsonConfigurationParser().ParseJson(json);
    }

    private IDictionary<string, string> ParseJson(string json)
    {
        _data.Clear();

        var jsonConfig = JObject.Parse(json);

        VisitJObject(jsonConfig);

        return _data;
    }

    private void VisitJObject(JObject jObject)
    {
        foreach (var property in jObject.Properties())
        {
            EnterContext(property.Name);
            VisitProperty(property);
            ExitContext();
        }
    }

    private void VisitProperty(JProperty property)
    {
        VisitToken(property.Value);
    }

    private void VisitToken(JToken token)
    {
        switch (token.Type)
        {
            case JTokenType.Object:
                VisitJObject(token.Value<JObject>());
                break;

            case JTokenType.Array:
                VisitArray(token.Value<JArray>());
                break;

            case JTokenType.Integer:
            case JTokenType.Float:
            case JTokenType.String:
            case JTokenType.Boolean:
            case JTokenType.Bytes:
            case JTokenType.Raw:
            case JTokenType.Null:
                VisitPrimitive(token.Value<JValue>());
                break;

            default:
                throw new FormatException("Unsupported JSON token");
        }
    }

    private void VisitArray(JArray array)
    {
        for (var index = 0; index < array.Count; index++)
        {
            EnterContext(index.ToString());
            VisitToken(array[index]);
            ExitContext();
        }
    }

    private void VisitPrimitive(JValue data)
    {
        var key = _currentPath;

        if (_data.ContainsKey(key)) throw new FormatException("Duplicate Key");

        _data[key] = data.Value != null
            ? data.ToString(CultureInfo.InvariantCulture)
            : null;
    }

    private void EnterContext(string context)
    {
        _context.Push(context);
        _currentPath = ConfigurationPath.Combine(_context.Reverse());
    }

    private void ExitContext()
    {
        _context.Pop();
        _currentPath = ConfigurationPath.Combine(_context.Reverse());
    }

    #endregion
}