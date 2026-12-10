using FluentValidation;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.DataAccessTier.Factory.UnitOfWork;
using HEAppE.DataStagingAPI.API.AbstractTypes;
using HEAppE.DataStagingAPI.Validations.AbstractTypes;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.ExtModels.FileTransfer.Models;
using HEAppE.ExtModels.General.Models;
using HEAppE.RestApiModels.FileTransfer;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using HEAppE.ServiceTier.FileTransfer;
using HEAppE.ServiceTier.UserAndLimitationManagement;
using HEAppE.Utils;
using Microsoft.AspNetCore.Mvc;
using HEAppE.RestApi.Logging;
#pragma warning disable CS8600, CS8602, CS8603, CS8604, CS8625, CS8632
using System;
using SshCaAPI;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.Exceptions.External;

namespace HEAppE.DataStagingAPI.API;

public class DataStagingEndpoint : IApiRoute
{
    public void Register(RouteGroupBuilder group)
    {
        group = group.AddEndpointFilter<AuthorizationKeyFilter>()
            .MapGroup("DataStaging")
            .WithTags("DataStaging");

        group.MapPost("GetFileTransferMethod", async ([Validate] GetFileTransferMethodModel model, [FromServices] ILogger<DataStagingEndpoint> logger, [FromServices] ISshCertificateAuthorityService sshCertificateAuthorityService,
                    [FromServices] IHttpContextKeys httpContextKeys, [FromServices] IUserOrgService userOrgService, [FromServices] IExpirioService expirioService) =>
                {
                    CheckJobNotQScheduler(model.SubmittedJobInfoId, logger);
                    LoggingUtils.AddJobIdToLogThreadContext(model.SubmittedJobInfoId);
                    logger.LogDebug("""Endpoint: "DataStaging" Method: "GetFileTransferMethod" Parameters: "{@model}" """, LogSanitizer.Sanitize(model));

                    var result = await (new FileTransferService(userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger))
                        .TrustfulRequestFileTransfer(model.SubmittedJobInfoId, model.SessionCode);

                    LoggingUtils.RemoveJobIdFromLogThreadContext();
                    return Results.Ok(result);
                }).Produces<FileTransferMethodExt>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .RequestSizeLimit(98)
            .WithOpenApi(generatedOperation =>
            {
                generatedOperation.Summary = "Obtain data transfer information for job.";
                generatedOperation.Description = "Obtain credentials and information for ensuring job data transfer.";
                return generatedOperation;
            });

        group.MapPost("ProvideCredentials", async ([Validate] ProvideCredentialsModel model, [FromServices] ILogger<DataStagingEndpoint> logger, [FromServices] ISshCertificateAuthorityService sshCertificateAuthorityService,
                    [FromServices] IHttpContextKeys httpContextKeys, [FromServices] IUserOrgService userOrgService, [FromServices] IExpirioService expirioService) =>
                {
                    CheckClusterNotQScheduler(model.ClusterId, logger);
                    logger.LogDebug("""Endpoint: "DataStaging" Method: "ProvideCredentials" Parameters: "{@model}" """, LogSanitizer.Sanitize(model));
                    var fileTransferService = new FileTransferService(userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger);
                    var result = await fileTransferService.ProvideCredentialsAsync(model.ProjectId, model.ClusterId);
                    return Results.Ok(result);
                }).Produces<FileTransferMethodExt>()
                .ProducesValidationProblem()
                .ProducesProblem(StatusCodes.Status401Unauthorized)
                .RequestSizeLimit(98)
                .WithOpenApi(generatedOperation =>
                {
                    generatedOperation.Summary = "Provide credentials for data transfer.";
                    generatedOperation.Description = "Provide credentials for data transfer to support uploading files to cluster-project directory.";
                    return generatedOperation;
                });

        group.MapPost("DownloadPartsOfJobFilesFromCluster", async ([Validate] DownloadPartsOfJobFilesFromClusterModel model,
                [FromServices] ILogger<DataStagingEndpoint> logger, [FromServices] ISshCertificateAuthorityService sshCertificateAuthorityService,
                [FromServices] IHttpContextKeys httpContextKeys, [FromServices] IUserOrgService userOrgService, [FromServices] IExpirioService expirioService) =>
            {
                CheckJobNotQScheduler(model.SubmittedJobInfoId, logger);
                LoggingUtils.AddJobIdToLogThreadContext(model.SubmittedJobInfoId);
                logger.LogDebug("""Endpoint: "DataStaging" Method: "DownloadPartsOfJobFilesFromCluster" Parameters: "{@model}" """, LogSanitizer.Sanitize(model));

                var result = await new FileTransferService(userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger)
                    .DownloadPartsOfJobFilesFromClusterAsync(model.SubmittedJobInfoId, model.TaskFileOffsets, model.SessionCode);

                LoggingUtils.RemoveJobIdFromLogThreadContext();
                return Results.Ok(result);
            }).Produces<JobFileContentExt>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequestSizeLimit(480)
            .WithOpenApi(generatedOperation =>
            {
                generatedOperation.Summary = "Get specific part of FileType content.";
                generatedOperation.Description = "Get specific part of FileType content.<br>FileType: LogFile - 0, ProgressFile - 1, StandardErrorFile - 2, StandardOutputFile - 3.";
                return generatedOperation;
            })
            .WithMetadata(new LogBehaviorAttribute(LoggingBehavior.HeadersOnly));

        group.MapGet("ListChangedFilesForJob", async ([FromQuery(Name = "SessionCode")] string? sessionCode,
                [FromQuery(Name = "SubmittedJobInfoId")] long submittedJobInfoId,
                [FromServices] ILogger<DataStagingEndpoint> logger,
                [FromServices] IValidator<AuthorizedSubmittedJobIdModel> validator, [FromServices] ISshCertificateAuthorityService sshCertificateAuthorityService,
                [FromServices] IHttpContextKeys httpContextKeys, [FromServices] IUserOrgService userOrgService, [FromServices] IExpirioService expirioService) =>
            {
                CheckJobNotQScheduler(submittedJobInfoId, logger);
                LoggingUtils.AddJobIdToLogThreadContext(submittedJobInfoId);
                var model = new AuthorizedSubmittedJobIdModel(sessionCode, submittedJobInfoId);
                validator.ValidateAndThrow(model);

                logger.LogDebug("""Endpoint: "DataStaging" Method: "ListChangedFilesForJob" Parameters: "{@model}" """, model);
                var result = await new FileTransferService(userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger)
                    .ListChangedFilesForJobAsync(submittedJobInfoId, sessionCode);

                LoggingUtils.RemoveJobIdFromLogThreadContext();
                return Results.Ok(result);
            }).Produces<IEnumerable<FileInformationExt>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequestSizeLimit(98)
            .WithOpenApi(generatedOperation =>
            {
                generatedOperation.Summary = "Get all changed files during job execution.";
                generatedOperation.Description = "Get all changed files during job execution with modification timestamp.";
                return generatedOperation;
            });

        group.MapPost("DownloadFileFromCluster",
                async ([Validate] DownloadFileFromClusterModel model, [FromServices] ILogger<DataStagingEndpoint> logger, [FromServices] ISshCertificateAuthorityService sshCertificateAuthorityService,
                    [FromServices] IHttpContextKeys httpContextKeys, [FromServices] IUserOrgService userOrgService, [FromServices] IExpirioService expirioService) =>
                {
                    CheckJobNotQScheduler(model.SubmittedJobInfoId, logger);
                    LoggingUtils.AddJobIdToLogThreadContext(model.SubmittedJobInfoId);
                    logger.LogDebug("""Endpoint: "FileTransfer" Method: "DownloadFileFromCluster" Parameters: "{@model}" """, LogSanitizer.Sanitize(model));

                    var result = await new FileTransferService(userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger)
                        .DownloadFileFromClusterAsync(model.SubmittedJobInfoId, model.RelativeFilePath, model.SessionCode);

                    LoggingUtils.RemoveJobIdFromLogThreadContext();
                    return Results.Ok(result);
                }).Produces<string>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequestSizeLimit(378)
            .WithMetadata(new LogBehaviorAttribute(LoggingBehavior.HeadersOnly));

        group.MapPost("UploadFilesToProjectDir",
                () =>
                {
                    throw new NotAllowedException("FileUploadNotAllowed");
                })
            .Accepts<IFormFileCollection>("multipart/form-data")
            .Produces<ICollection<FileUploadResultExt>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .DisableAntiforgery()
            .WithMetadata(new LogBehaviorAttribute(LoggingBehavior.HeadersOnly));

        group.MapPost("UploadJobScriptsToProjectDir",
                () =>
                {
                    throw new NotAllowedException("FileUploadNotAllowed");
                })
            .Accepts<IFormFileCollection>("multipart/form-data")
            .Produces<ICollection<JobUploadResultExt>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .DisableAntiforgery()
            .WithMetadata(new LogBehaviorAttribute(LoggingBehavior.HeadersOnly));
    }

