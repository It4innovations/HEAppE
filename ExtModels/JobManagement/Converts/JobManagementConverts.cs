using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.FileTransfer;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using HEAppE.DomainObjects.JobReporting.Enums;
using HEAppE.DomainObjects.Management;
using HEAppE.ExtModels.ClusterInformation.Converts;
using HEAppE.ExtModels.ClusterInformation.Models;
using HEAppE.ExtModels.JobManagement.Models;
using HEAppE.ExtModels.JobReporting.Models;
using HEAppE.ExtModels.Management.Models;
using HEAppE.ExtModels.UserAndLimitationManagement.Models;
using static HEAppE.DomainObjects.Management.Status;
using static HEAppE.ExtModels.Management.Models.StatusCheckLogsExt;
using static HEAppE.ExtModels.Management.Models.StatusCheckLogsExt.ByClusterAuthenticationCredentialExt;
using System;
using System.Collections.Generic;
using System.Linq;
using HEAppE.HpcConnectionFramework.Configuration;

namespace HEAppE.ExtModels.JobManagement.Converts;

public static class JobManagementConverts
{
    #region Methods for Object Converts
    
    public static DryRunJobInfoExt ConvertIntToExt(this DryRunJobInfo dryRunJobInfoExt)
    {
        var convert = new DryRunJobInfoExt
        {
            JobId = dryRunJobInfoExt.JobId,
            StartTime = dryRunJobInfoExt.StartTime,
            Processors = dryRunJobInfoExt.Processors,
            Node = dryRunJobInfoExt.Node,
            Partition = dryRunJobInfoExt.Partition,
            Message = dryRunJobInfoExt.Message
        };
        return convert;
    }

    public static JobSpecification ConvertExtToInt(this JobSpecificationExt jobSpecification, long projectId,
        long? subProject)
    {
        var result = new JobSpecification
        {
            Name = jobSpecification.Name,
            ProjectId = projectId,
            SubProjectId = subProject,
            WaitingLimit = jobSpecification.WaitingLimit ?? 0,
            WalltimeLimit = jobSpecification.WalltimeLimit,
            NotificationEmail = jobSpecification.NotificationEmail,
            PhoneNumber = jobSpecification.PhoneNumber,
            NotifyOnAbort = jobSpecification.NotifyOnAbort,
            NotifyOnFinish = jobSpecification.NotifyOnFinish,
            NotifyOnStart = jobSpecification.NotifyOnStart,
            EnvironmentVariables = jobSpecification.EnvironmentVariables?
                .Select(s => s.ConvertExtToInt())
                .ToList(),
            FileTransferMethodId = jobSpecification.FileTransferMethodId,
            ClusterId = jobSpecification.ClusterId ?? 0,
            Reservation = jobSpecification.Reservation,
        };

        //Same Reference for DependOn tasks
        Dictionary<TaskSpecificationExt, TaskSpecification> tasksSpecs = new();
        foreach (var taskExt in jobSpecification.Tasks)
        {
            var convertedTaskSpec = taskExt.ConvertExtToInt(result);
            if (taskExt.DependsOn != null)
            {
                var taskDependency = new List<TaskDependency>();
                foreach (var dependentTask in taskExt.DependsOn)
                    if (tasksSpecs.ContainsKey(dependentTask))
                        taskDependency.Add(new TaskDependency
                        {
                            TaskSpecification = convertedTaskSpec,
                            ParentTaskSpecification = tasksSpecs[dependentTask]
                        });
                convertedTaskSpec.DependsOn = taskDependency;
            }

            tasksSpecs.Add(taskExt, convertedTaskSpec);
        }

        result.Tasks = tasksSpecs.Values.ToList();

        //Agregation walltimelimit for tasks
        result.WalltimeLimit = result.Tasks.Sum(s => s.WalltimeLimit);
        return result;
    }

