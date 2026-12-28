using System.Globalization;
using System.Text;
using FluentValidation;
using HEAppE.Exceptions.AbstractTypes;
using HEAppE.Exceptions.External;
using HEAppE.Exceptions.Resources;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace HEAppE.DataStagingAPI;

/// <summary>
///     Exception middleware
/// </summary>
public class ExceptionMiddleware
{
    #region Constructor

    /// <summary>
    ///     Constructor
    /// </summary>
    /// <param name="next">Request delegate</param>
    /// <param name="logger">Logger</param>
    /// <param name="exceptionsLocalizer"></param>
    public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger,
        IStringLocalizer<ExceptionsMessages> exceptionsLocalizer)
    {
        _next = next;
        _logger = logger;
        _exceptionsLocalizer = exceptionsLocalizer;
    }

    #endregion

    /// <summary>
    ///     Invoke Middleware
    /// </summary>
    /// <param name="context">Context</param>
    /// <returns></returns>
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (ValidationException e)
        {
            ProblemDetails problem = new();
            problem.Title = "Validation Failed";
            problem.Status = StatusCodes.Status400BadRequest;
            problem.Extensions.Add("errors", e.Errors.Select(x => new
            {
                x.PropertyName,
                x.ErrorMessage
            }));
            problem.Extensions["TraceId"] = GetTraceId(context);

            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(problem);
        }
        catch (Exception ex)
        {
            await HandleException(context, ex);
        }
    }

    private static string GetTraceId(HttpContext context)
    {
        return System.Diagnostics.Activity.Current?.TraceId.ToHexString() ?? context.TraceIdentifier;
    }

    #region Instances

    /// <summary>
    ///     Default Culture
    /// </summary>
    private static readonly CultureInfo _defaultCultureInfo = new("en");

    /// <summary>
    ///     Request delegate
    /// </summary>
    private readonly RequestDelegate _next;

    /// <summary>
    ///     Logger
    /// </summary>
    private readonly ILogger<ExceptionMiddleware> _logger;

    /// <summary>
    ///     Resource localizer
    /// </summary>
    private readonly IStringLocalizer<ExceptionsMessages> _exceptionsLocalizer;

    #endregion

    #region Private Methods

    /// <summary>
    ///     Exception handling change Status code
    /// </summary>
    /// <param name="context">HTTP context</param>
    /// <param name="exception">Exception</param>
    private async Task HandleException(HttpContext context, Exception exception)
    {
        ProblemDetails problem = new()
        {
            Status = StatusCodes.Status500InternalServerError
        };

        var logLevel = LogLevel.Error;
        switch (exception)
        {
            case InputValidationException:
                problem.Title = "Validation Problem";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status400BadRequest;
                logLevel = LogLevel.Warning;
                break;
            case RequestedObjectDoesNotExistException:
                problem.Title = "Resource Not Found";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status404NotFound;
                logLevel = LogLevel.Warning;
                break;
            case DatabaseRestoreExternalException:
                problem.Title = "Backup File Not Found";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status404NotFound;
                logLevel = LogLevel.Warning;
                break;
            case InsufficientRoleException:
            case UnauthorizedAccessException:
            case AdaptorUserNotAuthorizedForJobException:
            case AdaptorUserNotReferencedForProjectException:
                problem.Title = "Access Forbidden";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status403Forbidden;
                logLevel = LogLevel.Warning;
                break;
            case NotAllowedException:
                problem.Title = "Not Allowed";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status403Forbidden;
                logLevel = LogLevel.Warning;
                break;
            case SessionCodeNotValidException:
                problem.Title = "Session Code Authentication Problem";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status401Unauthorized;
                logLevel = LogLevel.Warning;
                break;
            case AuthenticationTypeException:
                problem.Title = "Authentication Problem";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = exception.Message == "InvalidToken" ||
                                 exception.Message == "Expired" ||
                                 exception.Message == "NotPresent"
                    ? StatusCodes.Status401Unauthorized
                    : StatusCodes.Status500InternalServerError;
                logLevel = LogLevel.Warning;
                break;
            case InvalidAuthenticationCredentialsException:
                problem.Title = "Authentication Failed";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status401Unauthorized;
                logLevel = LogLevel.Warning;
                break;
            case JwtDecodeException:
                problem.Title = "Token Parsing Error";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status401Unauthorized;
                logLevel = LogLevel.Warning;
                break;
            case RequestedJobResourcesExceededUserLimitationsException:
                problem.Title = "Resource Limit Exceeded";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status400BadRequest;
                logLevel = LogLevel.Warning;
                break;
            case ResourceUsageException resourceUsageEx:
                problem.Title = resourceUsageEx.Message == "ReporterNoAccessToJob" ? "Access Forbidden" : "Resource Usage Error";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = resourceUsageEx.Message == "ReporterNoAccessToJob" ? StatusCodes.Status403Forbidden : StatusCodes.Status400BadRequest;
                logLevel = LogLevel.Warning;
                break;
            case FileTransferTemporaryKeyException tempKeyEx:
                problem.Title = tempKeyEx.Message == "SshKeyGenerationLimit" ? "Too Many Requests" : "File Transfer Key Error";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = tempKeyEx.Message == "SshKeyGenerationLimit" ? StatusCodes.Status429TooManyRequests : StatusCodes.Status400BadRequest;
                logLevel = LogLevel.Warning;
                break;
            case SshCAServiceTypeException:
                problem.Title = "SSH CA Service Error";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status502BadGateway;
                logLevel = LogLevel.Warning;
                break;
            case InternalException:
                problem.Title = "Problem";
                problem.Detail = GetExceptionMessage(exception);
                break;
            case ExternalException:
                problem.Title = "External Service Error";
                problem.Detail = GetExceptionMessage(exception);
                problem.Status = StatusCodes.Status502BadGateway;
                logLevel = LogLevel.Warning;
                break;
            case BadHttpRequestException:
                var badReqException = (BadHttpRequestException)exception;
                problem.Title = badReqException.Message;
                problem.Status = badReqException.Message switch
                {
                    "Request body too large." => StatusCodes.Status413PayloadTooLarge,
                    "Not found." => StatusCodes.Status404NotFound,
                    _ => StatusCodes.Status400BadRequest
                };
                break;
            default:
                problem.Title = "Problem";
                // Messages of exceptions HEAppE did not raise itself are not written for the caller
                // and may expose internals; they are logged and replaced in the response.
                problem.Detail = exception is BaseException
                    ? GetExceptionMessage(exception)
                    : "An unexpected error occurred.";
                break;
        }

        var traceId = GetTraceId(context);
        log4net.LogicalThreadContext.Properties["requestId"] = traceId;
        log4net.LogicalThreadContext.Properties["isUserAction"] = true;

        long? userId = context.Items.TryGetValue("UserId", out var uIdObj) && uIdObj is long uId ? uId : null;
        string? userName = context.Items.TryGetValue("UserName", out var uNameObj) ? uNameObj?.ToString() : null;
        string? email = context.Items.TryGetValue("UserEmail", out var uEmailObj) ? uEmailObj?.ToString() : null;
        string? userSub = context.Items.TryGetValue("UserSub", out var uSubObj) ? uSubObj?.ToString() : null;
        string? userSid = context.Items.TryGetValue("UserSid", out var uSidObj) ? uSidObj?.ToString() : null;
        long? jobId = context.Items.TryGetValue("JobId", out var jIdObj) && jIdObj is long jId ? jId : null;

        if (userId.HasValue || !string.IsNullOrEmpty(userName) || !string.IsNullOrEmpty(email) || !string.IsNullOrEmpty(userSub))
        {
            HEAppE.Utils.LoggingUtils.AddUserPropertiesToLogThreadContext(userId ?? 0, userName, email, userSub, userSid);
        }
        if (jobId.HasValue)
        {
            HEAppE.Utils.LoggingUtils.AddJobIdToLogThreadContext(jobId.Value);
        }

        try
        {
            _logger.Log(logLevel, exception, GetExceptionMessage(exception, _defaultCultureInfo));
        }
        finally
        {
            HEAppE.Utils.LoggingUtils.RemoveUserPropertiesFromLogThreadContext();
            HEAppE.Utils.LoggingUtils.RemoveJobIdFromLogThreadContext();
            log4net.LogicalThreadContext.Properties.Remove("isUserAction");
            log4net.LogicalThreadContext.Properties.Remove("requestId");
        }

        if (!string.IsNullOrEmpty(problem.Detail))
        {
            problem.Detail += $" (Request ID: {traceId})";
        }
        else
        {
            problem.Detail = $"Request ID: {traceId}";
        }

        problem.Extensions["TraceId"] = traceId;

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = problem.Status.Value;
        await context.Response.WriteAsJsonAsync(problem);
    }

    /// <summary>
    ///     Get exception message from resources based on exception type and message
    /// </summary>
    /// <param name="exception"></param>
    /// <param name="localizationCulture">Optional parameter to change localization culture</param>
    /// <returns></returns>
    private string GetExceptionMessage(Exception exception, CultureInfo? localizationCulture = null)
    {
        StringBuilder localizedMessage = new();

        // Localize exception message in language from localizationCulture parameter if set
        if (localizationCulture is not null)
        {
            var currentCultureInfo = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = localizationCulture;
            Thread.CurrentThread.CurrentUICulture = localizationCulture;
            FormatExceptionMessage(exception, localizedMessage);
            Thread.CurrentThread.CurrentCulture = currentCultureInfo;
            Thread.CurrentThread.CurrentUICulture = currentCultureInfo;
        }
        else
        {
            FormatExceptionMessage(exception, localizedMessage);
        }

        return localizedMessage.ToString();
    }

    /// <summary>
    ///     Recursively format localized exception messages
    /// </summary>
    /// <param name="exception"></param>
    /// <param name="builder"></param>
    private void FormatExceptionMessage(Exception exception, StringBuilder builder)
    {
        var exceptionName = $"{exception.GetType().Name}_{exception.Message}";
        var localizedException = exception switch
        {
            BaseException baseException when baseException.Args is not null => _exceptionsLocalizer.GetString(
                exceptionName, baseException.Args),
            BaseException => _exceptionsLocalizer.GetString(exceptionName),
            _ => exception.Message
        };

        var message = localizedException == exceptionName ? exception.Message : localizedException;
        builder.Append(message);

        // Only the messages of HEAppE exceptions are meant for the client. The text of an inner
        // framework exception (SQL, file system, network) stays in the log.
        if (exception.InnerException is BaseException)
            FormatExceptionMessage(exception.InnerException, builder);
    }

    #endregion
}