using System;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.Exceptions.External;
using HEAppE.ExtModels.JobManagement.Models;
using HEAppE.OpenStackAPI.DTO.JsonTypes.Authentication;
using HEAppE.RestApi.InputValidator;
using HEAppE.RestApiModels.JobManagement;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using HEAppE.ServiceTier.JobManagement;
using HEAppE.Utils;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using SshCaAPI;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HEAppE.RestApi.Logging;

using HEAppE.HpcConnectionFramework.Configuration;
using HEAppE.HpcConnectionFramework.SchedulerAdapters;

namespace HEAppE.RestApi.Controllers;

[ApiController]
[Route("heappe/[controller]")]
[Produces("application/json")]
public class JobManagementController : BaseController<JobManagementController>
{
    #region Instances

    private readonly IJobManagementService _service;
    private readonly ISshCertificateAuthorityService _sshCertificateAuthorityService;
    private readonly IHttpContextKeys _httpContextKeys;
    private readonly IExpirioService _expirioService;

    #endregion

    #region Constructors

    /// <summary>
    ///     Constructor
    /// </summary>
    /// <param name="logger">Logger</param>
    /// <param name="memoryCache">Memory cache provider</param>
    /// <param name="userOrgService"></param>
    /// <param name="sshCertificateAuthorityService">SSH Certificate Authority service</param>
    /// <param name="httpContextKeys"></param>
    /// <param name="expirioService">Expirio service</param>
    public JobManagementController(ILogger<JobManagementController> logger, IMemoryCache memoryCache, IUserOrgService userOrgService, ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, IExpirioService expirioService) : base(logger,
        memoryCache)
    {
        _sshCertificateAuthorityService = sshCertificateAuthorityService;
        _httpContextKeys = httpContextKeys;
        _expirioService = expirioService;
        _service = new JobManagementService(userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, memoryCache, _logger);
    }

    #endregion

    #region Methods

