#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.FileTransfer;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using HEAppE.DomainObjects.JobReporting.Enums;
using HEAppE.DomainObjects.Management;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.DomainObjects.Monitoring;
using static HEAppE.DomainObjects.Management.Status;

namespace HEAppE.BusinessLogicTier.Logic.Management;

public interface IManagementLogic
{
    CommandTemplate CreateCommandTemplate(string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelExecutableFile, string modelPreparationScript,
        long modelProjectId, long modelClusterNodeTypeId);

    Task<CommandTemplate> CreateCommandTemplateFromGeneric(long genericCommandTemplateId, string name, long projectId,
        string description, string code, string executableFile, string preparationScript, long? adaptorUserId);

    CommandTemplate ModifyCommandTemplate(long modelId, string modelName, string modelDescription,
        string modelExtendedAllocationCommand, string modelExecutableFile, string modelPreparationScript,
        long modelClusterNodeTypeId, bool modelIsEnabled);

    Task<CommandTemplate> ModifyCommandTemplateFromGeneric(long commandTemplateId, string name, long projectId,
        string description, string code, string executableFile, string preparationScript, long? adaptorUserId);

    void RemoveCommandTemplate(long commandTemplateId);

    List<Project> ListProjects();

    Project GetProjectByAccountingString(string accountingString);

    Project GetProjectById(long id);

    Project CreateProject(string accountingString, UsageType usageType, string name, string description,
        DateTime startDate, DateTime endDate, bool useAccountingStringForScheduler, string piEmail, bool isOneToOneMapping,
        AdaptorUser loggedUser);

    Project ModifyProject(long id, UsageType usageType, string modelName, string description, DateTime startDate,
        DateTime endDate, bool? useAccountingStringForScheduler, bool isOneToOneMapping);

    void RemoveProject(long id);
    Task<List<SecureShellKey>> GetSecureShellKeys(long projectId, long? adaptorUserId, bool isAdministrator);

    Task<List<SecureShellKey>> RenameClusterAuthenticationCredentials(string oldUsername, string newUsername,
        string newPassword, long projectId, long? adaptorUserId, bool isAdministrator);
    Task<List<SecureShellKey>> CreateSecureShellKey(IEnumerable<(string, string)> credentials, long projectId,
        long? adaptorUserId, ClusterAuthenticationCredentialsAuthType? preferredAuthType = null);
    
    Task<SecureShellKey> RegenerateSecureShellKey(string username, string password, long projectId, bool isAdministrator, long? ownerUserId = null);
    
    Task RemoveSecureShellKey(string publicKey, long projectId, bool isAdministrator, long? ownerUserId = null);

    Task<CredentialResponse> CreateCredential(string? username, string? password, ClusterAuthenticationCredentialsAuthType? authType, 
                                              bool? generateNewKey, string? privateKey, string? passphrase, long projectId, long? adaptorUserId);

    Task<List<CredentialResponse>> GetCredentials(long projectId, long? adaptorUserId, bool isAdministrator);

    //Task<List<CredentialResponse>> ModifyCredential(string username, string? password, ClusterAuthenticationCredentialsAuthType authType, bool? generateNewKey, 
    //                                                string? privateKey, string? passphrase, long projectId, long? adaptorUserId, bool isAdministrator);
    Task<List<CredentialResponse>> ModifyCredential(string oldUsername, string newUsername, string newPassword, long projectId, 
                                                    long? adaptorUserId, bool isAdministrator);

    Task RemoveCredential(string username, long projectId, long? adaptorUserId = null, bool isAdministrator = false);

    ClusterProject GetProjectAssignmentToClusterById(long projectId, long clusterId);
    List<ClusterProject> GetProjectAssignmentToClusters(long projectId);
    ClusterProject CreateProjectAssignmentToCluster(long projectId, long clusterId, string scratchStoragePath,
        string  projectStoragePath, ClusterAuthenticationCredentialsAuthType preferredAuthType);
    ClusterProject ModifyProjectAssignmentToCluster(long projectId, long clusterId, string scratchStoragePath,
        string projectStoragePath, ClusterAuthenticationCredentialsAuthType preferredAuthType);
    void RemoveProjectAssignmentToCluster(long projectId, long clusterId);

    Task<List<ClusterInitReport>> InitializeClusterScriptDirectory(long projectId,
        bool overwriteExistingProjectRootDirectory,
        long? adaptorUserId, string username, bool isAdministrator = false);
    
    public Task<List<ClusterAccessReport>> TestClusterAccessForAccount(long projectId, string username,
        long? adaptorUserId, bool isAdministrator = false);
    public Task<List<ClusterAccountStatus>> ClusterAccountStatus(long projectId, string username, long? adaptorUserId, bool isAdministrator = false);
    CommandTemplateParameter GetCommandTemplateParameterById(long id);

