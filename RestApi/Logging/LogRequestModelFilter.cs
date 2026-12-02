#pragma warning disable CS8600, CS8602, CS8603, CS8604, CS8625, CS8632
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using HEAppE.RestUtils;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Logging;

namespace HEAppE.RestApi.Logging;

public class LogRequestModelFilter : IAsyncActionFilter
{
    private readonly ILogger<LogRequestModelFilter> _logger;

    private static bool IsSensitiveKey(string key) => SensitiveDataRedactor.IsSensitiveKey(key);

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        return new JsonSerializerOptions
        {
            WriteIndented = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
            MaxDepth = 32,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new SensitiveDictionaryConverterFactory() },
            TypeInfoResolver = new DefaultJsonTypeInfoResolver
            {
                Modifiers = { ConfigureTypeInfo }
            }
        };
    }

    public LogRequestModelFilter(ILogger<LogRequestModelFilter> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        context.HttpContext.Items["LogRequestModelFilter_Executed"] = true;

        var behavior = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<LogBehaviorAttribute>()?.Behavior
                       ?? LoggingBehavior.Full;

        if (behavior != LoggingBehavior.None && _logger.IsEnabled(LogLevel.Information))
        {
            LogRequestFast(context, behavior == LoggingBehavior.HeadersOnly);
        }

        await next();
    }

    private void LogRequestFast(ActionExecutingContext context, bool headersOnly)
    {
        try
        {
            var actionName = context.ActionDescriptor.DisplayName ?? "UnknownAction";
            var headersJson = SerializeHeadersFast(context.HttpContext.Request.Headers, _logger.IsEnabled(LogLevel.Debug));
            var serviceParameterNames = GetServiceParameterNames(context);
            var argumentsJson = SerializeArgumentsFast(context.ActionArguments, serviceParameterNames, headersOnly);

            _logger.LogInformation("Action: {Action}, Headers: {Headers}, Arguments: {Arguments}",
                actionName, headersJson, argumentsJson);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to log request information for action {Action}",
                context.ActionDescriptor.DisplayName);
        }
    }

    /// <summary>
    ///     Headers relevant for auditing (who/where the call came from). Other headers (Host, Connection, traceparent,
    ///     X-Forwarded-Proto, ...) are only logged when Debug is enabled. Sensitive headers are always kept (redacted)
    ///     so the audit trail shows which authentication mechanism was used.
    /// </summary>
    private static readonly HashSet<string> AuditHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "User-Agent",
        "X-Real-IP",
        "X-Forwarded-For"
    };

    private static string SerializeHeadersFast(IHeaderDictionary headers, bool includeAllHeaders)
    {
        if (headers == null || headers.Count == 0) return "{}";

        var buffer = new ArrayBufferWriter<byte>(256);
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();

        foreach (var (key, value) in headers)
        {
            if (IsSensitiveKey(key))
            {
                writer.WriteString(key, "***REDACTED***");
            }
            else if (includeAllHeaders || AuditHeaders.Contains(key))
            {
                writer.WriteString(key, value.ToString());
            }
        }

        writer.WriteEndObject();
        writer.Flush();

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static HashSet<string>? GetServiceParameterNames(ActionExecutingContext context)
    {
        HashSet<string>? serviceParams = null;
        foreach (var param in context.ActionDescriptor.Parameters)
        {
            if (param.BindingInfo?.BindingSource == BindingSource.Services)
            {
                serviceParams ??= new HashSet<string>(StringComparer.Ordinal);
                serviceParams.Add(param.Name);
            }
        }
        return serviceParams;
    }

    /// <summary>
    ///     Serializes action arguments for the audit log. Sensitive properties are masked. For endpoints marked
    ///     <see cref="LoggingBehavior.HeadersOnly"/> complex arguments are reduced to their scalar top-level properties
    ///     (IDs, flags, short strings) so payloads, environment variables and headers are never written.
    /// </summary>
    public static string SerializeArgumentsFast(IDictionary<string, object?> arguments, HashSet<string>? serviceParameterNames, bool headersOnly = false)
    {
        if (arguments == null || arguments.Count == 0) return "{}";

        var buffer = new ArrayBufferWriter<byte>(512);
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();

        foreach (var (key, value) in arguments)
        {
            if (value == null) continue;
            if (serviceParameterNames != null && serviceParameterNames.Contains(key)) continue;
            if (IsUnsafeType(value)) continue;

            writer.WritePropertyName(key);
            if (IsSensitiveKey(key))
            {
                writer.WriteStringValue(SensitiveDataRedactor.RedactedValue);
            }
            else if (headersOnly && !IsScalar(value))
            {
                WriteScalarPropertiesOnly(writer, JsonSerializer.SerializeToElement(value, value.GetType(), JsonOptions));
            }
            else
            {
                JsonSerializer.Serialize(writer, value, value.GetType(), JsonOptions);
            }
        }

        writer.WriteEndObject();
        writer.Flush();

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private const int MaxHeadersOnlyStringLength = 256;

    private static bool IsScalar(object value)
    {
        var type = value.GetType();
        return type.IsPrimitive || type.IsEnum || value is string or decimal or DateTime or DateTimeOffset or Guid or TimeSpan;
    }

    private static void WriteScalarPropertiesOnly(Utf8JsonWriter writer, JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            writer.WriteStringValue("[omitted]");
            return;
        }

        writer.WriteStartObject();
        foreach (var property in element.EnumerateObject())
        {
            switch (property.Value.ValueKind)
            {
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False:
                    property.WriteTo(writer);
                    break;
                case JsonValueKind.String when property.Value.GetString()?.Length <= MaxHeadersOnlyStringLength:
                    // Query strings of URLs (e.g. HttpRequest proxied to a job node) can carry tokens.
                    var text = property.Value.GetString()!;
                    var queryStart = text.IndexOf('?');
                    if (queryStart >= 0) writer.WriteString(property.Name, text[..queryStart] + "?***");
                    else property.WriteTo(writer);
                    break;
            }
        }
        writer.WriteEndObject();
    }

    /// <summary>
    ///     Value properties of name/value pairs (environment variables, HTTP headers, command template parameter
    ///     values): the name says nothing about the value, so the value can hold a secret (API_TOKEN, Authorization).
    /// </summary>
    private static readonly string[] NameLikeProperties = { "name", "commandParameterIdentifier" };
    private static readonly string[] ValueLikeProperties = { "value", "parameterValue" };

    private static void ConfigureTypeInfo(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object) return;

        bool isNameValuePair = typeInfo.Properties.Any(p => NameLikeProperties.Contains(p.Name, StringComparer.OrdinalIgnoreCase));

        foreach (var property in typeInfo.Properties)
        {
            if (IsSensitiveKey(property.Name) ||
                property.Name.Contains("payload", StringComparison.OrdinalIgnoreCase) ||
                (isNameValuePair && ValueLikeProperties.Contains(property.Name, StringComparer.OrdinalIgnoreCase)))
            {
                property.CustomConverter = new StaticMaskConverter();
            }
            else if (typeof(CancellationToken).IsAssignableFrom(property.PropertyType) ||
                     typeof(Stream).IsAssignableFrom(property.PropertyType) ||
                     typeof(Delegate).IsAssignableFrom(property.PropertyType))
            {
                property.ShouldSerialize = static (_, _) => false;
            }
        }
    }

    private static bool IsUnsafeType(object? value)
    {
        if (value == null) return false;
        if (value is CancellationToken) return true;
        if (value is Stream) return true;
        if (value is Delegate) return true;
        return false;
    }

    private class StaticMaskConverter : JsonConverter<object>
    {
        public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => null;
        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(SensitiveDataRedactor.RedactedValue);
        }
    }

    private sealed class SensitiveDictionaryConverterFactory : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert)
        {
            if (!typeToConvert.IsGenericType) return false;
            var genericDef = typeToConvert.GetGenericTypeDefinition();
            if (genericDef != typeof(Dictionary<,>) &&
                genericDef != typeof(IDictionary<,>) &&
                genericDef != typeof(IReadOnlyDictionary<,>))
            {
                return false;
            }
            return typeToConvert.GetGenericArguments()[0] == typeof(string);
        }

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            var valueType = typeToConvert.GetGenericArguments()[1];
            var converterType = typeof(SensitiveDictionaryConverter<,>).MakeGenericType(typeToConvert, valueType);
            return (JsonConverter)Activator.CreateInstance(converterType)!;
        }
    }

    private sealed class SensitiveDictionaryConverter<TDict, TValue> : JsonConverter<TDict>
        where TDict : IEnumerable<KeyValuePair<string, TValue>>
    {
        public override TDict? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => default;

        public override void Write(Utf8JsonWriter writer, TDict value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var kvp in value)
            {
                writer.WritePropertyName(kvp.Key);
                if (kvp.Value != null && IsSensitiveKey(kvp.Key))
                {
                    writer.WriteStringValue(SensitiveDataRedactor.RedactedValue);
                }
                else
                {
                    JsonSerializer.Serialize(writer, kvp.Value, options);
                }
            }
            writer.WriteEndObject();
        }
    }
}