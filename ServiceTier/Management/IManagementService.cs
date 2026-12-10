#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.FileTransfer;
using HEAppE.DomainObjects.JobReporting.Enums;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.ExtModels.UserAndLimitationManagement.Models;
using HEAppE.ExtModels.ClusterInformation.Models;
using HEAppE.ExtModels.FileTransfer.Models;
using HEAppE.ExtModels.JobManagement.Models;
using HEAppE.ExtModels.Management.Models;

namespace HEAppE.ServiceTier.Management;

public interface IManagementService
{
    ExtendedCommandTemplateExt CreateCommandTemplateModel(string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelExecutableFile, string modelPreparationScript,
        long modelProjectId, long modelClusterNodeTypeId);

    Task<CommandTemplateExt> CreateCommandTemplateFromGeneric(long genericCommandTemplateId, string name,
        long projectId,
        string description, string extendedAllocationCommand, string executableFile, string preparationScript);

    ExtendedCommandTemplateExt ModifyCommandTemplateModel(long modelId, string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelExecutableFile, string modelPreparationScript,
        long modelClusterNodeTypeId, bool modelIsEnabled);

    Task<CommandTemplateExt> ModifyCommandTemplateFromGeneric(long commandTemplateId, string name, long projectId,
        string description, string extendedAllocationCommand, string executableFile, string preparationScript);

    void RemoveCommandTemplate(long commandTemplateId);

    List<ProjectExt> ListProjects();

    ProjectExt GetProjectByAccountingString(string accountingString);

    ProjectExt GetProjectById(long id);

    ProjectExt CreateProject(string accountingString, UsageType usageType, string name, string description,
        DateTime startDate, DateTime endDate, bool useAccountingStringForScheduler, string piEmail, bool isOneToOneMapping);

    ProjectExt ModifyProject(long id, UsageType usageType, string name, string description, DateTime startDate,
        DateTime endDate, bool? useAccountingStringForScheduler, bool isOneToOneMapping);

    void RemoveProject(long id);

    ClusterProjectExt GetProjectAssignmentToClusterById(long projectId, long clusterId);
    ClusterProjectExt[] GetProjectAssignmentToClusters(long projectId);

    ClusterProjectExt CreateProjectAssignmentToCluster(long projectId, long clusterId, string scratchStoragePath, string projectStoragePath, ClusterAuthenticationCredentialsAuthType preferredAuthType);

    ClusterProjectExt ModifyProjectAssignmentToCluster(long projectId, long clusterId, string scratchStoragePath, string projectStoragePath, ClusterAuthenticationCredentialsAuthType preferredAuthType);

    void RemoveProjectAssignmentToCluster(long projectId, long clusterId);

    Task<List<PublicKeyExt>> GetSecureShellKeys(long projectId);

    Task<List<PublicKeyExt>> CreateSecureShellKey(IEnumerable<(string, string)> credentials, long projectId);

    Task<PublicKeyExt> RegenerateSecureShellKey(string username, string password, string publicKey, long projectId);

    Task RemoveSecureShellKey(string username, string publicKey, long projectId);

    Task<CredentialResponseExt> CreateCredential(long projectId, string? username, ClusterAuthenticationCredentialsAuthType? authType, 
                                                      bool? generateNewKey, string? privateKey, string? password, string? passphrase, long? adaptorUserId = null);                                              
    
    Task<List<CredentialResponseExt>> GetCredentials(long projectId, long? adaptorUserId = null);

    Task<List<CredentialResponseExt>> ModifyCredential(string oldUsername, string newUsername, string newPassword, long projectId, long? adaptorUserId = null);

    Task RemoveCredential(long projectId, string username, long? adaptorUserId = null);

    public Task<List<ClusterInitReportExt>> InitializeClusterScriptDirectory(long projectId,
        bool overwriteExistingProjectRootDirectory, string username);

    public Task<List<ClusterAccessReportExt>> TestClusterAccessForAccount(long modelProjectId, string username);
    public Task<List<ClusterAccountStatusExt>> ClusterAccountStatus(long modelProjectId, string username);

    ExtendedCommandTemplateParameterExt GetCommandTemplateParameterById(long id);

    ExtendedCommandTemplateParameterExt CreateCommandTemplateParameter(string modelIdentifier, string modelQuery,
        string modelDescription, long modelCommandTemplateId, bool isVisible = true);

    ExtendedCommandTemplateParameterExt ModifyCommandTemplateParameter(long id, string modelIdentifier,
        string modelQuery, string modelDescription);

    string RemoveCommandTemplateParameter(long id);
    List<ExtendedCommandTemplateExt> ListCommandTemplates(long projectId);
    ExtendedCommandTemplateExt ListCommandTemplate(long commandTemplateId);
    SubProjectExt ListSubProject(long subProjectId);
    List<SubProjectExt> ListSubProjects(long projectId);

