using System.Collections.Generic;
using System.Threading.Tasks;
using HEAppE.ExtModels.ClusterInformation.Models;

namespace HEAppE.ServiceTier.ClusterInformation;

public interface IClusterInformationService
{
    Task<IEnumerable<ClusterExt>> ListAvailableClusters(string clusterName, string nodeTypeName,
        string projectName,
        string[] accountingString, string commandTemplateName, bool forceRefresh);

    public ClusterClearCacheInfoExt ListAvailableClustersClearCache();

    Task<IEnumerable<string>> RequestCommandTemplateParametersName(long commandTemplateId, long projectId,
        string userScriptPath);

    Task<ClusterNodeUsageExt> GetCurrentClusterNodeUsage(long clusterNodeId, long projectId);

    Task<string> GetMachineArchitecture(long clusterNodeTypeId, long projectId);
    Task<string> GetMachineInfo(long clusterNodeTypeId, long projectId);

    Task<string> GetMachineCalibration(long clusterNodeTypeId, string calibrationId, string endpoint, long projectId);
}