    private static TaskSpecification ConvertExtToInt(this TaskSpecificationExt taskSpecificationExt,
        JobSpecification jobSpecification)
    {
        var result = new TaskSpecification
        {
            Name = taskSpecificationExt.Name,
            MinCores = taskSpecificationExt.MinCores,
            MaxCores = taskSpecificationExt.MaxCores,
            GpuCores = taskSpecificationExt.GpuCores,
            GpuNodes = taskSpecificationExt.GpuNodes,
            WalltimeLimit = taskSpecificationExt.WalltimeLimit,
            PlacementPolicy = taskSpecificationExt.PlacementPolicy,
            QualityOfService = taskSpecificationExt.QualityOfService,
            RequiredNodes = taskSpecificationExt.RequiredNodes?
                .Select(s => new TaskSpecificationRequiredNode
                {
                    NodeName = s
                })
                .ToList(),
            Priority = taskSpecificationExt.Priority.ConvertExtToInt(),
            Project = jobSpecification.Project,
            JobArrays = taskSpecificationExt.JobArrays,
            IsExclusive = taskSpecificationExt.IsExclusive ?? false,
            IsRerunnable = !string.IsNullOrEmpty(taskSpecificationExt.JobArrays) ||
                           (taskSpecificationExt.IsRerunnable ?? false),
            StandardInputFile = taskSpecificationExt.StandardInputFile,
            StandardOutputFile = taskSpecificationExt.StandardOutputFile ?? "stdout.txt",
            StandardErrorFile = taskSpecificationExt.StandardErrorFile ?? "stderr.txt",
            ClusterTaskSubdirectory = taskSpecificationExt.ClusterTaskSubdirectory,
            ProgressFile = new FileSpecification
            {
                RelativePath = taskSpecificationExt.ProgressFile,
                NameSpecification = FileNameSpecification.FullName,
                SynchronizationType = FileSynchronizationType.IncrementalAppend
            },
            LogFile = new FileSpecification
            {
                RelativePath = taskSpecificationExt.LogFile,
                NameSpecification = FileNameSpecification.FullName,
                SynchronizationType = FileSynchronizationType.IncrementalAppend
            },
            ClusterNodeTypeId = taskSpecificationExt.ClusterNodeTypeId.Value,
            CommandTemplateId = taskSpecificationExt.CommandTemplateId,
            EnvironmentVariables = taskSpecificationExt.EnvironmentVariables?
                .Select(s => s.ConvertExtToInt())
                .ToList(),
            Memory = taskSpecificationExt.Memory,
            MemoryPerCPU = taskSpecificationExt.MemoryPerCPU,
            MemoryPerGPU = taskSpecificationExt.MemoryPerGPU,
            CpuHyperThreading = taskSpecificationExt.CpuHyperThreading,
            JobSpecification = jobSpecification,
            TaskParalizationSpecifications = taskSpecificationExt.TaskParallelizationParameters?
                .Select(s => s.ConvertExtToInt())
                .ToList(),
            CommandParameterValues = taskSpecificationExt.TemplateParameterValues?
                .Select(s => s.ConvertExtToInt())
                .ToList()
        };

        result.DependsOn = taskSpecificationExt.DependsOn?
            .Select(s => new TaskDependency
            {
                TaskSpecification = result,
                ParentTaskSpecification = s.ConvertExtToInt(jobSpecification)
            })
            .ToList();
        return result;
    }

    private static EnvironmentVariable ConvertExtToInt(this EnvironmentVariableExt environmentVariableExt)
    {
        var convert = new EnvironmentVariable
        {
            Name = environmentVariableExt.Name,
            Value = environmentVariableExt.Value
        };
        return convert;
    }

    private static TaskParalizationSpecification ConvertExtToInt(
        this TaskParalizationParameterExt taskParalizationSpecification)
    {
        var convert = new TaskParalizationSpecification
        {
            MaxCores = taskParalizationSpecification.MaxCores,
            MPIProcesses = taskParalizationSpecification.MPIProcesses,
            OpenMPThreads = taskParalizationSpecification.OpenMPThreads
        };
        return convert;
    }

