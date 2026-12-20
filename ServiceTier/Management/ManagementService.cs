using System.IO;
using HEAppE.BusinessLogicTier.Factory;
using HEAppE.DataAccessTier.Factory.UnitOfWork;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.FileTransfer;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.JobReporting.Enums;
using HEAppE.BusinessLogicTier.Configuration;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.Exceptions.External;
using HEAppE.ExtModels.ClusterInformation.Converts;
using HEAppE.ExtModels.ClusterInformation.Models;
using HEAppE.ExtModels.FileTransfer.Converts;
using HEAppE.ExtModels.FileTransfer.Models;
using HEAppE.ExtModels.JobManagement.Converts;
using HEAppE.ExtModels.JobManagement.Models;
using HEAppE.ExtModels.Management.Converts;
using HEAppE.ExtModels.Management.Models;
using HEAppE.ServiceTier.UserAndLimitationManagement;
using HEAppE.Utils;
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using SshCaAPI;
using HEAppE.ExtModels.UserAndLimitationManagement.Converts;
using HEAppE.ExtModels.UserAndLimitationManagement.Models;
using HEAppE.Services.UserOrg;
using HEAppE.Services.Expirio;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Caching.Memory;

namespace HEAppE.ServiceTier.Management;

public class ManagementService : IManagementService
{
    #region Instances

    private readonly ILogger _logger;
    private readonly ISshCertificateAuthorityService _sshCertificateAuthorityService;
    private readonly IHttpContextKeys _httpContextKeys;
    private readonly IUserOrgService _userOrgService;
    private readonly IExpirioService _expirioService;

    #endregion

    #region Constructors    

    public ManagementService(IUserOrgService userOrgService, ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, IExpirioService expirioService, ILogger logger)
    {
        _userOrgService = userOrgService;
        _expirioService = expirioService;
        _sshCertificateAuthorityService = sshCertificateAuthorityService ?? throw new ArgumentNullException(nameof(sshCertificateAuthorityService));
        _httpContextKeys = httpContextKeys;
        _logger = logger;
    }

    #endregion

    #region IManagementService Methods

    public ExtendedCommandTemplateExt CreateCommandTemplateModel(string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelExecutableFile, string modelPreparationScript,
        long modelProjectId, long modelClusterNodeTypeId, string modelSessionCode)
    {
        _logger.LogInformation(
            $"CreateCommandTemplateModel: Name: {LogSanitizer.Sanitize(modelName)}, Description: {LogSanitizer.Sanitize(modelDescription)}, ExtendedAllocationCommand: {LogSanitizer.Sanitize(modelExtendedAllocationCommand)}, ExecutableFile: {LogSanitizer.Sanitize(modelExecutableFile)}, PreparationScript: {LogSanitizer.Sanitize(modelPreparationScript)}, ProjectId: {modelProjectId}, ClusterNodeTypeId: {modelClusterNodeTypeId}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode,
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, modelProjectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var commandTemplate = managementLogic.CreateCommandTemplate(modelName, modelDescription,
                modelExtendedAllocationCommand, modelExecutableFile, modelPreparationScript, modelProjectId,
                modelClusterNodeTypeId);
            return commandTemplate.ConvertIntToExtendedExt();
        }
    }

