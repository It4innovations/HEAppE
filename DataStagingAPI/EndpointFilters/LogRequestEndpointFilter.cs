using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HEAppE.RestUtils;
using HEAppE.Utils;

namespace HEAppE.DataStagingAPI.EndpointFilters;

public class LogRequestEndpointFilter : IEndpointFilter
{
    private readonly ILogger<LogRequestEndpointFilter> _logger;

    private static bool IsSensitiveKey(string key) => SensitiveDataRedactor.IsSensitiveKey(key);

    private readonly JsonSerializerOptions _jsonOptions;

    public LogRequestEndpointFilter(ILogger<LogRequestEndpointFilter> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
            MaxDepth = 64,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver
            {
                Modifiers = { MaskSensitiveProperties }
            }
        };
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        long? jobId = null;
        foreach (var arg in context.Arguments)
        {
            if (arg == null) continue;
            var type = arg.GetType();
            var propNames = new[] { "JobId", "SubmittedJobInfoId", "CreatedJobInfoId", "jobId", "submittedJobInfoId", "createdJobInfoId" };
            foreach (var name in propNames)
            {
                var prop = type.GetProperty(name, System.Reflection.BindingFlags.IgnoreCase | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (prop != null)
                {
                    var val = prop.GetValue(arg);
                    if (val is long id && id > 0)
                    {
                        jobId = id;
                        break;
                    }
                }
            }
            if (jobId.HasValue) break;
        }

        if (jobId.HasValue)
        {
            HEAppE.Utils.LoggingUtils.AddJobIdToLogThreadContext(jobId.Value);
        }

        try
        {
            LogRequestDetails(context);
            return await next(context);
        }
        finally
        {
            if (jobId.HasValue)
            {
                HEAppE.Utils.LoggingUtils.RemoveJobIdFromLogThreadContext();
            }
        }
    }

    private void LogRequestDetails(EndpointFilterInvocationContext context)
    {
        try
        {
            var arguments = new Dictionary<string, object?>();
            for (int i = 0; i < context.Arguments.Count; i++)
            {
                var arg = context.Arguments[i];
                if (!IsUnsafeType(arg))
                {
                    arguments.Add($"arg{i}", arg);
                }
            }

            var serializedArgs = JsonSerializer.Serialize(arguments, _jsonOptions);

            var safeHeaders = ExtractSafeHeaders(context.HttpContext.Request.Headers);
            var serializedHeaders = JsonSerializer.Serialize(safeHeaders, _jsonOptions);

            _logger.LogInformation(
                "Endpoint: {Endpoint}, Headers: {Headers}, Arguments: {Arguments}",
                LogSanitizer.Sanitize(context.HttpContext.Request.Path.Value), LogSanitizer.Sanitize(serializedHeaders), LogSanitizer.Sanitize(serializedArgs));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to log request information for endpoint {Endpoint}",
                LogSanitizer.Sanitize(context.HttpContext.Request.Path.Value));
        }
    }

    /// <summary>
    ///     Headers relevant for auditing. Other headers are logged only at Debug; sensitive headers (including the
    ///     DataStaging API key header) are always redacted.
    /// </summary>
    private static readonly HashSet<string> AuditHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "User-Agent",
        "X-Real-IP",
        "X-Forwarded-For"
    };

    private Dictionary<string, string> ExtractSafeHeaders(IHeaderDictionary headers)
    {
        var result = new Dictionary<string, string>();
        bool includeAllHeaders = _logger.IsEnabled(LogLevel.Debug);

        foreach (var header in headers)
        {
            if (IsSensitiveKey(header.Key))
            {
                result.Add(header.Key, "***REDACTED***");
            }
            else if (includeAllHeaders || AuditHeaders.Contains(header.Key))
            {
                result.Add(header.Key, header.Value.ToString());
            }
        }

        return result;
    }

    private static void MaskSensitiveProperties(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object) return;

        foreach (var property in typeInfo.Properties)
        {
            if (IsSensitiveKey(property.Name))
            {
                property.CustomConverter = new StaticMaskConverter();
            }
        }
    }

    private static bool IsUnsafeType(object? value)
    {
        if (value == null) return false;
        if (value is CancellationToken) return true;
        if (value is Stream) return true;
        if (value is Delegate) return true;
        if (value is HttpContext) return true;
        if (value is HttpRequest) return true;
        if (value is HttpResponse) return true;
        return false;
    }

    private class StaticMaskConverter : JsonConverter<object>
    {
        public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => null;
        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            writer.WriteStringValue("***REDACTED***");
        }
    }
}
