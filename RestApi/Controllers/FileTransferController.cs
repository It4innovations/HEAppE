using FluentValidation;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.DataAccessTier.Factory.UnitOfWork;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.Exceptions.External;
using HEAppE.ExtModels.FileTransfer.Models;
using HEAppE.ExtModels.General.Models;
using HEAppE.RestApi.InputValidator;
using HEAppE.RestApiModels.FileTransfer;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using HEAppE.ServiceTier.FileTransfer;
using HEAppE.ServiceTier.UserAndLimitationManagement;
using HEAppE.Utils;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using SshCaAPI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HEAppE.RestApi.Logging;

namespace HEAppE.RestApi.Controllers;

[ApiController]
[Route("heappe/[controller]")]
[Produces("application/json")]
[LogBehavior(LoggingBehavior.HeadersOnly)]
public class FileTransferController : BaseController<FileTransferController>
{
    #region Instances

    private readonly IFileTransferService _service;
    private readonly IUserOrgService _userOrgService;
    private readonly ISshCertificateAuthorityService _sshCertificateAuthorityService;
    private readonly IHttpContextKeys _httpContextKeys;
    private readonly IExpirioService _expirioService;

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
    public FileTransferController(ILogger<FileTransferController> logger, IMemoryCache memoryCache, IUserOrgService userOrgService, ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, IExpirioService expirioService) : base(logger,
        memoryCache)
    {
        _userOrgService = userOrgService;
        _sshCertificateAuthorityService = sshCertificateAuthorityService;
        _httpContextKeys = httpContextKeys;
        _expirioService = expirioService;
        _service = new FileTransferService(userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger);
    }

    #endregion

    #region Methods

    /// <summary>
    ///     Create file transfer tunnel
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("RequestFileTransfer")]
    [RequestSizeLimit(98)]
    [ProducesResponseType(typeof(FileTransferMethodExt), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> RequestFileTransfer(GetFileTransferMethodModel model)
    {
        var validationResult = new FileTransferValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

        return Ok(await _service.RequestFileTransfer(model.SubmittedJobInfoId, model.SessionCode));
    }

    /// <summary>
    ///     Close file transfer tunnel
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("CloseFileTransfer")]
    [RequestSizeLimit(4700)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CloseFileTransfer(EndFileTransferModel model)
    {
        var validationResult = new FileTransferValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

            await _service.CloseFileTransferAsync(model.SubmittedJobInfoId, model.PublicKey, model.SessionCode);
        return Ok("File transfer closed");
    }

    /// <summary>
    ///     Download part of job files from Cluster
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("DownloadPartsOfJobFilesFromCluster")]
    [RequestSizeLimit(480)]
    [ProducesResponseType(typeof(IEnumerable<JobFileContentExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DownloadPartsOfJobFilesFromCluster(DownloadPartsOfJobFilesFromClusterModel model)
    {
        var validationResult = new FileTransferValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

            return Ok(await _service.DownloadPartsOfJobFilesFromClusterAsync(model.SubmittedJobInfoId, model.TaskFileOffsets,
            model.SessionCode));
    }

    /// <summary>
    ///     Get all changes files during job execution
    /// </summary>
    /// <param name="sessionCode">Session code</param>
    /// <param name="submittedJobInfoId">SubmittedJobInfo ID</param>
    /// <returns></returns>
    [HttpGet("ListChangedFilesForJob")]
    [RequestSizeLimit(98)]
    [LogBehavior(LoggingBehavior.Full)]
    [ProducesResponseType(typeof(IEnumerable<FileInformationExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ListChangedFilesForJob(string sessionCode, long submittedJobInfoId)
    {
        var model = new ListChangedFilesForJobModel
        {
            SessionCode = sessionCode,
            SubmittedJobInfoId = submittedJobInfoId
        };
        var validationResult = new FileTransferValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

            return Ok(await _service.ListChangedFilesForJobAsync(model.SubmittedJobInfoId, model.SessionCode));
    }

    /// <summary>
    ///     Download specific file from Cluster
    /// </summary>
    /// <param name="model"></param>
    /// <returns></returns>
    [HttpPost("DownloadFileFromCluster")]
    [RequestSizeLimit(700)]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DownloadFileFromCluster(DownloadFileFromClusterModel model)
    {
        var validationResult = new FileTransferValidator(model).Validate();
        if (!validationResult.IsValid) throw new InputValidationException(validationResult.Message);

            return Ok(await _service.DownloadFileFromClusterAsync(model.SubmittedJobInfoId, model.RelativeFilePath,
            model.SessionCode));
    }

    static async Task<List<FileUploadResultExt>> doExtractFilesUploadResult(IFormFileCollection files, List<Task<dynamic>> tasks)
    {
        var result = new List<FileUploadResultExt>();
        for (var i = 0; i < tasks.Count; i++)
        {
            var task = tasks[i];
            var file = files[i];
            var item = new FileUploadResultExt() { FileName = file.FileName, Succeeded = false, Path = null };
            result.Add(item);

            Dictionary<string, dynamic> taskResult = await task;
            if (taskResult == null)
                continue;
            item.Succeeded = taskResult["Succeeded"];
            item.Path = taskResult["Path"];
        }
        return result;
    }

    /// <summary>
    ///     Upload job to file to job execution dir
    /// </summary>
    /// <param name="sessionCode">sessionCode</param>
    /// <param name="files">files</param>
    /// <param name="taskId"></param>
    /// <param name="jobId"></param>
    /// <returns></returns>
    [HttpPost("UploadFilesToJobExecutionDir")]
    [RequestSizeLimit(2_200_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 2_200_000_000)]
    [DisableRequestSizeLimit]
    [ProducesResponseType(typeof(ICollection<FileUploadResultExt>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(BadRequestResult), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413RequestEntityTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> UploadFilesToJobExecutionDir(
        [FromQuery(Name = "SessionCode")] string sessionCode,
        [FromQuery(Name = "JobId")] long jobId,
        [FromQuery(Name = "TaskId")] long? taskId,
        [FromForm] IFormFileCollection files
    )
    {
        var model = new UploadFileToClusterModel() { SessionCode = sessionCode };
        var validator = new UploadFileToClusterModelValidator();
        validator.ValidateAndThrow(model);
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var job = unitOfWork.SubmittedJobInfoRepository.GetByIdWithTasks(jobId) ??
                      throw new InputValidationException("NotExistingJob", jobId);
            //check if task belongs to job
            if (taskId.HasValue)
            {
                if (job.Tasks.Any(t => t.Id == taskId.Value) == false)
                    throw new InputValidationException("TaskDoesNotBelongToJob", taskId.Value);
            }
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                                _logger, AdaptorUserRoleType.Submitter, job.Specification.ProjectId, _expirioService);
            if (job.Submitter.Id != loggedUser.Id)
                throw new AdaptorUserNotAuthorizedForJobException("ClusterOperationRequiresOwner", loggedUser.GetLogIdentification(), job.Id);
        }

        List<FileUploadResultExt> result = new List<FileUploadResultExt>();
        foreach (var file in files)
        {
            var item = new FileUploadResultExt() { FileName = file.FileName, Succeeded = false, Path = null };
            result.Add(item);
            
            try
            {
                using (var stream = file.OpenReadStream())
                {
                    dynamic taskResult = await _service.UploadFileToJobExecutionDir(stream, file.FileName, jobId, taskId, sessionCode);
                    if (taskResult != null)
                    {
                        item.Succeeded = taskResult["Succeeded"];
                        item.Path = taskResult["Path"];
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Failed to upload file '{file.FileName}' sequentially.");
            }
        }

        return Ok(result);
    }

    #endregion
}