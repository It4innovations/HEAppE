#nullable enable
using HEAppE.DomainObjects.UserAndLimitationManagement.Extensions;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.BusinessLogicTier.Configuration;
using HEAppE.BusinessLogicTier.Factory;
using HEAppE.BusinessLogicTier.Logic.ClusterInformation;
using HEAppE.CertificateGenerator;
using HEAppE.CertificateGenerator.Configuration;
using HEAppE.DataAccessTier.UnitOfWork;
using HEAppE.DataAccessTier.Vault;
using HEAppE.DataAccessTier.Vault.Settings;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.DomainObjects.Monitoring;
using System.Net.Http;
using System.Threading;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.FileTransfer;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using HEAppE.DomainObjects.JobReporting.Enums;
using HEAppE.DomainObjects.Management;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.Exceptions.External;
using HEAppE.ExternalAuthentication;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.HpcConnectionFramework.Configuration;
using HEAppE.HpcConnectionFramework.SchedulerAdapters;
using HEAppE.Services.Expirio;
using HEAppE.Services.Expirio.Configuration;
using HEAppE.Utils;
using Microsoft.Extensions.Logging;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Security;
using SshCaAPI;
using SshCaAPI.Configuration;
using Tmds.Ssh;
using HEAppE.HpcConnectionFramework.SystemConnectors.SSH;
using static HEAppE.DomainObjects.Management.Status;

namespace HEAppE.BusinessLogicTier.Logic.Management;

public class ManagementLogic : IManagementLogic
{
    /// <summary>
    ///     Script Configuration
    /// </summary>
    protected readonly ScriptsConfiguration _scripts = HPCConnectionFrameworkConfiguration.ScriptsSettings;

    protected readonly ILogger _logger;
    protected IUnitOfWork _unitOfWork;
    protected ISshCertificateAuthorityService _sshCertificateAuthorityService;
    private readonly IHttpContextKeys _httpContextKeys;
    private readonly IExpirioService _expirioService;
    public ManagementLogic(IUnitOfWork unitOfWork, ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, IExpirioService expirioService, ILogger logger)
    {
        _logger = logger;
        _unitOfWork = unitOfWork;
        _sshCertificateAuthorityService = sshCertificateAuthorityService;
        _httpContextKeys = httpContextKeys;
        _expirioService = expirioService;
    }


    /// <summary>
    ///     Create a command template based on a generic command template
    /// </summary>
    /// <param name="genericCommandTemplateId"></param>
    /// <param name="name"></param>
    /// <param name="projectId"></param>
    /// <param name="description"></param>
    /// <param name="extendedAllocationCommand"></param>
    /// <param name="executableFile"></param>
    /// <param name="preparationScript"></param>
    /// <param name="adaptorUserId"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    /// <exception cref="InputValidationException"></exception>
    public async Task<CommandTemplate> CreateCommandTemplateFromGeneric(long genericCommandTemplateId, string name,
        long projectId, string description, string extendedAllocationCommand, string executableFile,
        string preparationScript, long? adaptorUserId)
    {
        var project = _unitOfWork.ProjectRepository.GetByIdWithClusterProjects(projectId) ??
                      throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        var commandTemplate = _unitOfWork.CommandTemplateRepository.GetById(genericCommandTemplateId) ??
                              throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound");

        if (!commandTemplate.IsGeneric) throw new InputValidationException("CommandTemplateNotGeneric");

        var commandTemplateParameter =
            commandTemplate.TemplateParameters.FirstOrDefault(f => f.IsVisible);
        if (string.IsNullOrEmpty(commandTemplateParameter?.Identifier))
            throw new RequestedObjectDoesNotExistException("UserScriptNotDefined");

        if (string.IsNullOrEmpty(executableFile)) throw new InputValidationException("NoScriptPath");

        var cluster = commandTemplate.ClusterNodeType.Cluster;
        var serviceAccount = await
            _unitOfWork.ClusterAuthenticationCredentialsRepository.GetServiceAccountCredentials(cluster.Id,
                projectId, requireIsInitialized: true, adaptorUserId: adaptorUserId, logger: _logger);
        var commandTemplateParameters = (await SchedulerFactory.GetInstance(cluster.SchedulerType)
            .CreateScheduler(cluster, project, _sshCertificateAuthorityService, adaptorUserId, _expirioService, _expirioToken, _logger)
            .GetParametersFromGenericUserScriptAsync(cluster, serviceAccount, executableFile, _httpContextKeys.Context.SshCaToken, _expirioToken))
            .ToList();

        List<CommandTemplateParameter> templateParameters = new();
        foreach (var parameter in commandTemplateParameters)
            templateParameters.Add(new CommandTemplateParameter
            {
                Identifier = parameter,
                Description = parameter,
                Query = string.Empty
            });

        CommandTemplate newCommandTemplate = new()
        {
            Name = name,
            Description = description,
            IsGeneric = false,
            IsEnabled = true,
            IsDeleted = false,
            Project = project,
            ClusterNodeType = commandTemplate.ClusterNodeType,
            ClusterNodeTypeId = commandTemplate.ClusterNodeTypeId,
            ExtendedAllocationCommand = extendedAllocationCommand,
            ExecutableFile = executableFile,
            PreparationScript = preparationScript,
            TemplateParameters = templateParameters,
            CommandParameters = string.Join(' ', commandTemplateParameters.Select(x => $"%%{"{"}{x}{"}"}")),
            CreatedFromId = commandTemplate.CreatedFromId,
            CreatedFrom = commandTemplate,
            CreatedAt = DateTime.UtcNow
        };

        _logger.LogInformation($"Creating new command template: {LogSanitizer.Sanitize(newCommandTemplate.Name)}");
        _unitOfWork.CommandTemplateRepository.Insert(newCommandTemplate);
        _unitOfWork.Save();

        return newCommandTemplate;
    }

    public CommandTemplate CreateCommandTemplate(string modelName, string modelDescription,
        string modelExtendedAllocationCommand,
        string modelExecutableFile, string modelPreparationScript, long modelProjectId, long modelClusterNodeTypeId)
    {
        var clusterNodeType = _unitOfWork.ClusterNodeTypeRepository.GetById(modelClusterNodeTypeId) ??
                              throw new RequestedObjectDoesNotExistException("ClusterNodeTypeNotExists");

        var clusterProject =
            _unitOfWork.ClusterProjectRepository.GetClusterProjectForClusterAndProject(clusterNodeType.ClusterId.Value,
                modelProjectId) ??
            throw new RequestedObjectDoesNotExistException("ClusterProjectCombinationNotFound", modelClusterNodeTypeId,
                modelProjectId);

        var project = clusterProject.Project;

        CommandTemplate commandTemplate = new()
        {
            Name = modelName,
            Description = modelDescription,
            IsGeneric = false,
            IsEnabled = true,
            IsDeleted = false,
            Project = project,
            ProjectId = project.Id,
            ClusterNodeType = clusterNodeType,
            ClusterNodeTypeId = clusterNodeType.Id,
            ExtendedAllocationCommand = modelExtendedAllocationCommand,
            ExecutableFile = modelExecutableFile,
            PreparationScript = modelPreparationScript,
            TemplateParameters = new List<CommandTemplateParameter>(),
            CommandParameters = string.Empty,
            CreatedAt = DateTime.UtcNow,
            CreatedFrom = null
        };

        _logger.LogInformation($"Creating new command template: {LogSanitizer.Sanitize(commandTemplate)}");
        _unitOfWork.CommandTemplateRepository.Insert(commandTemplate);
        _unitOfWork.Save();

        return commandTemplate;
    }

    public CommandTemplate ModifyCommandTemplate(long modelId, string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelExecutableFile, string modelPreparationScript,
        long modelClusterNodeTypeId, bool modelIsEnabled)
    {
        var commandTemplate = _unitOfWork.CommandTemplateRepository.GetById(modelId) ??
                              throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound");

        if (commandTemplate.IsDeleted) throw new InputValidationException("CommandTemplateDeleted");

        if (commandTemplate.CreatedFrom is not null) throw new InvalidRequestException("CommandTemplateNotStatic");

        var project = commandTemplate.Project ??
                      (commandTemplate.ProjectId.HasValue ? _unitOfWork.ProjectRepository.GetById(commandTemplate.ProjectId.Value) : null) ??
                      throw new InputValidationException("NotPermitted");

        var clusterNodeType = _unitOfWork.ClusterNodeTypeRepository.GetById(modelClusterNodeTypeId) ??
                              throw new RequestedObjectDoesNotExistException("ClusterNodeTypeNotExists");


        _ = _unitOfWork.ClusterProjectRepository.GetClusterProjectForClusterAndProject(clusterNodeType.ClusterId.Value,
                project.Id) ??
            throw new RequestedObjectDoesNotExistException("ClusterProjectCombinationNotFound", modelClusterNodeTypeId,
                project.Id);

        commandTemplate.IsEnabled = modelIsEnabled;
        commandTemplate.Name = modelName;
        commandTemplate.Description = modelDescription;
        commandTemplate.ExtendedAllocationCommand = modelExtendedAllocationCommand;
        commandTemplate.ExecutableFile = modelExecutableFile;
        commandTemplate.PreparationScript = modelPreparationScript;
        commandTemplate.ClusterNodeType = clusterNodeType;
        commandTemplate.ClusterNodeTypeId = clusterNodeType.Id;
        commandTemplate.ModifiedAt = DateTime.UtcNow;

        _logger.LogInformation($"Modifying command template: {LogSanitizer.Sanitize(commandTemplate)}");
        _unitOfWork.Save();

        return commandTemplate;
    }

    /// <summary>
    ///     Modify command template
    /// </summary>
    /// <param name="commandTemplateId"></param>
    /// <param name="name"></param>
    /// <param name="projectId"></param>
    /// <param name="description"></param>
    /// <param name="extendedAllocationCommand"></param>
    /// <param name="executableFile"></param>
    /// <param name="preparationScript"></param>
    /// <param name="adaptorUserId"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    /// <exception cref="InputValidationException"></exception>
    public async Task<CommandTemplate> ModifyCommandTemplateFromGeneric(long commandTemplateId, string name,
        long projectId,
        string description, string extendedAllocationCommand, string executableFile, string preparationScript,
        long? adaptorUserId)
    {
        var commandTemplate = _unitOfWork.CommandTemplateRepository.GetById(commandTemplateId) ??
                              throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound");

        if (commandTemplate.CreatedFrom is null) throw new InvalidRequestException("CommandTemplateNotFromGeneric");

        // The caller is authorized for projectId, so the template has to belong to that project
        if (commandTemplate.ProjectId != projectId) throw new InputValidationException("NotPermitted");

        var project = _unitOfWork.ProjectRepository.GetByIdWithClusterProjects(projectId) ??
                      throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        if (commandTemplate.IsGeneric) throw new InputValidationException("CommandTemplateIsGeneric");

        if (executableFile is null) throw new InputValidationException("CommandTemplateNoExecutableFile");

        var cluster = commandTemplate.ClusterNodeType.Cluster;
        var serviceAccount = await
            _unitOfWork.ClusterAuthenticationCredentialsRepository.GetServiceAccountCredentials(cluster.Id, projectId, requireIsInitialized: true, adaptorUserId: adaptorUserId, logger: _logger);
        var commandTemplateParameters = (await SchedulerFactory.GetInstance(cluster.SchedulerType)
            .CreateScheduler(cluster, project, _sshCertificateAuthorityService, adaptorUserId, _expirioService, _expirioToken, _logger)
            .GetParametersFromGenericUserScriptAsync(cluster, serviceAccount, executableFile, _httpContextKeys.Context.SshCaToken, _expirioToken))
            .ToList();

        List<CommandTemplateParameter> templateParameters = new();
        foreach (var parameter in commandTemplateParameters)
            templateParameters.Add(new CommandTemplateParameter
            {
                Identifier = parameter,
                Description = parameter,
                Query = string.Empty
            });

        _logger.LogInformation($"Modifying command template: {commandTemplate.Name}");
        commandTemplate.Name = name;
        commandTemplate.Description = description;
        commandTemplate.ExtendedAllocationCommand = extendedAllocationCommand;
        commandTemplate.PreparationScript = preparationScript;
        commandTemplate.TemplateParameters.ForEach(_unitOfWork.CommandTemplateParameterRepository.Delete);
        commandTemplate.TemplateParameters.AddRange(templateParameters);
        commandTemplate.ExecutableFile = executableFile;
        commandTemplate.CommandParameters = string.Join(' ', commandTemplateParameters.Select(x => $"%%{"{"}{x}{"}"}"));
        commandTemplate.ModifiedAt = DateTime.UtcNow;

        _logger.LogInformation($"Modifying command template: {LogSanitizer.Sanitize(commandTemplate)}");
        _unitOfWork.Save();
        return commandTemplate;
    }

    /// <summary>
    ///     Removes the specified command template from the database
    /// </summary>
    /// <param name="commandTemplateId"></param>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public void RemoveCommandTemplate(long commandTemplateId)
    {
        var commandTemplate = _unitOfWork.CommandTemplateRepository.GetById(commandTemplateId)
                              ?? throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound");

        _logger.LogInformation($"Removing command template: {commandTemplate}");
        commandTemplate.IsDeleted = true;
        _unitOfWork.Save();
    }

    /// <summary>
    ///     Get all Projects
    /// </summary>
    /// <returns></returns>
    public List<Project> ListProjects()
    {
        return _unitOfWork.ProjectRepository.GetAllWithClusterProjects().ToList();
    }

    /// <summary>
    ///     Get Project by accounting string
    /// </summary>
    /// <param name="accountingString"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public Project GetProjectByAccountingString(string accountingString)
    {
        return _unitOfWork.ProjectRepository.GetByAccountingStringWithClusterProjects(accountingString) ??
               throw new RequestedObjectDoesNotExistException("ProjectNotFound");
    }

    /// <summary>
    ///     Get Project by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public Project GetProjectById(long id)
    {
        return _unitOfWork.ProjectRepository.GetByIdWithClusterProjects(id)
               ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");
    }

