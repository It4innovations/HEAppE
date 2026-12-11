using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HEAppE.Utils.Validation;

/// <summary>
///     Helpers for user-supplied paths and identifiers that end up in remote (cluster) file paths
///     or shell commands.
/// </summary>
public static class RemotePathGuard
{
    private static readonly Regex TempDirectoryNameRegex =
        new(@"^t[0-9a-f]{32}$", RegexOptions.Compiled);

    /// <summary>
    ///     Turns a configured identifier into a relative path that is safe to use as a directory
    ///     name and inside unquoted shell commands. Path segments are kept; within a segment
    ///     only ASCII letters, digits, '.', '_' and '-' survive and every other character is
    ///     replaced with '_'. A leading '-' and the "." / ".." segments are neutralised as well.
    ///     Values made only of allowed characters are returned unchanged.
    /// </summary>
    public static string SanitizeIdentifierPath(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;

        var segments = value.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var result = new StringBuilder(value.Length);
        foreach (var segment in segments)
        {
            var chars = segment.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                var c = chars[i];
                var allowed = c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-';
                if (!allowed) chars[i] = '_';
            }

            if (chars[0] == '-') chars[0] = '_';
            if (segment is "." or "..") Array.Fill(chars, '_');

            if (result.Length > 0) result.Append('/');
            result.Append(chars);
        }

        return result.ToString();
    }

    /// <summary>
    ///     True when the path is empty or a relative path that cannot leave its base directory:
    ///     no ".." segment, no control characters, no home-directory or variable expansion prefix.
    /// </summary>
    public static bool IsSafeRelativePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return true;
        if (path.Any(char.IsControl)) return false;

        var normalized = path.Replace('\\', '/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            if (segment == "..") return false;
        }

        var trimmed = normalized.TrimStart('/');
        return !trimmed.StartsWith('~') && !trimmed.StartsWith('$');
    }

    /// <summary>
    ///     True when <paramref name="path" /> may be used as a task file (log or progress file) that is
    ///     read relative to the task directory: a non-empty relative path accepted by
    ///     <see cref="IsSafeRelativePath" /> that is not rooted and has no whitespace-only or
    ///     option-like ("-x") first segment.
    /// </summary>
    public static bool IsSafeTaskFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (!IsSafeRelativePath(path)) return false;
        if (path[0] is '/' or '\\' or '-') return false;
        return !path.Contains('\\');
    }

    /// <summary>
    ///     Normalises a relative path (slashes, "." segments, leading slash) after checking it with
    ///     <see cref="IsSafeRelativePath" />. Throws <see cref="ArgumentException" /> for unsafe paths.
    /// </summary>
    public static string NormalizeRelativePath(string path)
    {
        if (!IsSafeRelativePath(path)) throw new ArgumentException("Path is not an allowed relative path.", nameof(path));
        if (string.IsNullOrEmpty(path)) return string.Empty;

        var segments = path.Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s != ".");
        return string.Join('/', segments);
    }

    /// <summary>
    ///     True when <paramref name="relativePath" /> (already normalised) lies inside
    ///     <paramref name="baseRelativeDirectory" /> (also normalised).
    /// </summary>
    public static bool IsUnder(string relativePath, string baseRelativeDirectory)
    {
        if (string.IsNullOrEmpty(baseRelativeDirectory)) return true;
        var basePrefix = baseRelativeDirectory.TrimEnd('/') + "/";
        return relativePath.StartsWith(basePrefix, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Builds the name of a temp directory from the code the client identifies it with (the session code
    ///     used for CopyJobDataToTemp). The code itself never reaches the cluster: the name is derived from
    ///     its SHA-256 hash, so it is safe in a shell command and does not disclose the code on disk.
    ///     When no code is given (e.g. bearer or API key authentication) the directory is bound to the user.
    /// </summary>
    public static string BuildTempDirectoryName(long adaptorUserId, string tempCode)
    {
        var key = string.IsNullOrEmpty(tempCode) ? $"user:{adaptorUserId}" : $"code:{tempCode}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return "t" + Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }

    /// <summary>
    ///     True when <paramref name="name" /> has the exact format produced by
    ///     <see cref="BuildTempDirectoryName" />.
    /// </summary>
    public static bool IsTempDirectoryName(string name)
    {
        return !string.IsNullOrEmpty(name) && TempDirectoryNameRegex.IsMatch(name);
    }

    private static readonly Regex SchedulerOptionValueRegex =
        new(@"^[A-Za-z0-9_.][A-Za-z0-9_.-]*\z", RegexOptions.Compiled);

    /// <summary>
    ///     True when <paramref name="value" /> is empty or a single word that is safe as the value of a
    ///     scheduler command-line option (no whitespace, no leading '-', no shell metacharacters).
    /// </summary>
    public static bool IsSafeSchedulerOptionValue(string value)
    {
        return string.IsNullOrEmpty(value) || SchedulerOptionValueRegex.IsMatch(value);
    }

    private static readonly Regex SchedulerReservationRegex =
        new(@"^[A-Za-z0-9_.-]+(,[A-Za-z0-9_.-]+)*\z", RegexOptions.Compiled);

    /// <summary>
    ///     True when <paramref name="reservation" /> is a scheduler reservation name (or a comma-separated
    ///     list of names) that is safe to pass as a command-line option value.
    /// </summary>
    public static bool IsSafeSchedulerReservation(string reservation)
    {
        return !string.IsNullOrEmpty(reservation)
               && reservation.Length <= 200
               && !reservation.StartsWith('-')
               && SchedulerReservationRegex.IsMatch(reservation);
    }
}