    static async Task<List<FileUploadResultExt>> doExtractFilesUploadResult(IFormFileCollection files, List<Task<dynamic>> tasks)
    {
        var result = new List<FileUploadResultExt>();
        for (var i = 0; i < tasks.Count; i++)
        {
            var item = new FileUploadResultExt() { FileName = files[i].FileName, Succeeded = false };
            if (await tasks[i] is Dictionary<string, dynamic> tr)
            {
                item.Succeeded = tr["Succeeded"];
                item.Path = tr["Path"];
            }
            result.Add(item);
        }
        return result;
    }

    static async Task<List<JobUploadResultExt>> doExtractJobsUploadResult(IFormFileCollection files, List<Task<dynamic>> tasks)
    {
        var result = new List<JobUploadResultExt>();
        for (var i = 0; i < tasks.Count; i++)
        {
            var item = new JobUploadResultExt() { FileName = files[i].FileName, Succeeded = false };
            if (await tasks[i] is Dictionary<string, dynamic> tr)
            {
                item.Succeeded = tr["Succeeded"];
                item.Path = tr["Path"];
                if (tr.TryGetValue("AttributesSet", out dynamic? val)) item.AttributesSet = val;
            }
            result.Add(item);
        }
        return result;
    }

    private static void CheckJobNotQScheduler(long submittedJobInfoId, ILogger logger)
    {
        using var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(logger);
        var isQScheduler = unitOfWork.SubmittedJobInfoRepository.GetJobsQuery()
            .Where(j => j.Id == submittedJobInfoId)
            .Select(j => j.Specification.Cluster.SchedulerType == SchedulerType.QScheduler)
            .FirstOrDefault();

        if (isQScheduler)
        {
            throw new NotAllowedException("DataStagingNotSupportedForQScheduler");
        }
    }

    private static void CheckClusterNotQScheduler(long clusterId, ILogger logger)
    {
        using var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(logger);
        var cluster = unitOfWork.ClusterRepository.GetById(clusterId);
        if (cluster != null && cluster.SchedulerType == SchedulerType.QScheduler)
        {
            throw new NotAllowedException("DataStagingNotSupportedForQScheduler");
        }
    }

    static void CheckValidatedUserForSessionCode(string sessionCode, long projectId, IUserOrgService userOrgService, ISshCertificateAuthorityService sshCertificateAuthorityService,
        IHttpContextKeys httpContextKeys, ILogger logger, AdaptorUserRoleType requiredUserRole, IExpirioService expirioService)
    {
        using var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(logger);
        UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, userOrgService, sshCertificateAuthorityService, httpContextKeys, logger, requiredUserRole, projectId, expirioService);
    }
}