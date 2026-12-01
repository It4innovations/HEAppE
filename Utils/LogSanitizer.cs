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
        // Every value must pass through Replace: an early "return value" branch would be treated
        // by static analysis (CodeQL cs/log-forging) as an unsanitized path.
        return (value ?? string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);
    }

    /// <summary>
    ///     Converts a value to string and removes CR/LF characters.
    /// </summary>
    public static string Sanitize(object? value) => Sanitize(value?.ToString());
}
