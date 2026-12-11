using log4net;

namespace HEAppE.Utils;

/// <summary>
///     Logging utility class
/// </summary>
public static class LoggingUtils
{
    private const string LOG_PROPERTY_USER_ID_PROPERTY = "userId";
    private const string LOG_PROPERTY_USER_NAME_PROPERTY = "userName";
    private const string LOG_PROPERTY_USER_EMAIL_PROPERTY = "userEmail";
    private const string LOG_PROPERTY_USER_SUB_PROPERTY = "userSub";
    private const string LOG_PROPERTY_USER_SID_PROPERTY = "userSid";
    private const string LOG_PROPERTY_JOB_ID_PROPERTY = "jobId";

    /// <summary>
    ///     Add user properties to log thread context
    /// </summary>
    /// <param name="userId"></param>
    /// <param name="userName">
    ///     User name of a local HEAppE account (see <c>AdaptorUserLogExtensions.LogName</c>); callers pass
    ///     <c>null</c> for an account that comes from an identity provider.
    /// </param>
    /// <param name="email">
    ///     Ignored. The e-mail is personal data that is not needed to identify the user in logs (user ID
    ///     and IdP <c>sub</c> are), so it is intentionally not written to any log appender (data minimization).
    /// </param>
    /// <param name="userSub">Token <c>sub</c> claim (or the subject stored on the account when there is no token)</param>
    /// <param name="userSid">Token <c>sid</c> claim (IdP session)</param>
    public static void AddUserPropertiesToLogThreadContext(long userId, string userName, string email, string userSub = null, string userSid = null)
    {
        if (userId > 0)
            LogicalThreadContext.Properties[LOG_PROPERTY_USER_ID_PROPERTY] = userId;
        if (!string.IsNullOrEmpty(userName))
            LogicalThreadContext.Properties[LOG_PROPERTY_USER_NAME_PROPERTY] = userName;
        if (!string.IsNullOrEmpty(userSub))
            LogicalThreadContext.Properties[LOG_PROPERTY_USER_SUB_PROPERTY] = userSub;
        if (!string.IsNullOrEmpty(userSid))
            LogicalThreadContext.Properties[LOG_PROPERTY_USER_SID_PROPERTY] = userSid;
    }

    /// <summary>
    ///     Remove user properties from log thread context
    /// </summary>
    public static void RemoveUserPropertiesFromLogThreadContext()
    {
        LogicalThreadContext.Properties.Remove(LOG_PROPERTY_USER_ID_PROPERTY);
        LogicalThreadContext.Properties.Remove(LOG_PROPERTY_USER_NAME_PROPERTY);
        LogicalThreadContext.Properties.Remove(LOG_PROPERTY_USER_EMAIL_PROPERTY);
        LogicalThreadContext.Properties.Remove(LOG_PROPERTY_USER_SUB_PROPERTY);
        LogicalThreadContext.Properties.Remove(LOG_PROPERTY_USER_SID_PROPERTY);
    }

    /// <summary>
    ///     Add job id to log thread context
    /// </summary>
    /// <param name="jobId"></param>
    public static void AddJobIdToLogThreadContext(long jobId)
    {
        LogicalThreadContext.Properties[LOG_PROPERTY_JOB_ID_PROPERTY] = jobId;
    }

    /// <summary>
    ///     Remove job id from log thread context
    /// </summary>
    public static void RemoveJobIdFromLogThreadContext()
    {
        LogicalThreadContext.Properties.Remove(LOG_PROPERTY_JOB_ID_PROPERTY);
    }
}
