#nullable enable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HEAppE.RestUtils;

/// <summary>
/// Provides shared detection and redaction of sensitive fields (tokens, session codes, passwords, API keys, secrets)
/// for HTTP request/response logging.
/// </summary>
public static partial class SensitiveDataRedactor
{
    public const string RedactedValue = "***REDACTED***";

    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "SessionCode", "Password", "Token", "Secret", "Key", "Ott",
        "Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie", "X-API-Key", "AuthKey"
    };

    private static readonly string[] SensitiveSubstrings =
    {
        "token", "password", "secret", "passphrase", "sessioncode",
        "privatekey", "signature", "apikey", "api_key", "credential",
        "authorization", "authkey",
        // Personal data (GDPR): not needed in logs, users are identified by ID / username / sub.
        "email", "phone"
    };

    /// <summary>
    ///     Name/value pairs (environment variables, HTTP headers, template parameter values): the name does not tell
    ///     whether the value is a secret (API_TOKEN, Authorization), so the value is always redacted.
    /// </summary>
    private static readonly string[] NameLikeKeys = { "name", "commandParameterIdentifier" };
    private static readonly string[] ValueLikeKeys = { "value", "parameterValue" };

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>
    /// Returns true if a header, property, or parameter name may hold a secret or token.
    /// </summary>
    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrEmpty(key)) return false;
        if (SensitiveKeys.Contains(key)) return true;

        foreach (var substring in SensitiveSubstrings)
        {
            if (key.Contains(substring, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Removes CR/LF characters from a value before writing it to logs to prevent log forging.
    /// </summary>
    public static string SanitizeForLog(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
        return value.Replace("\r", string.Empty).Replace("\n", string.Empty);
    }

    /// <summary>
    /// Redacts sensitive JSON properties or sensitive key=value / Bearer patterns in a logged HTTP body.
    /// </summary>
    public static string RedactBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return SanitizeForLog(body);

        var trimmed = body.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            try
            {
                using var doc = JsonDocument.Parse(body, DocumentOptions);
                var buffer = new ArrayBufferWriter<byte>(body.Length);
                using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
                {
                    WriteRedactedElement(writer, doc.RootElement);
                }

                return SanitizeForLog(Encoding.UTF8.GetString(buffer.WrittenSpan));
            }
            catch (JsonException)
            {
                // Fall through to text-based redaction for malformed/truncated JSON.
            }
        }

        return SanitizeForLog(RedactPlainText(body));
    }

    private static void WriteRedactedElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                bool isNameValuePair = false;
                foreach (var property in element.EnumerateObject())
                {
                    if (Array.Exists(NameLikeKeys, k => k.Equals(property.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        isNameValuePair = true;
                        break;
                    }
                }

                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    bool isPairValue = isNameValuePair &&
                                       Array.Exists(ValueLikeKeys, k => k.Equals(property.Name, StringComparison.OrdinalIgnoreCase));
                    if ((isPairValue || IsSensitiveKey(property.Name)) && property.Value.ValueKind != JsonValueKind.Null)
                    {
                        writer.WriteStringValue(RedactedValue);
                    }
                    else
                    {
                        WriteRedactedElement(writer, property.Value);
                    }
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteRedactedElement(writer, item);
                }
                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static string RedactPlainText(string text)
    {
        var redacted = BearerRegex().Replace(text, $"$1{RedactedValue}");
        redacted = KeyValueRegex().Replace(redacted, $"$1{RedactedValue}");
        return redacted;
    }

    [GeneratedRegex(@"(Bearer\s+)[^\s""'&,;]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"((?:sessionCode|password|passphrase|secret|token|ott|api[_-]?key|private[_-]?key|client_secret|subject_token|access_token|refresh_token)\s*[=:]\s*)[^\s&""',;]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex KeyValueRegex();
}