    SubProjectExt CreateSubProject(long modelProjectId, string modelIdentifier, string modelDescription,
        DateTime modelStartDate, DateTime? modelEndDate);

    SubProjectExt ModifySubProject(long modelId, string modelIdentifier, string modelDescription,
        DateTime modelStartDate, DateTime? modelEndDate);

    void RemoveSubProject(long modelId);
    ExtendedClusterExt GetClusterById(long clusterId, ClusterDetailLevelExt detailLevel = ClusterDetailLevelExt.Full);
    List<ExtendedClusterExt> GetClusters(ClusterDetailLevelExt detailLevel = ClusterDetailLevelExt.Full);

    Task<ExtendedClusterExt> CreateCluster(string name, string description, string masterNodeName, SchedulerType schedulerType,
        ClusterConnectionProtocol clusterConnectionProtocol,
        string timeZone, int? port, bool updateJobStateByServiceAccount, string domainName, long? proxyConnectionId,
        Dictionary<string, string>? customConfiguration, Dictionary<string, bool>? customConfigurationVaultToggles);

    Task<ExtendedClusterExt> ModifyCluster(long id, string name, string description, string masterNodeName,
        SchedulerType schedulerType, ClusterConnectionProtocol clusterConnectionProtocol,
        string timeZone, int? port, bool updateJobStateByServiceAccount, string domainName, long? proxyConnectionId,
        Dictionary<string, string>? customConfiguration, Dictionary<string, bool>? customConfigurationVaultToggles);

    void RemoveCluster(long id);

    List<ClusterNodeTypeExt> ListClusterNodeTypes();

    ClusterNodeTypeExt GetClusterNodeTypeById(long clusterId);

    ClusterNodeTypeExt CreateClusterNodeType(string name, string description, int? numberOfNodes, int coresPerNode,
        string queue, string qualityOfService, int? maxWalltime,
        string clusterAllocationName, long? clusterId, long? fileTransferMethodId, long? clusterNodeTypeAggregationId);

    ClusterNodeTypeExt ModifyClusterNodeType(long id, string name, string description, int? numberOfNodes,
        int coresPerNode, string queue, string qualityOfService,
        int? maxWalltime, string clusterAllocationName, long? clusterId, long? fileTransferMethodId,
        long? clusterNodeTypeAggregationId);

    void RemoveClusterNodeType(long id);
    ClusterProxyConnectionExt GetClusterProxyConnectionById(long clusterProxyConnectionId);
    List<ClusterProxyConnectionExt> GetClusterProxyConnections();

    ClusterProxyConnectionExt CreateClusterProxyConnection(string host, int port, string username, string password,
        ProxyType type);

    ClusterProxyConnectionExt ModifyClusterProxyConnection(long id, string host, int port, string username,
        string password, ProxyType type);

    void RemoveClusterProxyConnection(long id);

    List<FileTransferMethodNoCredentialsExt> ListFileTransferMethods();

    FileTransferMethodNoCredentialsExt GetFileTransferMethodById(long fileTransferMethodId);

    FileTransferMethodNoCredentialsExt CreateFileTransferMethod(string serverHostname, FileTransferProtocol protocol, long clusterId,
        int? port);

    FileTransferMethodNoCredentialsExt ModifyFileTransferMethod(long id, string serverHostname, FileTransferProtocol protocol,
        long clusterId, int? port);

    void RemoveFileTransferMethod(long id);
    ClusterNodeTypeAggregationExt GetClusterNodeTypeAggregationById(long id);
    List<ClusterNodeTypeAggregationExt> GetClusterNodeTypeAggregations();

    ClusterNodeTypeAggregationExt CreateClusterNodeTypeAggregation(string name, string description,
        string allocationType, DateTime validityFrom,
        DateTime? validityTo);

    ClusterNodeTypeAggregationExt ModifyClusterNodeTypeAggregation(long id, string name, string description,
        string allocationType, DateTime validityFrom,
        DateTime? validityTo);

    void RemoveClusterNodeTypeAggregation(long id);

    List<ClusterNodeTypeAggregationAccountingExt> ListClusterNodeTypeAggregationAccountings();

    ClusterNodeTypeAggregationAccountingExt GetClusterNodeTypeAggregationAccountingById(
        long clusterNodeTypeAggregationId, long accountingId);

    ClusterNodeTypeAggregationAccountingExt CreateClusterNodeTypeAggregationAccounting(
        long clusterNodeTypeAggregationId, long accountingId);

    void RemoveClusterNodeTypeAggregationAccounting(long clusterNodeTypeAggregationId, long accountingId);

    List<AccountingExt> ListAccountings();

    AccountingExt GetAccountingById(long id);

