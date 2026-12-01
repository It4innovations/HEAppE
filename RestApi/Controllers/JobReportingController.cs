using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.Exceptions.External;
using HEAppE.ExtModels.JobReporting.Models;
using HEAppE.ExtModels.JobReporting.Models.DetailedReport;
using HEAppE.ExtModels.JobReporting.Models.ListReport;
using HEAppE.RestApi.InputValidator;
using HEAppE.RestApiModels.JobReporting;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using HEAppE.ServiceTier.JobReporting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using SshCaAPI;

namespace HEAppE.RestApi.Controllers;

[ApiController]
[Route("heappe/[controller]")]
[Produces("application/json")]
public class JobReportingController : BaseController<JobReportingController>
{
    #region Instances

    private readonly ISshCertificateAuthorityService _sshCertificateAuthorityService;
    private readonly IHttpContextKeys _httpContextKeys;
    private readonly IJobReportingService _service;

    #endregion

    #region Constructors

    /// <summary>
    ///     Constructor
    /// </summary>
    /// <param name="logger">Logger</param>
    /// <param name="userOrgService"></param>
    /// <param name="httpContextKeys"></param>
    /// <param name="sshCertificateAuthorityService"></param>
    /// <param name="memoryCache">Memory cache provider</param>
    /// <param name="expirioService">Expirio service</param>
    public JobReportingController(ILogger<JobReportingController> logger, IUserOrgService userOrgService, ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, IMemoryCache memoryCache, IExpirioService expirioService) : base(logger,
        memoryCache)
    {
        _sshCertificateAuthorityService = sshCertificateAuthorityService;
        _httpContextKeys = httpContextKeys;
        _service = new JobReportingService(userOrgService, _sshCertificateAuthorityService, _httpContextKeys, expirioService, _logger);
    }

    #endregion

    #region Methods

