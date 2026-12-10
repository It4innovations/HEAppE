#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace HEAppE.Utils;

/// <summary>
///     Neutralizes user-controlled values before they are written to logs (prevents log forging / CWE-117).
/// </summary>
public static class LogSanitizer
{
    /// <summary>
    ///     Removes CR/LF characters so a value cannot inject fake log entries.
    /// </summary>
    public static string Sanitize(string? value)
    {
        // Every value must pass through Replace: an early "return value" branch would be treated
        // by static analysis (CodeQL cs/log-forging) as an unsanitized path.
        return (value ?? string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);
    }

    /// <summary>
    ///     Converts a value to string and removes CR/LF characters.
    /// </summary>
    public static string Sanitize(object? value) => Sanitize(value?.ToString());

    /// <summary>
    ///     Placeholder written instead of masked values.
    /// </summary>
    public const string MaskedValue = "***";

    /// <summary>
    ///     Minimal length of a value to be masked by <see cref="MaskValues"/>; shorter values (e.g. "1", "gpu")
    ///     are not secrets and masking them would garble the whole text.
    /// </summary>
    public const int MinMaskedValueLength = 4;

    private static readonly Regex Base64Blob = new(@"(?=[A-Za-z0-9+/]*[A-Z])(?=[A-Za-z0-9+/]*[a-z])(?=[A-Za-z0-9+/]*[0-9])[A-Za-z0-9+/]{40,}={0,2}", RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    private static readonly Regex CurlPayload = new(@"(\s(?:-d|--data(?:-raw|-binary|-urlencode)?)\s+)'(?:[^']|'\\'')*'", RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    private static readonly Regex UrlCredentials = new(@"(?<=https?://)[^@/\s]+@", RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    /// <summary>
    ///     Sanitizes a shell command for logging. Long base64 payloads (encoded job scripts that contain
    ///     environment variables and template parameter values) are replaced by their length, inline curl
    ///     payloads (<c>-d '...'</c>) are omitted and credentials embedded in URLs are masked.
    /// </summary>
    public static string SanitizeCommand(string? command)
    {
        var sanitized = Sanitize(command);
        try
        {
            sanitized = CurlPayload.Replace(sanitized, "$1'[payload omitted]'");
            sanitized = SanitizeUrl(sanitized);
            return Base64Blob.Replace(sanitized, m => $"[base64:{m.Length} chars]");
        }
        catch (RegexMatchTimeoutException)
        {
            return "[command omitted]";
        }
    }

    /// <summary>
    ///     Masks credentials embedded in URLs (<c>https://user:token@host</c>) and removes CR/LF characters.
    /// </summary>
    public static string SanitizeUrl(string? value)
    {
        var sanitized = Sanitize(value);
        try
        {
            return UrlCredentials.Replace(sanitized, "***:***@");
        }
        catch (RegexMatchTimeoutException)
        {
            return "[url omitted]";
        }
    }

    /// <summary>
    ///     Sanitizes text and replaces every occurrence of the given (potentially secret) values, including their
    ///     shell-escaped form, by <see cref="MaskedValue"/>.
    /// </summary>
    public static string MaskValues(string? text, IEnumerable<string?>? values)
    {
        var result = Sanitize(text);
        if (values == null) return result;

        foreach (var value in values
                     .Where(v => !string.IsNullOrEmpty(v) && v.Length >= MinMaskedValueLength)
                     .Distinct(StringComparer.Ordinal)
                     .OrderByDescending(v => v!.Length))
        {
            var escaped = value!.Replace("\\", "\\\\").Replace("\"", "\\\"");
            result = result.Replace(escaped, MaskedValue, StringComparison.Ordinal)
                           .Replace(value, MaskedValue, StringComparison.Ordinal);
        }

        return result;
    }
}