    private static CommandTemplateParameterValue ConvertExtToInt(
        this CommandTemplateParameterValueExt parameterValueExt)
    {
        CommandTemplateParameterValue convert = new()
        {
            CommandParameterIdentifier = parameterValueExt.CommandParameterIdentifier,
            Value = parameterValueExt.ParameterValue
        };
        return convert;
    }

    public static SubmittedJobInfoExt ConvertIntToExt(this SubmittedJobInfo jobInfo)
    {
        string timezone = jobInfo.Specification?.Cluster?.TimeZone 
            ?? jobInfo.Project?.ClusterProjects?.FirstOrDefault(cp => !cp.IsDeleted)?.Cluster?.TimeZone;

        SubmittedJobInfoExt convert = new()
        {
            Id = jobInfo.Id,
            Name = jobInfo.Name,
            State = jobInfo.State.ConvertIntToExt(),
            StateSource = jobInfo.StateSource.ConvertIntToExt(),
            StateUpdatedAt = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.StateUpdatedAt, timezone),
            CreationTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.CreationTime, timezone),
            SubmitTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.SubmitTime, timezone),
            StartTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.StartTime, timezone),
            EndTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.EndTime, timezone),
            TotalAllocatedTime = jobInfo.TotalAllocatedTime,
            SubProject = jobInfo.Specification.SubProject?.Identifier,
            Tasks = jobInfo.Tasks.Select(s => s.ConvertIntToExt(timezone))
                .ToArray()
        };
        return convert;
    }

    public static AdminSubmittedJobInfoExt ConvertToAdminSubmittedJobInfoExt(this SubmittedJobInfo jobInfo)
    {
        string timezone = jobInfo.Specification?.Cluster?.TimeZone 
            ?? jobInfo.Project?.ClusterProjects?.FirstOrDefault(cp => !cp.IsDeleted)?.Cluster?.TimeZone;

        AdminSubmittedJobInfoExt convert = new()
        {
            Id = jobInfo.Id,
            Name = jobInfo.Name,
            State = jobInfo.State.ConvertIntToExt(),
            StateSource = jobInfo.StateSource.ConvertIntToExt(),
            StateUpdatedAt = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.StateUpdatedAt, timezone),
            CreationTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.CreationTime, timezone),
            SubmitTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.SubmitTime, timezone),
            StartTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.StartTime, timezone),
            EndTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(jobInfo.EndTime, timezone),
            TotalAllocatedTime = jobInfo.TotalAllocatedTime,
            Submitter = jobInfo.Submitter == null ? null : new AdminSubmitterInfoExt
            {
                Id = jobInfo.Submitter.Id,
                Username = jobInfo.Submitter.Username,
                Email = jobInfo.Submitter.Email,
                IdpSub = jobInfo.Submitter.IdpSub,
#pragma warning disable CS0618 // deprecated alias kept for existing clients
                IdpSid = jobInfo.Submitter.IdpSub
#pragma warning restore CS0618
            },
            SubmitterGroup = jobInfo.Specification?.SubmitterGroup?.Name,
            ClusterUsername = jobInfo.Specification?.ClusterUser?.Username,
            ClusterAuthenticationType = jobInfo.Specification?.ClusterUser?.AuthenticationType != null 
                ? jobInfo.Specification.ClusterUser.AuthenticationType.ConvertIntToExt() 
                : null,
            ProjectId = jobInfo.Project?.Id,
            ProjectName = jobInfo.Project?.Name,
            SubProjectId = jobInfo.Specification?.SubProjectId,
            SubProjectIdentifier = jobInfo.Specification?.SubProject?.Identifier,
            ClusterId = jobInfo.Specification?.ClusterId ?? jobInfo.Specification?.Cluster?.Id,
            ClusterName = jobInfo.Specification?.Cluster?.Name,
            Reservation = jobInfo.Specification?.Reservation,
            Tasks = jobInfo.Tasks?.Select(t => t.ConvertToAdminTaskInfoExt(timezone)).ToArray()
        };
        return convert;
    }

    private static AdminTaskInfoExt ConvertToAdminTaskInfoExt(this SubmittedTaskInfo task, string timezone)
    {
        var spec = task.Specification;
        AdminTaskInfoExt convert = new()
        {
            Id = task.Id,
            Name = task.Name,
            State = task.State.ConvertIntToExt(),
            StateSource = task.StateSource.ConvertIntToExt(),
            StateUpdatedAt = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(task.StateUpdatedAt, timezone),
            Priority = task.Priority.ConvertIntToExt(),
            AllocatedTime = task.AllocatedTime,
            AllocatedCoreIds = task.TaskAllocationNodes?.Select(s => s.AllocationNodeId).Distinct().ToArray(),
            StartTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(task.StartTime, timezone),
            EndTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(task.EndTime, timezone),
            NodeType = task.NodeType == null ? null : task.NodeType.ConvertIntToExt(task.Project, spec?.CommandTemplate),
            ErrorMessage = task.ErrorMessage,
            Reason = task.Reason,
            CpuHyperThreading = task.CpuHyperThreading ?? spec?.CpuHyperThreading,
            MinCores = spec?.MinCores,
            MaxCores = spec?.MaxCores,
            GpuCores = spec?.GpuCores,
            GpuNodes = spec?.GpuNodes,
            WalltimeLimit = spec?.WalltimeLimit,
            Memory = spec?.Memory,
            MemoryPerCPU = spec?.MemoryPerCPU,
            MemoryPerGPU = spec?.MemoryPerGPU,
            PlacementPolicy = spec?.PlacementPolicy,
            QualityOfService = spec?.QualityOfService ?? task.NodeType?.QualityOfService,
            IsExclusive = spec?.IsExclusive,
            IsRerunnable = spec?.IsRerunnable,
            JobArrays = spec?.JobArrays,
            StandardInputFile = spec?.StandardInputFile,
            StandardOutputFile = spec?.StandardOutputFile,
            StandardErrorFile = spec?.StandardErrorFile,
            ClusterTaskSubdirectory = spec?.ClusterTaskSubdirectory,
            CommandTemplateId = spec?.CommandTemplateId,
            TemplateParameterValues = spec?.CommandParameterValues?.Select(v => new CommandTemplateParameterValueExt
            {
                CommandParameterIdentifier = v.CommandParameterIdentifier ?? v.TemplateParameter?.Identifier,
                ParameterValue = v.Value
            }).ToArray(),
            EnvironmentVariables = spec?.EnvironmentVariables?.Select(e => new EnvironmentVariableExt
            {
                Name = e.Name,
                Value = e.Value
            }).ToArray()
        };
        return convert;
    }

    private static ProjectForTaskExt ConvertIntToExt(this Project project, CommandTemplate commandTemplate)
    {
        if (project is null)
        {
            return null;
        }
        ProjectForTaskExt convert = new()
        {
            Id = project.Id,
            Name = project.Name,
            Description = project.Description,
            AccountingString = project.AccountingString,
            CommandTemplate = commandTemplate.ConvertIntToExt()
        };
        return convert;
    }

    private static ClusterNodeTypeForTaskExt ConvertIntToExt(this ClusterNodeType clusterNodeType, Project project,
        CommandTemplate commandTemplate)
    {
        ClusterNodeTypeForTaskExt convert = new()
        {
            Id = clusterNodeType.Id,
            Name = clusterNodeType.Name,
            Description = clusterNodeType.Description,
            Project = project.ConvertIntToExt(commandTemplate)
        };
        return convert;
    }

    private static SubmittedTaskInfoExt ConvertIntToExt(this SubmittedTaskInfo task, string timezone)
    {
        SubmittedTaskInfoExt convert = new()
        {
            Id = task.Id,
            Name = task.Name,
            State = task.State.ConvertIntToExt(),
            StateSource = task.StateSource.ConvertIntToExt(),
            StateUpdatedAt = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(task.StateUpdatedAt, timezone),
            Priority = task.Priority.ConvertIntToExt(),
            AllocatedTime = task.AllocatedTime,
            AllocatedCoreIds = task.TaskAllocationNodes?.Select(s => s.AllocationNodeId).Distinct()
                .ToArray(),
            StartTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(task.StartTime, timezone),
            EndTime = HEAppE.Utils.DateTimeZoneExtension.ConvertUtcToLocal(task.EndTime, timezone),
            CpuHyperThreading = task.CpuHyperThreading,
            ErrorMessage = task.ErrorMessage,
            Reason = task.Reason,
            QualityOfService = task.Specification?.QualityOfService ?? task.NodeType?.QualityOfService,
            NodeType = task.NodeType == null
                ? null
                : task.NodeType?.ConvertIntToExt(task.Project, task.Specification.CommandTemplate)
        };
        return convert;
    }

    public static ProjectExt ConvertIntToExt(this Project project)
    {
        if (project == null)
        {
            return null; 
        }
        ProjectExt convert = new()
        {
            Id = project.Id,
            Name = project.Name,
            Description = project.Description,
            AccountingString = project.AccountingString,
            StartDate = project.StartDate,
            EndDate = project.EndDate,
            UsageType = project.UsageType.ConvertIntToExt(),
            UseAccountingStringForScheduler = project.UseAccountingStringForScheduler,
            IsOneToOneMapping = project.IsOneToOneMapping,
            KeyScriptsDirectoryPath = ClusterRuntimeConfiguration.For(
                project.ClusterProjects?.FirstOrDefault(x => !x.IsDeleted)?.Cluster?.CustomConfiguration
            ).GetPathToScript(project.AccountingString, string.Empty),

            CommandTemplates = project.CommandTemplates?.Select(x => x.ConvertIntToExt()).ToArray(),
            ClusterProjectStoragePaths = GetClusterProjectStoragePathsSafe(project)
        };
        return convert;
    }

    private static List<ClusterProjectStoragePathExt> GetClusterProjectStoragePathsSafe(Project project)
    {
        try
        {
            return project.ClusterProjects?
                .Where(x => !x.IsDeleted)
                .GroupBy(x => x.ClusterId)
                .Select(g => g.First())
                .Select(x => new ClusterProjectStoragePathExt
                {
                    ClusterId = x.ClusterId,
                    ClusterName = x.Cluster?.Name,
                    ScratchStoragePath = x.ScratchStoragePath,
                    ProjectStoragePath = (string.IsNullOrEmpty(x.ProjectStoragePath) ? x.ScratchStoragePath : x.ProjectStoragePath)
                })
                .OrderBy(x => x.ClusterId)
                .ToList() ?? new List<ClusterProjectStoragePathExt>();
        }
        catch (Exception)
        {
            return new List<ClusterProjectStoragePathExt>();
        }
    }

    public static UsageTypeExt ConvertIntToExt(this UsageType usageType)
    {
        switch (usageType)
        {
            case UsageType.NodeHours:
                return UsageTypeExt.NodeHours;
            case UsageType.CoreHours:
                return UsageTypeExt.CoreHours;
            case UsageType.Credits:
                return UsageTypeExt.Credits;
            case UsageType.QPUSeconds:
                return UsageTypeExt.QPUSeconds;
            default:
                return UsageTypeExt.NodeHours;
        }
    }

    public static ExtendedProjectInfoExt ConvertIntToExtendedInfoExt(this Project project)
    {
        if (project == null)
        {
            return null; 
        }
        ExtendedProjectInfoExt convert = new()
        {
            Id = project.Id,
            Name = project.Name,
            Description = project.Description,
            AccountingString = project.AccountingString,
            StartDate = project.StartDate,
            EndDate = project.EndDate,
            PrimaryInvestigatorContact = project.ProjectContacts.FirstOrDefault(x => x.IsPI)?.Contact.Email,
            Contacts = project.ProjectContacts.OrderByDescending(x => x.IsPI).Select(x => x.Contact.Email).ToArray(),
            CommandTemplates = project.CommandTemplates.Select(x => x.ConvertIntToExt()).ToArray()
        };
        return convert;
    }

    public static ProjectResourceUsageExt ConvertIntToExt(this ProjectResourceUsage project)
    {
        ProjectResourceUsageExt convert = new()
        {
            Id = project.Id,
            Name = project.Name,
            Description = project.Description,
            AccountingString = project.AccountingString,
            StartDate = project.StartDate,
            EndDate = project.EndDate,
            NodeTypes = project.NodeTypes.Select(x => x.ConvertIntToExt()).ToArray()
        };
        return convert;
    }

    public static AccountingExt ConvertIntToExt(this Accounting accounting)
    {
        AccountingExt convert = new()
        {
            Id = accounting.Id,
            Formula = accounting.Formula,
            CreatedAt = accounting.CreatedAt,
            ModifiedAt = accounting.ModifiedAt,
            ValidityFrom = accounting.ValidityFrom,
            ValidityTo = accounting.ValidityTo
        };
        return convert;
    }

    public static ProjectClusterNodeTypeAggregationExt ConvertIntToExt(
        this ProjectClusterNodeTypeAggregation aggregation)
    {
        var convert = new ProjectClusterNodeTypeAggregationExt
        {
            ProjectId = aggregation.ProjectId,
            ClusterNodeTypeAggregationId = aggregation.ClusterNodeTypeAggregationId,
            AllocationAmount = aggregation.AllocationAmount,
            CreatedAt = aggregation.CreatedAt,
            ModifiedAt = aggregation.ModifiedAt
        };

        return convert;
    }

    public static DatabaseBackupExt ConvertIntToExt(
        this DatabaseBackup databaseBackup)
    {
        var convert = new DatabaseBackupExt
        {
            Type = databaseBackup.Type.ConvertIntToExt(),
            FileName = databaseBackup.FileName,
            FileSizeMB = databaseBackup.FileSizeMB,
            TimeStamp = databaseBackup.TimeStamp,
            Path = databaseBackup.Path,
        };

        return convert;
    }

    #endregion

    #region Methods for Enums Converts

    private static TaskPriority ConvertExtToInt(this TaskPriorityExt? priority)
    {
        if (priority.HasValue)
        {
            _ = Enum.TryParse(priority.ToString(), out TaskPriority convert);
            return convert;
        }

        return TaskPriority.Average;
    }

    public static DatabaseBackupType ConvertExtToInt(this DatabaseBackupTypeExt? backupType)
    {
        if (backupType.HasValue)
        {
            _ = Enum.TryParse(backupType.ToString(), out DatabaseBackupType convert);
            return convert;
        }

        return DatabaseBackupType.Full;
    }

    public static JobStateExt ConvertIntToExt(this JobState jobState)
    {
        _ = Enum.TryParse(jobState.ToString(), out JobStateExt convert);
        return convert;
    }

    public static JobStateSourceExt ConvertIntToExt(this JobStateSource jobStateSource)
    {
        _ = Enum.TryParse(jobStateSource.ToString(), out JobStateSourceExt convert);
        return convert;
    }

    public static TaskStateExt ConvertIntToExt(this TaskState taskState)
    {
        _ = Enum.TryParse(taskState.ToString(), out TaskStateExt convert);
        return convert;
    }

    public static TaskPriorityExt ConvertIntToExt(this TaskPriority taskPriority)
    {
        _ = Enum.TryParse(taskPriority.ToString(), out TaskPriorityExt convert);
        return convert;
    }

    public static StatusExt ConvertIntToExt(this Status status)
    {
        var convert = new StatusExt()
        {
            ProjectId = status.ProjectId,
            TimeFrom = status.TimeFrom,
            TimeTo = status.TimeTo,
            Statistics = new StatusExt.StatisticsExt_
            {
                TotalChecks = status.Statistics.TotalChecks,
                VaultCredential = new StatusExt.VaultCredentialCountsExt_()
                {
                    OkCount = status.Statistics.VaultCredential.OkCount,
                    FailCount = status.Statistics.VaultCredential.FailCount
                },
                ClusterConnection = new StatusExt.ClusterConnectionCountsExt_()
                {
                    OkCount = status.Statistics.ClusterConnection.OkCount,
                    FailCount = status.Statistics.ClusterConnection.FailCount
                },
                DryRunJob = new StatusExt.ClusterConnectionCountsExt_()
                {
                    OkCount = status.Statistics.DryRunJob.OkCount,
                    FailCount = status.Statistics.DryRunJob.FailCount
                }
            },
            Details = new List<StatusExt.DetailExt_>()
        };

        foreach (var detail in status.Details)
        {
            List<StatusExt.DetailExt_.CheckLogExt_> errors = null;

            (convert.Details as List<StatusExt.DetailExt_>).Add(new StatusExt.DetailExt_()
            {
                CheckTimestamp = detail.CheckTimestamp,
                ClusterAuthenticationCredential = new StatusExt.DetailExt_.ClusterAuthenticationCredentialExt_()
                {
                    Id = detail.ClusterAuthenticationCredential.Id,
                    Username = detail.ClusterAuthenticationCredential.Username,
                },
                VaultCredential = new StatusExt.VaultCredentialCountsExt_()
                {
                    OkCount = detail.VaultCredential.OkCount,
                    FailCount = detail.VaultCredential.FailCount
                },
                ClusterConnection = new StatusExt.ClusterConnectionCountsExt_()
                {
                    OkCount = detail.ClusterConnection.OkCount,
                    FailCount = detail.ClusterConnection.FailCount
                },
                DryRunJob = new StatusExt.DryRunJobCountsExt_()
                {
                    OkCount = detail.DryRunJob.OkCount,
                    FailCount = detail.DryRunJob.FailCount
                },
                Errors = errors
            });
        }

        return convert;
    }
    
    public static AdaptorUserCreatedExt ConvertIntToExt(this AdaptorUserCreated adaptorUserCreated)
    {
        var convert = new AdaptorUserCreatedExt()
        {
            Id = adaptorUserCreated.Id,
            Username = adaptorUserCreated.Username,
            ApiKey = adaptorUserCreated.ApiKey,
        };
        return convert;
    }

    public static StatusCheckLogsExt ConvertIntToExt(this StatusCheckLogs status)
    {
        var byClusterAuthenticationCredentialExt = new List<ByClusterAuthenticationCredentialExt>();
        var convert = new StatusCheckLogsExt()
        {
            ByClusterAuthenticationCredential = byClusterAuthenticationCredentialExt
        };
        
        foreach (var error in status.Errors)
        {
            var checkLogsExt = new List<CheckLogExt>();
            foreach (var checkLog in error.CheckLogs)
                checkLogsExt.Add(new CheckLogExt()
                {
                    CheckTimestamp = checkLog.CheckTimestamp,
                    ClusterConnectionOk = checkLog.ClusterConnectionOk,
                    DryRunJobOk = checkLog.DryRunJobOk,
                    VaultCredentialOk = checkLog.VaultCredentialOk,
                    ErrorMessage = checkLog.ErrorMessage
                });
            var errorExt = new ByClusterAuthenticationCredentialExt()
            {
                ClusterAuthenticationCredential = new ClusterAuthenticationCredentialExt()
                {
                    Id = error.ClusterAuthenticationCredential.Id,
                    Username = error.ClusterAuthenticationCredential.Username
                },
                CheckLogs = checkLogsExt
            };
            byClusterAuthenticationCredentialExt.Add(errorExt);
        }

        return convert;
    }

    public static DatabaseBackupTypeExt ConvertIntToExt(this DatabaseBackupType databaseBackup)
    {
        _ = Enum.TryParse(databaseBackup.ToString(), out DatabaseBackupTypeExt convert);
        return convert;
    }

    #endregion
}