    /// <summary>
    ///     Creates a new project in the database and returns it
    /// </summary>
    /// <param name="accountingString"></param>
    /// <param name="usageType"></param>
    /// <param name="name"></param>
    /// <param name="description"></param>
    /// <param name="startDate"></param>
    /// <param name="endDate"></param>
    /// <param name="loggedUser"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    public Project CreateProject(string accountingString, UsageType usageType, string name, string description,
        DateTime startDate, DateTime endDate, bool useAccountingStringForScheduler, string piEmail, bool isOneToOneMapping,
        AdaptorUser loggedUser)
    {
        var existingProject = _unitOfWork.ProjectRepository.GetByAccountingString(accountingString);
        if (existingProject != null) throw new InvalidRequestException("ProjectAlreadyExist", accountingString);

        var contact = _unitOfWork.ContactRepository.GetByEmail(piEmail)
                      ?? new Contact
                      {
                          Email = piEmail
                      };

        var project = InitializeProject(accountingString, usageType, name, description, startDate, endDate,
            useAccountingStringForScheduler, contact, isOneToOneMapping);

        // Create user groups for different purposes
        var defaultAdaptorUserGroup = CreateAdaptorUserGroup(project, name, description, string.Empty);
        var lexisAdaptorUserGroup = CreateAdaptorUserGroup(project, name, description,
            LexisAuthenticationConfiguration.HEAppEGroupNamePrefix);
        var openIdAdaptorUserGroup =
            CreateAdaptorUserGroup(project, name, description, ExternalAuthConfiguration.HEAppEUserPrefix);

        AdaptorUser userToUpdate = null;

        _unitOfWork.ExecuteExecutionStrategy(() =>
        {
            using (TransactionScope transactionScope = new(
                       TransactionScopeOption.Required,
                       new TransactionOptions { IsolationLevel = IsolationLevel.ReadCommitted }))
            {
                _unitOfWork.AdaptorUserGroupRepository.Insert(defaultAdaptorUserGroup);
                _unitOfWork.AdaptorUserGroupRepository.Insert(lexisAdaptorUserGroup);
                _unitOfWork.AdaptorUserGroupRepository.Insert(openIdAdaptorUserGroup);

                try
                {
                    _unitOfWork.Save();
                }
                //catch unique constraing to AccountingString 
                catch (Exception ex) when (ex.InnerException is not null &&
                                           ex.InnerException.Message.Contains("IX_Project_AccountingString"))
                {
                    throw new InvalidRequestException("ProjectAlreadyExist", accountingString);
                }
                
                var dynamicAssignments = _unitOfWork.SystemRoleAssignmentRepository.GetAll();
                RoleAssignmentConfiguration.LoadDynamicRoleAssignments(dynamicAssignments);
                RoleAssignmentConfiguration.AssignAllRolesFromConfig(defaultAdaptorUserGroup, _unitOfWork, _logger, true);

                userToUpdate = _unitOfWork.AdaptorUserRepository.GetById(loggedUser.Id) ?? loggedUser;

                var adaptorUserGroup = userToUpdate.UserType switch
                {
                    AdaptorUserType.Default => defaultAdaptorUserGroup,
                    AdaptorUserType.OpenId => openIdAdaptorUserGroup,
                    AdaptorUserType.Lexis => lexisAdaptorUserGroup,
                    _ => defaultAdaptorUserGroup
                };
                
                userToUpdate.CreateSpecificUserRoleForUser(adaptorUserGroup, AdaptorUserRoleType.ManagementAdmin);
                userToUpdate.CreateSpecificUserRoleForUser(adaptorUserGroup, AdaptorUserRoleType.Manager);
                userToUpdate.CreateSpecificUserRoleForUser(adaptorUserGroup, AdaptorUserRoleType.Reporter);
                userToUpdate.CreateSpecificUserRoleForUser(adaptorUserGroup, AdaptorUserRoleType.GroupReporter);
                userToUpdate.CreateSpecificUserRoleForUser(adaptorUserGroup, AdaptorUserRoleType.Maintainer);
                userToUpdate.CreateSpecificUserRoleForUser(adaptorUserGroup, AdaptorUserRoleType.Submitter);
                _unitOfWork.AdaptorUserRepository.Update(userToUpdate);
                _unitOfWork.Save();
                
                _logger.LogInformation($"Created project with id {project.Id}.");
                _logger.LogInformation($"Assigned user {userToUpdate.LogLabel()} to project '{project.Name}' with roles: {string.Join(", ", userToUpdate.AdaptorUserUserGroupRoles.Where(r => r.AdaptorUserGroupId == adaptorUserGroup.Id).Select(r => r.AdaptorUserRoleId))}");
                transactionScope.Complete();
            }
        });

        // Evict the in-memory user caches (both UserById_ and UserByName_ used by LocalAuthenticationHandler)
        // after the transaction commits so the next request (e.g. CreateProjectAssignmentToCluster) loads a fresh
        // AdaptorUser that includes the newly assigned ManagementAdmin role for this project.
        if (userToUpdate != null)
        {
            EvictUserCache(userToUpdate.Id, userToUpdate.Username);
        }

        return project;
    }
    
    

    /// <summary>
    ///     Modifies an existing project in the database and returns it
    /// </summary>
    /// <param name="id"></param>
    /// <param name="usageType"></param>
    /// <param name="modelName"></param>
    /// <param name="description"></param>
    /// <param name="accountingString"></param>
    /// <param name="startDate"></param>
    /// <param name="endDate"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public Project ModifyProject(long id, UsageType usageType, string modelName, string description, DateTime startDate,
        DateTime endDate, bool? useAccountingStringForScheduler, bool isOneToOneMapping)
    {
        var project = _unitOfWork.ProjectRepository.GetById(id)
                      ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        var oldStartDate = project.StartDate;
        var oldEndDate = project.EndDate;

        project.UsageType = usageType;
        project.Name = modelName ?? project.Name;
        project.Description = description ?? project.Description;
        project.StartDate = startDate;
        project.EndDate = endDate;
        project.ModifiedAt = DateTime.UtcNow;
        project.UseAccountingStringForScheduler =
            useAccountingStringForScheduler ?? project.UseAccountingStringForScheduler;
        project.IsOneToOneMapping = isOneToOneMapping;

        _unitOfWork.ProjectRepository.Update(project);

        var subProjects = _unitOfWork.SubProjectRepository.GetSubProjectsForProject(id);
        foreach (var subProject in subProjects)
        {
            var isModified = false;

            if (subProject.EndDate.HasValue)
            {
                if (subProject.EndDate == oldEndDate || subProject.EndDate > endDate)
                {
                    subProject.EndDate = endDate;
                    isModified = true;
                }
                else if (subProject.EndDate < endDate && subProject.EndDate <= DateTime.UtcNow && endDate > DateTime.UtcNow)
                {
                    subProject.EndDate = endDate;
                    isModified = true;
                }
            }

            if (subProject.StartDate == oldStartDate || subProject.StartDate < startDate)
            {
                subProject.StartDate = startDate;
                isModified = true;
            }

            if (isModified)
            {
                subProject.ModifiedAt = DateTime.UtcNow;
                _unitOfWork.SubProjectRepository.Update(subProject);
                _logger.LogInformation($"SubProject ID '{subProject.Id}' (Identifier: '{subProject.Identifier}') has been automatically updated due to Project ID '{project.Id}' modification.");
            }
        }

        _unitOfWork.Save();
        _logger.LogInformation($"Project ID '{project.Id}' has been modified.");

        return project;
    }

    /// <summary>
    ///     Removes project from the database
    /// </summary>
    /// <param name="id"></param>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public void RemoveProject(long id)
    {
        var project = _unitOfWork.ProjectRepository.GetById(id)
                      ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        var modified = DateTime.UtcNow;
        project.IsDeleted = true;
        project.ModifiedAt = modified;
        project.ClusterProjects.ForEach(x => RemoveProjectAssignmentToCluster(x.ProjectId, x.ClusterId));
        project.ProjectClusterNodeTypeAggregations.ForEach(x =>
        {
            x.ModifiedAt = modified;
            x.IsDeleted = true;
        });

        var subProjects = _unitOfWork.SubProjectRepository.GetSubProjectsForProject(id);
        foreach (var subProject in subProjects)
        {
            subProject.IsDeleted = true;
            subProject.ModifiedAt = modified;
            _unitOfWork.SubProjectRepository.Update(subProject);
        }

        _unitOfWork.ProjectRepository.Update(project);
        _logger.LogInformation($"Project id '{project.Id}' has been deleted.");
        _unitOfWork.Save();
    }

    /// <summary>
    ///     Get project to cluster assignment by id
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="clusterId"></param>
    /// <returns></returns>
    public ClusterProject GetProjectAssignmentToClusterById(long projectId, long clusterId)
    {
        var projectAssignmentToCluster = _unitOfWork.ClusterProjectRepository.GetClusterProjectForClusterAndProject(clusterId, projectId)
                                         ?? throw new InvalidRequestException("ProjectNoReferenceToCluster", projectId, clusterId);
        return projectAssignmentToCluster.IsDeleted ?
            throw new InvalidRequestException("ProjectNoReferenceToCluster", projectId, clusterId) :
            projectAssignmentToCluster;

    }
    
    /// <summary>
    /// Get all project to cluster assignments for a project
    /// </summary>
    /// <param name="projectId"></param>
    /// <returns></returns>
    public List<ClusterProject> GetProjectAssignmentToClusters(long projectId)
    {
        var projectAssignmentToCluster = _unitOfWork.ClusterProjectRepository
            .GetClusterProjectForProject(projectId)
            .Where(x => !x.IsDeleted)
            .ToList();

        return projectAssignmentToCluster;
    }


   /// <summary>
   /// Creates a new project assignment to a cluster. If the assignment already exists but is marked as deleted, it will be reactivated with the new storage paths. If the assignment already exists and is not deleted, an exception will be thrown.
   /// </summary>
   /// <param name="projectId"></param>
   /// <param name="clusterId"></param>
   /// <param name="scratchStoragePath"></param>
   /// <param name="projectStoragePath"></param>
   /// <returns></returns>
   /// <exception cref="RequestedObjectDoesNotExistException"></exception>
   /// <exception cref="InputValidationException"></exception>
    public ClusterProject CreateProjectAssignmentToCluster(long projectId, long clusterId, string scratchStoragePath, string projectStoragePath, ClusterAuthenticationCredentialsAuthType preferredAuthType)
    {
        var project = _unitOfWork.ProjectRepository.GetById(projectId) ??
                      throw new RequestedObjectDoesNotExistException("ProjectNotFound");
        
        var cluster = _unitOfWork.ClusterRepository.GetById(clusterId) ??
            throw new RequestedObjectDoesNotExistException("ClusterNotExists", clusterId);

        var existingAssignment = _unitOfWork.ClusterProjectRepository.GetClusterProjectForClusterAndProjectIncludingDeleted(clusterId, projectId);
        
        if (existingAssignment != null && !existingAssignment.IsDeleted)
        {
            throw new InputValidationException("ProjectAlreadyAssignedToCluster", projectId, clusterId);
        }
        else if (existingAssignment != null && existingAssignment.IsDeleted)
        {
            var now = DateTime.UtcNow;
            existingAssignment.IsDeleted = false;
            existingAssignment.ModifiedAt = now;
            existingAssignment.ScratchStoragePath = CleanPath(scratchStoragePath, cluster.CustomConfiguration);
            existingAssignment.ProjectStoragePath = CleanPath(projectStoragePath, cluster.CustomConfiguration);
            existingAssignment.PreferredAuthType = preferredAuthType;
            
            project.ModifiedAt = now;

            foreach (var credential in existingAssignment.ClusterProjectCredentials)
            {
                if (credential.IsDeleted)
                {
                    var authId = credential.ClusterAuthenticationCredentialsId;
                    var isUsedElsewhere = _unitOfWork.ClusterProjectRepository
                        .GetClusterProjectForProject(projectId)
                        .Where(x => !x.IsDeleted && x.ClusterId != clusterId)
                        .SelectMany(cp => cp.ClusterProjectCredentials)
                        .Any(cpc => !cpc.IsDeleted && cpc.ClusterAuthenticationCredentialsId == authId);
                    
                    if (isUsedElsewhere)
                    {
                        credential.IsDeleted = false;
                        credential.ModifiedAt = now;
                        if (credential.ClusterAuthenticationCredentials != null)
                        {
                            credential.ClusterAuthenticationCredentials.IsDeleted = false;
                        }
                    }
                }
            }
            
            _unitOfWork.ProjectRepository.Update(project);
            _unitOfWork.ClusterProjectRepository.Update(existingAssignment);
            _unitOfWork.Save();
            
            _logger.LogInformation($"Re-assigned Project ID '{projectId}' to Cluster ID '{clusterId}' by un-deleting. Project.ModifiedAt: {now}");
            return existingAssignment;
        }
        
        var createdAt = DateTime.UtcNow;
        ClusterProject clusterProject = new()
        {
            ClusterId = clusterId,
            ProjectId = projectId,
            ScratchStoragePath = CleanPath(scratchStoragePath, cluster.CustomConfiguration),
            ProjectStoragePath = CleanPath(projectStoragePath, cluster.CustomConfiguration),
            PreferredAuthType = preferredAuthType,
            CreatedAt = createdAt,
            ModifiedAt = createdAt,
            IsDeleted = false
        };
        
        var existingClusterProjects = _unitOfWork.ClusterProjectRepository.GetClusterProjectForProject(projectId)
            .Where(x => !x.IsDeleted && x.ClusterId != clusterId);

        var existingCredentials = existingClusterProjects
            .SelectMany(x => x.ClusterProjectCredentials)
            .Where(x => !x.IsDeleted)
            .DistinctBy(x => x.ClusterAuthenticationCredentialsId)
            .ToList();

        foreach (var existingCredential in existingCredentials)
        {
            var newCredential = new ClusterProjectCredential
            {
                ClusterAuthenticationCredentialsId = existingCredential.ClusterAuthenticationCredentialsId,
                CreatedAt = createdAt,
                IsDeleted = false,
                AdaptorUserId = existingCredential.AdaptorUserId,
                ClusterProject = clusterProject,
                IsInitialized = existingCredential.IsInitialized,
                IsServiceAccount = existingCredential.IsServiceAccount
            };
            clusterProject.ClusterProjectCredentials.Add(newCredential);
        }
        
        project.ModifiedAt = createdAt;
        _unitOfWork.ProjectRepository.Update(project);
        _unitOfWork.ClusterProjectRepository.Insert(clusterProject);
        _unitOfWork.Save();

        _logger.LogInformation($"New assignment: Project ID '{projectId}' to Cluster ID '{clusterId}'. Credentials copied: {clusterProject.ClusterProjectCredentials.Count}");
        return clusterProject;
    }

    /// <summary>
    ///     Modifies a project assignment to a clusters
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="clusterId"></param>
    /// <param name="scratchStoragePath"></param>
    /// <param name="projectStoragePath"></param>
    /// <returns></returns>
    /// <exception cref="InputValidationException"></exception>
    public ClusterProject ModifyProjectAssignmentToCluster(long projectId, long clusterId, string scratchStoragePath, string projectStoragePath, ClusterAuthenticationCredentialsAuthType preferredAuthType)
    {
        var clusterProject = _unitOfWork.ClusterProjectRepository.GetClusterProjectForClusterAndProject(clusterId, projectId)
            ?? throw new InvalidRequestException("ProjectNoReferenceToCluster", projectId, clusterId);

        if (clusterProject.IsDeleted)
        {
             throw new InputValidationException("CannotModifyDeletedAssignment");
        }

        var cluster = _unitOfWork.ClusterRepository.GetById(clusterId);
        var customConfiguration = cluster?.CustomConfiguration;
        var modified = DateTime.UtcNow;
        clusterProject.ScratchStoragePath = CleanPath(scratchStoragePath, customConfiguration);
        clusterProject.ProjectStoragePath = CleanPath(projectStoragePath, customConfiguration);
        clusterProject.PreferredAuthType = preferredAuthType;
        clusterProject.ModifiedAt = modified;
        clusterProject.Project.ModifiedAt = modified;

        _unitOfWork.ProjectRepository.Update(clusterProject.Project);
        _unitOfWork.ClusterProjectRepository.Update(clusterProject);
        _unitOfWork.Save();

        _logger.LogInformation($"Project ID '{projectId}' assignment to Cluster ID '{clusterId}' was modified. ModifiedAt: {modified}");
        return clusterProject;
    }

    /// <summary>
    ///     Removes a project assignment to a cluster
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="clusterId"></param>
    /// <exception cref="InputValidationException"></exception>
    public void RemoveProjectAssignmentToCluster(long projectId, long clusterId)
    {
        var clusterProject = _unitOfWork.ClusterProjectRepository.GetClusterProjectForClusterAndProject(clusterId, projectId)
            ?? throw new InvalidRequestException("ProjectNoReferenceToCluster", projectId, clusterId);

        if (clusterProject.IsDeleted) return;

        var modified = DateTime.UtcNow;
        clusterProject.IsDeleted = true;
        clusterProject.ModifiedAt = modified;
        
        var otherProjectAssignments = _unitOfWork.ClusterProjectRepository
            .GetClusterProjectForProject(projectId)
            .Where(cp => !cp.IsDeleted && cp.ClusterId != clusterId)
            .ToList();

        foreach (var x in clusterProject.ClusterProjectCredentials)
        {
            x.IsDeleted = true;
            x.ModifiedAt = modified;

            if (x.ClusterAuthenticationCredentials != null)
            {
                var authId = x.ClusterAuthenticationCredentials.Id;
                bool isUsedElsewhere = otherProjectAssignments
                    .SelectMany(cp => cp.ClusterProjectCredentials)
                    .Any(cpc => !cpc.IsDeleted && cpc.ClusterAuthenticationCredentials?.Id == authId);
                
                if (!isUsedElsewhere)
                {
                    x.ClusterAuthenticationCredentials.IsDeleted = true;
                }
            }
        }

        if (clusterProject.Project != null)
        {
            clusterProject.Project.ModifiedAt = modified;
            _unitOfWork.ProjectRepository.Update(clusterProject.Project);
            _logger.LogInformation($"Removing assignment: Project ID '{projectId}' from Cluster ID '{clusterId}'. Cache invalidated via Project.ModifiedAt.");
        }
        
        _unitOfWork.ClusterProjectRepository.Update(clusterProject);
        _unitOfWork.Save();

        _logger.LogInformation($"Removed assignment of the Project with ID '{projectId}' to the Cluster ID '{clusterId}'");
    }

    private string CleanPath(string path, Dictionary<string, string>? customConfiguration = null)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;

        var clean = path.Trim();
        if (customConfiguration != null)
        {
            var clusterConfig = ClusterRuntimeConfiguration.For(customConfiguration);
            clean = clean.Replace(clusterConfig.SubExecutionsPath, string.Empty, true, CultureInfo.InvariantCulture);
        }

        return clean
            .Replace(_scripts.SubExecutionsPath, string.Empty, true, CultureInfo.InvariantCulture)
            .TrimEnd('\\', '/')
            .Trim();
    }

    /// <summary>
    ///     Returns a list of SSH keys for the specified project
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="adaptorUserId"></param>
    /// <returns></returns>
    public async Task<List<SecureShellKey>> GetSecureShellKeys(long projectId, long? adaptorUserId, bool isAdministrator)
    {
        if (!isAdministrator && adaptorUserId != null)
        {
            await SynchronizeCredentialsAsync(projectId, adaptorUserId);
        }

        var project = _unitOfWork.ProjectRepository.GetById(projectId);
        if (project is null)
        {
            _logger.LogError($"Project with ID {projectId} not found or has already ended.");
            throw new RequestedObjectDoesNotExistException("ProjectNotFound");
        }

        if (project.IsOneToOneMapping)
        {
            _logger.LogInformation($"Project with ID {projectId} is one-to-one mapping, returning only service account credentials for user {adaptorUserId}.");
        }
        else
        {
            _logger.LogInformation($"Project with ID {projectId} is not one-to-one mapping, returning all SSH keys for project.");
        }
        
        return (await _unitOfWork.ClusterAuthenticationCredentialsRepository.GetAuthenticationCredentialsProject(projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, logger: _logger, isAdministrator: isAdministrator))
            .Where(x => !x.IsDeleted && (x.AuthenticationType == ClusterAuthenticationCredentialsAuthType.PrivateKeyInSshAgent || !string.IsNullOrEmpty(x.PrivateKey)))
            .Select(SSHGenerator.GetPublicKeyFromPrivateKey)
            .DistinctBy(x=>x.Username)
            .ToList();
    }
    
    public async Task<List<SecureShellKey>> RenameClusterAuthenticationCredentials(string oldUsername,
        string newUsername, string newPassword, long projectId, long? adaptorUserId, bool isAdministrator)
    {
        var project = _unitOfWork.ProjectRepository.GetById(projectId);
        if (project is null)
        {
            _logger.LogError($"Project with ID {projectId} not found or has already ended.");
            throw new RequestedObjectDoesNotExistException("ProjectNotFound");
        }
        
        if (isAdministrator)
        {
            _logger.LogInformation($"Administrator is renaming credentials for project ID {projectId}. Mapping check bypassed.");
        }
        else if (project.IsOneToOneMapping)
        {
            _logger.LogInformation($"Project with ID {projectId} is one-to-one mapping, returning only service account credentials for user {adaptorUserId}.");
        }
        else
        {
            _logger.LogInformation($"Project with ID {projectId} is not one-to-one mapping, returning all SSH keys for project.");
        }
        
        var credentials = (await _unitOfWork.ClusterAuthenticationCredentialsRepository
                .GetAuthenticationCredentialsProject(oldUsername, projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, logger: _logger, isAdministrator: isAdministrator))
            .Where(x => !x.IsDeleted && (x.AuthenticationType == ClusterAuthenticationCredentialsAuthType.PrivateKeyInSshAgent || !string.IsNullOrEmpty(x.PrivateKey)))
            .ToList();

        foreach (var cred in credentials)
        {
            cred.Username = newUsername;
            cred.Password = newPassword;
            await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(cred);
            _logger.LogInformation($"Renamed ClusterAuthenticationCredentials ID '{cred.Id}' username to '{LogSanitizer.Sanitize(newUsername)}'.");
        }

        _unitOfWork.Save();

        return credentials
            .Select(SSHGenerator.GetPublicKeyFromPrivateKey)
            .DistinctBy(x => x.Username)
            .ToList();
    }

    /// <summary>
    ///     Creates encrypted SSH key for the specified user and saves it to the database.
    /// </summary>
    /// <param name="credentials"></param>
    /// <param name="projectId"></param>
    /// <param name="adaptorUserId"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public async Task<List<SecureShellKey>> CreateSecureShellKey(IEnumerable<(string, string)> credentials,
        long projectId, long? adaptorUserId, ClusterAuthenticationCredentialsAuthType? preferredAuthType = null)
    {
        var project = _unitOfWork.ProjectRepository.GetById(projectId);
        if (project is null)
            throw new RequestedObjectDoesNotExistException("ProjectNotFound");
        List<SecureShellKey> secureShellKeys = new();
        foreach ((var username, var password) in credentials)
        {
            var existingCredentials = await 
                _unitOfWork.ClusterAuthenticationCredentialsRepository
                    .GetAuthenticationCredentialsForUsernameAndProject(username, projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, logger: _logger);
            if (existingCredentials.Any())
            {
                //get existing secure key
                var existingKey = existingCredentials.FirstOrDefault();
                if (existingKey != null && string.IsNullOrEmpty(existingKey.PrivateKey))
                {
                    SSHGenerator sshGenerator = new(_logger);
                    var passphrase = StringUtils.GetRandomString();
                    var secureShellKey = sshGenerator.GetEncryptedSecureShellKey(username, passphrase);

                    var modificationDate = DateTime.UtcNow;
                    foreach (var cred in existingCredentials)
                    {
                        cred.PrivateKey = secureShellKey.PrivateKeyPEM;
                        cred.PrivateKeyPassphrase = passphrase;
                        cred.PublicKeyFingerprint = secureShellKey.PublicKeyFingerprint;
                        cred.CipherType = secureShellKey.CipherType;

                        var firstCluster = project.ClusterProjects.FirstOrDefault(x => !x.IsDeleted)?.Cluster;
                        if (firstCluster != null)
                        {
                            cred.AuthenticationType = ClusterAuthenticationCredentialsUtils.GetCredentialsAuthenticationType(cred, firstCluster);
                        }

                        await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(cred);
                    }
                    _unitOfWork.Save();

                    secureShellKeys.Add(secureShellKey);
                    continue;
                }

                if (existingKey != null)
                {
                    //get PUBLIC KEY FROM PRIVATE KEY
                    var sshKey = SSHGenerator.GetPublicKeyFromPrivateKey(existingKey);
                    secureShellKeys.Add(sshKey);
                    continue;
                }
            }

            secureShellKeys.Add(await CreateSecureShellKey(username, password, project, adaptorUserId, preferredAuthType));
        }

        return secureShellKeys;
    }

    /// <summary>
    ///     Recreates encrypted SSH key for the specified user and saves it to the database.
    /// </summary>
    /// <param name="username"></param>
    /// <param name="password"></param>
    /// <param name="projectId"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public async Task<SecureShellKey> RegenerateSecureShellKey(string username, string password, long projectId)
    {
        var clusterAuthenticationCredentials = (await _unitOfWork.ClusterAuthenticationCredentialsRepository.GetAllByUserNameAsync(username, _logger)).Where(
            w => 
                 w.AuthenticationType != ClusterAuthenticationCredentialsAuthType.PrivateKeyInSshAgent &&
                 w.ClusterProjectCredentials.Any(a => a.ClusterProject.ProjectId == projectId));

        if (!clusterAuthenticationCredentials.Any()) throw new InvalidRequestException("HPCIdentityNotFound");

        _logger.LogInformation($"Recreating SSH key for user {username}.");

        var modificationDate = DateTime.UtcNow;
        SSHGenerator sshGenerator = new(_logger);
        var passphrase = StringUtils.GetRandomString();
        var secureShellKey = sshGenerator.GetEncryptedSecureShellKey(username, passphrase);

        foreach (var credentials in clusterAuthenticationCredentials)
        {
            credentials.PrivateKey = secureShellKey.PrivateKeyPEM;
            credentials.PrivateKeyPassphrase = passphrase;
            credentials.PublicKeyFingerprint = secureShellKey.PublicKeyFingerprint;
            credentials.CipherType = secureShellKey.CipherType;
            credentials.ClusterProjectCredentials.ForEach(cpc =>
            {
                cpc.IsDeleted = false;
                cpc.ModifiedAt = modificationDate;
                cpc.ClusterProject.Project.ModifiedAt = modificationDate;
            });
            await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(credentials);
        }

        _unitOfWork.Save();
        return secureShellKey;
    }

    /// <summary>
    ///     Removes encrypted SSH key
    /// </summary>
    /// <param name="username"></param>
    /// <param name="projectId"></param>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public async Task RemoveSecureShellKey(string username, long projectId)
    {
        var clusterAuthenticationCredentials = await _unitOfWork.ClusterAuthenticationCredentialsRepository.GetAllByUserNameAsync(username, _logger);

        var list = clusterAuthenticationCredentials.ToList();
        
        clusterAuthenticationCredentials = clusterAuthenticationCredentials.Where(
            w => 
                 !w.IsDeleted &&
                 w.ClusterProjectCredentials.Any(a => a.ClusterProject.ProjectId == projectId)).ToList();

        if (!clusterAuthenticationCredentials.Any()) throw new InvalidRequestException("HPCIdentityNotFound");


        var modificationDate = DateTime.UtcNow;
        _logger.LogInformation($"Removing SSH key for user {clusterAuthenticationCredentials.First().Username}.");
        foreach (var credentials in clusterAuthenticationCredentials)
        {
            credentials.IsDeleted = true;
            credentials.ClusterProjectCredentials.ForEach(cpc =>
            {
                cpc.IsDeleted = true;
                cpc.ModifiedAt = modificationDate;
                cpc.ClusterProject.Project.ModifiedAt = modificationDate;
            });
            await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(credentials);
        }

        _unitOfWork.Save();
    }

    public async Task<SecureShellKey> RegenerateSecureShellKey(string username, string password, long projectId, bool isAdministrator, long? ownerUserId = null)
    {
        // ownerUserId is set for projects with one-to-one mapping: a user may touch only their own account there.
        var clusterAuthenticationCredentials = (await _unitOfWork.ClusterAuthenticationCredentialsRepository.GetAllByUserNameAsync(username, _logger)).Where(
            w => 
                 w.AuthenticationType != ClusterAuthenticationCredentialsAuthType.PrivateKeyInSshAgent &&
                 w.ClusterProjectCredentials.Any(a => a.ClusterProject.ProjectId == projectId &&
                                                      (isAdministrator || ownerUserId == null || a.AdaptorUserId == ownerUserId)));

        var credsList = clusterAuthenticationCredentials.ToList();

        if (!credsList.Any()) throw new InvalidRequestException("HPCIdentityNotFound");

        var modificationDate = DateTime.UtcNow;
        SSHGenerator sshGenerator = new(_logger);
        var passphrase = StringUtils.GetRandomString();
        var secureShellKey = sshGenerator.GetEncryptedSecureShellKey(username, passphrase);

        foreach (var credentials in credsList)
        {
            credentials.PrivateKey = secureShellKey.PrivateKeyPEM;
            credentials.PrivateKeyPassphrase = passphrase;
            credentials.PublicKeyFingerprint = secureShellKey.PublicKeyFingerprint;
            credentials.CipherType = secureShellKey.CipherType;
            credentials.ClusterProjectCredentials.ForEach(cpc =>
            {
                cpc.IsDeleted = false;
                cpc.ModifiedAt = modificationDate;
                cpc.ClusterProject.Project.ModifiedAt = modificationDate;
            });
            await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(credentials);
        }

        _unitOfWork.Save();
        return secureShellKey;
    }

    public async Task RemoveSecureShellKey(string username, long projectId, bool isAdministrator = false, long? ownerUserId = null)
    {
        var clusterAuthenticationCredentials = await _unitOfWork.ClusterAuthenticationCredentialsRepository.GetAllByUserNameAsync(username, _logger);
        
        // ownerUserId is set for projects with one-to-one mapping: a user may touch only their own account there.
        var filteredCredentials = clusterAuthenticationCredentials.Where(
            w => 
                 !w.IsDeleted &&
                 w.ClusterProjectCredentials.Any(a => a.ClusterProject.ProjectId == projectId &&
                                                      (isAdministrator || ownerUserId == null || a.AdaptorUserId == ownerUserId))).ToList();

        if (!filteredCredentials.Any()) throw new InvalidRequestException("HPCIdentityNotFound");

        var modificationDate = DateTime.UtcNow;

        foreach (var credentials in filteredCredentials)
        {
            credentials.IsDeleted = true;
            credentials.ClusterProjectCredentials.ForEach(cpc =>
            {
                cpc.IsDeleted = true;
                cpc.ModifiedAt = modificationDate;
                cpc.ClusterProject.Project.ModifiedAt = modificationDate;
            });
            await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(credentials);
        }

        _unitOfWork.Save();
    }

    /// <summary>
    ///     Creates credential for the specified user and saves it to the database.
    /// </summary>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public async Task<CredentialResponse> CreateCredential(string? username, string? password, ClusterAuthenticationCredentialsAuthType? authType, 
                                                           bool? generateNewKey, string? privateKey, string? passphrase, long projectId, long? adaptorUserId)
    {
        var project = _unitOfWork.ProjectRepository.GetById(projectId);
        if (project is null)
            throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        // Track whether authType was explicitly provided or auto-resolved
        bool authTypeWasAutoResolved = authType == null;

        // Resolve AuthType if not provided
        if (authType == null)
        {
            var preferredAuthType = _unitOfWork.ClusterProjectRepository.GetAll()
                .Where(x => x.ProjectId == projectId && !x.IsDeleted)
                .Select(x => (ClusterAuthenticationCredentialsAuthType?)x.PreferredAuthType)
                .FirstOrDefault();

            if (preferredAuthType.HasValue && preferredAuthType.Value != ClusterAuthenticationCredentialsAuthType.Unknown)
            {
                authType = preferredAuthType.Value;
            }
            else if (!string.IsNullOrEmpty(_httpContextKeys.Context.SshCaToken) || SshCaSettings.UseCertificateAuthorityForAuthentication)
            {
                authType = ClusterAuthenticationCredentialsAuthType.SshCertificate;
            }
            else
            {
                authType = ClusterAuthenticationCredentialsAuthType.PrivateKey; // Default fallback
            }
            _logger.LogInformation($"AuthType not provided, using resolved type: {authType}");
        }

        // If the auth type is Unknown, map to FirecRestIdpViaExpirio if cluster is FirecREST
        if (authType == ClusterAuthenticationCredentialsAuthType.Unknown)
        {
            var hasFirecrest = _unitOfWork.ClusterProjectRepository.AsQueryable()
                .Include(x => x.Cluster)
                .Where(x => x.ProjectId == projectId && !x.IsDeleted && x.Cluster != null)
                .Any(x => (x.Cluster.SchedulerType & SchedulerType.FirecRestSlurm) == SchedulerType.FirecRestSlurm);
            if (hasFirecrest)
            {
                authType = ClusterAuthenticationCredentialsAuthType.FirecRestIdpViaExpirio;
                _logger.LogInformation($"Cluster uses FirecREST scheduler. Mapping Unknown PreferredAuthType to: {authType}");
            }
        }

        string keyCommentUsername = "heappe-user";
        if (adaptorUserId.HasValue)
        {
            var adaptorUser = _unitOfWork.AdaptorUserRepository.GetById(adaptorUserId.Value);
            if (adaptorUser != null && !string.IsNullOrEmpty(adaptorUser.Username))
            {
                keyCommentUsername = adaptorUser.Username;
            }
            else if (adaptorUser != null && !string.IsNullOrEmpty(adaptorUser.Email))
            {
                keyCommentUsername = adaptorUser.Email;
            }
        }

        SecureShellKey? preGeneratedKey = null;
        if (authType.HasValue && 
            authType.Value != ClusterAuthenticationCredentialsAuthType.FirecRestIdpViaExpirio &&
            authType.Value != ClusterAuthenticationCredentialsAuthType.Unknown &&
            authType.Value != ClusterAuthenticationCredentialsAuthType.Kerberos &&
            authType.Value != ClusterAuthenticationCredentialsAuthType.Password)
        {
            SSHGenerator sshGenerator = new(_logger);
            if (generateNewKey == true || (generateNewKey == null && string.IsNullOrEmpty(privateKey)))
            {
                preGeneratedKey = sshGenerator.GetEncryptedSecureShellKey(keyCommentUsername, passphrase);
            }
            else if (!string.IsNullOrEmpty(privateKey))
            {
                preGeneratedKey = SSHGenerator.GetPublicKeyFromPrivateKey(new ClusterAuthenticationCredentials
                {
                    Username = keyCommentUsername,
                    PrivateKey = privateKey,
                    PrivateKeyPassphrase = passphrase,
                    CipherType = sshGenerator.CipherType
                });
                preGeneratedKey.PrivateKeyPEM = privateKey;
                preGeneratedKey.Passphrase = passphrase;
            }
        }

        // Resolve Username if not provided
        if (string.IsNullOrEmpty(username))
        {
            _logger.LogInformation("Username not provided, attempting automatic resolution.");
            username = await ResolveUsernameFromContextAsync(adaptorUserId, project, preGeneratedKey?.PublicKeyInAuthorizedKeysFormat);

            if (string.IsNullOrEmpty(username))
            {
                 throw new InputValidationException("UsernameResolutionFailed");
            }
            
            _logger.LogInformation($"Resolved username: {username}");

            // Username synchronization - if the username has changed in the external system, update it in HEAppE
            if (adaptorUserId != null)
            {
                await SynchronizeCredentialsAsync(projectId, adaptorUserId);
            }
        }

        var existingCredentials = await 
            _unitOfWork.ClusterAuthenticationCredentialsRepository
                .GetAuthenticationCredentialsForUsernameAndProject(username, projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, logger: _logger);
        if (existingCredentials.Any())
        {
            //return existing credential with same type or throw exception
            var existingWithSameType = existingCredentials.FirstOrDefault(x => x.AuthenticationType == authType.Value);
            if (existingWithSameType != null)
                return CreateCredentialResponse(existingWithSameType, adaptorUserId);

            // When authType was auto-resolved (not explicitly provided), return existing credential
            // regardless of type mismatch to avoid blocking auto-provisioning flows
            if (authTypeWasAutoResolved)
            {
                var existingCredential = existingCredentials.First();
                _logger.LogWarning($"AuthType was auto-resolved to '{authType}' but existing credential for user '{LogSanitizer.Sanitize(username)}' " +
                    $"has type '{existingCredential.AuthenticationType}'. Returning existing credential (ID: {existingCredential.Id}).");
                return CreateCredentialResponse(existingCredential, adaptorUserId);
            }

            throw new InvalidRequestException("HPCIdentityAlreadyExistsWithDifferentType");
        }

        return await CreateCredential(username, password, project, adaptorUserId, authType.Value, generateNewKey, privateKey, passphrase, preGeneratedKey);
    }

    private CredentialResponse CreateCredentialResponse(ClusterAuthenticationCredentials clusterCredentials, long? adaptorUserId)
    {
        if (!string.IsNullOrEmpty(clusterCredentials.PrivateKey) &&
            clusterCredentials.AuthenticationType is ClusterAuthenticationCredentialsAuthType.PrivateKeyInSshAgent
                                                 or ClusterAuthenticationCredentialsAuthType.PrivateKeyInVaultAndInSshAgent
                                                 or ClusterAuthenticationCredentialsAuthType.Unknown)
        {
            clusterCredentials.AuthenticationType = ClusterAuthenticationCredentialsAuthType.PrivateKey;
        }

        var response = CredentialResponse.GetCredential(clusterCredentials, adaptorUserId);
        if (!string.IsNullOrEmpty(clusterCredentials.PrivateKey) &&
            (string.IsNullOrEmpty(response.PublicKeyExt) || string.IsNullOrEmpty(response.PublicKeyFingerprint)))
        {
            try
            {
                var derived = SSHGenerator.GetPublicKeyFromPrivateKey(clusterCredentials);
                if (derived != null)
                {
                    if (string.IsNullOrEmpty(response.PublicKeyExt) && !string.IsNullOrEmpty(derived.PublicKeyInAuthorizedKeysFormat))
                    {
                        response.PublicKeyExt = derived.PublicKeyInAuthorizedKeysFormat;
                        if (derived.PublicKeyInAuthorizedKeysFormat.Length <= 200)
                        {
                            clusterCredentials.PublicKey = derived.PublicKeyInAuthorizedKeysFormat;
                        }
                    }
                    if (string.IsNullOrEmpty(response.PublicKeyFingerprint) && !string.IsNullOrEmpty(derived.PublicKeyFingerprint))
                    {
                        response.PublicKeyFingerprint = derived.PublicKeyFingerprint;
                        if (derived.PublicKeyFingerprint.Length <= 200)
                        {
                            clusterCredentials.PublicKeyFingerprint = derived.PublicKeyFingerprint;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, $"Failed to derive public key for credential {clusterCredentials.Id} ({LogSanitizer.Sanitize(clusterCredentials.Username)}).");
            }
        }

        if (string.IsNullOrEmpty(response.PublicKeyFingerprint) && !string.IsNullOrEmpty(response.PublicKeyExt))
        {
            var fingerprint = SSHGenerator.ComputeFingerprintFromAuthorizedKeys(response.PublicKeyExt);
            if (!string.IsNullOrEmpty(fingerprint))
            {
                response.PublicKeyFingerprint = fingerprint;
                if (fingerprint.Length <= 200)
                {
                    clusterCredentials.PublicKeyFingerprint = fingerprint;
                }
            }
        }

        return response;
    }

    private async Task<CredentialResponse> CreateCredential(string username, string? password, Project project, long? adaptorUserId, 
                                                        ClusterAuthenticationCredentialsAuthType authType, bool? generateNewKey, string? privateKey, string? passphrase, SecureShellKey? preGeneratedKey = null)
    {
        _logger.LogInformation($"Creating credential for user {LogSanitizer.Sanitize(username)} for project {LogSanitizer.Sanitize(project.Name)}.");
        var clusterProjects = _unitOfWork.ClusterProjectRepository.GetAll().Where(x => x.ProjectId == project.Id && !x.IsDeleted)
            .ToList();
        if (!clusterProjects.Any()) 
            throw new InvalidRequestException("ProjectNoAssignToCluster", project.Id);

        SecureShellKey secureShellKey = preGeneratedKey;
        bool isGenerated = false;
        if (secureShellKey == null &&
            authType != ClusterAuthenticationCredentialsAuthType.FirecRestIdpViaExpirio &&
            authType != ClusterAuthenticationCredentialsAuthType.Unknown &&
            authType != ClusterAuthenticationCredentialsAuthType.Kerberos &&
            authType != ClusterAuthenticationCredentialsAuthType.Password)
        {
            SSHGenerator sshGenerator = new(_logger);
            if (generateNewKey == true || (generateNewKey == null && string.IsNullOrEmpty(privateKey)))
            {
                secureShellKey = sshGenerator.GetEncryptedSecureShellKey(username, passphrase);
                isGenerated = true;
            }
            else
            {
                isGenerated = false;
                secureShellKey = SSHGenerator.GetPublicKeyFromPrivateKey(new ClusterAuthenticationCredentials
                {
                    Username = username,
                    PrivateKey = privateKey,
                    PrivateKeyPassphrase = passphrase,
                    CipherType = sshGenerator.CipherType
                });
                secureShellKey.PrivateKeyPEM = privateKey;
                secureShellKey.Passphrase = passphrase;
            }
        }
        else if (preGeneratedKey != null)
        {
            isGenerated = generateNewKey == true || (generateNewKey == null && string.IsNullOrEmpty(privateKey));
        }

        var userCredentials = CreateClusterAuthenticationCredentials(authType, username, password, secureShellKey,
            passphrase, clusterProjects.FirstOrDefault()?.Cluster, isGenerated);

        foreach (var clusterProject in clusterProjects)
        {
            userCredentials.ClusterProjectCredentials.Add(
                CreateClusterProjectCredentials(clusterProject, userCredentials, adaptorUserId == null, false, adaptorUserId));
            _logger.LogInformation($"Creating new SSH key for project {project.Id} on cluster {clusterProject.ClusterId}.");
        }

        project.ModifiedAt = DateTime.UtcNow;
        _unitOfWork.ProjectRepository.Update(project);

        _unitOfWork.ClusterAuthenticationCredentialsRepository.Insert(userCredentials);
        await _unitOfWork.SaveAsync();

        var vaultConnector = new VaultConnector(_logger);
        bool vaultSuccess = await vaultConnector.SetClusterAuthenticationCredentialsAsync(userCredentials.ExportVaultData());

        if (!vaultSuccess)
        {
            _logger.LogWarning("Failed to set user credentials in the vault. Rolling back database insert.");
            _unitOfWork.ClusterAuthenticationCredentialsRepository.Delete(userCredentials);
            await _unitOfWork.SaveAsync();
            throw new SecureVaultException("ConnectionFailed");
        }

        return CreateCredentialResponse(userCredentials, adaptorUserId);
    }

    /// <summary>
    ///     Returns a list of credentials for the specified project
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="adaptorUserId"></param>
    /// <returns></returns>
    public async Task<List<CredentialResponse>> GetCredentials(long projectId, long? adaptorUserId, bool isAdministrator)
    {
        if (!isAdministrator && adaptorUserId != null)
        {
            await SynchronizeCredentialsAsync(projectId, adaptorUserId);
        }

        var project = _unitOfWork.ProjectRepository.GetById(projectId);
        if (project is null)
        {
            _logger.LogError($"Project with ID {projectId} not found or has already ended.");
            throw new RequestedObjectDoesNotExistException("ProjectNotFound");
        }

        if (project.IsOneToOneMapping)
        {
            _logger.LogInformation($"Project with ID {projectId} is one-to-one mapping, returning only service account credentials for user {adaptorUserId}.");
        }
        else
        {
            _logger.LogInformation($"Project with ID {projectId} is not one-to-one mapping, returning all credentials for project.");
        }
        
        var projectCredentials = await _unitOfWork.ClusterAuthenticationCredentialsRepository.GetClusterProjectCredentials(projectId, adaptorUserId, isAdministrator);
        
        return projectCredentials
            .Where(cpc => !cpc.IsDeleted && !cpc.ClusterAuthenticationCredentials.IsDeleted)
            .Select(cpc => CreateCredentialResponse(cpc.ClusterAuthenticationCredentials, cpc.AdaptorUserId))
            .DistinctBy(x => new { x.Username, x.AdaptorUserId })
            .ToList();
    }

/*
    public async Task<List<CredentialResponse>> ModifyCredential(string username, string? password, ClusterAuthenticationCredentialsAuthType authType, bool? generateNewKey, 
                                                                  string? privateKey, string? passphrase, long projectId, long? adaptorUserId, bool isAdministrator)
    {
        var clusterAuthenticationCredentials = (await _unitOfWork.ClusterAuthenticationCredentialsRepository.GetAllByUserNameAsync(username)).Where(
            w => 
                 w.AuthenticationType != ClusterAuthenticationCredentialsAuthType.PrivateKeyInSshAgent &&
                 w.ClusterProjectCredentials.Any(a => a.ClusterProject.ProjectId == projectId));

        var credsList = clusterAuthenticationCredentials.ToList();

        if (!credsList.Any()) 
            throw new InvalidRequestException("HPCIdentityNotFound");

        _logger.Info($"Modifying credentials for user {username}.");

        var modificationDate = DateTime.UtcNow;
        SecureShellKey secureShellKey = null;
        if(authType != ClusterAuthenticationCredentialsAuthType.Kerberos)
        {
            SSHGenerator sshGenerator = new();
            passphrase = StringUtils.GetRandomString();
            secureShellKey = sshGenerator.GetEncryptedSecureShellKey(username, passphrase);
        }

        foreach (var credentials in credsList)
        {
            credentials.AuthenticationType = authType;
            //if(authType != ClusterAuthenticationCredentialsAuthType.Kerberos)
            {
                credentials.PrivateKeyPassphrase = passphrase;
                credentials.PrivateKey = secureShellKey.PrivateKeyPEM;
                credentials.PublicKeyFingerprint = secureShellKey.PublicKeyFingerprint;
                credentials.CipherType = secureShellKey.CipherType;
            }

            credentials.ClusterProjectCredentials.ForEach(cpc =>
            {
                cpc.IsDeleted = false;
                cpc.ModifiedAt = modificationDate;
                cpc.ClusterProject.Project.ModifiedAt = modificationDate;
            });
            await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(credentials);
        }

        _unitOfWork.Save();
        return credsList
                .Where(x => !x.IsDeleted)
                .Select(CredentialResponse.GetCredential)
                .DistinctBy(x => x.Username)
                .ToList();
    }
*/
    public async Task<List<CredentialResponse>> ModifyCredential(string oldUsername, string newUsername, string newPassword, long projectId, 
                                                                 long? adaptorUserId, bool isAdministrator)
    {
        var project = _unitOfWork.ProjectRepository.GetById(projectId);
        if (project is null)
        {
            _logger.LogError($"Project with ID {projectId} not found or has already ended.");
            throw new RequestedObjectDoesNotExistException("ProjectNotFound");
        }
        
        if (isAdministrator)
        {
            _logger.LogInformation($"Administrator is renaming credentials for project ID {projectId}. Mapping check bypassed.");
        }
        else if (project.IsOneToOneMapping)
        {
            _logger.LogInformation($"Project with ID {projectId} is one-to-one mapping, returning only service account credentials for user {adaptorUserId}.");
        }
        else
        {
            _logger.LogInformation($"Project with ID {projectId} is not one-to-one mapping, returning all SSH keys for project.");
        }
        
        var credentials = (await _unitOfWork.ClusterAuthenticationCredentialsRepository
                .GetAuthenticationCredentialsProject(oldUsername, projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, isAdministrator: isAdministrator, logger: _logger))
                .Where(x => !x.IsDeleted)
                .ToList();

        foreach (var cred in credentials)
        {
            cred.Username = newUsername;
            cred.Password = newPassword;
            await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(cred);
            _logger.LogInformation($"Renamed ClusterAuthenticationCredentials ID '{cred.Id}' username to '{LogSanitizer.Sanitize(newUsername)}'.");
        }

        await _unitOfWork.SaveAsync();

        return credentials
                .Select(x => CreateCredentialResponse(x, adaptorUserId))
                .ToList();
    }

    public async Task RemoveCredential(string username, long projectId, long? adaptorUserId = null, bool isAdministrator = false)
    {
        var clusterAuthenticationCredentials = await _unitOfWork.ClusterAuthenticationCredentialsRepository.GetAllByUserNameAsync(username, _logger);

        var filteredCredentials = clusterAuthenticationCredentials.Where(
            w => 
                 w.ClusterProjectCredentials.Any(a => a.ClusterProject.ProjectId == projectId && (isAdministrator || adaptorUserId == null || a.AdaptorUserId == adaptorUserId))).ToList();

        if (!filteredCredentials.Any()) 
            throw new InvalidRequestException("HPCIdentityNotFound");

        var modificationDate = DateTime.UtcNow;
        _logger.LogInformation($"Removing credentials for user {filteredCredentials.First().Username}.");
        foreach (var credentials in filteredCredentials)
        {
            credentials.IsDeleted = true;
            credentials.ClusterProjectCredentials.ForEach(cpc =>
            {
                cpc.IsDeleted = true;
                cpc.ModifiedAt = modificationDate;
                cpc.ClusterProject.Project.ModifiedAt = modificationDate;
            });
            await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(credentials);
        }

        _unitOfWork.Save();
    }

    public async Task<List<ClusterInitReport>> InitializeClusterScriptDirectory(long projectId,
        bool overwriteExistingProjectRootDirectory, long? adaptorUserId, string username, bool isAdministrator = false)
    {
        var project = _unitOfWork.ProjectRepository.GetByIdWithClusterProjects(projectId);
        if (project == null) 
            throw new RequestedObjectDoesNotExistException("ProjectNotFound", projectId);
        
        List<ClusterAuthenticationCredentials> clusterAuthenticationCredentials = new();

        if (!string.IsNullOrEmpty(username))
        {
            var specificCreds = await _unitOfWork.ClusterAuthenticationCredentialsRepository
                .GetAuthenticationCredentialsProject(username, projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, logger: _logger, isAdministrator: isAdministrator);
            
            clusterAuthenticationCredentials.AddRange(specificCreds);
        }
        else
        {
            if (isAdministrator)
            {
                clusterAuthenticationCredentials.AddRange(
                    await _unitOfWork.ClusterAuthenticationCredentialsRepository
                        .GetAuthenticationCredentialsProject(projectId, requireIsInitialized: false, adaptorUserId: null, logger: _logger, isAdministrator: true));
            }
            else
            {
                if (project.IsOneToOneMapping)
                {
                     clusterAuthenticationCredentials.AddRange(
                            await _unitOfWork.ClusterAuthenticationCredentialsRepository
                                .GetAuthenticationCredentialsProject(projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, logger: _logger, isAdministrator: false));
                }
                else
                {
                    clusterAuthenticationCredentials.AddRange(
                        await _unitOfWork.ClusterAuthenticationCredentialsRepository
                            .GetAuthenticationCredentialsProject(projectId, requireIsInitialized: false, adaptorUserId: null, logger: _logger, isAdministrator: false));
                }
            }
        }

        if (!clusterAuthenticationCredentials.Any())
            throw new RequestedObjectDoesNotExistException("NotExistingPublicKey");

        Dictionary<Cluster, ClusterInitReport> clusterInitReports = new();

        foreach (var clusterAuthCredentials in clusterAuthenticationCredentials.DistinctBy(x => x.Id).OrderBy(x => x.Username))
        {
            foreach (var clusterProjectCredential in clusterAuthCredentials.ClusterProjectCredentials
                         .Where(x => !x.IsDeleted && x.ClusterProject.ProjectId == projectId)
                         .OrderByDescending(x => x.IsServiceAccount))
            {
                var cluster = clusterProjectCredential.ClusterProject.Cluster;
                var localBasepath = clusterProjectCredential.ClusterProject.ScratchStoragePath;
                
                var scheduler = SchedulerFactory.GetInstance(cluster.SchedulerType)
                    .CreateScheduler(cluster, project, _sshCertificateAuthorityService, adaptorUserId, _expirioService, _expirioToken, _logger);
                
                string path = Path.Combine(project.AccountingString, _scripts.InstanceIdentifierPath); 
                
                var isInitialized = await scheduler.InitializeClusterScriptDirectoryAsync(path, overwriteExistingProjectRootDirectory, localBasepath,
                    cluster, clusterAuthCredentials, clusterProjectCredential.IsServiceAccount, _httpContextKeys.Context.SshCaToken, _expirioToken);

                if (clusterAuthCredentials.IsGenerated)
                    clusterProjectCredential.IsInitialized = isInitialized;

                clusterProjectCredential.IsInitialized = isInitialized;            
                
                if (!clusterInitReports.ContainsKey(cluster))
                {
                    clusterInitReports.Add(cluster, new ClusterInitReport { Cluster = cluster });
                }

                if (isInitialized)
                {
                    clusterInitReports[cluster].NumberOfInitializedAccounts++;
                    _logger.LogInformation($"Initialized cluster script directory for project {project.Id} on cluster {cluster.Id} with account {clusterAuthCredentials.Username}.");
                }
                else
                {
                    clusterInitReports[cluster].NumberOfNotInitializedAccounts++;
                    _logger.LogError($"Initialization of cluster script directory failed for project {project.Id} on cluster {cluster.Id} with account {clusterAuthCredentials.Username}.");
                }
            }
        }

        if (clusterInitReports.Count > 0)
                _unitOfWork.Save();
        
        return clusterInitReports.Values.ToList();
    }
    public async Task<List<ClusterAccessReport>> TestClusterAccessForAccount(long projectId, string username, long? adaptorUserId, bool isAdministrator = false)
    {
        List<ClusterAccessReport> clusterAccountAccess = new();
        List<ClusterAuthenticationCredentials> clusterAuthenticationCredentials = new();

        if (!string.IsNullOrEmpty(username))
        {
            var specificCreds = await _unitOfWork.ClusterAuthenticationCredentialsRepository
                .GetAuthenticationCredentialsProject(username, projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, logger: _logger, isAdministrator: isAdministrator);
            clusterAuthenticationCredentials.AddRange(specificCreds);
        }
        else
        {
            clusterAuthenticationCredentials.AddRange(
                await _unitOfWork.ClusterAuthenticationCredentialsRepository
                    .GetAuthenticationCredentialsProject(projectId, requireIsInitialized: false, adaptorUserId: isAdministrator ? null : adaptorUserId, logger: _logger, isAdministrator: isAdministrator));
        }

        var targetCredentials = clusterAuthenticationCredentials
            .Where(w =>
                !w.IsDeleted &&
                w.ClusterProjectCredentials.Any(a => a.ClusterProject.ProjectId == projectId))
            .ToList();

        if (!targetCredentials.Any()) throw new InvalidRequestException("HPCIdentityNotFound");

        foreach (var clusterAuthCredentials in targetCredentials.Where(x => !x.IsDeleted).DistinctBy(x => x.Username))
        {
            foreach (var clusterProjectCredential in clusterAuthCredentials.ClusterProjectCredentials
                         .Where(x => !x.IsDeleted && x.ClusterProject.ProjectId == projectId)
                         .DistinctBy(x => x.ClusterProject))
            {
                var cluster = clusterProjectCredential.ClusterProject.Cluster;
                var project = clusterProjectCredential.ClusterProject.Project;

                var scheduler = SchedulerFactory.GetInstance(cluster.SchedulerType)
                    .CreateScheduler(cluster, project, _sshCertificateAuthorityService, adaptorUserId: null, _expirioService, _expirioToken, _logger);
                
                var status = await scheduler.TestClusterAccessForAccountAsync(cluster, clusterAuthCredentials,
                    _httpContextKeys.Context.SshCaToken, _expirioToken);
                
                if (!status.Item1)
                {
                    _logger.LogInformation(
                        $"Test cluster access failed for project {project.Id} on cluster {cluster.Id} with account {clusterAuthCredentials.Username}. Error: {status.Item2}");
                    clusterAccountAccess.Add(new ClusterAccessReport 
                    { 
                        Cluster = cluster, 
                        IsClusterAccessible = false
                    });
                }
                else
                {
                    _logger.LogInformation(
                        $"Test cluster access succeeded for project {project.Id} on cluster {cluster.Id} with account {clusterAuthCredentials.Username}. Message: {status.Item2}");
                    clusterAccountAccess.Add(new ClusterAccessReport 
                    { 
                        Cluster = cluster, 
                        IsClusterAccessible = true 
                    });
                }
            }
        }
        
        _logger.LogInformation($"Tested cluster access for project {projectId} with username {LogSanitizer.Sanitize(username)} (Admin: {isAdministrator}) with results: {LogSanitizer.Sanitize(string.Join(", ", clusterAccountAccess.Select(x => $"{x.Cluster.Name}: {x.IsClusterAccessible}")))}");
        return clusterAccountAccess;
    }

    public async Task<List<ClusterAccountStatus>> ClusterAccountStatus(long projectId, string username,
        long? adaptorUserId, bool isAdministrator = false)
    {
        List<ClusterAccountStatus> clusterAccountStatusList = new();
        List<ClusterAuthenticationCredentials> clusterAuthenticationCredentials = new();

        if (!string.IsNullOrEmpty(username))
        {
            var specificCreds = await _unitOfWork.ClusterAuthenticationCredentialsRepository
                .GetAuthenticationCredentialsProject(username, projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, logger: _logger, isAdministrator: isAdministrator);
            clusterAuthenticationCredentials.AddRange(specificCreds);
        }
        else
        {
            clusterAuthenticationCredentials.AddRange(
                await _unitOfWork.ClusterAuthenticationCredentialsRepository
                    .GetAuthenticationCredentialsProject(projectId, requireIsInitialized: false, adaptorUserId: isAdministrator ? null : adaptorUserId, logger: _logger, isAdministrator: isAdministrator));
        }

        var targetCredentials = clusterAuthenticationCredentials
            .Where(w => w.ClusterProjectCredentials.Any(a => a.ClusterProject.ProjectId == projectId))
            .ToList();

        if (!targetCredentials.Any()) throw new InvalidRequestException("HPCIdentityNotFound");
        
        foreach (var clusterAuthCredentials in targetCredentials.Where(x => !x.IsDeleted).DistinctBy(x => x.Username))
        {
            foreach (var clusterProjectCredential in clusterAuthCredentials.ClusterProjectCredentials
                         .Where(x => !x.IsDeleted && x.ClusterProject.ProjectId == projectId)
                         .DistinctBy(x => x.ClusterProject))
            {
                var cluster = clusterProjectCredential.ClusterProject.Cluster;
                var project = clusterProjectCredential.ClusterProject.Project;

                clusterAccountStatusList.Add(new ClusterAccountStatus
                {
                    Cluster = cluster,
                    Project = project,
                    IsInitialized = clusterProjectCredential.IsInitialized
                });
            }
        }
        
        return clusterAccountStatusList;
    }

    /// <summary>
    ///     Get GetCommandTemplateParameter by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public CommandTemplateParameter GetCommandTemplateParameterById(long id)
    {
        return _unitOfWork.CommandTemplateParameterRepository.GetById(id)
               ?? throw new RequestedObjectDoesNotExistException("CommandTemplateParameterNotFound", id);
    }

    /// <summary>
    ///     Create command template parameter
    /// </summary>
    /// <param name="modelIdentifier"></param>
    /// <param name="modelQuery"></param>
    /// <param name="modelDescription"></param>
    /// <param name="modelCommandTemplateId"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    /// <exception cref="InputValidationException"></exception>
    /// <exception cref="InvalidRequestException"></exception>
    public CommandTemplateParameter CreateCommandTemplateParameter(string modelIdentifier, string modelQuery,
        string modelDescription, long modelCommandTemplateId, bool isVisible = true)
    {
        var commandTemplate = _unitOfWork.CommandTemplateRepository.GetById(modelCommandTemplateId);
        if (commandTemplate is null) throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound");

        //if is not static
        if (commandTemplate.CreatedFrom is not null) throw new InvalidRequestException("CommandTemplateNotStatic");

        //if identifier already exists in command template
        if (commandTemplate.TemplateParameters.Exists(x => x.Identifier == modelIdentifier))
            throw new InputValidationException("CommandTemplateAlreadyParameterExists");

        CommandTemplateParameter commandTemplateParameter = new()
        {
            Identifier = modelIdentifier,
            Query = modelQuery,
            Description = modelDescription,
            CommandTemplate = commandTemplate,
            CommandTemplateId = commandTemplate.Id,
            CreatedAt = DateTime.UtcNow,
            IsVisible = isVisible
        };

        _unitOfWork.CommandTemplateParameterRepository.Insert(commandTemplateParameter);
        AddCommandTemplateParameterToCommandTemplate(commandTemplate, commandTemplateParameter);
        _unitOfWork.Save();

        return commandTemplateParameter;
    }

    /// <summary>
    ///     Modify command template parameter
    /// </summary>
    /// <param name="modelId"></param>
    /// <param name="modelIdentifier"></param>
    /// <param name="modelQuery"></param>
    /// <param name="modelDescription"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    /// <exception cref="InputValidationException"></exception>
    /// <exception cref="InvalidRequestException"></exception>
    public CommandTemplateParameter ModifyCommandTemplateParameter(long id, string modelIdentifier, string modelQuery,
        string modelDescription)
    {
        var commandTemplateParameter = _unitOfWork.CommandTemplateParameterRepository.GetById(id);
        if (commandTemplateParameter is null)
            throw new RequestedObjectDoesNotExistException("CommandTemplateParameterNotFound", id);

        if (commandTemplateParameter.CommandTemplate.IsDeleted)
            throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound");

        //if is not static
        if (commandTemplateParameter.CommandTemplate.CreatedFrom is not null)
            throw new InvalidRequestException("CommandTemplateNotStatic");

        //if identifier already exists in command template
        if (!commandTemplateParameter.CommandTemplate.TemplateParameters.Exists(x => x.Identifier == modelIdentifier))
        {
            var previousIdentifier = commandTemplateParameter.Identifier;
            commandTemplateParameter.Identifier = modelIdentifier;
            ModifyCommandTemplateParameterFromCommandTemplate(commandTemplateParameter.CommandTemplate,
                commandTemplateParameter, previousIdentifier);
        }

        commandTemplateParameter.Query = modelQuery;
        commandTemplateParameter.Description = modelDescription;
        commandTemplateParameter.ModifiedAt = DateTime.UtcNow;

        _unitOfWork.CommandTemplateParameterRepository.Update(commandTemplateParameter);
        _unitOfWork.Save();

        return commandTemplateParameter;
    }

    /// <summary>
    ///     Remove command template parameter
    /// </summary>
    /// <param name="modelId"></param>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    /// <exception cref="InputValidationException"></exception>
    /// <exception cref="InvalidRequestException"></exception>
    public void RemoveCommandTemplateParameter(long id)
    {
        var commandTemplateParameter = _unitOfWork.CommandTemplateParameterRepository.GetById(id);
        if (commandTemplateParameter is null)
            throw new RequestedObjectDoesNotExistException("CommandTemplateParameterNotFound", id);

        if (commandTemplateParameter.CommandTemplate.IsDeleted)
            throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound");

        //if is not static
        if (commandTemplateParameter.CommandTemplate.CreatedFrom is not null)
            throw new InvalidRequestException("CommandTemplateNotStatic");

        RemoveCommandTemplateParameterFromCommandTemplate(commandTemplateParameter.CommandTemplate,
            commandTemplateParameter);
        commandTemplateParameter.IsEnabled = false;
        commandTemplateParameter.ModifiedAt = DateTime.UtcNow;
        commandTemplateParameter.IsVisible = false;
        _unitOfWork.Save();
    }

    /// <summary>
    ///     List command templates
    /// </summary>
    /// <param name="projectId"></param>
    /// <returns></returns>
    public List<CommandTemplate> ListCommandTemplates(long projectId)
    {
        return _unitOfWork.CommandTemplateRepository.GetCommandTemplatesByProjectId(projectId)
            .Where(x => !x.IsDeleted)
            .ToList();
    }

    /// <summary>
    ///     Get cluster by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public Cluster GetClusterById(long id, ClusterDetailLevel detailLevel = ClusterDetailLevel.Full)
    {
        var cluster = _unitOfWork.ClusterRepository.GetById(id, detailLevel);

        return cluster ?? throw new RequestedObjectDoesNotExistException("ClusterNotExists", id);
    }
    
    public Cluster GetByIdWithProxyConnection(long id)
    {
        var cluster = _unitOfWork.ClusterRepository.GetByIdWithProxyConnection(id);
        return cluster ?? throw new RequestedObjectDoesNotExistException("ClusterNotExists", id);
    }

    /// <summary>
    ///     Creates a new cluster in the database and returns it
    /// </summary>
    /// <param name="name"></param>
    /// <param name="description"></param>
    /// <param name="masterNodeName"></param>
    /// <param name="schedulerType"></param>
    /// <param name="clusterConnectionProtocol"></param>
    /// <param name="timeZone"></param>
    /// <param name="port"></param>
    /// <param name="updateJobStateByServiceAccount"></param>
    /// <param name="domainName"></param>
    /// <param name="proxyConnectionId"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public async Task<Cluster> CreateCluster(string name, string description, string masterNodeName, SchedulerType schedulerType,
        ClusterConnectionProtocol clusterConnectionProtocol,
        string timeZone, int? port, bool updateJobStateByServiceAccount, string domainName,
        long? proxyConnectionId, Dictionary<string, string>? customConfiguration, Dictionary<string, bool>? customConfigurationVaultToggles)
    {
        if (proxyConnectionId.HasValue)
        {
            var proxyConnection = _unitOfWork.ClusterProxyConnectionRepository.GetById((long)proxyConnectionId) ??
                throw new RequestedObjectDoesNotExistException("ProxyConnectionNotFound", proxyConnectionId);
        }

        if (schedulerType.HasFlag(SchedulerType.FirecRestSlurm))
        {
            if (clusterConnectionProtocol == ClusterConnectionProtocol.None)
                clusterConnectionProtocol = ClusterConnectionProtocol.Https;
        }

        var secretsToSave = new Dictionary<string, string>();
        if (customConfigurationVaultToggles != null && customConfiguration != null)
        {
            foreach (var key in customConfigurationVaultToggles.Keys)
            {
                if (customConfigurationVaultToggles[key] && customConfiguration.TryGetValue(key, out var val))
                {
                    if (!string.IsNullOrEmpty(val))
                    {
                        secretsToSave[key] = val;
                    }
                    customConfiguration[key] = "";
                }
            }
        }

        var cluster = new Cluster
        {
            Name = name,
            Description = description,
            MasterNodeName = masterNodeName,
            SchedulerType = schedulerType,
            ConnectionProtocol = clusterConnectionProtocol,
            TimeZone = timeZone,
            Port = port,
            UpdateJobStateByServiceAccount = updateJobStateByServiceAccount,
            DomainName = domainName,
            ProxyConnectionId = proxyConnectionId,
            CustomConfiguration = customConfiguration,
            CustomConfigurationVaultToggles = customConfigurationVaultToggles
        };
        _unitOfWork.ClusterRepository.Insert(cluster);
        _unitOfWork.Save();

        if (secretsToSave.Count > 0)
        {
            var vaultConnector = new VaultConnector(_logger);
            await vaultConnector.SetClusterSecretsAsync(cluster.Id, secretsToSave);
        }

        return cluster;
    }

    /// <summary>
    ///     Modify existing cluster
    /// </summary>
    /// <param name="id"></param>
    /// <param name="name"></param>
    /// <param name="description"></param>
    /// <param name="masterNodeName"></param>
    /// <param name="schedulerType"></param>
    /// <param name="clusterConnectionProtocol"></param>
    /// <param name="timeZone"></param>
    /// <param name="port"></param>
    /// <param name="updateJobStateByServiceAccount"></param>
    /// <param name="domainName"></param>
    /// <param name="proxyConnectionId"></param>
    /// <param name="customConfiguration"></param>
    /// <param name="customConfigurationVaultToggles"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public async Task<Cluster> ModifyCluster(long id, string name, string description, string masterNodeName,
        SchedulerType schedulerType, ClusterConnectionProtocol clusterConnectionProtocol,
        string timeZone, int? port, bool updateJobStateByServiceAccount, string domainName,
        long? proxyConnectionId, Dictionary<string, string>? customConfiguration, Dictionary<string, bool>? customConfigurationVaultToggles)
    {
        var existingCluster = _unitOfWork.ClusterRepository.GetById(id) ??
                              throw new RequestedObjectDoesNotExistException("ClusterNotExists", id);
        if (proxyConnectionId.HasValue)
            _ = _unitOfWork.ClusterProxyConnectionRepository.GetById((long)proxyConnectionId) ??
                throw new RequestedObjectDoesNotExistException("ProxyConnectionNotFound", proxyConnectionId);

        if (schedulerType.HasFlag(SchedulerType.FirecRestSlurm))
        {
            if (clusterConnectionProtocol == ClusterConnectionProtocol.None)
                clusterConnectionProtocol = ClusterConnectionProtocol.Https;
        }

        string? GetScriptsBasePath(Dictionary<string, string>? dict)
        {
            if (dict == null) return null;
            if (dict.TryGetValue("ScriptsBasePath", out var path)) return path;
            if (dict.TryGetValue("HPCConnectionFrameworkSettings:ScriptsSettings:ScriptsBasePath", out path)) return path;
            return null;
        }

        string? NormalizePath(string? p) => p?.TrimEnd('/', '\\');

        var oldBasePath = GetScriptsBasePath(existingCluster.CustomConfiguration);
        var newBasePath = GetScriptsBasePath(customConfiguration);
        var globalBasePath = HPCConnectionFrameworkConfiguration.ScriptsSettings.ScriptsBasePath;

        var normOld = NormalizePath(oldBasePath);
        var normNew = NormalizePath(newBasePath);
        var normGlobal = NormalizePath(globalBasePath);

        bool hasOld = !string.IsNullOrEmpty(normOld);
        bool hasNew = !string.IsNullOrEmpty(normNew);

        if ((hasOld && hasNew && normOld != normNew) || 
            (!hasOld && hasNew && normGlobal != normNew) ||
            (hasOld && !hasNew && normOld != normGlobal))
        {
            var templates = _unitOfWork.CommandTemplateRepository.GetCommandTemplatesByClusterId(id);
            foreach (var template in templates)
            {
                if (string.IsNullOrEmpty(template.ExecutableFile)) continue;

                string targetPath = hasNew ? newBasePath! : globalBasePath;
                var prefixToReplace = "";

                if (hasOld && template.ExecutableFile.StartsWith(oldBasePath!))
                    prefixToReplace = oldBasePath!;
                else if (hasOld && normOld != null && template.ExecutableFile.StartsWith(normOld))
                    prefixToReplace = normOld;
                else if (hasNew && template.ExecutableFile.StartsWith(globalBasePath))
                    prefixToReplace = globalBasePath;
                else if (hasNew && normGlobal != null && template.ExecutableFile.StartsWith(normGlobal))
                    prefixToReplace = normGlobal;

                if (!string.IsNullOrEmpty(prefixToReplace))
                {
                    template.ExecutableFile = targetPath + template.ExecutableFile.Substring(prefixToReplace.Length);
                    _unitOfWork.CommandTemplateRepository.Update(template);
                }
            }
        }

        // --- Generic Custom Configuration Vault Management ---
        bool hasVaultSecrets =
            (customConfigurationVaultToggles != null && customConfigurationVaultToggles.Values.Any(v => v)) ||
            (existingCluster.CustomConfigurationVaultToggles != null && existingCluster.CustomConfigurationVaultToggles.Values.Any(v => v));

        Dictionary<string, string> existingVaultSecrets;
        Dictionary<string, string> updatedVaultSecrets;
        var vaultConnector = new VaultConnector(_logger);

        if (hasVaultSecrets)
        {
            existingVaultSecrets = await vaultConnector.GetClusterSecretsAsync(existingCluster.Id) ?? new Dictionary<string, string>();
            updatedVaultSecrets = new Dictionary<string, string>(existingVaultSecrets);
        }
        else
        {
            existingVaultSecrets = new Dictionary<string, string>();
            updatedVaultSecrets = new Dictionary<string, string>();
        }

        bool vaultSecretsModified = false;

        var allKeys = new HashSet<string>();
        if (customConfiguration != null) allKeys.UnionWith(customConfiguration.Keys);
        if (customConfigurationVaultToggles != null) allKeys.UnionWith(customConfigurationVaultToggles.Keys);
        if (existingCluster.CustomConfiguration != null) allKeys.UnionWith(existingCluster.CustomConfiguration.Keys);
        if (existingCluster.CustomConfigurationVaultToggles != null) allKeys.UnionWith(existingCluster.CustomConfigurationVaultToggles.Keys);

        foreach (var key in allKeys)
        {
            bool storeInVault = customConfigurationVaultToggles != null && 
                                customConfigurationVaultToggles.TryGetValue(key, out bool toggled) && 
                                toggled;

            string? newValue = null;
            customConfiguration?.TryGetValue(key, out newValue);

            if (storeInVault)
            {
                if (newValue == "********")
                {
                    // Leave what's in Vault
                }
                else if (string.IsNullOrEmpty(newValue))
                {
                    // Remove from Vault
                    if (updatedVaultSecrets.Remove(key))
                    {
                        vaultSecretsModified = true;
                    }
                }
                else
                {
                    // Update/add in Vault
                    updatedVaultSecrets[key] = newValue;
                    vaultSecretsModified = true;
                }

                // Ensure it is empty in DB
                if (customConfiguration != null)
                {
                    customConfiguration[key] = "";
                }
            }
            else // DB Storage
            {
                if (newValue == "********")
                {
                    // Check if it was previously stored in Vault
                    bool previouslyInVault = existingCluster.CustomConfigurationVaultToggles != null && 
                                             existingCluster.CustomConfigurationVaultToggles.TryGetValue(key, out bool prevToggled) && 
                                             prevToggled;

                    if (previouslyInVault)
                    {
                        // Restore value from Vault to DB
                        if (existingVaultSecrets.TryGetValue(key, out var vaultVal))
                        {
                            if (customConfiguration != null) customConfiguration[key] = vaultVal;
                        }
                        
                        // Remove from Vault since it is now stored in DB
                        if (updatedVaultSecrets.Remove(key))
                        {
                            vaultSecretsModified = true;
                        }
                    }
                    else
                    {
                        // Restore existing value from DB to dictionary if present
                        if (existingCluster.CustomConfiguration != null && existingCluster.CustomConfiguration.TryGetValue(key, out var existingToken))
                        {
                            if (customConfiguration != null) customConfiguration[key] = existingToken;
                        }
                    }
                }
                else if (string.IsNullOrEmpty(newValue))
                {
                    // Clear in DB and ensure removed from Vault
                    if (customConfiguration != null) customConfiguration[key] = "";
                    if (updatedVaultSecrets.Remove(key))
                    {
                        vaultSecretsModified = true;
                    }
                }
                else
                {
                    // New plain value - stored in DB as-is (already in customConfiguration)
                    // Ensure removed from Vault
                    if (updatedVaultSecrets.Remove(key))
                    {
                        vaultSecretsModified = true;
                    }
                }
            }
        }

        if (vaultSecretsModified)
        {
            if (updatedVaultSecrets.Count == 0)
            {
                await vaultConnector.DeleteClusterSecretsAsync(existingCluster.Id);
            }
            else
            {
                await vaultConnector.SetClusterSecretsAsync(existingCluster.Id, updatedVaultSecrets);
            }
        }
        // ------------------------------------------------------

        existingCluster.Name = name;
        existingCluster.Description = description;
        existingCluster.MasterNodeName = masterNodeName;
        existingCluster.SchedulerType = schedulerType;
        existingCluster.ConnectionProtocol = clusterConnectionProtocol;
        existingCluster.TimeZone = timeZone;
        existingCluster.Port = port;
        existingCluster.UpdateJobStateByServiceAccount = updateJobStateByServiceAccount;
        existingCluster.DomainName = domainName;
        existingCluster.ProxyConnectionId = proxyConnectionId;
        existingCluster.CustomConfiguration = customConfiguration;
        existingCluster.CustomConfigurationVaultToggles = customConfigurationVaultToggles;
        _unitOfWork.ClusterRepository.Update(existingCluster);
        _unitOfWork.Save();

        return existingCluster;
    }

    /// <summary>
    ///     Remove existing cluster
    /// </summary>
    /// <param name="id"></param>
    public void RemoveCluster(long id)
    {
        var existingCluster = _unitOfWork.ClusterRepository.GetById(id) ??
                              throw new RequestedObjectDoesNotExistException("ClusterNotExists", id);

        // remove cluster project references
        existingCluster.ClusterProjects.ForEach(x => RemoveProjectAssignmentToCluster(x.ProjectId, x.ClusterId));
        // soft delete cluster node types
        existingCluster.NodeTypes.ToList().ForEach(nt => RemoveClusterNodeType(nt.Id));
        // TODO - delete job specification?
        // soft delete file transfer methods
        existingCluster.FileTransferMethods.ToList().ForEach(ftm => RemoveFileTransferMethod(ftm.Id));
        // soft delete proxy connection, do not delete FirecREST proxies
        if (existingCluster.ProxyConnectionId != null && existingCluster.ProxyConnection.Type != ProxyType.FirecRest)
        {
            // soft delete the proxy only if it is used by this cluster that is being deleted
            var clusters = _unitOfWork.ClusterRepository.GetAllByClusterProxyConnectionId(id);
            if (clusters.Count() == 1 && clusters.First().Id == id)
                RemoveClusterProxyConnection(existingCluster.ProxyConnectionId.Value);
        }
        // soft delete cluster
        existingCluster.IsDeleted = true;
        _unitOfWork.ClusterRepository.Update(existingCluster);
        _unitOfWork.Save();
    }

    /// <summary>
    ///     Get all ClusterNodeTypes
    /// </summary>
    /// <returns></returns>
    public List<ClusterNodeType> ListClusterNodeTypes()
    {
        return _unitOfWork.ClusterNodeTypeRepository.GetAllWithPossibleCommands().ToList();
    }

    /// <summary>
    ///     Get ClusterNodeType by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public ClusterNodeType GetClusterNodeTypeById(long id)
    {
        return _unitOfWork.ClusterNodeTypeRepository.GetByIdWithClusterAndProjects(id) ??
               throw new RequestedObjectDoesNotExistException("ClusterNodeTypeNotExists", id);
    }

    /// <summary>
    ///     Create ClusterNodeType
    /// </summary>
    /// <param name="name"></param>
    /// <param name="description"></param>
    /// <param name="numberOfNodes"></param>
    /// <param name="coresPerNode"></param>
    /// <param name="queue"></param>
    /// <param name="qualityOfService"></param>
    /// <param name="maxWalltime"></param>
    /// <param name="clusterAllocationName"></param>
    /// <param name="clusterId"></param>
    /// <param name="fileTransferMethodId"></param>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public ClusterNodeType CreateClusterNodeType(string name, string description, int? numberOfNodes, int coresPerNode,
        string queue, string qualityOfService, int? maxWalltime,
        string clusterAllocationName, long? clusterId, long? fileTransferMethodId, long? clusterNodeTypeAggregationId)
    {
        if (clusterId.HasValue)
            _ = _unitOfWork.ClusterRepository.GetById((long)clusterId) ??
                throw new RequestedObjectDoesNotExistException("ClusterNotExists", clusterId);
        if (fileTransferMethodId.HasValue)
            _ = _unitOfWork.FileTransferMethodRepository.GetById((long)fileTransferMethodId) ??
                throw new RequestedObjectDoesNotExistException("FileTransferMethodNotFound", fileTransferMethodId);
        if (clusterNodeTypeAggregationId.HasValue)
            _ = _unitOfWork.ClusterNodeTypeAggregationRepository.GetById((long)clusterNodeTypeAggregationId) ??
                throw new RequestedObjectDoesNotExistException("ClusterNodeTypeAggregationNotFound",
                    clusterNodeTypeAggregationId);

        var clusterNodeType = new ClusterNodeType
        {
            Name = name,
            Description = description,
            NumberOfNodes = numberOfNodes,
            CoresPerNode = coresPerNode,
            Queue = queue,
            QualityOfService = qualityOfService,
            MaxWalltime = maxWalltime,
            ClusterAllocationName = clusterAllocationName,
            ClusterId = clusterId,
            FileTransferMethodId = fileTransferMethodId,
            ClusterNodeTypeAggregationId = clusterNodeTypeAggregationId
        };
        _unitOfWork.ClusterNodeTypeRepository.Insert(clusterNodeType);
        _unitOfWork.Save();

        return clusterNodeType;
    }

    /// <summary>
    ///     Modify ClusterNodeType
    /// </summary>
    /// <param name="id"></param>
    /// <param name="name"></param>
    /// <param name="description"></param>
    /// <param name="numberOfNodes"></param>
    /// <param name="coresPerNode"></param>
    /// <param name="queue"></param>
    /// <param name="qualityOfService"></param>
    /// <param name="maxWalltime"></param>
    /// <param name="clusterAllocationName"></param>
    /// <param name="clusterId"></param>
    /// <param name="fileTransferMethodId"></param>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public ClusterNodeType ModifyClusterNodeType(long id, string name, string description, int? numberOfNodes,
        int coresPerNode, string queue, string qualityOfService,
        int? maxWalltime, string clusterAllocationName, long? clusterId, long? fileTransferMethodId,
        long? clusterNodeTypeAggregationId)
    {
        var existingClusterNodeType = _unitOfWork.ClusterNodeTypeRepository.GetById(id) ??
                                      throw new RequestedObjectDoesNotExistException("ClusterNodeTypeNotExists", id);

        if (clusterId.HasValue)
            _ = _unitOfWork.ClusterRepository.GetById((long)clusterId) ??
                throw new RequestedObjectDoesNotExistException("ClusterNotExists", clusterId);
        if (fileTransferMethodId.HasValue)
            _ = _unitOfWork.FileTransferMethodRepository.GetById((long)fileTransferMethodId) ??
                throw new RequestedObjectDoesNotExistException("FileTransferMethodNotFound", fileTransferMethodId);
        if (clusterNodeTypeAggregationId.HasValue)
            _ = _unitOfWork.ClusterNodeTypeAggregationRepository.GetById((long)clusterNodeTypeAggregationId) ??
                throw new RequestedObjectDoesNotExistException("ClusterNodeTypeAggregationNotFound",
                    clusterNodeTypeAggregationId);

        existingClusterNodeType.Name = name;
        existingClusterNodeType.Description = description;
        existingClusterNodeType.NumberOfNodes = numberOfNodes;
        existingClusterNodeType.CoresPerNode = coresPerNode;
        existingClusterNodeType.Queue = queue;
        existingClusterNodeType.QualityOfService = qualityOfService;
        existingClusterNodeType.MaxWalltime = maxWalltime;
        existingClusterNodeType.ClusterAllocationName = clusterAllocationName;
        existingClusterNodeType.ClusterId = clusterId;
        existingClusterNodeType.FileTransferMethodId = fileTransferMethodId;
        existingClusterNodeType.ClusterNodeTypeAggregationId = clusterNodeTypeAggregationId;
        _unitOfWork.ClusterNodeTypeRepository.Update(existingClusterNodeType);
        _unitOfWork.Save();

        return existingClusterNodeType;
    }

    /// <summary>
    ///     Remove ClusterNodeType
    /// </summary>
    /// <param name="id"></param>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public void RemoveClusterNodeType(long id)
    {
        var existingClusterNodeType = _unitOfWork.ClusterNodeTypeRepository.GetById(id) ??
                                      throw new RequestedObjectDoesNotExistException("ClusterNodeTypeNotExists", id);

        // delete cluster node type requested groups
        existingClusterNodeType.RequestedNodeGroups.ForEach(_unitOfWork.ClusterNodeTypeRequestedGroupRepository.Delete);
        // remove command templates
        existingClusterNodeType.PossibleCommands.ForEach(c => RemoveCommandTemplate(c.Id));
        // soft delete cluster node type
        existingClusterNodeType.IsDeleted = true;
        _unitOfWork.ClusterNodeTypeRepository.Update(existingClusterNodeType);
        _unitOfWork.Save();
    }

    /// <summary>
    ///     Get ClusterProxyConnection by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public ClusterProxyConnection GetClusterProxyConnectionById(long id)
    {
        var clusterProxyConnection = _unitOfWork.ClusterProxyConnectionRepository.GetById(id);

        return clusterProxyConnection ??
               throw new RequestedObjectDoesNotExistException("ClusterProxyConnectionNotExists", id);
    }
    
    /// <summary>
    ///     Get ClusterProxyConnections 
    /// </summary>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public List<ClusterProxyConnection> GetClusterProxyConnections()
    {
        var clusterProxyConnection = _unitOfWork.ClusterProxyConnectionRepository.GetAll();

        return clusterProxyConnection.ToList();
    }

    /// <summary>
    ///     Create ClusterProxyConnection
    /// </summary>
    /// <param name="host"></param>
    /// <param name="port"></param>
    /// <param name="username"></param>
    /// <param name="password"></param>
    /// <param name="type"></param>
    /// <returns></returns>
    public ClusterProxyConnection CreateClusterProxyConnection(string host, int port, string username, string password,
        ProxyType type)
    {
        var clusterProxyConnection = new ClusterProxyConnection
        {
            Host = host,
            Port = port,
            Username = username,
            Password = password,
            Type = type
        };
        _unitOfWork.ClusterProxyConnectionRepository.Insert(clusterProxyConnection);
        _unitOfWork.Save();

        return clusterProxyConnection;
    }

    /// <summary>
    ///     Modify ClusterProxyConnection
    /// </summary>
    /// <param name="id"></param>
    /// <param name="host"></param>
    /// <param name="port"></param>
    /// <param name="username"></param>
    /// <param name="password"></param>
    /// <param name="type"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public ClusterProxyConnection ModifyClusterProxyConnection(long id, string host, int port, string username,
        string password, ProxyType type)
    {
        var existingClusterProxyConnection = _unitOfWork.ClusterProxyConnectionRepository.GetById(id) ??
                                             throw new RequestedObjectDoesNotExistException(
                                                 "ClusterProxyConnectionNotExists", id);

        existingClusterProxyConnection.Host = host;
        existingClusterProxyConnection.Port = port;
        existingClusterProxyConnection.Username = username;
        existingClusterProxyConnection.Password = password;
        existingClusterProxyConnection.Type = type;
        _unitOfWork.ClusterProxyConnectionRepository.Update(existingClusterProxyConnection);
        _unitOfWork.Save();

        return existingClusterProxyConnection;
    }

    /// <summary>
    ///     Remove ClusterProxyConnection
    /// </summary>
    /// <param name="id"></param>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public void RemoveClusterProxyConnection(long id)
    {
        var existingClusterProxyConnection = _unitOfWork.ClusterProxyConnectionRepository.GetById(id) ??
                                             throw new RequestedObjectDoesNotExistException(
                                                 "ClusterProxyConnectionNotExists", id);

        // remove reference from clusters
        var clusters = _unitOfWork.ClusterRepository.GetAllByClusterProxyConnectionId(id);
        foreach (var c in clusters)
        {
            c.ProxyConnection = null;
            _unitOfWork.ClusterRepository.Update(c);
        }

        // soft delete cluster proxy connection
        existingClusterProxyConnection.IsDeleted = true;
        _unitOfWork.ClusterProxyConnectionRepository.Update(existingClusterProxyConnection);
        _unitOfWork.Save();
    }

    /// <summary>
    ///     Get all FileTransferMethods
    /// </summary>
    /// <returns></returns>
    public List<FileTransferMethod> ListFileTransferMethods()
    {
        return _unitOfWork.FileTransferMethodRepository.GetAll().ToList();
    }

    /// <summary>
    ///     Get FileTransferMethod by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public FileTransferMethod GetFileTransferMethodById(long id)
    {
        var fileTransferMethod = _unitOfWork.FileTransferMethodRepository.GetById(id);

        return fileTransferMethod ?? throw new RequestedObjectDoesNotExistException("FileTransferMethodNotFound", id);
    }

    /// <summary>
    ///     Create FileTransferMethod
    /// </summary>
    /// <param name="serverHostname"></param>
    /// <param name="protocol"></param>
    /// <param name="clusterId"></param>
    /// <param name="port"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public FileTransferMethod CreateFileTransferMethod(string serverHostname, FileTransferProtocol protocol,
        long clusterId, int? port)
    {
        _ = _unitOfWork.ClusterRepository.GetById(clusterId) ??
            throw new RequestedObjectDoesNotExistException("ClusterNotExists", clusterId);

        var fileTransferMethod = new FileTransferMethod
        {
            ServerHostname = serverHostname,
            Protocol = protocol,
            ClusterId = clusterId,
            Port = port
        };
        _unitOfWork.FileTransferMethodRepository.Insert(fileTransferMethod);
        _unitOfWork.Save();

        return fileTransferMethod;
    }

    /// <summary>
    ///     Modify FileTransferMethod
    /// </summary>
    /// <param name="id"></param>
    /// <param name="serverHostname"></param>
    /// <param name="protocol"></param>
    /// <param name="clusterId"></param>
    /// <param name="port"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public FileTransferMethod ModifyFileTransferMethod(long id, string serverHostname, FileTransferProtocol protocol,
        long clusterId, int? port)
    {
        var existingFileTransferMethod = _unitOfWork.FileTransferMethodRepository.GetById(id) ??
                                         throw new RequestedObjectDoesNotExistException("FileTransferMethodNotFound",
                                             id);

        _ = _unitOfWork.ClusterRepository.GetById(clusterId) ??
            throw new RequestedObjectDoesNotExistException("ClusterNotExists", clusterId);

        existingFileTransferMethod.ServerHostname = serverHostname;
        existingFileTransferMethod.Protocol = protocol;
        existingFileTransferMethod.ClusterId = clusterId;
        existingFileTransferMethod.Port = port;
        _unitOfWork.FileTransferMethodRepository.Update(existingFileTransferMethod);
        _unitOfWork.Save();

        return existingFileTransferMethod;
    }

    /// <summary>
    ///     Remove FileTransferMethod
    /// </summary>
    /// <param name="id"></param>
    /// <param name="sessionCode"></param>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public void RemoveFileTransferMethod(long id)
    {
        var existingFileTransferMethod = _unitOfWork.FileTransferMethodRepository.GetById(id)
                                         ?? throw new RequestedObjectDoesNotExistException("FileTransferMethodNotFound",
                                             id);

        // remove reference from node types
        var nodeTypes = _unitOfWork.ClusterNodeTypeRepository.GetAllByFileTransferMethod(id);
        foreach (var nt in nodeTypes)
        {
            nt.FileTransferMethod = null;
            _unitOfWork.ClusterNodeTypeRepository.Update(nt);
        }

        // remove reference from job specification
        var jobSpecifications = _unitOfWork.JobSpecificationRepository.GetAllByFileTransferMethod(id);
        foreach (var js in jobSpecifications)
        {
            js.FileTransferMethod = null;
            _unitOfWork.JobSpecificationRepository.Update(js);
        }

        // soft delete file transfer method
        existingFileTransferMethod.IsDeleted = true;
        _unitOfWork.FileTransferMethodRepository.Update(existingFileTransferMethod);
        _unitOfWork.Save();
    }

    /// <summary>
    ///     Get ClusterNodeTypeAggregation by id
    /// </summary>
    /// <param name="id"></param>
    /// <param name="sessionCode"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public ClusterNodeTypeAggregation GetClusterNodeTypeAggregationById(long id)
    {
        var clusterNodeTypeAggregation = _unitOfWork.ClusterNodeTypeAggregationRepository.GetById(id);

        return clusterNodeTypeAggregation ??
               throw new RequestedObjectDoesNotExistException("ClusterNodeTypeAggregationNotFound", id);
    }

    /// <summary>
    ///     Get all ClusterNodeTypeAggregation
    /// </summary>
    /// <returns></returns>
    public List<ClusterNodeTypeAggregation> GetClusterNodeTypeAggregations()
    {
        return _unitOfWork.ClusterNodeTypeAggregationRepository.GetAll().ToList();
    }

    /// <summary>
    ///     Create ClusterNodeTypeAggregation
    /// </summary>
    /// <param name="name"></param>
    /// <param name="description"></param>
    /// <param name="allocationType"></param>
    /// <param name="validityFrom"></param>
    /// <param name="validityTo"></param>
    /// <returns></returns>
    public ClusterNodeTypeAggregation CreateClusterNodeTypeAggregation(string name, string description,
        string allocationType, DateTime validityFrom, DateTime? validityTo)
    {
        var clusterNodeTypeAggregation = new ClusterNodeTypeAggregation
        {
            Name = name,
            Description = description,
            AllocationType = allocationType,
            ValidityFrom = validityFrom,
            ValidityTo = validityTo
        };
        _unitOfWork.ClusterNodeTypeAggregationRepository.Insert(clusterNodeTypeAggregation);
        _unitOfWork.Save();

        var defaultAccounting = _unitOfWork.AccountingRepository.GetByFormula("1");
        if (defaultAccounting == null)
        {
            defaultAccounting = new Accounting
            {
                Formula = "1",
                CreatedAt = DateTime.UtcNow,
                ValidityFrom = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                IsDeleted = false
            };
            _unitOfWork.AccountingRepository.Insert(defaultAccounting);
            _unitOfWork.Save();
        }

        var mapping = new ClusterNodeTypeAggregationAccounting
        {
            ClusterNodeTypeAggregationId = clusterNodeTypeAggregation.Id,
            AccountingId = defaultAccounting.Id,
            IsDeleted = false
        };
        _unitOfWork.ClusterNodeTypeAggregationAccountingRepository.Insert(mapping);
        _unitOfWork.Save();

        return clusterNodeTypeAggregation;
    }

    /// <summary>
    ///     Modify ClusterNodeTypeAggregation
    /// </summary>
    /// <param name="id"></param>
    /// <param name="name"></param>
    /// <param name="description"></param>
    /// <param name="allocationType"></param>
    /// <param name="validityFrom"></param>
    /// <param name="validityTo"></param>
    /// <returns></returns>
    public ClusterNodeTypeAggregation ModifyClusterNodeTypeAggregation(long id, string name, string description,
        string allocationType, DateTime validityFrom, DateTime? validityTo)
    {
        var clusterNodeTypeAggregation = _unitOfWork.ClusterNodeTypeAggregationRepository.GetById(id) ??
                                         throw new RequestedObjectDoesNotExistException(
                                             "ClusterNodeTypeAggregationNotFound", id);

        clusterNodeTypeAggregation.Name = name;
        clusterNodeTypeAggregation.Description = description;
        clusterNodeTypeAggregation.AllocationType = allocationType;
        clusterNodeTypeAggregation.ValidityFrom = validityFrom;
        clusterNodeTypeAggregation.ValidityTo = validityTo;
        _unitOfWork.ClusterNodeTypeAggregationRepository.Update(clusterNodeTypeAggregation);
        _unitOfWork.Save();

        return clusterNodeTypeAggregation;
    }

    /// <summary>
    ///     Remove ClusterNodeTypeAggregation
    /// </summary>
    /// <param name="id"></param>
    public void RemoveClusterNodeTypeAggregation(long id)
    {
        var clusterNodeTypeAggregation = _unitOfWork.ClusterNodeTypeAggregationRepository.GetById(id) ??
                                         throw new RequestedObjectDoesNotExistException(
                                             "ClusterNodeTypeAggregationNotFound", id);

        // remove ClusterNodeTypeAggregationAccounting
        clusterNodeTypeAggregation.ClusterNodeTypeAggregationAccountings.ForEach(agg => { agg.IsDeleted = true; });
        // remove reference from node types
        clusterNodeTypeAggregation.ClusterNodeTypes.ForEach(nt => { nt.ClusterNodeTypeAggregation = null; });
        // remove ProjectClusterNodeTypeAggregation
        clusterNodeTypeAggregation.ProjectClusterNodeTypeAggregations.ForEach(p =>
        {
            p.ModifiedAt = DateTime.Now;
            p.IsDeleted = true;
        });
        // soft delete cluster node type aggregation
        clusterNodeTypeAggregation.IsDeleted = true;
        _unitOfWork.ClusterNodeTypeAggregationRepository.Update(clusterNodeTypeAggregation);
        _unitOfWork.Save();
    }

    /// <summary>
    ///     Get all ClusterNodeTypeAggregationAccountings
    /// </summary>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public List<ClusterNodeTypeAggregationAccounting> ListClusterNodeTypeAggregationAccountings()
    {
        return _unitOfWork.ClusterNodeTypeAggregationAccountingRepository.GetAll().ToList();
    }

    /// <summary>
    ///     Get ClusterNodeTypeAggregationAccounting by clusterNodeTypeAggregationId and accountingId
    /// </summary>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <param name="accountingId"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public ClusterNodeTypeAggregationAccounting GetClusterNodeTypeAggregationAccountingById(
        long clusterNodeTypeAggregationId, long accountingId)
    {
        return _unitOfWork.ClusterNodeTypeAggregationAccountingRepository.GetById(clusterNodeTypeAggregationId,
                   accountingId)
               ?? throw new RequestedObjectDoesNotExistException("ClusterNodeTypeAggregationAccountingNotFound",
                   clusterNodeTypeAggregationId, accountingId);
    }

    /// <summary>
    ///     Create ClusterNodeTypeAggregationAccounting
    /// </summary>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <param name="accountingId"></param>
    /// <returns></returns>
    /// <exception cref="InvalidRequestException"></exception>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public ClusterNodeTypeAggregationAccounting CreateClusterNodeTypeAggregationAccounting(
        long clusterNodeTypeAggregationId, long accountingId)
    {
        // we want to check if there is soft deleted entity with same ids because M:N connection entities cause exceptions if we want to create with same ids
        // so we restore soft deleted instead of creating new one
        var clusterNodeTypeAggregationAccounting =
            _unitOfWork.ClusterNodeTypeAggregationAccountingRepository.GetByIdIncludeSoftDeleted(
                clusterNodeTypeAggregationId, accountingId);

        if (clusterNodeTypeAggregationAccounting != null && !clusterNodeTypeAggregationAccounting.IsDeleted)
            throw new InvalidRequestException("ClusterNodeTypeAggregationAccountingAlreadyExists",
                clusterNodeTypeAggregationId, accountingId);

        if (_unitOfWork.ClusterNodeTypeAggregationRepository.GetById(clusterNodeTypeAggregationId) == null)
            throw new RequestedObjectDoesNotExistException("ClusterNodeTypeAggregationNotFound",
                clusterNodeTypeAggregationId);

        if (_unitOfWork.AccountingRepository.GetById(accountingId) == null)
            throw new RequestedObjectDoesNotExistException("AccountingNotFound", accountingId);

        // restore soft deleted entity - otherwise create new
        if (clusterNodeTypeAggregationAccounting != null && clusterNodeTypeAggregationAccounting.IsDeleted)
        {
            clusterNodeTypeAggregationAccounting.IsDeleted = false;
        }
        else
        {
            clusterNodeTypeAggregationAccounting = new ClusterNodeTypeAggregationAccounting
            {
                ClusterNodeTypeAggregationId = clusterNodeTypeAggregationId,
                AccountingId = accountingId
            };
            _unitOfWork.ClusterNodeTypeAggregationAccountingRepository.Insert(clusterNodeTypeAggregationAccounting);
        }

        _unitOfWork.Save();

        return clusterNodeTypeAggregationAccounting;
    }

    /// <summary>
    ///     Remove ClusterNodeTypeAggregationAccounting
    /// </summary>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <param name="accountingId"></param>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public void RemoveClusterNodeTypeAggregationAccounting(long clusterNodeTypeAggregationId, long accountingId)
    {
        var clusterNodeTypeAggregationAccounting =
            _unitOfWork.ClusterNodeTypeAggregationAccountingRepository.GetById(clusterNodeTypeAggregationId,
                accountingId)
            ?? throw new RequestedObjectDoesNotExistException("ClusterNodeTypeAggregationAccountingNotFound",
                clusterNodeTypeAggregationId, accountingId);

        // soft delete cluster node type aggregation accounting
        clusterNodeTypeAggregationAccounting.IsDeleted = true;
        _unitOfWork.ClusterNodeTypeAggregationAccountingRepository.Update(clusterNodeTypeAggregationAccounting);
        _unitOfWork.Save();
    }

    /// <summary>
    ///     List all Accountings
    /// </summary>
    /// <returns></returns>
    public List<Accounting> ListAccountings()
    {
        return _unitOfWork.AccountingRepository.GetAll().ToList();
    }

    /// <summary>
    ///     Get Accounting by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public Accounting GetAccountingById(long id)
    {
        return _unitOfWork.AccountingRepository.GetById(id)
               ?? throw new RequestedObjectDoesNotExistException("AccountingNotFound", id);
    }

    /// <summary>
    ///     Create Accounting
    /// </summary>
    /// <param name="formula"></param>
    /// <param name="validityFrom"></param>
    /// <param name="validityTo"></param>
    /// <returns></returns>
    public Accounting CreateAccounting(string formula, DateTime validityFrom, DateTime? validityTo)
    {
        var accounting = new Accounting
        {
            Formula = formula,
            ValidityFrom = validityFrom,
            ValidityTo = validityTo,
            CreatedAt = DateTime.UtcNow
        };
        _unitOfWork.AccountingRepository.Insert(accounting);
        _unitOfWork.Save();

        return accounting;
    }

    /// <summary>
    ///     Modify Accounting
    /// </summary>
    /// <param name="id"></param>
    /// <param name="formula"></param>
    /// <param name="validityFrom"></param>
    /// <param name="validityTo"></param>
    /// <returns></returns>
    public Accounting ModifyAccounting(long id, string formula, DateTime validityFrom, DateTime? validityTo)
    {
        var accounting = _unitOfWork.AccountingRepository.GetById(id)
                         ?? throw new RequestedObjectDoesNotExistException("AccountingNotFound", id);

        accounting.Formula = formula;
        accounting.ValidityFrom = validityFrom;
        accounting.ValidityTo = validityTo;
        accounting.ModifiedAt = DateTime.UtcNow;
        _unitOfWork.AccountingRepository.Update(accounting);
        _unitOfWork.Save();

        return accounting;
    }

    /// <summary>
    ///     Remove Accounting
    /// </summary>
    /// <param name="id"></param>
    public void RemoveAccounting(long id)
    {
        var accounting = _unitOfWork.AccountingRepository.GetById(id)
                         ?? throw new RequestedObjectDoesNotExistException("AccountingNotFound", id);

        // remove ClusterNodeTypeAggregationAccountings
        accounting.ClusterNodeTypeAggregationAccountings.ForEach(agg => { agg.IsDeleted = true; });
        // soft delete accounting
        accounting.ModifiedAt = DateTime.UtcNow;
        accounting.IsDeleted = true;
        _unitOfWork.AccountingRepository.Update(accounting);
        _unitOfWork.Save();
    }

    /// <summary>
    ///     Get ProjectClusterNodeTypeAggregation by id
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    public ProjectClusterNodeTypeAggregation GetProjectClusterNodeTypeAggregationById(long projectId,
        long clusterNodeTypeAggregationId)
    {
        return _unitOfWork.ProjectClusterNodeTypeAggregationRepository.GetById(projectId, clusterNodeTypeAggregationId)
               ?? throw new RequestedObjectDoesNotExistException("ProjectClusterNodeTypeAggregationNotFound", projectId,
                   clusterNodeTypeAggregationId);
    }

    /// <summary>
    ///     Get ProjectClusterNodeTypeAggregation by ProjectId
    /// </summary>
    /// <param name="projectId"></param>
    /// <returns></returns>
    public List<ProjectClusterNodeTypeAggregation> GetProjectClusterNodeTypeAggregationsByProjectId(long projectId)
    {
        return _unitOfWork.ProjectClusterNodeTypeAggregationRepository.GetAllByProjectId(projectId);
    }

    /// <summary>
    ///     Create ProjectClusterNodeTypeAggregation
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <param name="allocationAmount"></param>
    /// <returns></returns>
    public ProjectClusterNodeTypeAggregation CreateProjectClusterNodeTypeAggregation(long projectId,
        long clusterNodeTypeAggregationId, long allocationAmount)
    {
        // we want to check if there is soft deleted entity with same ids because M:N connection entities cause exceptions if we want to create with same ids
        // so we restore soft deleted instead of creating new one
        var projectClusterNodeTypeAggregation =
            _unitOfWork.ProjectClusterNodeTypeAggregationRepository.GetByIdIncludeSoftDeleted(projectId,
                clusterNodeTypeAggregationId);

        if (projectClusterNodeTypeAggregation != null && !projectClusterNodeTypeAggregation.IsDeleted)
            throw new InvalidRequestException("ProjectClusterNodeTypeAggregationAlreadyExists", projectId,
                clusterNodeTypeAggregationId);

        if (_unitOfWork.ClusterNodeTypeAggregationRepository.GetById(clusterNodeTypeAggregationId) == null)
            throw new RequestedObjectDoesNotExistException("ClusterNodeTypeAggregationNotFound",
                clusterNodeTypeAggregationId);

        if (_unitOfWork.ProjectRepository.GetById(projectId) == null)
            throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        // restore soft deleted entity - otherwise create new
        if (projectClusterNodeTypeAggregation != null && projectClusterNodeTypeAggregation.IsDeleted)
        {
            projectClusterNodeTypeAggregation.IsDeleted = false;
            projectClusterNodeTypeAggregation.AllocationAmount = allocationAmount;
            projectClusterNodeTypeAggregation.ModifiedAt = DateTime.UtcNow;
        }
        else
        {
            projectClusterNodeTypeAggregation = new ProjectClusterNodeTypeAggregation
            {
                ProjectId = projectId,
                ClusterNodeTypeAggregationId = clusterNodeTypeAggregationId,
                AllocationAmount = allocationAmount
            };
            _unitOfWork.ProjectClusterNodeTypeAggregationRepository.Insert(projectClusterNodeTypeAggregation);
        }

        _unitOfWork.Save();

        return projectClusterNodeTypeAggregation;
    }

    /// <summary>
    ///     Create ProjectClusterNodeTypeAggregation
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <param name="allocationAmount"></param>
    /// <param name="sessionCode"></param>
    /// <returns></returns>
    public ProjectClusterNodeTypeAggregation ModifyProjectClusterNodeTypeAggregation(long projectId,
        long clusterNodeTypeAggregationId, long allocationAmount)
    {
        var projectClusterNodeTypeAggregation =
            _unitOfWork.ProjectClusterNodeTypeAggregationRepository.GetById(projectId, clusterNodeTypeAggregationId)
            ?? throw new RequestedObjectDoesNotExistException("ProjectClusterNodeTypeAggregationNotFound", projectId,
                clusterNodeTypeAggregationId);

        projectClusterNodeTypeAggregation.AllocationAmount = allocationAmount;
        projectClusterNodeTypeAggregation.ModifiedAt = DateTime.UtcNow;
        _unitOfWork.ProjectClusterNodeTypeAggregationRepository.Update(projectClusterNodeTypeAggregation);
        _unitOfWork.Save();

        return projectClusterNodeTypeAggregation;
    }

    /// <summary>
    ///     Remove ProjectClusterNodeTypeAggregation
    /// </summary>
    /// <param name="projectId"></param>
    /// <param name="clusterNodeTypeAggregationId"></param>
    /// <exception cref="RequestedObjectDoesNotExistException"></exception>
    public void RemoveProjectClusterNodeTypeAggregation(long projectId, long clusterNodeTypeAggregationId)
    {
        var projectClusterNodeTypeAggregation =
            _unitOfWork.ProjectClusterNodeTypeAggregationRepository.GetById(projectId, clusterNodeTypeAggregationId)
            ?? throw new RequestedObjectDoesNotExistException("ProjectClusterNodeTypeAggregationNotFound", projectId,
                clusterNodeTypeAggregationId);

        // soft delete project cluster node type aggregation
        projectClusterNodeTypeAggregation.ModifiedAt = DateTime.UtcNow;
        projectClusterNodeTypeAggregation.IsDeleted = true;
        _unitOfWork.ProjectClusterNodeTypeAggregationRepository.Update(projectClusterNodeTypeAggregation);
        _unitOfWork.Save();
    }

    private async Task<SecureShellKey> CreateSecureShellKey(string username, string password, Project project, long? adaptorUserId, ClusterAuthenticationCredentialsAuthType? preferredAuthType = null)
    {
        _logger.LogInformation($"Creating SSH key for user {username} for project {project.Name}.");
        var clusterProjects = _unitOfWork.ClusterProjectRepository.AsQueryable()
            .Include(x => x.Cluster)
            .Where(x => x.ProjectId == project.Id && !x.IsDeleted)
            .ToList();
        if (!clusterProjects.Any()) throw new InvalidRequestException("ProjectNoAssignToCluster", project.Id);

        if (project.IsOneToOneMapping && adaptorUserId.HasValue && (string.IsNullOrEmpty(username) || username.StartsWith("account_")))
        {
            var user = _unitOfWork.AdaptorUserRepository.GetById(adaptorUserId.Value);
            if (user != null && !string.IsNullOrEmpty(user.Username))
            {
                username = user.Username;
                _logger.LogInformation($"Resolved 1:1 mapping username to {username} for adaptor user {adaptorUserId.Value}.");
            }
        }

        SSHGenerator sshGenerator = new(_logger);
        var passphrase = StringUtils.GetRandomString();
        var secureShellKey = sshGenerator.GetEncryptedSecureShellKey(username, passphrase);

        var firstCluster = clusterProjects.FirstOrDefault()?.Cluster;
        var authType = preferredAuthType ?? (firstCluster != null ? ClusterAuthenticationCredentialsUtils.GetCredentialsAuthenticationType(new ClusterAuthenticationCredentials { Username = username, Password = password, PrivateKey = secureShellKey.PrivateKeyPEM }, firstCluster) : ClusterAuthenticationCredentialsAuthType.PasswordAndPrivateKey);

        var userCredentials = CreateClusterAuthenticationCredentials(authType, username, password, secureShellKey,
            passphrase, firstCluster, true);

        foreach (var clusterProject in clusterProjects)
        {
            userCredentials.ClusterProjectCredentials.Add(
                CreateClusterProjectCredentials(clusterProject, userCredentials, false, false, adaptorUserId));
            _logger.LogInformation($"Creating new SSH key for project {project.Id} on cluster {clusterProject.ClusterId}.");
        }

        project.ModifiedAt = DateTime.UtcNow;
        _unitOfWork.ProjectRepository.Update(project);

        _unitOfWork.ClusterAuthenticationCredentialsRepository.Insert(userCredentials);
        _unitOfWork.Save();

        var vaultConnector = new VaultConnector(_logger);
        bool vaultSuccess = await vaultConnector.SetClusterAuthenticationCredentialsAsync(userCredentials.ExportVaultData());

        if (!vaultSuccess)
        {
            _logger.LogWarning("Failed to set user credentials in the vault. Rolling back database insert.");
            _unitOfWork.ClusterAuthenticationCredentialsRepository.Delete(userCredentials);
            _unitOfWork.Save();
            throw new SecureVaultException("ConnectionFailed");
        }

        return secureShellKey;
    }


    #region SubProject

    /// <summary>
    ///     Creates a new subproject if it does not exist
    /// </summary>
    /// <param name="identifier"></param>
    /// <returns></returns>
    public SubProject CreateSubProject(string identifier, long projectId)
    {
        var project = _unitOfWork.ProjectRepository.GetById(projectId)
                      ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        var subProject = _unitOfWork.SubProjectRepository.GetByIdentifier(identifier, projectId);
        if (subProject is not null)
        {
            if (subProject.IsDeleted)
                throw new InputValidationException("SubProjectDeletedOrEnded");

            // If the subproject has expired but the parent project is active, auto-extend the subproject
            if (subProject.EndDate.HasValue && subProject.EndDate <= DateTime.UtcNow &&
                project.EndDate > DateTime.UtcNow && project.StartDate <= DateTime.UtcNow)
            {
                subProject.EndDate = project.EndDate;
                subProject.ModifiedAt = DateTime.UtcNow;
                _unitOfWork.SubProjectRepository.Update(subProject);
                _unitOfWork.Save();
                _logger.LogInformation($"SubProject ID '{subProject.Id}' (Identifier: '{subProject.Identifier}') was expired but auto-extended to project EndDate '{project.EndDate}' because Project ID '{project.Id}' is active.");
            }

            if ((subProject.EndDate.HasValue && subProject.EndDate <= DateTime.UtcNow) || subProject.StartDate >= DateTime.UtcNow)
                throw new InputValidationException("SubProjectDeletedOrEnded");

            //already exists, reuse it
            return subProject;
        }

        //create new 
        SubProject newSubProject = new()
        {
            Identifier = identifier,
            CreatedAt = DateTime.UtcNow,
            StartDate = DateTime.UtcNow,
            EndDate = project.EndDate,
            IsDeleted = false,
            ProjectId = projectId
        };
        _unitOfWork.SubProjectRepository.Insert(newSubProject);
        _unitOfWork.Save();
        return newSubProject;
    }

    public SubProject CreateSubProject(long modelProjectId, string modelIdentifier, string modelDescription,
        DateTime modelStartDate, DateTime? modelEndDate)
    {
        var project = _unitOfWork.ProjectRepository.GetById(modelProjectId)
                      ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        if (modelEndDate.HasValue && modelEndDate.Value > project.EndDate)
            throw new InputValidationException("SubProjectEndDateAfterProjectEndDate");
        if (modelStartDate < project.StartDate)
            throw new InputValidationException("SubProjectStartDateBeforeProjectStartDate");

        //test if not exist subproject with the same identifier
        if (_unitOfWork.SubProjectRepository.GetByIdentifier(modelIdentifier, modelProjectId) != null)
            throw new InputValidationException("SubProjectIdentifierAlreadyExists");
        SubProject newSubProject = new()
        {
            Identifier = modelIdentifier,
            Description = modelDescription,
            CreatedAt = DateTime.UtcNow,
            StartDate = modelStartDate,
            EndDate = modelEndDate,
            IsDeleted = false,
            ProjectId = modelProjectId
        };
        _unitOfWork.SubProjectRepository.Insert(newSubProject);
        _unitOfWork.Save();
        return newSubProject;
    }

    public SubProject ModifySubProject(long modelId, string modelIdentifier, string modelDescription,
        DateTime modelStartDate,
        DateTime? modelEndDate)
    {
        var subProject = _unitOfWork.SubProjectRepository.GetById(modelId)
                         ?? throw new RequestedObjectDoesNotExistException("SubProjectNotFound");

        var project = _unitOfWork.ProjectRepository.GetById(subProject.ProjectId)
                      ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        if (modelEndDate.HasValue && modelEndDate.Value > project.EndDate)
            throw new InputValidationException("SubProjectEndDateAfterProjectEndDate");
        if (modelStartDate < project.StartDate)
            throw new InputValidationException("SubProjectStartDateBeforeProjectStartDate");


        var subProjectWithSameIdentifier =
            _unitOfWork.SubProjectRepository.GetByIdentifier(modelIdentifier, subProject.ProjectId);
        if (subProjectWithSameIdentifier != null && subProjectWithSameIdentifier.Id != modelId)
            throw new InputValidationException("SubProjectIdentifierAlreadyExists");
        subProject.Identifier = modelIdentifier;
        subProject.Description = modelDescription;
        subProject.StartDate = modelStartDate;
        subProject.EndDate = modelEndDate;
        subProject.ModifiedAt = DateTime.UtcNow;
        _unitOfWork.SubProjectRepository.Update(subProject);
        _unitOfWork.Save();
        return subProject;
    }

    public void RemoveSubProject(long modelId)
    {
        var subProject = _unitOfWork.SubProjectRepository.GetById(modelId)
                         ?? throw new RequestedObjectDoesNotExistException("SubProjectNotFound");

        subProject.IsDeleted = true;
        subProject.ModifiedAt = DateTime.UtcNow;
        _unitOfWork.SubProjectRepository.Update(subProject);
        _unitOfWork.Save();
    }

    public void ComputeAccounting(DateTime modelStartTime, DateTime modelEndTime, long projectId)
    {
        //get all submittedtasks from project and compute with formula
        var project = _unitOfWork.ProjectRepository.GetByIdWithAccountingStates(projectId) ??
                      throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        var submittedTasks = _unitOfWork.SubmittedTaskInfoRepository
            .GetSubmittedTasksForAccounting(modelStartTime, modelEndTime, projectId)
            .ToList();

        var accountingState = new AccountingState
        {
            ProjectId = project.Id,
            Project = project,
            AccountingStateType = AccountingStateType.Running,
            ComputingStartDate = DateTime.UtcNow,
            TriggeredAt = DateTime.UtcNow,
            LastUpdatedAt = DateTime.UtcNow
        };

        project.AccountingStates.Add(accountingState);
        _unitOfWork.ProjectRepository.Update(project);
        _logger.LogInformation(
            $"Accounting for project {project.Id} has been started. Total tasks to compute: {submittedTasks.Count}.");
        //compute accounting
        foreach (var submittedTask in submittedTasks)
        {
            ResourceAccountingUtils.ComputeAccounting(submittedTask, submittedTask, _logger, taskId => 
                _unitOfWork.SubmittedTaskInfoRepository.GetById(taskId)?.ResourceConsumed);

            _unitOfWork.SubmittedTaskInfoRepository.Update(submittedTask);
        }

        accountingState.AccountingStateType = AccountingStateType.Finished;
        accountingState.ComputingEndDate = DateTime.UtcNow;
        accountingState.LastUpdatedAt = DateTime.UtcNow;
        _unitOfWork.ProjectRepository.Update(project);
        _unitOfWork.Save();
        _logger.LogInformation($"Accounting for project {project.Id} has been finished.");
    }

    public List<AccountingState> ListAccountingStates(long projectId)
    {
        var project = _unitOfWork.ProjectRepository.GetByIdWithAccountingStates(projectId)
                      ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        return project.AccountingStates?.ToList() ?? new List<AccountingState>();
    }

    public Task<Status> Status(long projectId, DateTime? timeFrom, DateTime? timeTo)
    {
        var logs = _unitOfWork.ClusterProjectRepository.GetAllClusterProjectCredentialsCheckLogForProject(projectId, timeFrom, timeTo);

        var statistics = new Status.Statistics_()
        {
            TotalChecks = logs.Count(),
            VaultCredential = new Status.VaultCredentialCounts_()
            {
                OkCount = logs.Where(x => x.VaultCredentialOk.HasValue && x.VaultCredentialOk.Value == true).Count(),
                FailCount = logs.Where(x => x.VaultCredentialOk.HasValue && x.VaultCredentialOk.Value == false).Count()
            },
            ClusterConnection = new Status.ClusterConnectionCounts_()
            {
                OkCount = logs.Where(x => x.ClusterConnectionOk.HasValue && x.ClusterConnectionOk.Value == true).Count(),
                FailCount = logs.Where(x => x.ClusterConnectionOk.HasValue && x.ClusterConnectionOk.Value == false).Count()
            },
            DryRunJob = new Status.ClusterConnectionCounts_()
            {
                OkCount = logs.Where(x => x.DryRunJobOk.HasValue && x.DryRunJobOk.Value == true).Count(),
                FailCount = logs.Where(x => x.DryRunJobOk.HasValue && x.DryRunJobOk.Value == false).Count()
            }
        };

        var details = new List<Status.Detail_>();
        Status.Detail_ detail;
        foreach (var groupedLogs in logs.GroupBy(l => l.ClusterAuthenticationCredentialsId).ToList())
        {
            var clusterAuthenticationCredentials = groupedLogs.First().ClusterProjectCredential.ClusterAuthenticationCredentials;
            detail = new()
            {
                CheckTimestamp = DateTime.Parse("2025-08-05T10:15:00Z", null, System.Globalization.DateTimeStyles.RoundtripKind),
                ClusterAuthenticationCredential = new Status.Detail_.ClusterAuthenticationCredential_()
                {
                    Id = clusterAuthenticationCredentials.Id,
                    Username = clusterAuthenticationCredentials.Username,
                },
                VaultCredential = new Status.VaultCredentialCounts_()
                {
                    OkCount = groupedLogs.Where(x => x.VaultCredentialOk.HasValue && x.VaultCredentialOk.Value == true).Count(),
                    FailCount = groupedLogs.Where(x => x.VaultCredentialOk.HasValue && x.VaultCredentialOk.Value == false).Count()
                },
                ClusterConnection = new Status.ClusterConnectionCounts_()
                {
                    OkCount = groupedLogs.Where(x => x.ClusterConnectionOk.HasValue && x.ClusterConnectionOk.Value == true).Count(),
                    FailCount = groupedLogs.Where(x => x.ClusterConnectionOk.HasValue && x.ClusterConnectionOk.Value == false).Count()
                },
                DryRunJob = new Status.DryRunJobCounts_()
                {
                    OkCount = groupedLogs.Where(x => x.DryRunJobOk.HasValue && x.DryRunJobOk.Value == true).Count(),
                    FailCount = groupedLogs.Where(x => x.DryRunJobOk.HasValue && x.DryRunJobOk.Value == false).Count()
                }
            };

            details.Add(detail);
        }

        var result = new Status()
        {
            ProjectId = projectId,
            TimeFrom = timeFrom,
            TimeTo = timeTo,
            Statistics = statistics,
            Details = details
        };

        return Task.FromResult(result);
    }

    public StatusCheckLogs StatusErrorLogs(long projectId, DateTime? timeFrom, DateTime? timeTo)
    {
        var resultErrors = new List<StatusCheckLogs.ByClusterAuthenticationCredential_>();
        var result = new StatusCheckLogs()
        {
            Errors = resultErrors
        };



        var logs = _unitOfWork.ClusterProjectRepository.GetAllClusterProjectCredentialsCheckLogForProject(projectId, timeFrom, timeTo);
        foreach (var groupedLogs in logs.GroupBy(l => l.ClusterAuthenticationCredentialsId).ToList())
        {
            var clusterAuthenticationCredentials = groupedLogs.First().ClusterProjectCredential.ClusterAuthenticationCredentials;

            var errors = groupedLogs.Where(x => !x.VaultCredentialOk.Value || !x.ClusterConnectionOk.Value || !x.DryRunJobOk.Value);
            var checkLogs = new List<StatusCheckLogs.ByClusterAuthenticationCredential_.CheckLog_>();
            foreach (var err in errors)
                checkLogs.Add(new()
                {
                    CheckTimestamp = err.CheckTimestamp,
                    VaultCredentialOk = err.VaultCredentialOk,
                    ClusterConnectionOk = err.ClusterConnectionOk,
                    DryRunJobOk = err.DryRunJobOk,
                    ErrorMessage = err.ErrorMessage
                });
            var detail = new StatusCheckLogs.ByClusterAuthenticationCredential_()
            {
                ClusterAuthenticationCredential = new StatusCheckLogs.ByClusterAuthenticationCredential_.ClusterAuthenticationCredential_
                {
                    Id = clusterAuthenticationCredentials.Id,
                    Username = clusterAuthenticationCredentials.Username
                },
                CheckLogs = checkLogs
            };
            resultErrors.Add(detail);
        }

        return result;
    }

    public async Task<dynamic> CheckClusterProjectCredentialsStatus()
    {
        _logger.LogInformation("Starting CheckClusterProjectCredentialsStatus background task.");
        var clusterProjectCredentials = _unitOfWork.ClusterProjectRepository
            .GetAllActiveClusterProjectCredentialsUntracked()
            .ToList();

        // Auto-initialize uninitialized credentials sequentially first to avoid DbContext concurrency issues
        if (BusinessLogicConfiguration.AutoInitializeProjectCredentialsOnFirstUse)
        {
            var uninitializedCredentials = clusterProjectCredentials.Where(c => !c.IsInitialized).ToList();
            if (uninitializedCredentials.Any())
            {
                _logger.LogInformation($"Auto-initializing {uninitializedCredentials.Count} credentials sequentially.");
                var clusterInformationLogic = LogicFactory.GetLogicFactory().CreateClusterInformationLogic(_unitOfWork, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
                foreach (var credential in uninitializedCredentials)
                {
                    try
                    {
                        var project = credential.ClusterProject.Project;
                        await clusterInformationLogic.InitializeCredentialInBackgroundTask(credential.ClusterAuthenticationCredentials, project.Id, null);
                    }
                    catch (Exception ex)
                    {
                         _logger.LogError(ex, $"Auto-initialization failed for credential ID {credential.ClusterAuthenticationCredentialsId}, UserName {credential.ClusterAuthenticationCredentials.Username}", ex);
                    }
                }
            }
        }
        
        const int batchSize = 20;

        foreach (var batch in clusterProjectCredentials.Chunk(batchSize))
        {
            var tasks = batch.Select(ProcessCredentialAsync).ToList();

            try
            {
                _logger.LogInformation($"Processing a batch of {tasks.Count} credentials.");
                var results = await Task.WhenAll(tasks);

                foreach (var log in results.Where(x => x != null).OrderBy(cl => cl.CreatedAt))
                {
                    _unitOfWork.ClusterProjectRepository.AddClusterProjectCredentialCheckLog(log);
                }
                _logger.LogInformation($"Finished processing a batch of {tasks.Count} credentials. Saving results to the database.");
                _unitOfWork.Save();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"An error occurred during processing a batch of {batchSize} credentials.");
            }
        }
        _logger.LogInformation("Finished processing all credential batches.");
        return null;
    }

    private async Task<ClusterProjectCredentialCheckLog> ProcessCredentialAsync(ClusterProjectCredential credential)
    {
        try
        {
            if (credential.AdaptorUser != null)
            {
                HEAppE.Utils.LoggingUtils.AddUserPropertiesToLogThreadContext(
                    credential.AdaptorUser.Id, credential.AdaptorUser.LogName(), credential.AdaptorUser.Email);
            }

            var clusterProject = credential.ClusterProject;
            var cluster = clusterProject.Cluster;
            var project = clusterProject.Project;

            var scheduler = SchedulerFactory.GetInstance(cluster.SchedulerType)
                .CreateScheduler(cluster, project, _sshCertificateAuthorityService, adaptorUserId: null, _expirioService, _expirioToken, _logger);
            
            return await scheduler.CheckClusterProjectCredentialStatus(credential);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to check status for credential ID ID {credential.ClusterAuthenticationCredentialsId}, UserName {credential.ClusterAuthenticationCredentials.Username}");
            return null;
        }
        finally
        {
            HEAppE.Utils.LoggingUtils.RemoveUserPropertiesFromLogThreadContext();
        }
    }
    
    

    public AdaptorUserCreated CreateAdaptorUser(string username)
    {
        //test if username already exists
        var existingUser = _unitOfWork.AdaptorUserRepository.GetByName(username);
        if (existingUser != null)
            throw new InputValidationException("AdaptorUserUsernameAlreadyExists", username);

        string apiKey = GenerateApiKeyBase64();
        var createdAt = DateTime.UtcNow;
        string rawApiKey = apiKey;
        //store a salted PBKDF2 hash of the api key
        string passwordHash = HEAppE.Utils.Security.PasswordHasher.Hash(rawApiKey);
        
        var adaptorUser = new AdaptorUser
        {
            Username = username,
            Password = passwordHash,
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>(),
            CreatedAt = createdAt,
            UserType = AdaptorUserType.Default
        };
        _unitOfWork.AdaptorUserRepository.Insert(adaptorUser);
        _unitOfWork.Save();
        
        var adaptorUserCreated = new AdaptorUserCreated
        {
            Id = adaptorUser.Id,
            Username = adaptorUser.Username,
            ApiKey = apiKey
        };
        return adaptorUserCreated;
    }

    
    public string GenerateApiKeyBase64()
    {
        byte[] randomBytes = RandomNumberGenerator.GetBytes(32);
        string base64 = Convert.ToBase64String(randomBytes);
        return base64.Replace("+", "").Replace("/", "").Replace("=", "");
    }

    public AdaptorUserCreated ModifyAdaptorUser(string oldUsername, string newUsername)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByName(oldUsername)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", oldUsername);
        
        //new username already exists?
        if (!string.Equals(oldUsername, newUsername, StringComparison.OrdinalIgnoreCase))
        {
            var existingUser = _unitOfWork.AdaptorUserRepository.GetByName(newUsername);
            if (existingUser != null)
                throw new InputValidationException("AdaptorUserNewUsernameAlreadyExists", newUsername);
        }
        
        
        //check type of user
        if (adaptorUser.UserType != AdaptorUserType.Default)
            throw new InputValidationException("AdaptorUserCannotModifyNonDefaultUser", oldUsername);

        //generate new api key
        string apiKey = GenerateApiKeyBase64();
        string rawApiKey = apiKey;
        //store a salted PBKDF2 hash of the api key
        string passwordHash = HEAppE.Utils.Security.PasswordHasher.Hash(rawApiKey);
        
        adaptorUser.Password = passwordHash;
        adaptorUser.Username = newUsername;
        adaptorUser.ModifiedAt = DateTime.UtcNow;
        _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
        _unitOfWork.Save();
        EvictUserCache(adaptorUser.Id, adaptorUser.Username);
        if (!string.Equals(oldUsername, adaptorUser.Username, StringComparison.OrdinalIgnoreCase))
        {
            EvictUserCache(0, oldUsername);
        }

        var adaptorUserCreated = new AdaptorUserCreated
        {
            Id = adaptorUser.Id,
            Username = adaptorUser.Username,
            ApiKey = apiKey
        };
        return adaptorUserCreated;
    }

    public AdaptorUserCreated SetAdaptorUserBlockStatus(string username, bool isBlocked)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByName(username)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", username);

        adaptorUser.IsBlocked = isBlocked;
        adaptorUser.ModifiedAt = DateTime.UtcNow;
        _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
        _unitOfWork.Save();
        EvictUserCache(adaptorUser.Id, adaptorUser.Username);

        _logger.LogInformation($"SetAdaptorUserBlockStatus: User {adaptorUser.LogLabel()} block status set to {isBlocked}.");

        return new AdaptorUserCreated
        {
            Id = adaptorUser.Id,
            Username = adaptorUser.Username,
            ApiKey = string.Empty
        };
    }

    public string DeleteAdaptorUser(string modelUsername)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByName(modelUsername)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", modelUsername);
        
        //check type of user
        if (adaptorUser.UserType != AdaptorUserType.Default)
            throw new InputValidationException("AdaptorUserCannotDeleteNonDefaultUser", modelUsername);

        _unitOfWork.AdaptorUserRepository.Delete(adaptorUser);
        _unitOfWork.Save();
        EvictUserCache(adaptorUser.Id, adaptorUser.Username);
        return modelUsername;
    }

    public AdaptorUser GetAdaptorUserByUsername(string username)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByName(username)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", username);
        return adaptorUser;
    }

    public AdaptorUser AssignAdaptorUserToProject(string modelUsername, long modelProjectId, AdaptorUserRoleType modelRole)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByNameIgnoreQueryFilters(modelUsername)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", modelUsername);

        var project = _unitOfWork.ProjectRepository.GetById(modelProjectId)
                      ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        var adaptorUserRole = _unitOfWork.AdaptorUserRoleRepository.GetByRoleName(modelRole.ToString())
                              ?? throw new RequestedObjectDoesNotExistException("AdaptorUserRoleNotFound", modelRole);

        var existingAssignment = adaptorUser.AdaptorUserUserGroupRoles
            .FirstOrDefault(x => x.AdaptorUserGroup.ProjectId == modelProjectId && x.AdaptorUserRole.Name == modelRole.ToString());

        if (existingAssignment != null)
        {
            if (existingAssignment.IsDeleted)
            {
                var userGroupsToRestore = project.AdaptorUserGroups
                    .Where(ug => (string.IsNullOrEmpty(LexisAuthenticationConfiguration.HEAppEGroupNamePrefix) || !ug.Name.StartsWith(LexisAuthenticationConfiguration.HEAppEGroupNamePrefix)) && 
                                 (string.IsNullOrEmpty(ExternalAuthConfiguration.HEAppEUserPrefix) || !ug.Name.StartsWith(ExternalAuthConfiguration.HEAppEUserPrefix)))
                    .Select(ug => ug.Id)
                    .ToList();

                var assignmentsToRestore = adaptorUser.AdaptorUserUserGroupRoles
                    .Where(x => userGroupsToRestore.Contains(x.AdaptorUserGroupId) && x.AdaptorUserRole.Name == modelRole.ToString());

                foreach (var assignment in assignmentsToRestore)
                {
                    assignment.IsDeleted = false;
                    assignment.CreatedAt = DateTime.UtcNow;
                }

                _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
                _unitOfWork.Save();
                EvictUserCache(adaptorUser.Id, adaptorUser.Username);
                return adaptorUser;
            }

            throw new InputValidationException("AdaptorUserAlreadyAssignedToProject", modelUsername, modelProjectId);
        }

        var userGroups = project.AdaptorUserGroups
            .Where(ug => (string.IsNullOrEmpty(LexisAuthenticationConfiguration.HEAppEGroupNamePrefix) || !ug.Name.StartsWith(LexisAuthenticationConfiguration.HEAppEGroupNamePrefix)) && 
                         (string.IsNullOrEmpty(ExternalAuthConfiguration.HEAppEUserPrefix) || !ug.Name.StartsWith(ExternalAuthConfiguration.HEAppEUserPrefix)))
            .ToList();

        foreach (var userGroup in userGroups)
        {
            adaptorUser.AdaptorUserUserGroupRoles.Add(new AdaptorUserUserGroupRole
            {
                AdaptorUser = adaptorUser,
                AdaptorUserGroup = userGroup,
                AdaptorUserRole = adaptorUserRole,
                CreatedAt = DateTime.UtcNow,
                IsDeleted = false
            });
        }
        
        _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
        _unitOfWork.Save();
        EvictUserCache(adaptorUser.Id, adaptorUser.Username);

        return adaptorUser;
    }

    public AdaptorUser RemoveAdaptorUserFromProject(string modelUsername, long modelProjectId, AdaptorUserRoleType modelRole)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByNameIgnoreQueryFilters(modelUsername)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", modelUsername);

        var existingAssignment = adaptorUser.AdaptorUserUserGroupRoles
            .FirstOrDefault(x => x.AdaptorUserGroup.ProjectId == modelProjectId && 
                                 !x.IsDeleted && 
                                 x.AdaptorUserRole.Name == modelRole.ToString());
        
        if (existingAssignment == null)
        {
            throw new InputValidationException("AdaptorUserAssignmentNotFoundOrRoleMismatch", modelUsername, modelProjectId, modelRole);
        }
        
        existingAssignment.IsDeleted = true;
        existingAssignment.ModifiedAt = DateTime.UtcNow;
        
        _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
        _unitOfWork.Save();
        EvictUserCache(adaptorUser.Id, adaptorUser.Username);

        return adaptorUser;
    }

    public List<AdaptorUser> ListAdaptorUsersInProject(long projectId)
    {
        var project = _unitOfWork.ProjectRepository.GetById(projectId)
                      ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        var userGroups = project.AdaptorUserGroups;
        _logger.LogInformation($"ListAdaptorUsersInProject: ProjectId={projectId}, AdaptorUserGroups Count={userGroups?.Count ?? -1}");
        var adaptorUsers = new List<AdaptorUser>();
        foreach (var userGroup in userGroups)
        {
            var usersInGroup = _unitOfWork.AdaptorUserRepository.GetAllUsersInGroup(userGroup.Id);
            _logger.LogInformation($"ListAdaptorUsersInProject: GroupId={userGroup.Id}, GroupName={userGroup.Name}, Users count={usersInGroup.Count}");
            adaptorUsers.AddRange(usersInGroup);
        }

        return adaptorUsers.Distinct().ToList();
    }

    public CommandTemplate CreateGenericCommandTemplate(string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelPreparationScript, long modelProjectId,
        long modelClusterNodeTypeId)
    {
        var project = _unitOfWork.ProjectRepository.GetById(modelProjectId)
                      ?? throw new RequestedObjectDoesNotExistException("ProjectNotFound");

        var clusterNodeType = _unitOfWork.ClusterNodeTypeRepository.GetById(modelClusterNodeTypeId)
                              ?? throw new RequestedObjectDoesNotExistException("ClusterNodeTypeNotExists", modelClusterNodeTypeId);

        var cluster = clusterNodeType.Cluster ?? _unitOfWork.ClusterRepository.GetById(clusterNodeType.ClusterId.Value);
        var commandTemplate = new CommandTemplate
        {
            Name = modelName,
            Description = modelDescription,
            ExtendedAllocationCommand = modelExtendedAllocationCommand,
            ExecutableFile = ClusterRuntimeConfiguration.For(cluster?.CustomConfiguration).GetPathToScript(project.AccountingString, "generic.sh"),
            PreparationScript = modelPreparationScript,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false,
            Project = project,
            ClusterNodeType = clusterNodeType,
            TemplateParameters = new List<CommandTemplateParameter>(),
            CommandParameters = string.Empty,
            IsGeneric = true
        };

        _unitOfWork.CommandTemplateRepository.Insert(commandTemplate);
        _unitOfWork.Save();

        return commandTemplate;
    }

    public CommandTemplate ModifyGenericCommandTemplate(long modelId, string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelPreparationScript, long modelClusterNodeTypeId,
        bool modelIsEnabled)
    {
        var commandTemplate = _unitOfWork.CommandTemplateRepository.GetById(modelId)
                              ?? throw new RequestedObjectDoesNotExistException("CommandTemplateNotFound", modelId);

        var clusterNodeType = _unitOfWork.ClusterNodeTypeRepository.GetById(modelClusterNodeTypeId)
                              ?? throw new RequestedObjectDoesNotExistException("ClusterNodeTypeNotExists", modelClusterNodeTypeId);

        if (!commandTemplate.IsGeneric)
            throw new InputValidationException("CommandTemplateNotGeneric", modelId);
        
        commandTemplate.Name = modelName;
        commandTemplate.Description = modelDescription;
        commandTemplate.ExecutableFile = HPCConnectionFrameworkConfiguration.GetPathToScript(
            commandTemplate.Project?.AccountingString ?? (commandTemplate.ProjectId.HasValue ? _unitOfWork.ProjectRepository.GetById(commandTemplate.ProjectId.Value)?.AccountingString : null), "generic.sh");
        commandTemplate.ExtendedAllocationCommand = modelExtendedAllocationCommand;
        commandTemplate.PreparationScript = modelPreparationScript;
        commandTemplate.ClusterNodeType = clusterNodeType;
        commandTemplate.IsEnabled = modelIsEnabled;
        commandTemplate.ModifiedAt = DateTime.UtcNow;

        _unitOfWork.CommandTemplateRepository.Update(commandTemplate);
        _unitOfWork.Save();

        return commandTemplate;
    }

    public List<AdaptorUser> ListAdaptorUsersInUserGroup(long userGroupId)
    {
        var userGroup = _unitOfWork.AdaptorUserGroupRepository.GetById(userGroupId)
                        ?? throw new RequestedObjectDoesNotExistException("AdaptorUserGroupNotFound", userGroupId);
        var adaptorUsers = _unitOfWork.AdaptorUserRepository.GetAllUsersInGroup(userGroup.Id);
        return adaptorUsers;
    }

    public AdaptorUser AssignAdaptorUserToUserGroup(string modelUsername, long modelUserGroupId, AdaptorUserRoleType modelRole)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByNameIgnoreQueryFilters(modelUsername)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", modelUsername);

        var userGroup = _unitOfWork.AdaptorUserGroupRepository.GetById(modelUserGroupId)
                        ?? throw new RequestedObjectDoesNotExistException("AdaptorUserGroupNotFound", modelUserGroupId);

        var adaptorUserRole = _unitOfWork.AdaptorUserRoleRepository.GetByRoleName(modelRole.ToString())
                              ?? throw new RequestedObjectDoesNotExistException("AdaptorUserRoleNotFound", modelRole);

        var existingAssignment = adaptorUser.AdaptorUserUserGroupRoles
            .FirstOrDefault(x => x.AdaptorUserGroupId == modelUserGroupId && x.AdaptorUserRole.Name == modelRole.ToString());

        if (existingAssignment != null)
        {
            if (existingAssignment.IsDeleted)
            {
                existingAssignment.IsDeleted = false;
                existingAssignment.CreatedAt = DateTime.UtcNow;
                _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
                _unitOfWork.Save();
                EvictUserCache(adaptorUser.Id, adaptorUser.Username);
                return adaptorUser;
            }

            throw new InputValidationException("AdaptorUserAlreadyAssignedToUserGroup", modelUsername, modelUserGroupId);
        }

        adaptorUser.AdaptorUserUserGroupRoles.Add(new AdaptorUserUserGroupRole
        {
            AdaptorUser = adaptorUser,
            AdaptorUserGroup = userGroup,
            AdaptorUserRole = adaptorUserRole,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        });

        _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
        _unitOfWork.Save();
        EvictUserCache(adaptorUser.Id, adaptorUser.Username);
        return adaptorUser;
    }

    public AdaptorUser RemoveAdaptorUserFromUserGroup(string modelUsername, long modelUserGroupId, AdaptorUserRoleType modelRole)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByNameIgnoreQueryFilters(modelUsername)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", modelUsername);

        var userGroup = _unitOfWork.AdaptorUserGroupRepository.GetById(modelUserGroupId)
                        ?? throw new RequestedObjectDoesNotExistException("AdaptorUserGroupNotFound", modelUserGroupId);

        //check if assigned
        var existingAssignment = adaptorUser.AdaptorUserUserGroupRoles
            .FirstOrDefault(x => x.AdaptorUserGroupId == modelUserGroupId && !x.IsDeleted);
        if (existingAssignment == null)
            throw new InputValidationException("AdaptorUserNotAssignedToUserGroup", modelUsername, modelUserGroupId);

        //check role
        if (existingAssignment.AdaptorUserRole.Name != modelRole.ToString())
            throw new InputValidationException("AdaptorUserRoleMismatch", modelUsername, modelUserGroupId, modelRole);

        //soft delete assignment
        existingAssignment.IsDeleted = true;
        existingAssignment.ModifiedAt = DateTime.UtcNow;

        _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
        _unitOfWork.Save();
        EvictUserCache(adaptorUser.Id, adaptorUser.Username);

        return adaptorUser;
    }

    public List<AdaptorUser> ListAdaptorUsers()
    {
        var adaptorUsers = _unitOfWork.AdaptorUserRepository.GetAllWithGroupsAndRoles();
        return adaptorUsers;
    }


    public async Task<string> BackupDatabase()
    {
        return await _unitOfWork.DatabaseBackupService.BackupDatabase();
    }

    public string BackupDatabaseTransactionLogs()
    {
        return _unitOfWork.DatabaseBackupService.BackupDatabaseTransactionLogs();
    }

    public List<DatabaseBackup> ListDatabaseBackups(DateTime? fromDateTime, DateTime? toDateTime, DatabaseBackupType type)
    {
        return _unitOfWork.DatabaseBackupService.ListDatabaseBackups(fromDateTime, toDateTime, type);
    }

    public void RestoreDatabase(string backupFileName, bool includeLogs)
    {
        _unitOfWork.DatabaseBackupService.RestoreDatabase(backupFileName, includeLogs);
    }

    public async Task<byte[]> ExportMigrationPackage(string? passphrase)
    {
        return await _unitOfWork.DatabaseBackupService.ExportMigrationPackage(passphrase);
    }

    public async Task ImportMigrationPackage(Stream encryptedPackageStream, string? passphrase)
    {
        await _unitOfWork.DatabaseBackupService.ImportMigrationPackage(encryptedPackageStream, passphrase);
    }

    #endregion

    #region Private methods

    private void AddCommandTemplateParameterToCommandTemplate(CommandTemplate commandTemplate,
        CommandTemplateParameter commandTemplateParameter)
    {
        //if commandTemplate.CommandParameters does not contain commandTemplateParameter.Identifier
        if (!commandTemplate.CommandParameters.Contains(commandTemplateParameter.Identifier))
            commandTemplate.CommandParameters = string.Join(' ',
                commandTemplate.TemplateParameters.Select(x => $"%%{"{"}{x.Identifier}{"}"}"));
    }

    private void ModifyCommandTemplateParameterFromCommandTemplate(CommandTemplate commandTemplate,
        CommandTemplateParameter commandTemplateParameter, string previousIdentifier)
    {
        // modify commandTemplate.CommandParameters, replace %%{previousIdentifier} with %%{commandTemplateParameter.Identifier}
        commandTemplate.CommandParameters = commandTemplate.CommandParameters.Replace(
            $"%%{"{"}{previousIdentifier}{"}"}", $"%%{"{"}{commandTemplateParameter.Identifier}{"}"}");
    }

    private void RemoveCommandTemplateParameterFromCommandTemplate(CommandTemplate commandTemplate,
        CommandTemplateParameter commandTemplateParameter)
    {
        commandTemplate.TemplateParameters.Remove(commandTemplateParameter);
        commandTemplate.CommandParameters = string.Join(' ',
            commandTemplate.TemplateParameters.Select(x => $"%%{"{"}{x.Identifier}{"}"}"));
    }

    /// <summary>
    ///     Returns the path to the private key file for the specified project
    /// </summary>
    /// <param name="accountingString"></param>
    /// <returns></returns>
    private string GetUniquePrivateKeyPath(string accountingString)
    {
        var directoryPath = Path.Combine(CertificateGeneratorConfiguration.GeneratedKeysDirectory, accountingString);
        if (!Directory.Exists(directoryPath)) Directory.CreateDirectory(directoryPath);
        //get count of files in directory and increment by 1
        var nextId = Directory.GetFiles(directoryPath).Length + 1;
        var keyPath = Path.Combine(directoryPath,
            $"{CertificateGeneratorConfiguration.GeneratedKeyPrefix}_{nextId:D2}");
        return keyPath;
    }

    /// <summary>
    ///     Initializes a new project with the specified parameters
    /// </summary>
    /// <param name="accountingString"></param>
    /// <param name="usageType"></param>
    /// <param name="name"></param>
    /// <param name="description"></param>
    /// <param name="startDate"></param>
    /// <param name="endDate"></param>
    /// <param name="useAccountingStringForScheduler"></param>
    /// <param name="contact"></param>
    /// <returns></returns>
    private static Project InitializeProject(string accountingString, UsageType usageType, string name,
        string description, DateTime startDate, DateTime endDate, bool useAccountingStringForScheduler, Contact contact, bool isOneToOneMapping)
    {
        return new Project
        {
            AccountingString = accountingString,
            Name = name,
            Description = description,
            CreatedAt = DateTime.UtcNow,
            StartDate = startDate,
            EndDate = endDate,
            UsageType = usageType,
            IsDeleted = false,
            UseAccountingStringForScheduler = useAccountingStringForScheduler,
            ProjectContacts = new List<ProjectContact>
            {
                new()
                {
                    IsPI = true,
                    Contact = contact
                }
            },
            IsOneToOneMapping = isOneToOneMapping
        };
    }

    /// <summary>
    ///     Creates a new user group with the specified parameters
    /// </summary>
    /// <param name="project"></param>
    /// <param name="name"></param>
    /// <param name="description"></param>
    /// <param name="prefix"></param>
    /// "
    /// <returns></returns>
    private static AdaptorUserGroup CreateAdaptorUserGroup(Project project, string name, string description,
        string prefix)
    {
        return new AdaptorUserGroup
        {
            Name = string.Concat(prefix, name),
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>(),
            Description = string.Concat(prefix, description),
            Project = project
        };
    }

    /// <summary>
    ///     Create auth credentials
    /// </summary>
    /// <param name="username"></param>
    /// <param name="password"></param>
    /// <param name="sshKey"></param>
    /// <param name="passphrase"></param>
    /// <param name="publicKeyFingerprint"></param>
    /// <param name="cluster"></param>
    /// <returns></returns>
    private static ClusterAuthenticationCredentials CreateClusterAuthenticationCredentials(string username,
        string password, SecureShellKey sshKey, string passphrase, Cluster cluster)
    {
        ClusterAuthenticationCredentials credentials = new()
        {
            Username = username,
            Password = password,
            PrivateKey = sshKey.PrivateKeyPEM,
            PrivateKeyPassphrase = passphrase,
            CipherType = CipherGeneratorConfiguration.Type,
            PublicKeyFingerprint = sshKey.PublicKeyFingerprint,
            ClusterProjectCredentials = new List<ClusterProjectCredential>(),
            IsGenerated = true
        };
        credentials.AuthenticationType =
            ClusterAuthenticationCredentialsUtils.GetCredentialsAuthenticationType(credentials, cluster);
        return credentials;
    }

    /// <summary>
    ///     Create auth credentials, generic method
    /// </summary>
    /// <param name="authType"></param>
    /// <param name="username"></param>
    /// <param name="password"></param>
    /// <param name="sshKey"></param>
    /// <param name="passphrase"></param>
    /// <param name="cluster"></param>
    /// <returns></returns>
    private static ClusterAuthenticationCredentials CreateClusterAuthenticationCredentials(ClusterAuthenticationCredentialsAuthType authType, string username, 
        string password, SecureShellKey sshKey, string passphrase, Cluster cluster, bool isGenerated)
    {
        ClusterAuthenticationCredentials credentials = null;
        switch(authType)
        {
            case ClusterAuthenticationCredentialsAuthType.FirecRestIdpViaExpirio:
            case ClusterAuthenticationCredentialsAuthType.Unknown:
            case ClusterAuthenticationCredentialsAuthType.Kerberos:
                credentials = new()
                {
                    Username = username,
                    ClusterProjectCredentials = new List<ClusterProjectCredential>(),
                    IsGenerated = isGenerated
                };
                break;
            case ClusterAuthenticationCredentialsAuthType.Password:
                credentials = new()
                {
                    Username = username,
                    Password = password,
                    ClusterProjectCredentials = new List<ClusterProjectCredential>(),
                    IsGenerated = isGenerated
                };
                break;
            case ClusterAuthenticationCredentialsAuthType.PrivateKey:
            case ClusterAuthenticationCredentialsAuthType.PasswordAndPrivateKey:
            case ClusterAuthenticationCredentialsAuthType.SshCertificate:
            case ClusterAuthenticationCredentialsAuthType.SshCertificateViaProxy:
                credentials = new()
                {
                    Username = username,
                    Password = password,
                    PrivateKey = sshKey.PrivateKeyPEM,
                    PrivateKeyPassphrase = passphrase,
                    CipherType = CipherGeneratorConfiguration.Type,
                    PublicKeyFingerprint = sshKey?.PublicKeyFingerprint,
                    PublicKey = sshKey?.PublicKeyInAuthorizedKeysFormat != null && sshKey.PublicKeyInAuthorizedKeysFormat.Length <= 200 
                        ? sshKey.PublicKeyInAuthorizedKeysFormat 
                        : null,
                    ClusterProjectCredentials = new List<ClusterProjectCredential>(),
                    IsGenerated = isGenerated
                };
                break;
            default:
                throw new AuthenticationTypeException("Not Supported Authentication");
        }
        credentials.AuthenticationType = authType;
            //ClusterAuthenticationCredentialsUtils.GetCredentialsAuthenticationType(credentials, cluster);
        return credentials;
    }

    /// <summary>
    ///     Creates a new cluster reference to project and map credentials with the specified parameters
    /// </summary>
    /// <param name="clusterProject"></param>
    /// <param name="clusterAuthenticationCredentials"></param>
    /// <param name="isServiceAccount"></param>
    /// <returns></returns>
    private static ClusterProjectCredential CreateClusterProjectCredentials(ClusterProject clusterProject,
        ClusterAuthenticationCredentials clusterAuthenticationCredentials, bool isServiceAccount, bool isInitialized, long? adaptorUserId)
    {
        return new ClusterProjectCredential
        {
            ClusterProject = clusterProject,
            ClusterAuthenticationCredentials = clusterAuthenticationCredentials,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false,
            IsServiceAccount = isServiceAccount,
            IsInitialized = isInitialized,
            AdaptorUserId = adaptorUserId
        };
    }

    /// <summary>
    ///     Computes the fingerprint of the specified public key in base64 format
    /// </summary>
    /// <param name="publicKey"></param>
    /// <returns>SHA256 hash</returns>
    /// <exception cref="InputValidationException"></exception>
    private static string ComputePublicKeyFingerprint(string publicKey)
    {
        publicKey = publicKey.Replace("\n", "");
        Regex base64Regex = new(@"([A-Za-z0-9+\/=]+=)");
        var base64Match = base64Regex.Match(publicKey);

        if (!base64Match.Success || !TryFromBase64String(base64Match.Value, out var base64EncodedBytes))
            throw new InputValidationException("InvalidPublicKey");

        var fingerprintBytes = DigestUtilities.CalculateDigest("SHA256", base64EncodedBytes);
        return BitConverter.ToString(fingerprintBytes).Replace("-", string.Empty).ToLower();
    }

    private static bool TryFromBase64String(string base64, out byte[] result)
    {
        try
        {
            result = Convert.FromBase64String(base64);
            return true;
        }
        catch (FormatException)
        {
            result = null;
            return false;
        }
    }

    private Task<string?> ResolveUsernameFromContextAsync(long? adaptorUserId, Project? project = null, string? publicKey = null)
    {
        return UsernameResolutionHelper.ResolveUsernameFromContextAsync(
            _unitOfWork,
            _sshCertificateAuthorityService,
            _httpContextKeys,
            _expirioService,
            _logger,
            adaptorUserId,
            project,
            publicKey);
    }

    private async Task SynchronizeCredentialsAsync(long projectId, long? adaptorUserId)
    {
        if (adaptorUserId == null) return;
        
        var project = _unitOfWork.ProjectRepository.GetById(projectId);
        if (project == null || !project.IsOneToOneMapping) return;

        var existingForUser = await _unitOfWork.ClusterAuthenticationCredentialsRepository
            .GetAuthenticationCredentialsProject(projectId, requireIsInitialized: false, adaptorUserId: adaptorUserId, logger: _logger);

        if (!existingForUser.Any()) return;

        var firstCred = existingForUser.FirstOrDefault();
        string? publicKey = null;
        if (firstCred != null)
        {
            publicKey = ClusterAuthenticationCredentialsUtils.GetPublicKeyForUsernameLookup(firstCred, _logger);
        }

        var username = await ResolveUsernameFromContextAsync(adaptorUserId, project, publicKey);
        
        if (string.IsNullOrEmpty(username)) return;

        bool anyChanged = false;
        foreach (var cred in existingForUser)
        {
            if (cred.Username != username)
            {
                _logger.LogInformation($"Synchronizing username for Credential ID {cred.Id}: {cred.Username} -> {username}");
                cred.Username = username;
                await _unitOfWork.ClusterAuthenticationCredentialsRepository.UpdateAsync(cred);
                anyChanged = true;
            }
        }

        if (anyChanged)
        {
            await _unitOfWork.SaveAsync();
        }
    }

    public async Task<JobMonitoringPage> GetJobsMonitoring(int pageSize, long? lastJobId)
    {
        var query = _unitOfWork.SubmittedJobInfoRepository.GetJobsQuery()
            .Include(j => j.Submitter)
            .Include(j => j.Project)
            .Include(j => j.Specification)
                .ThenInclude(s => s.Cluster)
            .Include(j => j.Tasks)
                .ThenInclude(t => t.Specification)
                    .ThenInclude(ts => ts.CommandTemplate)
            .Include(j => j.Tasks)
                .ThenInclude(t => t.Specification)
                    .ThenInclude(ts => ts.CommandParameterValues)
                        .ThenInclude(cpv => cpv.TemplateParameter)
            .Include(j => j.Tasks)
                .ThenInclude(t => t.Specification)
                    .ThenInclude(ts => ts.EnvironmentVariables)
            .AsSplitQuery();

        if (lastJobId.HasValue)
        {
            query = query.Where(j => j.Id < lastJobId.Value);
        }

        var jobs = await query
            .OrderByDescending(j => j.Id)
            .Take(pageSize + 1)
            .ToListAsync();

        long? nextCursorId = null;
        if (jobs.Count > pageSize)
        {
            nextCursorId = jobs[pageSize - 1].Id;
            jobs.RemoveAt(pageSize);
        }

        var jobExts = jobs.Select(j => new JobMonitoringInfo
        {
            Id = j.Id,
            Name = j.Name,
            State = j.State.ToString().ToLowerInvariant(),
            SubmittedBy = j.Submitter?.Username,
            Project = j.Project?.Name,
            Cluster = j.Specification?.Cluster?.Name,
            CreationTime = j.CreationTime,
            SubmitTime = j.SubmitTime,
            StartTime = j.StartTime,
            EndTime = j.EndTime,
            TotalAllocatedTime = j.TotalAllocatedTime,

            WaitingLimit = j.Specification?.WaitingLimit,
            NotificationEmail = j.Specification?.NotificationEmail,
            PhoneNumber = j.Specification?.PhoneNumber,
            NotifyOnAbort = j.Specification?.NotifyOnAbort,
            NotifyOnFinish = j.Specification?.NotifyOnFinish,
            NotifyOnStart = j.Specification?.NotifyOnStart,
            Reservation = j.Specification?.Reservation,

            Tasks = j.Tasks.Select(t => new JobMonitoringTaskInfo
            {
                Id = t.Id,
                Name = t.Name,
                State = t.State.ToString().ToLowerInvariant(),
                ScheduledJobId = t.ScheduledJobId,
                AllocatedCores = t.AllocatedCores,
                AllocatedGpus = t.AllocatedGpus,
                AllocatedTime = t.AllocatedTime,
                StartTime = t.StartTime,
                EndTime = t.EndTime,
                ErrorMessage = t.ErrorMessage,

                Priority = t.Priority.ToString().ToLowerInvariant(),
                Reason = t.Reason,
                AllParameters = t.AllParameters,
                MinCores = t.Specification?.MinCores,
                MaxCores = t.Specification?.MaxCores,
                WalltimeLimit = t.Specification?.WalltimeLimit,
                Memory = t.Specification?.Memory,
                MemoryPerCPU = t.Specification?.MemoryPerCPU,
                MemoryPerGPU = t.Specification?.MemoryPerGPU,
                IsExclusive = t.Specification?.IsExclusive ?? false,
                IsRerunnable = t.Specification?.IsRerunnable ?? false,
                StandardInputFile = t.Specification?.StandardInputFile,
                StandardOutputFile = t.Specification?.StandardOutputFile,
                StandardErrorFile = t.Specification?.StandardErrorFile,
                LocalDirectory = t.Specification?.LocalDirectory,
                ClusterTaskSubdirectory = t.Specification?.ClusterTaskSubdirectory,
                CpuHyperThreading = t.Specification?.CpuHyperThreading,
                CommandTemplateId = t.Specification?.CommandTemplateId,
                CommandTemplateName = t.Specification?.CommandTemplate?.Name,

                CommandParameterValues = t.Specification?.CommandParameterValues?.Select(cpv => new CommandParameterValueInfo
                {
                    Identifier = cpv.TemplateParameter?.Identifier ?? cpv.CommandParameterIdentifier,
                    Value = cpv.Value
                }).ToList() ?? new List<CommandParameterValueInfo>(),

                EnvironmentVariables = t.Specification?.EnvironmentVariables?.Select(ev => new EnvironmentVariableInfo
                {
                    Name = ev.Name,
                    Value = ev.Value
                }).ToList() ?? new List<EnvironmentVariableInfo>()
            }).ToList()
        }).ToList();

        return new JobMonitoringPage
        {
            Jobs = jobExts,
            NextCursorId = nextCursorId,
            Count = jobExts.Count
        };
    }

    private const string ExternalServicesLiveStatusCacheKey = "ExternalServices/LiveStatus";
    private static readonly TimeSpan LiveStatusCacheDuration = TimeSpan.FromSeconds(5);

    public async Task<ExternalServicesReport> GetExternalServicesReport(DateTime? from, DateTime? to)
    {
        var liveStatuses = await GetExternalServicesLiveStatus();

        var fromDate = from ?? DateTime.UtcNow.AddHours(-24);
        var toDate = to ?? DateTime.UtcNow;

        var stats = await GetExternalServicesStatistics(fromDate, toDate);

        return new ExternalServicesReport
        {
            LiveStatus = liveStatuses,
            Statistics = stats
        };
    }

    public async Task<List<ExternalServiceHealthLog>> GetJobExternalServiceLogs(long jobId)
    {
        return await _unitOfWork.ExternalServiceHealthLogRepository.GetLogsByJobIdAsync(jobId);
    }

    public async Task<List<ExternalServiceStatistics>> GetExternalServicesStatistics(DateTime? from, DateTime? to, string serviceName = null, long? clusterId = null)
    {
        var fromDate = from ?? DateTime.UtcNow.AddHours(-24);
        var toDate = to ?? DateTime.UtcNow;

        var logs = await _unitOfWork.ExternalServiceHealthLogRepository.GetFilteredLogsInTimeRangeAsync(fromDate, toDate, serviceName, clusterId);

        return logs
            .GroupBy(l => new 
            { 
                ServiceName = l.ServiceName.ToLowerInvariant(), 
                ServiceType = l.ServiceType?.ToLowerInvariant() ?? "unknown",
                CommandOrPath = l.CommandOrPath?.ToLowerInvariant() 
            })
            .Select(g =>
            {
                var total = g.Count();
                var successful = g.Count(x => x.IsAvailable);
                var failed = total - successful;
                var successLogs = g.Where(x => x.IsAvailable).ToList();

                double availabilityPct = total > 0 ? ((double)successful / total) * 100.0 : 0.0;
                long avgResponseTime = successLogs.Any() ? (long)successLogs.Average(x => x.ResponseTimeMs) : 0;
                long minResponseTime = successLogs.Any() ? successLogs.Min(x => x.ResponseTimeMs) : 0;
                long maxResponseTime = successLogs.Any() ? successLogs.Max(x => x.ResponseTimeMs) : 0;

                long p95ResponseTime = 0;
                if (successLogs.Count > 0)
                {
                    var sorted = successLogs.Select(x => x.ResponseTimeMs).OrderBy(x => x).ToList();
                    int index = (int)Math.Ceiling(0.95 * sorted.Count) - 1;
                    p95ResponseTime = sorted[Math.Clamp(index, 0, sorted.Count - 1)];
                }

                return new ExternalServiceStatistics
                {
                    ServiceName = g.Key.ServiceName,
                    ServiceType = g.Key.ServiceType,
                    CommandOrPath = g.Key.CommandOrPath,
                    AvailabilityPercentage = Math.Round(availabilityPct, 2),
                    AverageResponseTimeMs = avgResponseTime,
                    MinResponseTimeMs = minResponseTime,
                    MaxResponseTimeMs = maxResponseTime,
                    P95ResponseTimeMs = p95ResponseTime,
                    TotalChecks = total,
                    FailedChecks = failed
                };
            }).ToList();
    }

    public async Task<List<ExternalServiceLiveStatus>> GetExternalServicesLiveStatus()
    {
        try
        {
            var cache = LogicFactory.GetService<IMemoryCache>();
            if (cache != null && cache.TryGetValue(ExternalServicesLiveStatusCacheKey, out List<ExternalServiceLiveStatus>? cachedStatus) && cachedStatus != null)
            {
                return cachedStatus;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read external services status from cache");
        }

        var servicesToProbe = await GetServicesToProbeList();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var probeTasks = servicesToProbe.Select(async service =>
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            bool isAvailable = false;
            string? errorMsg = null;
            long elapsed = 0;
            try
            {
                var result = await service.ProbeFunc(cts.Token);
                isAvailable = result.Success;
                elapsed = result.ResponseTimeMs;
                errorMsg = result.Error;
            }
            catch (OperationCanceledException)
            {
                errorMsg = "request timed out";
            }
            catch (Exception ex)
            {
                errorMsg = ex.Message;
            }
            finally
            {
                stopwatch.Stop();
            }

            return new ExternalServiceLiveStatus
            {
                ServiceName = service.Name.ToLowerInvariant(),
                Type = service.Type.ToLowerInvariant(),
                Protocol = service.Protocol.ToLowerInvariant(),
                EndpointOrHost = service.EndpointOrHost,
                Port = service.Port,
                IsAvailable = isAvailable,
                ResponseTimeMs = isAvailable ? elapsed : 0,
                ErrorMessage = isAvailable ? null : (errorMsg ?? "unknown error"),
                LastCheck = DateTime.UtcNow
            };
        });

        var results = (await Task.WhenAll(probeTasks)).ToList();

        try
        {
            var cache = LogicFactory.GetService<IMemoryCache>();
            cache?.Set(ExternalServicesLiveStatusCacheKey, results, LiveStatusCacheDuration);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to write external services status to cache");
        }

        return results;
    }

    public async Task LogExternalServiceHealth(ExternalServiceHealthLog log)
    {
        _unitOfWork.ExternalServiceHealthLogRepository.Insert(log);
        await _unitOfWork.SaveAsync();
    }

    public async Task PurgeOldExternalServiceHealthLogs()
    {
        var threshold = DateTime.UtcNow.AddDays(-30);
        await _unitOfWork.ExternalServiceHealthLogRepository.DeleteOlderThanAsync(threshold);
    }

    private async Task<(bool Success, long ResponseTimeMs, string? Error)> TestTcpConnectionAsync(string host, int port, CancellationToken ct)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var tcpClient = new System.Net.Sockets.TcpClient();
            var connectTask = tcpClient.ConnectAsync(host, port);
            if (await Task.WhenAny(connectTask, Task.Delay(2000, ct)) == connectTask)
            {
                await connectTask;
                stopwatch.Stop();
                return (tcpClient.Connected, stopwatch.ElapsedMilliseconds, tcpClient.Connected ? null : "connection failed");
            }
            else
            {
                stopwatch.Stop();
                return (false, 0, "tcp connection timeout");
            }
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            return (false, 0, ex.Message);
        }
    }

    private static readonly HttpClient _probeHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectTimeout = TimeSpan.FromSeconds(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    private static async Task<(bool Success, long ResponseTimeMs, string? Error)> TestHttpEndpointAsync(string url, CancellationToken ct)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var response = await _probeHttpClient.GetAsync(url, ct);
            stopwatch.Stop();
            return (response.IsSuccessStatusCode, stopwatch.ElapsedMilliseconds, response.IsSuccessStatusCode ? null : $"http status: {(int)response.StatusCode}");
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            return (false, 0, "request timed out");
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            return (false, 0, ex.Message);
        }
    }

    private async Task<List<ServiceToCheck>> GetServicesToProbeList()
    {
        var list = new List<ServiceToCheck>();

        // 1. Clusters (Dynamic from database)
        var clusters = (await _unitOfWork.ClusterRepository.GetAllAsync()).Where(c => !c.IsDeleted).ToList();

        foreach (var cluster in clusters)
        {
            var host = cluster.MasterNodeName;
            var port = cluster.ConnectionProtocol == ClusterConnectionProtocol.Https ? 443 : 80;

            if (cluster.ConnectionProtocol == ClusterConnectionProtocol.Http || cluster.ConnectionProtocol == ClusterConnectionProtocol.Https)
            {
                if ((cluster.SchedulerType & SchedulerType.FirecRestSlurm) != SchedulerType.FirecRestSlurm)
                {
                    // QScheduler
                    int resolvedPort = 4300;
                    if (cluster.CustomConfiguration != null &&
                        cluster.CustomConfiguration.TryGetValue("QSchedulerPort", out var portStr) &&
                        int.TryParse(portStr, out var customPort))
                    {
                        resolvedPort = customPort;
                    }
                    else if (cluster.Port.HasValue)
                    {
                        resolvedPort = cluster.Port.Value;
                    }
                    port = resolvedPort;
                }
            }
            else
            {
                // SSH
                port = cluster.Port ?? 22;
            }

            // If master node name is actually a URL, parse it to extract the real host and port
            if (Uri.TryCreate(cluster.MasterNodeName, UriKind.Absolute, out var uri))
            {
                host = uri.Host;
                port = uri.Port;
            }

            list.Add(new ServiceToCheck
            {
                Name = cluster.Name.ToLowerInvariant(),
                Type = "cluster",
                Protocol = cluster.ConnectionProtocol.ToString().ToLowerInvariant(),
                EndpointOrHost = host,
                Port = port,
                CommandOrPath = null,
                ProbeFunc = async (ct) => await TestTcpConnectionAsync(host, port, ct)
            });
        }

        // 2. HashiCorp Vault
        if (!string.IsNullOrWhiteSpace(VaultConnectorSettings.VaultBaseAddress))
        {
            var vaultUrl = VaultConnectorSettings.VaultBaseAddress.TrimEnd('/');
            var checkPath = "/v1/sys/health";
            list.Add(new ServiceToCheck
            {
                Name = "hashicorp vault",
                Type = "keymanagement",
                Protocol = vaultUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http",
                EndpointOrHost = vaultUrl,
                Port = null,
                CommandOrPath = checkPath.ToLowerInvariant(),
                ProbeFunc = async (ct) => await TestHttpEndpointAsync(vaultUrl + checkPath, ct)
            });
        }

        // 3. Keycloak / OIDC Identity
        if (!string.IsNullOrWhiteSpace(ExternalAuthConfiguration.BaseUrl))
        {
            var keycloakUrl = ExternalAuthConfiguration.BaseUrl.TrimEnd('/');
            var realm = ExternalAuthConfiguration.RealmName;
            var checkPath = !string.IsNullOrEmpty(realm) ? $"/realms/{realm}/.well-known/openid-configuration" : "/.well-known/openid-configuration";
            list.Add(new ServiceToCheck
            {
                Name = "keycloak",
                Type = "identity",
                Protocol = keycloakUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http",
                EndpointOrHost = keycloakUrl,
                Port = null,
                CommandOrPath = checkPath.ToLowerInvariant(),
                ProbeFunc = async (ct) => await TestHttpEndpointAsync(keycloakUrl + checkPath, ct)
            });
        }

        // 4. Expirio API
        if (!string.IsNullOrWhiteSpace(ExpirioSettings.BaseUrl))
        {
            var expirioUrl = ExpirioSettings.BaseUrl.TrimEnd('/');
            list.Add(new ServiceToCheck
            {
                Name = "expirio",
                Type = "accounting",
                Protocol = expirioUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http",
                EndpointOrHost = expirioUrl,
                Port = null,
                CommandOrPath = null,
                ProbeFunc = async (ct) => await TestHttpEndpointAsync(expirioUrl, ct)
            });
        }

        // 5. SSH Certificate Authority API
        if (!string.IsNullOrWhiteSpace(SshCaSettings.BaseUri))
        {
            var sshCaUrl = SshCaSettings.BaseUri.TrimEnd('/');
            list.Add(new ServiceToCheck
            {
                Name = "ssh ca",
                Type = "certificateauthority",
                Protocol = sshCaUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http",
                EndpointOrHost = sshCaUrl,
                Port = null,
                CommandOrPath = null,
                ProbeFunc = async (ct) => await TestHttpEndpointAsync(sshCaUrl, ct)
            });
        }

        // 6. LEXIS UserOrg Service
        if (!string.IsNullOrWhiteSpace(LexisAuthenticationConfiguration.BaseAddress))
        {
            var userOrgUrl = LexisAuthenticationConfiguration.BaseAddress.TrimEnd('/');
            var checkPath = "/api/version";
            list.Add(new ServiceToCheck
            {
                Name = "lexis userorg",
                Type = "identity",
                Protocol = userOrgUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http",
                EndpointOrHost = userOrgUrl,
                Port = null,
                CommandOrPath = checkPath,
                ProbeFunc = async (ct) => await TestHttpEndpointAsync(userOrgUrl + checkPath, ct)
            });
        }

        // 7. LEXIS Token Flow Service
        if (JwtTokenIntrospectionConfiguration.LexisTokenFlowConfiguration?.IsEnabled == true &&
            !string.IsNullOrWhiteSpace(JwtTokenIntrospectionConfiguration.LexisTokenFlowConfiguration.BaseUrl))
        {
            var tokenFlowUrl = JwtTokenIntrospectionConfiguration.LexisTokenFlowConfiguration.BaseUrl.TrimEnd('/');
            list.Add(new ServiceToCheck
            {
                Name = "lexis token flow",
                Type = "identity",
                Protocol = tokenFlowUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http",
                EndpointOrHost = tokenFlowUrl,
                Port = null,
                CommandOrPath = null,
                ProbeFunc = async (ct) => await TestHttpEndpointAsync(tokenFlowUrl, ct)
            });
        }

        // 8. SQL Database
        list.Add(new ServiceToCheck
        {
            Name = "sql server",
            Type = "database",
            Protocol = "sql",
            EndpointOrHost = "database connection",
            Port = null,
            CommandOrPath = "select 1",
            ProbeFunc = async (ct) =>
            {
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
                        HEAppE.DataAccessTier.MiddlewareContextSettings.ConnectionString)
                    {
                        ConnectTimeout = 2,
                        CommandTimeout = 2
                    };
                    using var connection = new Microsoft.Data.SqlClient.SqlConnection(builder.ConnectionString);
                    await connection.OpenAsync(ct);
                    try
                    {
                        using var command = new Microsoft.Data.SqlClient.SqlCommand("SELECT 1", connection);
                        await command.ExecuteScalarAsync(ct);
                    }
                    finally
                    {
                        connection.Close();
                    }
                    stopwatch.Stop();
                    return (true, stopwatch.ElapsedMilliseconds, null);
                }
                catch (Exception ex)
                {
                    stopwatch.Stop();
                    return (false, 0, ex.Message);
                }
            }
        });

        return list;
    }

    public SystemRoleAssignment AssignSystemRoleToUser(string username, AdaptorUserRoleType role)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByNameIgnoreQueryFilters(username)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", username);

        _ = _unitOfWork.AdaptorUserRoleRepository.GetByRoleName(role.ToString())
            ?? throw new RequestedObjectDoesNotExistException("AdaptorUserRoleNotFound", role);

        // The first system administrator ends the mode in which every Administrator administers the
        // whole instance; the other Administrators keep only their own projects from now on.
        var isFirstSystemAdministrator = role == AdaptorUserRoleType.Administrator &&
                                         !RoleAssignmentConfiguration.HasSystemAdministrator;

        RoleAssignmentConfiguration.AddDynamicRoleAssignment(username, role);

        var existingDbAssignment = _unitOfWork.SystemRoleAssignmentRepository.GetByUsernameAndRole(adaptorUser.Username, role);
        if (existingDbAssignment == null)
        {
            _unitOfWork.SystemRoleAssignmentRepository.Insert(new SystemRoleAssignment
            {
                Username = adaptorUser.Username,
                Role = role,
                CreatedAt = DateTime.UtcNow
            });
        }

        var groups = _unitOfWork.AdaptorUserGroupRepository.GetAll()
            .Where(ug => (string.IsNullOrEmpty(LexisAuthenticationConfiguration.HEAppEGroupNamePrefix) || !ug.Name.StartsWith(LexisAuthenticationConfiguration.HEAppEGroupNamePrefix)) &&
                         (string.IsNullOrEmpty(ExternalAuthConfiguration.HEAppEUserPrefix) || !ug.Name.StartsWith(ExternalAuthConfiguration.HEAppEUserPrefix)))
            .ToList();

        foreach (var group in groups)
        {
            var existingAssignment = adaptorUser.AdaptorUserUserGroupRoles?
                .FirstOrDefault(r => r.AdaptorUserGroupId == group.Id && r.AdaptorUserRoleId == (long)role);

            if (existingAssignment != null)
            {
                if (existingAssignment.IsDeleted)
                {
                    existingAssignment.IsDeleted = false;
                    existingAssignment.CreatedAt = DateTime.UtcNow;
                }
            }
            else
            {
                adaptorUser.CreateSpecificUserRoleForUser(group, role);
            }
        }

        _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
        _unitOfWork.Save();

        EvictUserCache(adaptorUser.Id, adaptorUser.Username);

        if (isFirstSystemAdministrator)
            _logger.LogWarning(
                "Account Id {UserId} became the first system administrator. Instance-wide administration is from now on limited to system administrators; every other Administrator, including the one who made this assignment, administers only the projects in which the role is held.",
                adaptorUser.Id);

        return new SystemRoleAssignment
        {
            Username = adaptorUser.Username,
            Role = role,
            Source = RoleAssignmentConfiguration.GetRoleAssignmentSource(adaptorUser.Username, role)
        };
    }

    public SystemRoleAssignment RemoveSystemRoleFromUser(string username, AdaptorUserRoleType role)
    {
        var adaptorUser = _unitOfWork.AdaptorUserRepository.GetByNameIgnoreQueryFilters(username)
                          ?? throw new RequestedObjectDoesNotExistException("AdaptorUserNotFound", username);

        _ = _unitOfWork.AdaptorUserRoleRepository.GetByRoleName(role.ToString())
            ?? throw new RequestedObjectDoesNotExistException("AdaptorUserRoleNotFound", role);

        RoleAssignmentConfiguration.RemoveDynamicRoleAssignment(username, role);

        var dbAssignment = _unitOfWork.SystemRoleAssignmentRepository.GetByUsernameAndRole(adaptorUser.Username, role);
        if (dbAssignment != null)
        {
            _unitOfWork.SystemRoleAssignmentRepository.Delete(dbAssignment);
        }

        var assignments = adaptorUser.AdaptorUserUserGroupRoles?
            .Where(r => r.AdaptorUserRoleId == (long)role && !r.IsDeleted)
            .ToList();

        if (assignments != null && assignments.Any())
        {
            foreach (var assignment in assignments)
            {
                assignment.IsDeleted = true;
                assignment.ModifiedAt = DateTime.UtcNow;
            }

            _unitOfWork.AdaptorUserRepository.Update(adaptorUser);
        }

        _unitOfWork.Save();

        EvictUserCache(adaptorUser.Id, adaptorUser.Username);

        if (role == AdaptorUserRoleType.Administrator && !RoleAssignmentConfiguration.HasSystemAdministrator)
            _logger.LogWarning(
                "The last system administrator (account Id {UserId}) was removed. Every holder of the Administrator role administers the whole instance and all projects again until a system administrator is defined.",
                adaptorUser.Id);

        return new SystemRoleAssignment
        {
            Username = adaptorUser.Username,
            Role = role,
            Source = RoleAssignmentConfiguration.GetRoleAssignmentSource(adaptorUser.Username, role)
        };
    }

    public List<SystemRoleAssignment> ListSystemRoleAssignments()
    {
        var dbAssignments = _unitOfWork.SystemRoleAssignmentRepository.GetAll();
        RoleAssignmentConfiguration.LoadDynamicRoleAssignments(dbAssignments);
        return RoleAssignmentConfiguration.GetAllRoleAssignments();
    }


    private class ServiceToCheck
    {
        public string Name { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Protocol { get; set; } = string.Empty;
        public string? EndpointOrHost { get; set; }
        public int? Port { get; set; }
        public string? CommandOrPath { get; set; }
        public Func<CancellationToken, Task<(bool Success, long ResponseTimeMs, string? Error)>> ProbeFunc { get; set; } = null!;
    }


#pragma warning disable IDE1006
    private string _expirioToken
    {
        get => _httpContextKeys.Context.ExpirioToken;
    }
#pragma warning restore IDE1006

    private void EvictUserCache(long userId, string username = null)
    {
        CacheUtils.EvictUserCache(LogicFactory.GetService<IMemoryCache>(), userId, username, _logger);
    }

    #endregion
}