    AccountingExt CreateAccounting(string formula, DateTime validityFrom, DateTime? validityTo);

    AccountingExt ModifyAccounting(long id, string formula, DateTime validityFrom, DateTime? validityTo);

    void RemoveAccounting(long id);

    ProjectClusterNodeTypeAggregationExt GetProjectClusterNodeTypeAggregationById(long projectId,
        long clusterNodeTypeAggregationId);

    List<ProjectClusterNodeTypeAggregationExt> GetProjectClusterNodeTypeAggregations();
    List<ProjectClusterNodeTypeAggregationExt> GetProjectClusterNodeTypeAggregationsByProjectId(long projectId);

    ProjectClusterNodeTypeAggregationExt CreateProjectClusterNodeTypeAggregation(long projectId,
        long clusterNodeTypeAggregationId, long allocationAmount);

    ProjectClusterNodeTypeAggregationExt ModifyProjectClusterNodeTypeAggregation(long projectId,
        long clusterNodeTypeAggregationId, long allocationAmount);

    void RemoveProjectClusterNodeTypeAggregation(long projectId, long clusterNodeTypeAggregationId);
    void ComputeAccounting(DateTime modelStartTime, DateTime modelEndTime, long projectId);
    List<AccountingStateExt> ListAccountingStates(long projectId);
    Task<string> BackupDatabase();
    string BackupDatabaseTransactionLogs();
    List<DatabaseBackupExt> ListDatabaseBackups(DateTime? fromDateTime, DateTime? toDateTime, DatabaseBackupTypeExt? type);
    void RestoreDatabase(string backupFileName, bool includeLogs);
    Task<byte[]> ExportMigrationPackage(string? passphrase);
    Task ImportMigrationPackage(Stream encryptedPackageStream, string? passphrase);
    public Task<List<PublicKeyExt>> ModifyClusterAuthenticationCredential(string oldUsername, string newUsername,
        string newPassword, long projectId);

    Task<StatusExt> Status(long projectId, DateTime? timeFrom, DateTime? timeTo);

    StatusCheckLogsExt StatusErrorLogs(long projectId, DateTime? timeFrom, DateTime? timeTo);
    AdaptorUserCreatedExt CreateAdaptorUser(string username);
    AdaptorUserCreatedExt ModifyAdaptorUser(string oldUsername, string newUsername);
    AdaptorUserCreatedExt SetAdaptorUserBlockStatus(string username, bool isBlocked);
    string DeleteAdaptorUser(string modelUsername);
    AdaptorUserExt GetAdaptorUserByUsername(string username);
    AdaptorUserExt AssignAdaptorUserToProject(string modelUsername, long modelProjectId, AdaptorUserRoleType modelRole);
    AdaptorUserExt RemoveAdaptorUserFromProject(string modelUsername, long modelProjectId, AdaptorUserRoleType modelRole);
    AdaptorUserExt[] ListAdaptorUsersInProject(long projectId);
    ExtendedCommandTemplateExt CreateGenericCommandTemplate(string modelName, string modelDescription, string modelExtendedAllocationCommand, string modelPreparationScript, long modelProjectId, long modelClusterNodeTypeId);
    ExtendedCommandTemplateExt ModifyGenericCommandTemplate(long modelId, string modelName, string modelDescription, string modelExtendedAllocationCommand, string modelPreparationScript, long modelClusterNodeTypeId, bool modelIsEnabled);
    AdaptorUserExt[] ListAdaptorUsersInUserGroup(long userGroupId);
    AdaptorUserExt AssignAdaptorUserToUserGroup(string modelUsername, long modelUserGroupId, AdaptorUserRoleType modelRole);
    AdaptorUserExt RemoveAdaptorUserFromUserGroup(string modelUsername, long modelUserGroupId, AdaptorUserRoleType modelRole);
    List<AdaptorUserExt> ListAdaptorUsers();
    Task<JobMonitoringPageExt> GetJobsMonitoring(int pageSize, long? lastJobId);
    Task<ExternalServicesReportExt> GetExternalServicesReport(DateTime? from, DateTime? to);
    Task<List<JobExternalServiceLogExt>> GetJobExternalServiceLogs(long jobId);
    Task<List<ExternalServiceStatisticsExt>> GetExternalServicesStatistics(DateTime? from, DateTime? to, string? serviceName, long? clusterId);
    Task<List<ExternalServiceLiveStatusExt>> GetExternalServicesLiveStatus();
    SystemRoleAssignmentExt AssignSystemRoleToUser(string modelUsername, AdaptorUserRoleType modelRole);
    SystemRoleAssignmentExt RemoveSystemRoleFromUser(string modelUsername, AdaptorUserRoleType modelRole);
    List<SystemRoleAssignmentExt> ListSystemRoleAssignments();
}
