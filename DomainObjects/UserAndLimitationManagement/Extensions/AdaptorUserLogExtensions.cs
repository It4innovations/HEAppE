using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;

namespace HEAppE.DomainObjects.UserAndLimitationManagement.Extensions;

/// <summary>
///     How a user is written to the log. The user name is written only for local HEAppE accounts; an account
///     that comes from an identity provider is identified by its ID and the token <c>sub</c>.
/// </summary>
public static class AdaptorUserLogExtensions
{
    /// <summary>
    ///     The user name for the log, or <c>null</c> when the account is not a local one.
    /// </summary>
    public static string LogName(this AdaptorUser user)
    {
        return user is { UserType: AdaptorUserType.Default } && !string.IsNullOrEmpty(user.Username)
            ? user.Username.Replace("\r", string.Empty).Replace("\n", string.Empty)
            : null;
    }

    /// <summary>
    ///     The user for a log message: <c>7 (jdoe)</c> for a local account, <c>7</c> for any other.
    /// </summary>
    public static string LogLabel(this AdaptorUser user)
    {
        if (user is null) return "-";
        var name = user.LogName();
        return name is null ? user.Id.ToString() : $"{user.Id} ({name})";
    }
}