    CommandTemplateParameter CreateCommandTemplateParameter(string modelIdentifier, string modelQuery,
        string modelDescription, long modelCommandTemplateId, bool isVisible = true);

    CommandTemplateParameter ModifyCommandTemplateParameter(long id, string modelIdentifier, string modelQuery,
        string modelDescription);

    void RemoveCommandTemplateParameter(long id);
    List<CommandTemplate> ListCommandTemplates(long projectId);
    SubProject CreateSubProject(string identifier, long projectId);

    SubProject CreateSubProject(long modelProjectId, string modelIdentifier, string modelDescription,
        DateTime modelStartDate, DateTime? modelEndDate);

    SubProject ModifySubProject(long modelId, string modelIdentifier, string modelDescription, DateTime modelStartDate,
        DateTime? modelEndDate);

    void RemoveSubProject(long modelId);
    void ComputeAccounting(DateTime modelStartTime, DateTime modelEndTime, long projectId);
    Cluster GetClusterById(long clusterId, ClusterDetailLevel detailLevel = ClusterDetailLevel.Full);
    Cluster GetByIdWithProxyConnection(long clusterId);

    Task<Cluster> CreateCluster(string name, string description, string masterNodeName, SchedulerType schedulerType,
        ClusterConnectionProtocol clusterConnectionProtocol,
        string timeZone, int? port, bool updateJobStateByServiceAccount, string domainName, long? proxyConnectionId,
        Dictionary<string, string>? customConfiguration, Dictionary<string, bool>? customConfigurationVaultToggles);

    Task<Cluster> ModifyCluster(long id, string name, string description, string masterNodeName, SchedulerType schedulerType,
        ClusterConnectionProtocol clusterConnectionProtocol,
        string timeZone, int? port, bool updateJobStateByServiceAccount, string domainName, long? proxyConnectionId,
        Dictionary<string, string>? customConfiguration, Dictionary<string, bool>? customConfigurationVaultToggles);

    void RemoveCluster(long id);

    List<ClusterNodeType> ListClusterNodeTypes();

    ClusterNodeType GetClusterNodeTypeById(long id);

    ClusterNodeType CreateClusterNodeType(string name, string description, int? numberOfNodes, int coresPerNode,
        string queue, string qualityOfService, int? maxWalltime,
        string clusterAllocationName, long? clusterId, long? fileTransferMethodId, long? clusterNodeTypeAggregationId);

    ClusterNodeType ModifyClusterNodeType(long id, string name, string description, int? numberOfNodes,
        int coresPerNode, string queue, string qualityOfService, int? maxWalltime,
        string clusterAllocationName, long? clusterId, long? fileTransferMethodId, long? clusterNodeTypeAggregationId);

    void RemoveClusterNodeType(long id);
    ClusterProxyConnection GetClusterProxyConnectionById(long id);
    List<ClusterProxyConnection> GetClusterProxyConnections();

    ClusterProxyConnection CreateClusterProxyConnection(string host, int port, string username, string password,
        ProxyType type);

    ClusterProxyConnection ModifyClusterProxyConnection(long id, string host, int port, string username,
        string password, ProxyType type);

    void RemoveClusterProxyConnection(long id);

    List<FileTransferMethod> ListFileTransferMethods();

    FileTransferMethod GetFileTransferMethodById(long id);

    FileTransferMethod CreateFileTransferMethod(string serverHostname, FileTransferProtocol protocol, long clusterId,
        int? port);

    FileTransferMethod ModifyFileTransferMethod(long id, string serverHostname, FileTransferProtocol protocol,
        long clusterId, int? port);

    void RemoveFileTransferMethod(long id);
    ClusterNodeTypeAggregation GetClusterNodeTypeAggregationById(long id);
    List<ClusterNodeTypeAggregation> GetClusterNodeTypeAggregations();

    ClusterNodeTypeAggregation CreateClusterNodeTypeAggregation(string name, string description, string allocationType,
        DateTime validityFrom, DateTime? validityTo);

    ClusterNodeTypeAggregation ModifyClusterNodeTypeAggregation(long id, string name, string description,
        string allocationType, DateTime validityFrom, DateTime? validityTo);

    void RemoveClusterNodeTypeAggregation(long id);

    List<ClusterNodeTypeAggregationAccounting> ListClusterNodeTypeAggregationAccountings();

    ClusterNodeTypeAggregationAccounting GetClusterNodeTypeAggregationAccountingById(long clusterNodeTypeAggregationId,
        long accountingId);

