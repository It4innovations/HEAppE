using System;
using System.Linq;

namespace HEAppE.FileTransferFramework.Sftp.Commands;

/// <summary>
///     Quoting of path arguments for commands written to the interactive <c>sftp</c> client.
/// </summary>
internal static class SftpArgument
{
    private static readonly char[] ForbiddenCharacters = { '"', '\'', '\\', '*', '?', '[', ']', '{', '}' };

    /// <summary>
    ///     Returns <paramref name="path" /> as one double-quoted sftp argument, so that whitespace in it
    ///     cannot split the argument list. Control characters, quotes, backslashes and glob characters
    ///     are refused because the client would interpret them.
    /// </summary>
    public static string Quote(string path)
    {
        if (string.IsNullOrEmpty(path))
            throw new ArgumentException("The path for the sftp command is empty.", nameof(path));

        if (path.Any(char.IsControl) || path.IndexOfAny(ForbiddenCharacters) >= 0)
            throw new ArgumentException("The path contains characters that are not allowed in an sftp command.", nameof(path));

        return $"\"{path}\"";
    }
}
