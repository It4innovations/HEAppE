using System.Collections.Generic;
using System.Threading.Tasks;
using HEAppE.ExtModels.JobManagement.Models;

namespace HEAppE.ServiceTier.JobManagement;

public interface IJobManagementService
{
    Task<SubmittedJobInfoExt> CreateJob(JobSpecificationExt specification);
    Task<SubmittedJobInfoExt> SubmitJobAsync(long createdJobInfoId);
    Task<SubmittedJobInfoExt> GetActualTasksInfo(long submittedJobInfoId);
    Task<SubmittedJobInfoExt> CancelJob(long submittedJobInfoId);
    Task<bool> DeleteJob(long submittedJobInfoId, bool archiveLogs);
    Task<SubmittedJobInfoExt[]> ListJobsForCurrentUser(string jobStates = null, int? limit = null, int? offset = null, long? userId = null, long? clusterId = null, long? subProjectId = null, long? projectId = null);
    Task<AdminJobPagedResultExt> ListDetailedJobsForAdmin(string jobStates = null, int? limit = null, int? offset = null, long? userId = null, long? clusterId = null, long? subProjectId = null, long? projectId = null, string search = null);
    Task<SubmittedJobInfoExt> CurrentInfoForJob(long submittedJobInfoId, bool forceDirectQuery = false);
    Task CopyJobDataToTempAsync(long createdJobInfoId, string path);
    Task CopyJobDataFromTempAsync(long createdJobInfoId);
    Task<IEnumerable<string>> AllocatedNodesIPsAsync(long submittedTaskInfoId);
    Task<DryRunJobInfoExt> DryRunJob(long modelProjectId, long modelClusterNodeTypeId, long modelNodes,
        long modelTasksPerNode, long modelWallTimeInMinutes);
    Task ProcessTaskCallbackAsync(string scheduledJobId, string token, string? rawResponse, string? qSchedulerState);
    Task<long> OpenQSchedulerSessionAsync(long clusterId, long projectId, string machineId, int walltimeLimitSecs);
    Task CloseQSchedulerSessionAsync(long clusterId, long projectId, long sessionId);
    Task<QSchedulerSessionInfoExt> GetQSchedulerSessionInfoAsync(long sessionId);
    Task<SubmittedJobInfoExt> CreateAndSubmitQSchedulerJob(QSchedulerJobSpecificationExt specification);
    Task<IEnumerable<QSchedulerSessionInfoExt>> ListQSchedulerSessionsAsync(string state = null, long? clusterId = null, long? projectId = null);
    Task<System.IO.Stream> GetQuantumTaskResultAsync(long submittedTaskId);
    Task<System.IO.Stream> GetQuantumTaskArtifactAsync(long submittedTaskId, string artifactName);
}