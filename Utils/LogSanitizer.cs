#nullable enable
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
        if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
        return value.Replace("\r", string.Empty).Replace("\n", string.Empty);
    }

    /// <summary>
    ///     Converts a value to string and removes CR/LF characters.
    /// </summary>
    public static string Sanitize(object? value) => Sanitize(value?.ToString());
}