    /// <summary>
    ///     Get user groups
    /// </summary>
    /// <param name="sessionCode">Session code</param>
    /// <returns></returns>
    [HttpGet("ListAdaptorUserGroups")]
    [RequestSizeLimit(58)]
    [ProducesResponseType(typeof(UserGroupListReportExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ListAdaptorUserGroups(string sessionCode)
    {
        var validationResult = new SessionCodeValidator(sessionCode).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(_service.ListAdaptorUserGroups(sessionCode));
    }

    /// <summary>
    ///     Get resource usage report for user
    /// </summary>
    /// <param name="userId">User ID</param>
    /// <param name="startTime">StartTime</param>
    /// <param name="endTime">EndTime</param>
    /// <param name="subProjects">SubProjects</param>
    /// <param name="sessionCode">SessionCode</param>
    /// <param name="limit">Max number of jobs to return</param>
    /// <param name="offset">Number of jobs to skip</param>
    /// <param name="clusterId">Filter by cluster ID</param>
    /// <returns></returns>
    [HttpGet("UserResourceUsageReport")]
    [RequestSizeLimit(200)]
    [ProducesResponseType(typeof(IEnumerable<ProjectReportExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult UserResourceUsageReport([Required] long? userId, DateTime? startTime, DateTime? endTime,
        [FromQuery] string[] subProjects, string sessionCode, int? limit = null, int? offset = null, long? clusterId = null)
    {
        if (userId == null) throw new InputValidationException("UserId is required.");

        var model = new UserResourceUsageReportModel
        {
            StartTime = startTime ?? DateTime.MinValue,
            EndTime = endTime ?? DateTime.UtcNow,
            UserId = userId,
            SessionCode = sessionCode
        };
        var validationResult = new JobReportingValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(_service.UserResourceUsageReport(model.UserId.Value, model.StartTime, model.EndTime, subProjects,
            model.SessionCode, limit, offset, clusterId));
    }

    /// <summary>
    ///     Get resource usage for user group
    /// </summary>
    /// <param name="groupId">Group ID</param>
    /// <param name="startTime">StartTime</param>
    /// <param name="endTime">EndTime</param>
    /// <param name="subProjects">SubProjects</param>
    /// <param name="sessionCode">SessionCode</param>
    /// <param name="limit">Max number of jobs to return</param>
    /// <param name="offset">Number of jobs to skip</param>
    /// <param name="clusterId">Filter by cluster ID</param>
    /// <param name="userId">Filter by user ID</param>
    /// <returns></returns>
    [HttpGet("UserGroupResourceUsageReport")]
    [RequestSizeLimit(200)]
    [ProducesResponseType(typeof(ProjectReportExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult UserGroupResourceUsageReport([Required] long? groupId, DateTime? startTime, DateTime? endTime,
        [FromQuery] string[] subProjects, string sessionCode, int? limit = null, int? offset = null, long? clusterId = null, long? userId = null)
    {
        if (groupId == null) throw new InputValidationException("GroupId is required.");

        var model = new UserGroupResourceUsageReportModel
        {
            StartTime = startTime ?? DateTime.MinValue,
            EndTime = endTime ?? DateTime.UtcNow,
            GroupId = groupId,
            SessionCode = sessionCode
        };
        var validationResult = new JobReportingValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(_service.UserGroupResourceUsageReport(model.GroupId.Value, model.StartTime, model.EndTime, subProjects,
            model.SessionCode, limit, offset, clusterId, userId));
    }

    /// <summary>
    ///     Get aggregated resource report usage for user groups
    /// </summary>
    /// <param name="startTime"></param>
    /// <param name="endTime"></param>
    /// <param name="sessionCode"></param>
    /// <param name="limit">Max number of jobs to return</param>
    /// <param name="offset">Number of jobs to skip</param>
    /// <param name="clusterId">Filter by cluster ID</param>
    /// <param name="userId">Filter by user ID</param>
    /// <returns></returns>
    [HttpGet("AggregatedUserGroupResourceUsageReport")]
    [ApiExplorerSettings(GroupName = "DetailedJobReporting")]
    [RequestSizeLimit(200)]
    [ProducesResponseType(typeof(IEnumerable<ProjectAggregatedReportExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult AggregatedUserGroupResourceUsageReport(DateTime? startTime, DateTime? endTime,
        string sessionCode, int? limit = null, int? offset = null, long? clusterId = null, long? userId = null)
    {
        var model = new GetAggredatedUserGroupResourceUsageReportModel
        {
            StartTime = startTime ?? DateTime.MinValue, // Default value is 0001-01-01 00:00:00
            EndTime = endTime ?? DateTime.UtcNow,
            SessionCode = sessionCode
        };
        var validationResult = new JobReportingValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(_service.AggregatedUserGroupResourceUsageReport(model.StartTime, model.EndTime, model.SessionCode, limit, offset, clusterId, userId));
    }

    /// <summary>
    ///     Get resource usage for executed job
    /// </summary>
    /// <param name="sessionCode">Session code</param>
    /// <param name="jobId">Job ID</param>
    /// <returns></returns>
    [HttpGet("ResourceUsageReportForJob")]
    [RequestSizeLimit(86)]
    [ProducesResponseType(typeof(ProjectExtendedReportExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult ResourceUsageReportForJob(string sessionCode, [Required] long? jobId)
    {
        if (jobId == null) throw new InputValidationException("JobId is required.");

        var model = new ResourceUsageReportForJobModel
        {
            SessionCode = sessionCode,
            JobId = jobId
        };
        var validationResult = new JobReportingValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(_service.ResourceUsageReportForJob(model.JobId.Value, model.SessionCode));
    }

    /// <summary>
    ///     Get job state aggregation report
    /// </summary>
    /// <param name="sessionCode">Session code</param>
    /// <returns></returns>
    [HttpGet("JobsStateAgregationReport")]
    [RequestSizeLimit(90)]
    [ProducesResponseType(typeof(IEnumerable<JobStateAggregationReportExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult JobAgregationReport(string sessionCode)
    {
        var validationResult = new SessionCodeValidator(sessionCode).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(_service.GetJobsStateAgregationReport(sessionCode));
    }

    /// <summary>
    /// Get job detailed report
    /// </summary>
    /// <param name="subProjects"></param>
    /// <param name="timeFrom"></param>
    /// <param name="timeTo"></param>
    /// <param name="sessionCode"></param>
    /// <param name="limit">Max number of jobs to return</param>
    /// <param name="offset">Number of jobs to skip</param>
    /// <param name="clusterId">Filter by cluster ID</param>
    /// <param name="userId">Filter by user ID</param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    [HttpGet("JobsDetailedReport")]
    [ApiExplorerSettings(GroupName = "DetailedJobReporting")]
    [RequestSizeLimit(120)]
    [ProducesResponseType(typeof(IEnumerable<ProjectDetailedReportExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public IActionResult JobsDetailedReport([FromQuery] string[] subProjects, DateTime? timeFrom, DateTime? timeTo, string sessionCode,
        int? limit = null, int? offset = null, long? clusterId = null, long? userId = null)
    {
        var validationResult = new SessionCodeValidator(sessionCode).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(_service.JobsDetailedReport(subProjects, timeFrom, timeTo, sessionCode, limit, offset, clusterId, userId));
    }

    #endregion
}