    ClusterNodeTypeAggregationAccounting CreateClusterNodeTypeAggregationAccounting(long clusterNodeTypeAggregationId,
        long accountingId);

    void RemoveClusterNodeTypeAggregationAccounting(long clusterNodeTypeAggregationId, long accountingId);

    List<Accounting> ListAccountings();

    Accounting GetAccountingById(long id);

    Accounting CreateAccounting(string formula, DateTime validityFrom, DateTime? validityTo);

    Accounting ModifyAccounting(long id, string formula, DateTime validityFrom, DateTime? validityTo);

    void RemoveAccounting(long id);

    ProjectClusterNodeTypeAggregation GetProjectClusterNodeTypeAggregationById(long projectId,
        long clusterNodeTypeAggregationId);

    List<ProjectClusterNodeTypeAggregation> GetProjectClusterNodeTypeAggregationsByProjectId(long projectId);

    ProjectClusterNodeTypeAggregation CreateProjectClusterNodeTypeAggregation(long projectId,
        long clusterNodeTypeAggregationId, long allocationAmount);

    ProjectClusterNodeTypeAggregation ModifyProjectClusterNodeTypeAggregation(long projectId,
        long clusterNodeTypeAggregationId, long allocationAmount);

    void RemoveProjectClusterNodeTypeAggregation(long projectId, long clusterNodeTypeAggregationId);
    List<AccountingState> ListAccountingStates(long projectId);

    Task<string> BackupDatabase();
    string BackupDatabaseTransactionLogs();
    List<DatabaseBackup> ListDatabaseBackups(DateTime? fromDateTime, DateTime? toDateTime, DatabaseBackupType type);
    void RestoreDatabase(string backupFileName, bool includeLogs);
    Task<byte[]> ExportMigrationPackage(string? passphrase);
    Task ImportMigrationPackage(Stream encryptedPackageStream, string? passphrase);

    Task<Status> Status(long projectId, DateTime? timeFrom, DateTime? timeTo);

    StatusCheckLogs StatusErrorLogs(long projectId, DateTime? timeFrom, DateTime? timeTo);

    Task<dynamic> CheckClusterProjectCredentialsStatus();
    AdaptorUserCreated CreateAdaptorUser(string username);
    AdaptorUserCreated ModifyAdaptorUser(string oldUsername, string newUsername);
    AdaptorUserCreated SetAdaptorUserBlockStatus(string username, bool isBlocked);
    string DeleteAdaptorUser(string modelUsername);
    AdaptorUser GetAdaptorUserByUsername(string username);
    AdaptorUser AssignAdaptorUserToProject(string modelUsername, long modelProjectId, AdaptorUserRoleType modelRole);
    AdaptorUser RemoveAdaptorUserFromProject(string modelUsername, long modelProjectId, AdaptorUserRoleType modelRole);
    List<AdaptorUser> ListAdaptorUsersInProject(long projectId);
    CommandTemplate CreateGenericCommandTemplate(string modelName, string modelDescription, string modelExtendedAllocationCommand, string modelPreparationScript, long modelProjectId, long modelClusterNodeTypeId);
    CommandTemplate ModifyGenericCommandTemplate(long modelId, string modelName, string modelDescription, string modelExtendedAllocationCommand, string modelPreparationScript, long modelClusterNodeTypeId, bool modelIsEnabled);
    List<AdaptorUser>  ListAdaptorUsersInUserGroup(long userGroupId);
    AdaptorUser AssignAdaptorUserToUserGroup(string modelUsername, long modelUserGroupId, AdaptorUserRoleType modelRole);
    AdaptorUser RemoveAdaptorUserFromUserGroup(string modelUsername, long modelUserGroupId, AdaptorUserRoleType modelRole);
    List<AdaptorUser> ListAdaptorUsers();
    Task<JobMonitoringPage> GetJobsMonitoring(int pageSize, long? lastJobId);
    Task<ExternalServicesReport> GetExternalServicesReport(DateTime? from, DateTime? to);
    Task<List<ExternalServiceHealthLog>> GetJobExternalServiceLogs(long jobId);
    Task<List<ExternalServiceStatistics>> GetExternalServicesStatistics(DateTime? from, DateTime? to, string serviceName = null, long? clusterId = null);
    Task<List<ExternalServiceLiveStatus>> GetExternalServicesLiveStatus();
    Task LogExternalServiceHealth(ExternalServiceHealthLog log);
    Task PurgeOldExternalServiceHealthLogs();
    SystemRoleAssignment AssignSystemRoleToUser(string username, AdaptorUserRoleType role);
    SystemRoleAssignment RemoveSystemRoleFromUser(string username, AdaptorUserRoleType role);
    List<SystemRoleAssignment> ListSystemRoleAssignments();
}