    public async Task<CommandTemplateExt> CreateCommandTemplateFromGeneric(long genericCommandTemplateId, string name,
        long projectId,
        string description, string extendedAllocationCommand, string executableFile, string preparationScript,
        string sessionCode)
    {
        _logger.LogInformation(
            $"CreateCommandTemplateFromGeneric: GenericCommandTemplateId: {genericCommandTemplateId}, Name: {LogSanitizer.Sanitize(name)}, ProjectId: {projectId}, Description: {LogSanitizer.Sanitize(description)}, ExtendedAllocationCommand: {LogSanitizer.Sanitize(extendedAllocationCommand)}, ExecutableFile: {LogSanitizer.Sanitize(executableFile)}, PreparationScript: {LogSanitizer.Sanitize(preparationScript)}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.Manager, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var commandTemplate = await managementLogic.CreateCommandTemplateFromGeneric(genericCommandTemplateId, name,
                projectId, description, extendedAllocationCommand, executableFile, preparationScript,
                adaptorUserId: loggedUser.Id);
            return commandTemplate.ConvertIntToExt();
        }
    }

    public ExtendedCommandTemplateExt ModifyCommandTemplateModel(long modelId, string modelName,
        string modelDescription,
        string modelExtendedAllocationCommand, string modelExecutableFile, string modelPreparationScript,
        long modelClusterNodeTypeId, bool modelIsEnabled, string modelSessionCode)
    {
        _logger.LogInformation(
            $"ModifyCommandTemplateModel: Id: {modelId}, Name: {LogSanitizer.Sanitize(modelName)}, Description: {LogSanitizer.Sanitize(modelDescription)}, ExtendedAllocationCommand: {LogSanitizer.Sanitize(modelExtendedAllocationCommand)}, ExecutableFile: {LogSanitizer.Sanitize(modelExecutableFile)}, PreparationScript: {LogSanitizer.Sanitize(modelPreparationScript)}, ClusterNodeTypeId: {modelClusterNodeTypeId}, IsEnabled: {modelIsEnabled}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var commandTemplate = unitOfWork.CommandTemplateRepository.GetById(modelId)
                                  ?? throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound");
            if (!commandTemplate.ProjectId.HasValue || commandTemplate.IsDeleted)
                throw new InputValidationException("NotPermitted");
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode,
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, commandTemplate.ProjectId.Value, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var updatedCommandTemplate = managementLogic.ModifyCommandTemplate(modelId, modelName, modelDescription,
                modelExtendedAllocationCommand, modelExecutableFile, modelPreparationScript, modelClusterNodeTypeId,
                modelIsEnabled);
            return updatedCommandTemplate.ConvertIntToExtendedExt();
        }
    }

    public async Task<CommandTemplateExt> ModifyCommandTemplateFromGeneric(long commandTemplateId, string name,
        long projectId,
        string description, string extendedAllocationCommand, string executableFile, string preparationScript,
        string sessionCode)
    {
        _logger.LogInformation(
            $"ModifyCommandTemplateFromGeneric: Id: {commandTemplateId}, Name: {LogSanitizer.Sanitize(name)}, ProjectId: {projectId}, Description: {LogSanitizer.Sanitize(description)}, ExtendedAllocationCommand: {LogSanitizer.Sanitize(extendedAllocationCommand)}, ExecutableFile: {LogSanitizer.Sanitize(executableFile)}, PreparationScript: {LogSanitizer.Sanitize(preparationScript)}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.Manager, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var commandTemplate = unitOfWork.CommandTemplateRepository.GetById(commandTemplateId) ??
                                  throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound");
            if (!commandTemplate.ProjectId.HasValue || commandTemplate.IsDeleted)
                throw new InputValidationException("NotPermitted");
            var updatedCommandTemplate = await managementLogic.ModifyCommandTemplateFromGeneric(commandTemplateId, name, projectId,
                description, extendedAllocationCommand, executableFile, preparationScript,
                adaptorUserId: loggedUser.Id);
            return updatedCommandTemplate.ConvertIntToExt();
        }
    }

    public void RemoveCommandTemplate(long commandTemplateId, string sessionCode)
    {
        _logger.LogInformation($"RemoveCommandTemplate: Id: {commandTemplateId}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var commandTemplate = unitOfWork.CommandTemplateRepository.GetById(commandTemplateId)
                                  ?? throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound", commandTemplateId);

            if (commandTemplate.ProjectId == null)
                throw new InputValidationException("CommandTemplateCannotBeRemoved");

            UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.Manager, commandTemplate.ProjectId.Value, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveCommandTemplate(commandTemplateId);
        }
    }

    public List<ProjectExt> ListProjects(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var projects = managementLogic.ListProjects();
            return projects.Select(p => p.ConvertIntToExt()).ToList();
        }
    }

    public ProjectExt GetProjectByAccountingString(string accountingString, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var project = managementLogic.GetProjectByAccountingString(accountingString);
            return project.ConvertIntToExt();
        }
    }

    public ProjectExt GetProjectById(long id, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var project = managementLogic.GetProjectById(id);
            return project.ConvertIntToExt();
        }
    }

    public ProjectExt CreateProject(string accountingString, UsageType usageType, string name, string description,
        DateTime startDate, DateTime endDate, bool useAccountingStringForScheduler, string piEmail, bool isOneToOneMapping,
        string sessionCode)
    {
        _logger.LogInformation(
            $"CreateProject: AccountingString: {LogSanitizer.Sanitize(accountingString)}, UsageType: {usageType}, Name: {LogSanitizer.Sanitize(name)}, Description: {LogSanitizer.Sanitize(description)}, StartDate: {startDate}, EndDate: {endDate}, UseAccountingStringForScheduler: {useAccountingStringForScheduler}, IsOneToOneMapping: {isOneToOneMapping}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var project = managementLogic.CreateProject(accountingString, usageType, name, description, startDate,
                endDate, useAccountingStringForScheduler, piEmail, isOneToOneMapping, loggedUser);
            
            // Also evict the session-code user cache (covers pure session-code auth and the combined
            // X-API-Key + SessionCode path used by the automated setup script).
            // The UserById_ cache is evicted inside ManagementLogic.CreateProject.
            if (!string.IsNullOrEmpty(sessionCode))
            {
                try
                {
                    var cache = LogicFactory.GetService<IMemoryCache>();
                    cache?.Remove($"SessionUser_{sessionCode}");
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Failed to evict SessionUser from cache.");
                }
            }
            
            return project.ConvertIntToExt();
        }
    }

    public ProjectExt ModifyProject(long id, UsageType usageType, string name, string description, DateTime startDate,
        DateTime endDate, bool? useAccountingStringForScheduler, bool isOneToOneMapping, string sessionCode)
    {
        _logger.LogInformation(
            $"ModifyProject: Id: {id}, UsageType: {usageType}, Name: {LogSanitizer.Sanitize(name)}, Description: {LogSanitizer.Sanitize(description)}, StartDate: {startDate}, EndDate: {endDate}, UseAccountingStringForScheduler: {useAccountingStringForScheduler}, IsOneToOneMapping: {isOneToOneMapping}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, id, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var project = managementLogic.ModifyProject(id, usageType, name, description, startDate, endDate,
                useAccountingStringForScheduler, isOneToOneMapping);
            return project.ConvertIntToExt();
        }
    }

    public void RemoveProject(long id, string sessionCode)
    {
        _logger.LogInformation($"RemoveProject: Id: {id}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                _logger,  AdaptorUserRoleType.ManagementAdmin, id, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveProject(id);
        }
    }

    public ClusterProjectExt GetProjectAssignmentToClusterById(long projectId, long clusterId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterProject = managementLogic.GetProjectAssignmentToClusterById(projectId, clusterId);
            return clusterProject.ConvertIntToExt();
        }
    }
    
    public ClusterProjectExt[] GetProjectAssignmentToClusters(long projectId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterProject = managementLogic.GetProjectAssignmentToClusters(projectId);
            return clusterProject.Select(x=>x.ConvertIntToExt()).ToArray();
        }
    }

    public ClusterProjectExt CreateProjectAssignmentToCluster(long projectId, long clusterId, string scratchStoragePath, string projectStoragePath, ClusterAuthenticationCredentialsAuthType preferredAuthType,
        string sessionCode)
    {
        _logger.LogInformation(
            $"CreateProjectAssignmentToCluster: ProjectId: {projectId}, ClusterId: {clusterId}, ScratchStoragePath: {scratchStoragePath?.Replace("\r", string.Empty).Replace("\n", string.Empty)}, ProjectStoragePath: {projectStoragePath?.Replace("\r", string.Empty).Replace("\n", string.Empty)}, PreferredAuthType: {preferredAuthType}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterProject = managementLogic.CreateProjectAssignmentToCluster(projectId, clusterId, scratchStoragePath, projectStoragePath, preferredAuthType);
            return clusterProject.ConvertIntToExt();
        }
    }

    public ClusterProjectExt ModifyProjectAssignmentToCluster(long projectId, long clusterId, string scratchStoragePath, string projectStoragePath, ClusterAuthenticationCredentialsAuthType preferredAuthType,
        string sessionCode)
    {
        _logger.LogInformation(
            $"ModifyProjectAssignmentToCluster: ProjectId: {projectId}, ClusterId: {clusterId}, ScratchStoragePath: {scratchStoragePath?.Replace("\r", string.Empty).Replace("\n", string.Empty)}, ProjectStoragePath: {projectStoragePath?.Replace("\r", string.Empty).Replace("\n", string.Empty)}, PreferredAuthType: {preferredAuthType}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterProject = managementLogic.ModifyProjectAssignmentToCluster(projectId, clusterId, scratchStoragePath, projectStoragePath, preferredAuthType);
            return clusterProject.ConvertIntToExt();
        }
    }

    public void RemoveProjectAssignmentToCluster(long projectId, long clusterId, string sessionCode)
    {
        _logger.LogInformation($"RemoveProjectAssignmentToCluster: ProjectId: {projectId}, ClusterId: {clusterId}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveProjectAssignmentToCluster(projectId, clusterId);
        }
    }

    public async Task<List<PublicKeyExt>> GetSecureShellKeys(long projectId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);
            AdaptorUser loggedUser = null;
            if (project.IsOneToOneMapping)
            {
                // In one-to-one mapping, the session code is used to identify the user
                _logger.LogInformation($"Selected project with Id: {projectId} is in one-to-one mapping mode. Using session code to identify user (needed role: Submitter).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.Submitter, projectId, _expirioService, true);
            }
            else
            {
                _logger.LogInformation($"Selected project with Id: {projectId} is not in one-to-one mapping mode. Using session code to identify user (needed role: ManagementAdmin).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            }
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            long? adaptorUserId = project.IsOneToOneMapping ? loggedUser.Id : (long?)null;
            return (await managementLogic.GetSecureShellKeys(projectId,
                adaptorUserId: adaptorUserId, isAdministrator: isAdministrator)).Select(x => x.ConvertIntToExt()).ToList();
        }
    }

    public async Task<List<PublicKeyExt>> ModifyClusterAuthenticationCredential(string oldUsername, string newUsername, string newPassword, long projectId,string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);
            AdaptorUser loggedUser = null;
            if (project.IsOneToOneMapping)
            {
                // In one-to-one mapping, the session code is used to identify the user
                _logger.LogInformation($"Selected project with Id: {projectId} is in one-to-one mapping mode. Using session code to identify user (needed role: Submitter).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.Submitter, projectId, _expirioService, true);
            }
            else
            {
                _logger.LogInformation($"Selected project with Id: {projectId} is not in one-to-one mapping mode. Using session code to identify user (needed role: ManagementAdmin).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            }
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return (await managementLogic.RenameClusterAuthenticationCredentials(oldUsername, newUsername, newPassword, projectId, project.IsOneToOneMapping ? loggedUser.Id : null, isAdministrator)).
                Select(x => x.ConvertIntToExt()).
                ToList();
            
        }
    }

    public async Task<List<PublicKeyExt>> CreateSecureShellKey(IEnumerable<(string, string)> credentials,
        long projectId,
        string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);
            AdaptorUser loggedUser = null;
            if (project.IsOneToOneMapping)
            {
                // In one-to-one mapping, the session code is used to identify the user
                _logger.LogInformation($"Selected project with Id: {projectId} is in one-to-one mapping mode. Using session code to identify user (needed role: Submitter).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.Submitter, projectId, _expirioService, true);
            }
            else
            {
                _logger.LogInformation($"Selected project with Id: {projectId} is not in one-to-one mapping mode. Using session code to identify user (needed role: ManagementAdmin).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            }
            
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return (await managementLogic.CreateSecureShellKey(credentials, projectId,
                project.IsOneToOneMapping ? loggedUser.Id : null)).Select(x => x.ConvertIntToExt()).ToList();
        }
    }

    public async Task<PublicKeyExt> RegenerateSecureShellKey(string username, string password, string publicKey,
        long projectId,
        string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);
            AdaptorUser loggedUser = null;
            if (project.IsOneToOneMapping)
            {
                // In one-to-one mapping, the session code is used to identify the user
                _logger.LogInformation($"Selected project with Id: {projectId} is in one-to-one mapping mode. Using session code to identify user (needed role: Submitter).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.Submitter, projectId, _expirioService, true);
            }
            else
            {
                _logger.LogInformation($"Selected project with Id: {projectId} is not in one-to-one mapping mode. Using session code to identify user (needed role: ManagementAdmin).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            }
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            long? ownerUserId = project.IsOneToOneMapping ? loggedUser.Id : null;
            return (await managementLogic.RegenerateSecureShellKey(username, password, projectId, isAdministrator, ownerUserId)).ConvertIntToExt();
        }
    }

    public async Task RemoveSecureShellKey(string username, string publicKey, long projectId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);
            AdaptorUser loggedUser = null;
            if (project.IsOneToOneMapping)
            {
                // In one-to-one mapping, the session code is used to identify the user
                _logger.LogInformation($"Selected project with Id: {projectId} is in one-to-one mapping mode. Using session code to identify user (needed role: Submitter).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.Submitter, projectId, _expirioService, true);
            }
            else
            {
                _logger.LogInformation($"Selected project with Id: {projectId} is not in one-to-one mapping mode. Using session code to identify user (needed role: ManagementAdmin).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            }
            
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            long? ownerUserId = project.IsOneToOneMapping ? loggedUser.Id : null;
            await managementLogic.RemoveSecureShellKey(username, projectId, isAdministrator, ownerUserId);
        }
    }
    
    public async Task<CredentialResponseExt> CreateCredential(long projectId, string sessionCode, string? username, ClusterAuthenticationCredentialsAuthType? authType, 
                                                                   bool? generateNewKey, string? privateKey, string? password, string? passphrase, long? adaptorUserId = null)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);

            // Determine user roles
            var authLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var loggedUser = UserAndLimitationManagementService.AuthenticateUser(sessionCode, authLogic, _httpContextKeys);
            
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            bool isManager = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Manager, projectId, true);
            bool isSubmitter = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Submitter, projectId, true);

            if (adaptorUserId.HasValue)
            {
                if (!isAdministrator && !isManager)
                {
                    _logger.LogError($"User with ID {loggedUser.Id} is not an administrator or manager, managing credentials for user {adaptorUserId} is not allowed.");
                    throw new UnauthorizedAccessException("Only administrators and managers can manage credentials of other users.");
                }
            }
            else
            {
                if (!isAdministrator && !isManager && !isSubmitter)
                {
                    throw new UnauthorizedAccessException("Unauthorized");
                }
                EnsureCanManageSharedCredentials(project, loggedUser, isAdministrator);
                adaptorUserId = project.IsOneToOneMapping ? loggedUser.Id : (long?)null;
            }

            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return (await managementLogic.CreateCredential(username, password, authType, generateNewKey, privateKey, passphrase, 
                                                           projectId, adaptorUserId)).ConvertIntToExt();
        }
    }

    /// <summary>
    ///     In a project with shared cluster accounts the credentials belong to every user of the project.
    ///     Changing them is therefore reserved to an administrator or a ManagementAdmin of the project,
    ///     the same as for the secure shell key management methods.
    /// </summary>
    private static void EnsureCanManageSharedCredentials(Project project, AdaptorUser loggedUser, bool isAdministrator)
    {
        if (project.IsOneToOneMapping || isAdministrator) return;
        if (!UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.ManagementAdmin, project.Id, true))
            throw new InsufficientRoleException("MissingRoleForProject", AdaptorUserRoleType.ManagementAdmin.ToString(), project.Id);
    }

    public async Task<List<CredentialResponseExt>> GetCredentials(long projectId, string sessionCode, long? adaptorUserId = null)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);

            // Determine user roles
            var authLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var loggedUser = UserAndLimitationManagementService.AuthenticateUser(sessionCode, authLogic, _httpContextKeys);
            
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            bool isManager = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Manager, projectId, true);
            bool isSubmitter = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Submitter, projectId, true);

            if (adaptorUserId.HasValue)
            {
                if (!isAdministrator && !isManager)
                {
                    _logger.LogError($"User with ID {loggedUser.Id} is not an administrator or manager, searching for credentials of user {adaptorUserId} is not allowed.");
                    throw new UnauthorizedAccessException("Only administrators and managers can search for credentials of other users.");
                }
            }
            else
            {
                if (isAdministrator)
                {
                    adaptorUserId = null; // show all
                }
                else if (isManager)
                {
                    adaptorUserId = project.IsOneToOneMapping ? loggedUser.Id : (long?)null;
                }
                else if (isSubmitter)
                {
                    adaptorUserId = project.IsOneToOneMapping ? loggedUser.Id : (long?)null;
                }
                else
                {
                    throw new UnauthorizedAccessException("Unauthorized");
                }
            }
            
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return (await managementLogic.GetCredentials(projectId, adaptorUserId, isAdministrator)).Select(x => x.ConvertIntToExt()).ToList();
        }
    }

    public async Task<CredentialResponseExt> GetOrCreatePersonalCredential(long projectId, string? sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);

            var authLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var loggedUser = UserAndLimitationManagementService.AuthenticateUser(sessionCode, authLogic, _httpContextKeys);

            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            bool isManager = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Manager, projectId, true);
            bool isSubmitter = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Submitter, projectId, true);

            if (!isAdministrator && !isManager && !isSubmitter)
            {
                _logger.LogError($"User with ID {loggedUser.Id} does not have access to project {projectId}.");
                throw new UnauthorizedAccessException($"User '{loggedUser.Username}' does not have access to project {projectId}.");
            }

            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(
                unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var result = await managementLogic.CreateCredential(
                username: null,
                password: null,
                authType: null,
                generateNewKey: true,
                privateKey: null,
                passphrase: null,
                projectId: projectId,
                adaptorUserId: loggedUser.Id);

            return result.ConvertIntToExt();
        }
    }

    //public async Task<List<CredentialResponseExt>> ModifyCredential(long projectId, string sessionCode, string username, ClusterAuthenticationCredentialsAuthType authType, 
     //                                                         bool? generateNewKey, string? privateKey, string? password, string? passphrase)
    public async Task<List<CredentialResponseExt>> ModifyCredential(string oldUsername, string newUsername, string newPassword, long projectId, string sessionCode, long? adaptorUserId = null)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);

            // Determine user roles
            var authLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var loggedUser = UserAndLimitationManagementService.AuthenticateUser(sessionCode, authLogic, _httpContextKeys);
            
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            bool isManager = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Manager, projectId, true);
            bool isSubmitter = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Submitter, projectId, true);

            if (adaptorUserId.HasValue)
            {
                if (!isAdministrator && !isManager)
                {
                    _logger.LogError($"User with ID {loggedUser.Id} is not an administrator or manager, managing credentials for user {adaptorUserId} is not allowed.");
                    throw new UnauthorizedAccessException("Only administrators and managers can manage credentials of other users.");
                }
            }
            else
            {
                if (!isAdministrator && !isManager && !isSubmitter)
                {
                    throw new UnauthorizedAccessException("Unauthorized");
                }
                EnsureCanManageSharedCredentials(project, loggedUser, isAdministrator);
                adaptorUserId = project.IsOneToOneMapping ? loggedUser.Id : (long?)null;
            }
            
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return (await managementLogic.ModifyCredential(oldUsername, newUsername, newPassword, projectId, adaptorUserId, isAdministrator))
                                            .Select(x => x.ConvertIntToExt()).ToList();
        }
    }

    public async Task RemoveCredential(long projectId, string sessionCode, string username, long? adaptorUserId = null)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);

            // Determine user roles
            var authLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var loggedUser = UserAndLimitationManagementService.AuthenticateUser(sessionCode, authLogic, _httpContextKeys);
            
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            bool isManager = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Manager, projectId, true);
            bool isSubmitter = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Submitter, projectId, true);

            if (adaptorUserId.HasValue)
            {
                if (!isAdministrator && !isManager)
                {
                    _logger.LogError($"User with ID {loggedUser.Id} is not an administrator or manager, managing credentials for user {adaptorUserId} is not allowed.");
                    throw new UnauthorizedAccessException("Only administrators and managers can manage credentials of other users.");
                }
            }
            else
            {
                if (!isAdministrator && !isManager && !isSubmitter)
                {
                    throw new UnauthorizedAccessException("Unauthorized");
                }
                EnsureCanManageSharedCredentials(project, loggedUser, isAdministrator);
                adaptorUserId = project.IsOneToOneMapping ? loggedUser.Id : (long?)null;
            }
            
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            await managementLogic.RemoveCredential(username, projectId, adaptorUserId, isAdministrator);
        }
    }

    public async Task<List<ClusterInitReportExt>> InitializeClusterScriptDirectory(long projectId,
        bool overwriteExistingProjectRootDirectory, string sessionCode, string username)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);
            AdaptorUser loggedUser = null;
            if (project.IsOneToOneMapping)
            {
                // In one-to-one mapping, the session code is used to identify the user
                _logger.LogInformation($"Selected project with Id: {projectId} is in one-to-one mapping mode. Using session code to identify user (needed role: Submitter).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.Submitter, projectId, _expirioService, true);
            }
            else
            {
                _logger.LogInformation($"Selected project with Id: {projectId} is not in one-to-one mapping mode. Using session code to identify user (needed role: ManagementAdmin).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            }
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return (await managementLogic.InitializeClusterScriptDirectory(projectId, overwriteExistingProjectRootDirectory,
                adaptorUserId: loggedUser.Id, username: username, isAdministrator:isAdministrator)).Select(x => x.ConvertIntToExt()).ToList();
        }
    }

    public async Task<List<ClusterAccessReportExt>> TestClusterAccessForAccount(long projectId, string sessionCode,
        string username)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);
            AdaptorUser loggedUser = null;
            if (project.IsOneToOneMapping)
            {
                // In one-to-one mapping, the session code is used to identify the user
                _logger.LogInformation($"Selected project with Id: {projectId} is in one-to-one mapping mode. Using session code to identify user (needed role: Submitter).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.Submitter, projectId, _expirioService, true);
            }
            else
            {
                _logger.LogInformation($"Selected project with Id: {projectId} is not in one-to-one mapping mode. Using session code to identify user (needed role: ManagementAdmin).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            }
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return (await managementLogic.TestClusterAccessForAccount(projectId, username, loggedUser.Id, isAdministrator))
                .Select(x => x.ConvertIntToExt())
                .ToList();
        }
    }
    
    public async Task<List<ClusterAccountStatusExt>> ClusterAccountStatus(long projectId, string sessionCode,
        string username)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project == null)
                throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);
            List<Project> projects = new();
            AdaptorUser loggedUser = null;
            if (project.IsOneToOneMapping)
            {
                // In one-to-one mapping, the session code is used to identify the user
                _logger.LogInformation($"Selected project with Id: {projectId} is in one-to-one mapping mode. Using session code to identify user (needed role: Submitter).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.Submitter, projectId, _expirioService, true);
                (_, var submitterProjects) = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.Submitter, _expirioService, true);
                projects.AddRange(submitterProjects);
            }
            else
            {
                _logger.LogInformation($"Selected project with Id: {projectId} is not in one-to-one mapping mode. Using session code to identify user (needed role: ManagementAdmin).");
                loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
                (_, var managementAdminProjects) = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
                projects.AddRange(managementAdminProjects);
            }
            //get all user projects for conversion
            bool isAdministrator = RoleAssignmentConfiguration.IsAdministratorForProject(loggedUser, projectId);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            long? adaptorUserId = project.IsOneToOneMapping ? loggedUser.Id : (long?)null;
            return (await managementLogic.ClusterAccountStatus(projectId, username, adaptorUserId, isAdministrator))
                .Select(x => x.ConvertIntToExt(projects, true))
                .ToList();
        }
    }

    public ExtendedCommandTemplateParameterExt GetCommandTemplateParameterById(long id, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var parameter = unitOfWork.CommandTemplateParameterRepository.GetByIdWithCommandTemplate(id)
                            ?? throw new RequestedObjectDoesNotExistException("CommandTemplateParameterNotFound", id);

            if (!parameter.CommandTemplate.ProjectId.HasValue)
            {
                _logger.LogWarning($"Method: GetCommandTemplateParameterById: Command Template Parameter with Id: {id} for Command Template with Id: {parameter.CommandTemplateId} has no reference to Project.");
                throw new RequestedObjectDoesNotExistException("CommandTemplateParameterHasNoProjectAssigned", id, parameter.CommandTemplateId);
            }

            // The role has to be held in the project that owns the command template
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, parameter.CommandTemplate.ProjectId.Value, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var commandTemplateParameter = managementLogic.GetCommandTemplateParameterById(id);
            return commandTemplateParameter.ConvertIntToExtendedExt();
        }
    }

    public ExtendedCommandTemplateParameterExt CreateCommandTemplateParameter(string modelIdentifier,
        string modelQuery,
        string modelDescription, long modelCommandTemplateId, string modelSessionCode, bool isVisible = true)
    {
        _logger.LogInformation(
            $"CreateCommandTemplateParameter: Identifier: {LogSanitizer.Sanitize(modelIdentifier)}, Query: {LogSanitizer.Sanitize(modelQuery)}, Description: {LogSanitizer.Sanitize(modelDescription)}, CommandTemplateId: {modelCommandTemplateId}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var commandTemplate = unitOfWork.CommandTemplateRepository.GetById(modelCommandTemplateId)
                                  ?? throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound", modelCommandTemplateId);

            //command template has no project assigned
            if (!commandTemplate.ProjectId.HasValue)
            {
                _logger.LogWarning($"Method: CreateCommandTemplateParameter: Command Template with Id: {modelCommandTemplateId} has no reference to Project.");
                throw new RequestedObjectDoesNotExistException("CommandTemplateHasNoProjectAssigned", modelCommandTemplateId);
            }

            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode, 
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, commandTemplate.ProjectId.Value, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var commandTemplateParameter = managementLogic.CreateCommandTemplateParameter(modelIdentifier, modelQuery,
                modelDescription, modelCommandTemplateId, isVisible);
            return commandTemplateParameter.ConvertIntToExtendedExt();
        }
    }

    public ExtendedCommandTemplateParameterExt ModifyCommandTemplateParameter(long id, string modelIdentifier,
        string modelQuery,
        string modelDescription, string modelSessionCode)
    {
        _logger.LogInformation($"ModifyCommandTemplateParameter: Id: {id}, Identifier: {LogSanitizer.Sanitize(modelIdentifier)}, Query: {LogSanitizer.Sanitize(modelQuery)}, Description: {LogSanitizer.Sanitize(modelDescription)}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var commandTemplateParameter = unitOfWork.CommandTemplateParameterRepository.GetByIdWithCommandTemplate(id)
                                           ?? throw new RequestedObjectDoesNotExistException(
                                               "CommandTemplateParameterNotFound", id);

            //command template has no project assigned
            if (!commandTemplateParameter.CommandTemplate.ProjectId.HasValue)
            {
                _logger.LogWarning($"Method: ModifyCommandTemplateParameter: Command Template Parameter with Id: {id} for Command Template with Id: {commandTemplateParameter.CommandTemplateId} has no reference to Project.");
                throw new RequestedObjectDoesNotExistException("CommandTemplateParameterHasNoProjectAssigned", id, commandTemplateParameter.CommandTemplateId);
            }

            if (commandTemplateParameter.CommandTemplate.IsDeleted) throw new InputValidationException("NotPermitted");
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode,
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, commandTemplateParameter.CommandTemplate.ProjectId.Value, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var updatedCommandTemplateParameter =
                managementLogic.ModifyCommandTemplateParameter(id, modelIdentifier, modelQuery, modelDescription);
            return updatedCommandTemplateParameter.ConvertIntToExtendedExt();
        }
    }

    public string RemoveCommandTemplateParameter(long id, string modelSessionCode)
    {
        _logger.LogInformation($"RemoveCommandTemplateParameter: Id: {id}");
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var commandTemplateParameter = unitOfWork.CommandTemplateParameterRepository.GetByIdWithCommandTemplate(id)
                                           ?? throw new RequestedObjectDoesNotExistException(
                                               "CommandTemplateParameterNotFound", id);

            if (!commandTemplateParameter.CommandTemplate.ProjectId.HasValue)
                throw new InputValidationException("CommandTemplateParameterCannotBeRemoved", id);

            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode,
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, commandTemplateParameter.CommandTemplate.ProjectId.Value, _expirioService,
                true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveCommandTemplateParameter(id);
            return $"CommandTemplateParameter with Id: '{id}' was removed";
        }
    }

    public List<ExtendedCommandTemplateExt> ListCommandTemplates(long projectId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return managementLogic.ListCommandTemplates(projectId).Select(x => x.ConvertIntToExtendedExt()).ToList();
        }
    }

    public ExtendedCommandTemplateExt ListCommandTemplate(long commandTemplateId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var commandTemplate = unitOfWork.CommandTemplateRepository.GetById(commandTemplateId)
                                  ?? throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound", commandTemplateId);
            if (commandTemplate.IsDeleted) throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound", commandTemplateId);
            if (!commandTemplate.ProjectId.HasValue)
            {
                (var loggedUser, _) =
                    UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                        _logger, AdaptorUserRoleType.Manager, _expirioService, true);
                return commandTemplate.ConvertIntToExtendedExt();
            }
            else
            {
                var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode,
                    unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, commandTemplate.ProjectId.Value, _expirioService, true);
                return commandTemplate.ConvertIntToExtendedExt();
            }
        }
    }

    public SubProjectExt ListSubProject(long subProjectId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var subProject = unitOfWork.SubProjectRepository.GetById(subProjectId)
                             ?? throw new RequestedObjectDoesNotExistException("SubProjectNotFound");
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, subProject.ProjectId, _expirioService, true);
            return subProject.ConvertIntToExt();
        }
    }

    public List<SubProjectExt> ListSubProjects(long projectId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var project = unitOfWork.ProjectRepository.GetByIdWithSubProjects(projectId)
                          ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, projectId, _expirioService, true);
            var subProjects = project.SubProjects.ToList();
            return subProjects.Select(x => x.ConvertIntToExt()).ToList();
        }
    }

    public SubProjectExt CreateSubProject(long modelProjectId, string modelIdentifier, string modelDescription,
        DateTime modelStartDate, DateTime? modelEndDate, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode,
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, modelProjectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var subProject = managementLogic.CreateSubProject(modelProjectId, modelIdentifier, modelDescription,
                modelStartDate, modelEndDate);
            return subProject.ConvertIntToExt();
        }
    }

    public SubProjectExt ModifySubProject(long modelId, string modelIdentifier, string modelDescription,
        DateTime modelStartDate,
        DateTime? modelEndDate, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var subProject = unitOfWork.SubProjectRepository.GetById(modelId)
                             ?? throw new RequestedObjectDoesNotExistException("SubProjectNotFound");
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode,
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, subProject.ProjectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var updatedSubProject = managementLogic.ModifySubProject(modelId, modelIdentifier, modelDescription,
                modelStartDate, modelEndDate);
            return updatedSubProject.ConvertIntToExt();
        }
    }

    public void RemoveSubProject(long modelId, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var subProject = unitOfWork.SubProjectRepository.GetById(modelId)
                             ?? throw new RequestedObjectDoesNotExistException("SubProjectNotFound");
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode,
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, subProject.ProjectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveSubProject(modelId);
        }
    }

    public void ComputeAccounting(DateTime modelStartTime, DateTime modelEndTime, long projectId,
        string modelSessionCode)
    {
        Task.Run(() => ComputeAccountingTask(modelStartTime, modelEndTime, projectId, modelSessionCode))
            .ContinueWith(t =>
            {
                if (t.IsFaulted)
                    _logger.LogError(
                        $"Error while computing accounting for project {projectId} with session code {LogSanitizer.Sanitize(modelSessionCode)}: {LogSanitizer.Sanitize(t.Exception)}");
            });
    }

    private void ComputeAccountingTask(DateTime modelStartTime, DateTime modelEndTime, long projectId,
        string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var user = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            _logger.LogInformation(
                $"User {user.Username} is computing accounting for project {projectId} from {modelStartTime} to {modelEndTime}");
            managementLogic.ComputeAccounting(modelStartTime, modelEndTime, projectId);
        }
    }

    public List<AccountingStateExt> ListAccountingStates(long projectId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var user = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return managementLogic.ListAccountingStates(projectId).Select(x => x.ConvertIntToExt()).ToList();
        }
    }

    public ExtendedClusterExt GetClusterById(long clusterId, string sessionCode, ClusterDetailLevelExt detailLevel = ClusterDetailLevelExt.Full)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, var projects) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var cluster = managementLogic.GetClusterById(clusterId, detailLevel.ConvertExtToInt());
            var ext = cluster.ConvertIntToExtendedExt(projects, false, detailLevel);
            ext.UseCallback = HEAppE.HpcConnectionFramework.Configuration.ClusterRuntimeConfiguration.For(cluster.CustomConfiguration).EnableCallback;
            return ext;
        }
    }
    
    public List<ExtendedClusterExt> GetClusters(string sessionCode, ClusterDetailLevelExt detailLevel = ClusterDetailLevelExt.Full)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, var projects) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var clusterLogic = LogicFactory.GetLogicFactory().CreateClusterInformationLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusters = clusterLogic.ListAvailableClusters(detailLevel.ConvertExtToInt())
                .Select(s =>
                {
                    var ext = s.ConvertIntToExtendedExt(projects, false, detailLevel);
                    ext.UseCallback = HEAppE.HpcConnectionFramework.Configuration.ClusterRuntimeConfiguration.For(s.CustomConfiguration).EnableCallback;
                    return ext;
                })
                .ToList();
            return clusters;
        }
    }

    private static Dictionary<string, string> SanitizeCustomConfiguration(Dictionary<string, string>? customConfiguration)
    {
        var config = customConfiguration != null
            ? new Dictionary<string, string>(customConfiguration, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "EnableCallback", HEAppE.HpcConnectionFramework.Configuration.HPCConnectionFrameworkConfiguration.ScriptsSettings.EnableCallback ? "true" : "false" },
            { "EnableGracefulTimeout", HEAppE.HpcConnectionFramework.Configuration.HPCConnectionFrameworkConfiguration.ScriptsSettings.EnableGracefulTimeout ? "true" : "false" },
            { "GracefulTimeoutSeconds", HEAppE.HpcConnectionFramework.Configuration.HPCConnectionFrameworkConfiguration.ScriptsSettings.GracefulTimeoutSeconds.ToString() },
            { "SyncScriptsViaSftp", HEAppE.HpcConnectionFramework.Configuration.HPCConnectionFrameworkConfiguration.ScriptsSettings.SyncScriptsViaSftp ? "true" : "false" }
        };

        if (!string.IsNullOrEmpty(HEAppE.HpcConnectionFramework.Configuration.HPCConnectionFrameworkConfiguration.ScriptsSettings.CallbackUrl))
        {
            defaults["CallbackUrl"] = HEAppE.HpcConnectionFramework.Configuration.HPCConnectionFrameworkConfiguration.ScriptsSettings.CallbackUrl;
        }

        foreach (var (key, defaultValue) in defaults)
        {
            if (!config.TryGetValue(key, out var val) || string.IsNullOrWhiteSpace(val))
            {
                config[key] = defaultValue;
            }
        }

        return config;
    }

    public async Task<ExtendedClusterExt> CreateCluster(string name, string description, string masterNodeName, SchedulerType schedulerType,
        ClusterConnectionProtocol clusterConnectionProtocol,
        string timeZone, int? port, bool updateJobStateByServiceAccount, string domainName, long? proxyConnectionId,
        Dictionary<string, string>? customConfiguration, Dictionary<string, bool>? customConfigurationVaultToggles, string sessionCode)
    {
        customConfiguration = SanitizeCustomConfiguration(customConfiguration);
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, var projects) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var cluster = await managementLogic.CreateCluster(name, description, masterNodeName, schedulerType,
                clusterConnectionProtocol,
                timeZone, port, updateJobStateByServiceAccount, domainName, proxyConnectionId, customConfiguration, customConfigurationVaultToggles);
            var ext = cluster.ConvertIntToExtendedExt(projects, false);
            ext.UseCallback = HEAppE.HpcConnectionFramework.Configuration.ClusterRuntimeConfiguration.For(cluster.CustomConfiguration).EnableCallback;
            return ext;
        }
    }

    public async Task<ExtendedClusterExt> ModifyCluster(long id, string name, string description, string masterNodeName,
        SchedulerType schedulerType, ClusterConnectionProtocol clusterConnectionProtocol,
        string timeZone, int? port, bool updateJobStateByServiceAccount, string domainName, long? proxyConnectionId,
        Dictionary<string, string>? customConfiguration, Dictionary<string, bool>? customConfigurationVaultToggles, string sessionCode)
    {
        customConfiguration = SanitizeCustomConfiguration(customConfiguration);
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, var projects) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var cluster = await managementLogic.ModifyCluster(id, name, description, masterNodeName, schedulerType,
                clusterConnectionProtocol,
                timeZone, port, updateJobStateByServiceAccount, domainName, proxyConnectionId, customConfiguration, customConfigurationVaultToggles);
            var ext = cluster.ConvertIntToExtendedExt(projects, false);
            ext.UseCallback = HEAppE.HpcConnectionFramework.Configuration.ClusterRuntimeConfiguration.For(cluster.CustomConfiguration).EnableCallback;
            return ext;
        }
    }

    public void RemoveCluster(long id, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveCluster(id);
        }
    }

    public List<ClusterNodeTypeExt> ListClusterNodeTypes(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, var projects) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeTypes = managementLogic.ListClusterNodeTypes();
            return clusterNodeTypes.Select(n => n.ConvertIntToExt()).ToList();
        }
    }

    public ClusterNodeTypeExt GetClusterNodeTypeById(long clusterId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, var projects) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeType = managementLogic.GetClusterNodeTypeById(clusterId);
            return clusterNodeType.ConvertIntToExt(projects, false);
        }
    }

    public ClusterNodeTypeExt CreateClusterNodeType(string name, string description, int? numberOfNodes,
        int coresPerNode, string queue, string qualityOfService, int? maxWalltime,
        string clusterAllocationName, long? clusterId, long? fileTransferMethodId, long? clusterNodeTypeAggregationId,
        string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, var projects) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeType = managementLogic.CreateClusterNodeType(name, description, numberOfNodes, coresPerNode,
                queue, qualityOfService, maxWalltime,
                clusterAllocationName, clusterId, fileTransferMethodId, clusterNodeTypeAggregationId);
            return clusterNodeType.ConvertIntToExt(projects, false);
        }
    }

    public ClusterNodeTypeExt ModifyClusterNodeType(long id, string name, string description, int? numberOfNodes,
        int coresPerNode, string queue, string qualityOfService,
        int? maxWalltime, string clusterAllocationName, long? clusterId, long? fileTransferMethodId,
        long? clusterNodeTypeAggregationId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, var projects) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeType = managementLogic.ModifyClusterNodeType(id, name, description, numberOfNodes,
                coresPerNode, queue, qualityOfService, maxWalltime,
                clusterAllocationName, clusterId, fileTransferMethodId, clusterNodeTypeAggregationId);
            return clusterNodeType.ConvertIntToExt(projects, false);
        }
    }

    public void RemoveClusterNodeType(long id, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveClusterNodeType(id);
        }
    }

    public ClusterProxyConnectionExt GetClusterProxyConnectionById(long clusterProxyConnectionId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterProxyConnection = managementLogic.GetClusterProxyConnectionById(clusterProxyConnectionId);
            return clusterProxyConnection.ConvertIntToExt();
        }
    }

    public List<ClusterProxyConnectionExt> GetClusterProxyConnections(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterProxyConnection = managementLogic.GetClusterProxyConnections();
            return clusterProxyConnection
                .Select(x=> x.ConvertIntToExt())
                .ToList();
        }
    }

    public ClusterProxyConnectionExt CreateClusterProxyConnection(string host, int port, string username,
        string password, ProxyType type, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterProxyConnection =
                managementLogic.CreateClusterProxyConnection(host, port, username, password, type);
            return clusterProxyConnection.ConvertIntToExt();
        }
    }

    public ClusterProxyConnectionExt ModifyClusterProxyConnection(long id, string host, int port, string username,
        string password, ProxyType type, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterProxyConnection =
                managementLogic.ModifyClusterProxyConnection(id, host, port, username, password, type);
            return clusterProxyConnection.ConvertIntToExt();
        }
    }

    public void RemoveClusterProxyConnection(long id, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveClusterProxyConnection(id);
        }
    }

    public List<FileTransferMethodNoCredentialsExt> ListFileTransferMethods(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var fileTransferMethods = managementLogic.ListFileTransferMethods();
            return fileTransferMethods.Select(f => f.ConvertIntToNoCredentialsExt()).ToList();
        }
    }

    public FileTransferMethodNoCredentialsExt GetFileTransferMethodById(long fileTransferMethodId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var fileTransferMethod = managementLogic.GetFileTransferMethodById(fileTransferMethodId);
            return fileTransferMethod.ConvertIntToNoCredentialsExt();
        }
    }

    public FileTransferMethodNoCredentialsExt CreateFileTransferMethod(string serverHostname, FileTransferProtocol protocol,
        long clusterId, int? port, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var fileTransferMethod =
                managementLogic.CreateFileTransferMethod(serverHostname, protocol, clusterId, port);
            return fileTransferMethod.ConvertIntToNoCredentialsExt();
        }
    }

    public FileTransferMethodNoCredentialsExt ModifyFileTransferMethod(long id, string serverHostname, FileTransferProtocol protocol,
        long clusterId, int? port, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var fileTransferMethod =
                managementLogic.ModifyFileTransferMethod(id, serverHostname, protocol, clusterId, port);
            return fileTransferMethod.ConvertIntToNoCredentialsExt();
        }
    }

    public void RemoveFileTransferMethod(long id, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveFileTransferMethod(id);
        }
    }

    public ClusterNodeTypeAggregationExt GetClusterNodeTypeAggregationById(long id, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, 
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeTypeAggregation = managementLogic.GetClusterNodeTypeAggregationById(id);
            return clusterNodeTypeAggregation.ConvertIntToExt();
        }
    }

    public List<ClusterNodeTypeAggregationExt> GetClusterNodeTypeAggregations(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeTypeAggregation = managementLogic.GetClusterNodeTypeAggregations();
            return clusterNodeTypeAggregation.Select(cna => cna.ConvertIntToExt()).ToList();
        }
    }

    public ClusterNodeTypeAggregationExt CreateClusterNodeTypeAggregation(string name, string description,
        string allocationType, DateTime validityFrom,
        DateTime? validityTo, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeTypeAggregation = managementLogic.CreateClusterNodeTypeAggregation(name, description,
                allocationType, validityFrom,
                validityTo);
            return clusterNodeTypeAggregation.ConvertIntToExt();
        }
    }

    public ClusterNodeTypeAggregationExt ModifyClusterNodeTypeAggregation(long id, string name, string description,
        string allocationType, DateTime validityFrom,
        DateTime? validityTo, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeTypeAggregation = managementLogic.ModifyClusterNodeTypeAggregation(id, name, description,
                allocationType, validityFrom,
                validityTo);
            return clusterNodeTypeAggregation.ConvertIntToExt();
        }
    }

    public void RemoveClusterNodeTypeAggregation(long id, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveClusterNodeTypeAggregation(id);
        }
    }

    public List<ClusterNodeTypeAggregationAccountingExt> ListClusterNodeTypeAggregationAccountings(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeTypeAggregationAccountings =
                managementLogic.ListClusterNodeTypeAggregationAccountings();
            return clusterNodeTypeAggregationAccountings.Select(a => a.ConvertIntToExt()).ToList();
        }
    }

    public ClusterNodeTypeAggregationAccountingExt GetClusterNodeTypeAggregationAccountingById(
        long clusterNodeTypeAggregationId, long accountingId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeTypeAggregationAccounting =
                managementLogic.GetClusterNodeTypeAggregationAccountingById(clusterNodeTypeAggregationId, accountingId);
            return clusterNodeTypeAggregationAccounting.ConvertIntToExt();
        }
    }

    public ClusterNodeTypeAggregationAccountingExt CreateClusterNodeTypeAggregationAccounting(
        long clusterNodeTypeAggregationId, long accountingId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var clusterNodeTypeAggregationAccounting =
                managementLogic.CreateClusterNodeTypeAggregationAccounting(clusterNodeTypeAggregationId, accountingId);
            return clusterNodeTypeAggregationAccounting.ConvertIntToExt();
        }
    }

    public void RemoveClusterNodeTypeAggregationAccounting(long clusterNodeTypeAggregationId, long accountingId,
        string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveClusterNodeTypeAggregationAccounting(clusterNodeTypeAggregationId, accountingId);
        }
    }

    public List<AccountingExt> ListAccountings(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var accountings = managementLogic.ListAccountings();
            return accountings.Select(a => a.ConvertIntToExt()).ToList();
        }
    }

    public AccountingExt GetAccountingById(long id, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var accounting = managementLogic.GetAccountingById(id);
            return accounting.ConvertIntToExt();
        }
    }

    public AccountingExt CreateAccounting(string formula, DateTime validityFrom, DateTime? validityTo,
        string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var accounting = managementLogic.CreateAccounting(formula, validityFrom, validityTo);
            return accounting.ConvertIntToExt();
        }
    }

    public AccountingExt ModifyAccounting(long id, string formula, DateTime validityFrom, DateTime? validityTo,
        string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger,  AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var accounting = managementLogic.ModifyAccounting(id, formula, validityFrom, validityTo);
            return accounting.ConvertIntToExt();
        }
    }

    public void RemoveAccounting(long id, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveAccounting(id);
        }
    }

    public ProjectClusterNodeTypeAggregationExt GetProjectClusterNodeTypeAggregationById(long projectId,
        long clusterNodeTypeAggregationId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The role has to be held in the project that the request names
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var aggregation =
                managementLogic.GetProjectClusterNodeTypeAggregationById(projectId, clusterNodeTypeAggregationId);
            return aggregation.ConvertIntToExt();
        }
    }

    public List<ProjectClusterNodeTypeAggregationExt> GetProjectClusterNodeTypeAggregations(
        string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, var projects) =
                UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, AdaptorUserRoleType.ManagementAdmin, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            List<ProjectClusterNodeTypeAggregation> aggregations = new();
            foreach (var project in projects)
            {
                var list = managementLogic.GetProjectClusterNodeTypeAggregationsByProjectId(project.Id);
                aggregations.AddRange(list);
            }
            return aggregations.Select(pcna => pcna.ConvertIntToExt()).ToList();
        }
    }
    public List<ProjectClusterNodeTypeAggregationExt> GetProjectClusterNodeTypeAggregationsByProjectId(long projectId,
        string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The role has to be held in the project that the request names
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var aggregations = managementLogic.GetProjectClusterNodeTypeAggregationsByProjectId(projectId);
            return aggregations.Select(pcna => pcna.ConvertIntToExt()).ToList();
        }
    }

    public ProjectClusterNodeTypeAggregationExt CreateProjectClusterNodeTypeAggregation(long projectId,
        long clusterNodeTypeAggregationId, long allocationAmount, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The role has to be held in the project that the request names
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var aggregation =
                managementLogic.CreateProjectClusterNodeTypeAggregation(projectId, clusterNodeTypeAggregationId,
                    allocationAmount);
            return aggregation.ConvertIntToExt();
        }
    }

    public ProjectClusterNodeTypeAggregationExt ModifyProjectClusterNodeTypeAggregation(long projectId,
        long clusterNodeTypeAggregationId, long allocationAmount, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The role has to be held in the project that the request names
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var aggregation =
                managementLogic.ModifyProjectClusterNodeTypeAggregation(projectId, clusterNodeTypeAggregationId,
                    allocationAmount);
            return aggregation.ConvertIntToExt();
        }
    }

    public void RemoveProjectClusterNodeTypeAggregation(long projectId, long clusterNodeTypeAggregationId,
        string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The role has to be held in the project that the request names
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            managementLogic.RemoveProjectClusterNodeTypeAggregation(projectId, clusterNodeTypeAggregationId);
        }
    }

    public async Task<StatusExt> Status(long projectId, DateTime? timeFrom, DateTime? timeTo, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The role has to be held in the project that the request names
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var result = (await managementLogic.Status(projectId, timeFrom, timeTo));
            return result.ConvertIntToExt();
        }
    }

    public StatusCheckLogsExt StatusErrorLogs(long projectId, DateTime? timeFrom, DateTime? timeTo, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The role has to be held in the project that the request names
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.ManagementAdmin, projectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var result = managementLogic.StatusErrorLogs(projectId, timeFrom, timeTo);
            return result.ConvertIntToExt();
        }
    }

    public AdaptorUserCreatedExt CreateAdaptorUser(string username, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUserCreated = managementLogic.CreateAdaptorUser(username);
            return adaptorUserCreated.ConvertIntToExt();
        }
    }

    public AdaptorUserCreatedExt ModifyAdaptorUser(string oldUsername, string newUsername, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUserCreated = managementLogic.ModifyAdaptorUser(oldUsername, newUsername);
            return adaptorUserCreated.ConvertIntToExt();
        }
    }

    public AdaptorUserCreatedExt SetAdaptorUserBlockStatus(string username, bool isBlocked, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var result = managementLogic.SetAdaptorUserBlockStatus(username, isBlocked);
            return result.ConvertIntToExt();
        }
    }

    public string DeleteAdaptorUser(string modelUsername, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            return managementLogic.DeleteAdaptorUser(modelUsername);
        }
    }

    public AdaptorUserExt GetAdaptorUserByUsername(string username, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUser = managementLogic.GetAdaptorUserByUsername(username);
            return adaptorUser.ConvertIntToExt();
        }
    }

    public AdaptorUserExt AssignAdaptorUserToProject(string modelUsername, long modelProjectId, AdaptorUserRoleType modelRole,
        string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            UserAndLimitationManagementService.GetValidatedProjectAdministrator(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, modelProjectId, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUser = managementLogic.AssignAdaptorUserToProject(modelUsername, modelProjectId, modelRole);
            return adaptorUser.ConvertIntToExt();
        }
    }

    public AdaptorUserExt RemoveAdaptorUserFromProject(string modelUsername, long modelProjectId, AdaptorUserRoleType modelRole,
        string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            UserAndLimitationManagementService.GetValidatedProjectAdministrator(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, modelProjectId, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUser = managementLogic.RemoveAdaptorUserFromProject(modelUsername, modelProjectId, modelRole);
            return adaptorUser.ConvertIntToExt();
        }
    }

    public AdaptorUserExt[] ListAdaptorUsersInProject(long projectId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            UserAndLimitationManagementService.GetValidatedProjectAdministrator(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, projectId, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUsers = managementLogic.ListAdaptorUsersInProject(projectId);
            return adaptorUsers.Select(au => au.ConvertIntToExt()).ToArray();
        }
    }

    public ExtendedCommandTemplateExt CreateGenericCommandTemplate(string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelPreparationScript, long modelProjectId,
        long modelClusterNodeTypeId, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            //manager in project
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode,
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, modelProjectId, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var commandTemplate = managementLogic.CreateGenericCommandTemplate(modelName, modelDescription,
                modelExtendedAllocationCommand, modelPreparationScript, modelProjectId,
                modelClusterNodeTypeId);
            return commandTemplate.ConvertIntToExtendedExt();
        }
    }

    public ExtendedCommandTemplateExt ModifyGenericCommandTemplate(long modelId, string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelPreparationScript, long modelClusterNodeTypeId,
        bool modelIsEnabled, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            //get template to find project id
            var commandTemplateToModify = unitOfWork.CommandTemplateRepository.GetById(modelId);
            if (commandTemplateToModify == null)
            {
                throw new NotAllowedException($"Command template with id {modelId} does not exist.");
            }

            if (!commandTemplateToModify.ProjectId.HasValue)
            {
                throw new NotAllowedException($"Command template with id {modelId} is not a generic command template.");
            }
            var project = unitOfWork.ProjectRepository.GetById(commandTemplateToModify.ProjectId.Value);
            //manager in project
            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(modelSessionCode,
                unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Manager, project.Id, _expirioService, true);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var commandTemplate = managementLogic.ModifyGenericCommandTemplate(modelId, modelName, modelDescription,
                modelExtendedAllocationCommand, modelPreparationScript, modelClusterNodeTypeId,
                modelIsEnabled);
            return commandTemplate.ConvertIntToExtendedExt();
        }
    }

    public AdaptorUserExt[] ListAdaptorUsersInUserGroup(long userGroupId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The group decides which project the caller has to administer
            UserAndLimitationManagementService.GetValidatedProjectAdministrator(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, unitOfWork.AdaptorUserGroupRepository.GetById(userGroupId)?.ProjectId, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUsers = managementLogic.ListAdaptorUsersInUserGroup(userGroupId);
            return adaptorUsers.Select(au => au.ConvertIntToExt()).ToArray();
        }
    }

    public AdaptorUserExt AssignAdaptorUserToUserGroup(string modelUsername, long modelUserGroupId, AdaptorUserRoleType modelRole,
        string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The group decides which project the caller has to administer
            UserAndLimitationManagementService.GetValidatedProjectAdministrator(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, unitOfWork.AdaptorUserGroupRepository.GetById(modelUserGroupId)?.ProjectId, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUser = managementLogic.AssignAdaptorUserToUserGroup(modelUsername, modelUserGroupId, modelRole);
            return adaptorUser.ConvertIntToExt();
        }
    }

    public AdaptorUserExt RemoveAdaptorUserFromUserGroup(string modelUsername, long modelUserGroupId,
        AdaptorUserRoleType modelRole, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The group decides which project the caller has to administer
            UserAndLimitationManagementService.GetValidatedProjectAdministrator(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, unitOfWork.AdaptorUserGroupRepository.GetById(modelUserGroupId)?.ProjectId, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUser = managementLogic.RemoveAdaptorUserFromUserGroup(modelUsername, modelUserGroupId, modelRole);
            return adaptorUser.ConvertIntToExt();
        }
    }

    public List<AdaptorUserExt> ListAdaptorUsers(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var adaptorUsers = managementLogic.ListAdaptorUsers();
            return adaptorUsers.Select(au => au.ConvertIntToExt()).ToList();
        }
    }


    public async Task<string> BackupDatabase(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

           return await managementLogic.BackupDatabase();
        }
    }

    public string BackupDatabaseTransactionLogs(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            return managementLogic.BackupDatabaseTransactionLogs();
        }
    }

    public List<DatabaseBackupExt> ListDatabaseBackups(DateTime? fromDateTime, DateTime? toDateTime, DatabaseBackupTypeExt? type, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var backups = managementLogic.ListDatabaseBackups(fromDateTime, toDateTime, type.ConvertExtToInt());
            return backups.Select(b => b.ConvertIntToExt()).ToList();
        }
    }

    public void RestoreDatabase(string backupFileName, bool includeLogs, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            managementLogic.RestoreDatabase(backupFileName, includeLogs);
        }
    }

    public async Task<byte[]> ExportMigrationPackage(string? passphrase, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            return await managementLogic.ExportMigrationPackage(passphrase);
        }
    }

    public async Task ImportMigrationPackage(Stream encryptedPackageStream, string? passphrase, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            await managementLogic.ImportMigrationPackage(encryptedPackageStream, passphrase);
        }
    }

    public async Task<JobMonitoringPageExt> GetJobsMonitoring(int pageSize, long? lastJobId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            
            var domainPage = await managementLogic.GetJobsMonitoring(pageSize, lastJobId);
            return new JobMonitoringPageExt
            {
                Count = domainPage.Count,
                NextCursorId = domainPage.NextCursorId,
                Jobs = domainPage.Jobs.Select(j => new JobMonitoringExt
                {
                    Id = j.Id,
                    Name = j.Name,
                    State = j.State,
                    SubmittedBy = j.SubmittedBy,
                    Project = j.Project,
                    Cluster = j.Cluster,
                    CreationTime = j.CreationTime,
                    SubmitTime = j.SubmitTime,
                    StartTime = j.StartTime,
                    EndTime = j.EndTime,
                    TotalAllocatedTime = j.TotalAllocatedTime,

                    WaitingLimit = j.WaitingLimit,
                    NotificationEmail = j.NotificationEmail,
                    PhoneNumber = j.PhoneNumber,
                    NotifyOnAbort = j.NotifyOnAbort,
                    NotifyOnFinish = j.NotifyOnFinish,
                    NotifyOnStart = j.NotifyOnStart,
                    Reservation = j.Reservation,

                    Tasks = j.Tasks.Select(t => new JobMonitoringTaskExt
                    {
                        Id = t.Id,
                        Name = t.Name,
                        State = t.State,
                        ScheduledJobId = t.ScheduledJobId,
                        AllocatedCores = t.AllocatedCores,
                        AllocatedGpus = t.AllocatedGpus,
                        AllocatedTime = t.AllocatedTime,
                        StartTime = t.StartTime,
                        EndTime = t.EndTime,
                        ErrorMessage = t.ErrorMessage,

                        Priority = t.Priority,
                        Reason = t.Reason,
                        AllParameters = t.AllParameters,
                        MinCores = t.MinCores,
                        MaxCores = t.MaxCores,
                        WalltimeLimit = t.WalltimeLimit,
                        Memory = t.Memory,
                        MemoryPerCPU = t.MemoryPerCPU,
                        MemoryPerGPU = t.MemoryPerGPU,
                        IsExclusive = t.IsExclusive,
                        IsRerunnable = t.IsRerunnable,
                        StandardInputFile = t.StandardInputFile,
                        StandardOutputFile = t.StandardOutputFile,
                        StandardErrorFile = t.StandardErrorFile,
                        LocalDirectory = t.LocalDirectory,
                        ClusterTaskSubdirectory = t.ClusterTaskSubdirectory,
                        CpuHyperThreading = t.CpuHyperThreading,
                        CommandTemplateId = t.CommandTemplateId,
                        CommandTemplateName = t.CommandTemplateName,

                        CommandParameterValues = t.CommandParameterValues.Select(cpv => new HEAppE.ExtModels.ClusterInformation.Models.CommandTemplateParameterValueExt
                        {
                            CommandParameterIdentifier = cpv.Identifier,
                            ParameterValue = cpv.Value
                        }).ToList(),

                        EnvironmentVariables = t.EnvironmentVariables.Select(ev => new HEAppE.ExtModels.JobManagement.Models.EnvironmentVariableExt
                        {
                            Name = ev.Name,
                            Value = ev.Value
                        }).ToList()
                    }).ToList()
                }).ToList()
            };
        }
    }

    public async Task<ExternalServicesReportExt> GetExternalServicesReport(DateTime? from, DateTime? to, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            
            var domainReport = await managementLogic.GetExternalServicesReport(from, to);
            return domainReport.ConvertIntToExt();
        }
    }

    public async Task<List<JobExternalServiceLogExt>> GetJobExternalServiceLogs(long jobId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var job = await unitOfWork.SubmittedJobInfoRepository.GetByIdWithProjectAsync(jobId) ??
                      throw new InputValidationException("NotExistingJob", jobId);

            var loggedUser = UserAndLimitationManagementService.GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                _logger, AdaptorUserRoleType.Submitter, job.Project.Id, _expirioService);

            long projectId = job.Project?.Id ?? 0;
            bool isAdmin = UserAndLimitationManagementService.CheckIfUserHasRoleForProject(loggedUser, AdaptorUserRoleType.Administrator, projectId, true);
            bool isJobOwner = job.Submitter?.Id == loggedUser.Id;

            if (!isJobOwner && !isAdmin)
            {
                throw new AdaptorUserNotAuthorizedForJobException("UserNotAuthorizedToWorkWithJob",
                    loggedUser.GetLogIdentification(), job.Id);
            }

            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var logs = await managementLogic.GetJobExternalServiceLogs(jobId);
            return logs.Select(l => l.ConvertIntToExt()).ToList();
        }
    }

    public async Task<List<ExternalServiceStatisticsExt>> GetExternalServicesStatistics(DateTime? from, DateTime? to, string? serviceName, long? clusterId, string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            
            var stats = await managementLogic.GetExternalServicesStatistics(from, to, serviceName, clusterId);
            return stats.Select(s => s.ConvertIntToExt()).ToList();
        }
    }

    public async Task<List<ExternalServiceLiveStatusExt>> GetExternalServicesLiveStatus(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (var loggedUser, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            
            var liveStatus = await managementLogic.GetExternalServicesLiveStatus();
            return liveStatus.Select(ls => ls.ConvertIntToExt()).ToList();
        }
    }

    public SystemRoleAssignmentExt AssignSystemRoleToUser(string modelUsername, AdaptorUserRoleType modelRole, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var assignment = managementLogic.AssignSystemRoleToUser(modelUsername, modelRole);
            return assignment.ConvertIntToExt();
        }
    }

    public SystemRoleAssignmentExt RemoveSystemRoleFromUser(string modelUsername, AdaptorUserRoleType modelRole, string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var assignment = managementLogic.RemoveSystemRoleFromUser(modelUsername, modelRole);
            return assignment.ConvertIntToExt();
        }
    }

    public List<SystemRoleAssignmentExt> ListSystemRoleAssignments(string modelSessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            (_, _) =
                UserAndLimitationManagementService.GetValidatedInstanceAdministrator(modelSessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys,
                    _logger, _expirioService);
            var managementLogic = LogicFactory.GetLogicFactory().CreateManagementLogic(unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);

            var assignments = managementLogic.ListSystemRoleAssignments();
            return assignments.Select(a => a.ConvertIntToExt()).ToList();
        }
    }

    #endregion
}