    /// <summary>
    ///     Create job specification
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("CreateJob")]
    [RequestSizeLimit(250000)]
    [LogBehavior(LoggingBehavior.HeadersOnly)]
    [ProducesResponseType(typeof(SubmittedJobInfoExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CreateJob(CreateJobByProjectModel model)
    {
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _service.CreateJob(model.JobSpecification, model.SessionCode));
    }

    /// <summary>
    ///     Submit job
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("SubmitJob")]
    [RequestSizeLimit(94)]
    [ProducesResponseType(typeof(SubmittedJobInfoExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> SubmitJob(SubmitJobModel model)
    {
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _service.SubmitJobAsync(model.CreatedJobInfoId, model.SessionCode));
    }

    /// <summary>
    ///     Cancel job
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPut("CancelJob")]
    [RequestSizeLimit(98)]
    [ProducesResponseType(typeof(SubmittedJobInfoExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CancelJob(CancelJobModel model)
    {
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _service.CancelJob(model.SubmittedJobInfoId, model.SessionCode));
    }

    /// <summary>
    ///     Delete job
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpDelete("DeleteJob")]
    [RequestSizeLimit(120)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DeleteJob(DeleteJobModel model)
    {
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        var isDeleted = await _service.DeleteJob(model.SubmittedJobInfoId, model.ArchiveLogs, model.SessionCode);
        if (isDeleted)
            return Ok("Job was deleted");
        return BadRequest("Job was not deleted");
    }

    /// <summary>
    ///     Get all jobs for user
    /// </summary>
    /// <param name="sessionCode">Session code</param>
    /// <param name="jobStates">
    ///     Job states separated by coma; eg.: "1,2,8,16,32"
    /// </param>
    /// <param name="limit">Max number of jobs to return</param>
    /// <param name="offset">Number of jobs to skip</param>
    /// <param name="userId">Filter by user ID</param>
    /// <param name="clusterId">Filter by cluster ID</param>
    /// <param name="subProjectId">Filter by subproject ID</param>
    /// <param name="projectId">Filter by project ID</param>
    /// <returns></returns>
    [HttpGet("ListJobsForCurrentUser")]
    [RequestSizeLimit(60)]
    [ProducesResponseType(typeof(IEnumerable<SubmittedJobInfoExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ListJobsForCurrentUser(string sessionCode, string jobStates = null, int? limit = null, int? offset = null, long? userId = null, long? clusterId = null, long? subProjectId = null, long? projectId = null)
    {
        var model = new ListJobsForCurrentUserModel
        {
            SessionCode = sessionCode
        };
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _service.ListJobsForCurrentUser(model.SessionCode, jobStates, limit, offset, userId, clusterId, subProjectId, projectId));
    }

    /// <summary>
    ///     List detailed jobs for project admin or manager with pagination and filters
    /// </summary>
    /// <param name="sessionCode">Session code</param>
    /// <param name="jobStates">Comma separated string of job state IDs (e.g. "1,2,4,8,128")</param>
    /// <param name="limit">Max number of jobs to return</param>
    /// <param name="offset">Number of jobs to skip</param>
    /// <param name="userId">Filter by user ID</param>
    /// <param name="clusterId">Filter by cluster ID</param>
    /// <param name="subProjectId">Filter by subproject ID</param>
    /// <param name="projectId">Filter by project ID</param>
    /// <param name="search">Search term (job or task name)</param>
    /// <returns></returns>
    [HttpGet("ListDetailedJobsForAdmin")]
    [RequestSizeLimit(60)]
    [ProducesResponseType(typeof(AdminJobPagedResultExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ListDetailedJobsForAdmin(
        string sessionCode,
        string jobStates = null,
        int? limit = null,
        int? offset = null,
        long? userId = null,
        long? clusterId = null,
        long? subProjectId = null,
        long? projectId = null,
        string search = null)
    {
        var model = new ListDetailedJobsForAdminModel
        {
            SessionCode = sessionCode,
            JobStates = jobStates,
            Limit = limit,
            Offset = offset,
            UserId = userId,
            ClusterId = clusterId,
            SubProjectId = subProjectId,
            ProjectId = projectId,
            Search = search
        };
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _service.ListDetailedJobsForAdmin(model.SessionCode, jobStates, limit, offset, userId, clusterId, subProjectId, projectId, search));
    }

    /// <summary>
    ///     Get current info for job
    /// </summary>
    /// <param name="sessionCode">Session code</param>
    /// <param name="submittedJobInfoId">SubmittedJobInfo ID</param>
    /// <param name="forceDirectQuery">Force direct status query on cluster scheduler (overrides callback DB cache)</param>
    /// <returns></returns>
    [HttpGet("CurrentInfoForJob")]
    [RequestSizeLimit(98)]
    [ProducesResponseType(typeof(SubmittedJobInfoExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CurrentInfoForJob(string sessionCode, long submittedJobInfoId, bool forceDirectQuery = false)
    {
        var model = new CurrentInfoForJobModel
        {
            SessionCode = sessionCode,
            SubmittedJobInfoId = submittedJobInfoId,
            ForceDirectQuery = forceDirectQuery
        };
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _service.CurrentInfoForJob(model.SubmittedJobInfoId, model.SessionCode, model.ForceDirectQuery));
    }

    /// <summary>
    ///     Copy job data to temp folder
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("CopyJobDataToTemp")]
    [RequestSizeLimit(364)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CopyJobDataToTemp(CopyJobDataToTempModel model)
    {
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        await _service.CopyJobDataToTempAsync(model.CreatedJobInfoId, model.SessionCode, model.Path);
        return Ok("Data were copied to Temp");
    }

    /// <summary>
    ///     Copy job data from temp folder
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("CopyJobDataFromTemp")]
    [RequestSizeLimit(154)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CopyJobDataFromTemp(CopyJobDataFromTempModel model)
    {
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        await _service.CopyJobDataFromTempAsync(model.CreatedJobInfoId, model.SessionCode, model.TempSessionCode);
        return Ok("Data were copied from Temp");
    }

    /// <summary>
    ///     Get Allocated Nodes IPs
    /// </summary>
    /// <param name="sessionCode">Session code</param>
    /// <param name="submittedTaskInfoId">SubmittedTaskInfo ID</param>
    /// <returns></returns>
    [HttpGet("AllocatedNodesIPs")]
    [RequestSizeLimit(98)]
    [ProducesResponseType(typeof(IEnumerable<string>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> AllocatedNodesIPs(string sessionCode, long submittedTaskInfoId)
    {
        var model = new AllocatedNodesIPsModel
        {
            SessionCode = sessionCode,
            SubmittedTaskInfoId = submittedTaskInfoId
        };
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _service.AllocatedNodesIPsAsync(model.SubmittedTaskInfoId, model.SessionCode));
    }
    
    /// <summary>
    ///     Dry run job
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("DryRunJob")]
    [RequestSizeLimit(250000)]
    [LogBehavior(LoggingBehavior.HeadersOnly)]
    [ProducesResponseType(typeof(DryRunJobInfoExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> DryRunJob(DryRunJobModel model)
    {
        var validationResult = new JobManagementValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _service.DryRunJob(model.ProjectId, model.ClusterNodeTypeId, model.Nodes, model.TasksPerNode, model.WallTimeInMinutes, model.SessionCode));
    }

    /// <summary>
    ///     Update task status callback
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("TaskCallback")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> TaskCallback([FromBody] TaskCallbackModel model)
    {
        if (model == null || string.IsNullOrEmpty(model.Token))
        {
            return BadRequest("Invalid callback payload. Token is required.");
        }

        string? scheduledJobId = model.ScheduledJobId;
        string? sessionId = model.SessionId;
        string? qSchedulerState = model.QSchedulerState;
        string? rawResponse = model.RawResponse;

        // If nested QScheduler properties are present, resolve them
        if (string.IsNullOrEmpty(scheduledJobId) && string.IsNullOrEmpty(sessionId))
        {
            var nestedId = model.GetTaskOrSessionId();
            if (model.TaskElement != null && model.TaskElement.Value.ValueKind != System.Text.Json.JsonValueKind.Null && model.TaskElement.Value.ValueKind != System.Text.Json.JsonValueKind.Undefined)
            {
                scheduledJobId = nestedId;
            }
            else if (model.SessionElement != null && model.SessionElement.Value.ValueKind != System.Text.Json.JsonValueKind.Null && model.SessionElement.Value.ValueKind != System.Text.Json.JsonValueKind.Undefined)
            {
                sessionId = nestedId;
            }
        }

        if (string.IsNullOrEmpty(qSchedulerState))
        {
            qSchedulerState = model.GetState();
        }

        if (string.IsNullOrEmpty(rawResponse))
        {
            rawResponse = model.GetRawResponse();
        }

        if (string.IsNullOrEmpty(scheduledJobId) && !string.IsNullOrEmpty(sessionId))
        {
            scheduledJobId = $"session:{sessionId}";
        }

        if (string.IsNullOrEmpty(scheduledJobId))
        {
            return BadRequest("Invalid callback payload. task_id or session_id is required.");
        }

        await _service.ProcessTaskCallbackAsync(scheduledJobId, model.Token, rawResponse, qSchedulerState);
        return Ok("Task status updated successfully.");
    }

    #endregion
}