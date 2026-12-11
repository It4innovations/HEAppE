using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using HEAppE.HpcConnectionFramework.SchedulerAdapters.ConversionAdapter;

namespace HEAppE.HpcConnectionFramework.SchedulerAdapters.HyperQueue.Generic.ConversionAdapter;

/// <summary>
///     HyperQueue task adapter
/// </summary>
public class HyperQueueTaskAdapter : ISchedulerTaskAdapter
{
    protected StringBuilder _hqAutoAllocParametersBuilder = new();
    protected StringBuilder _taskBuilder = new();

    //private string _queueTimeLimit;

    public HyperQueueTaskAdapter(string taskSource)
    {
        _taskBuilder.Append($"{taskSource}");
    }

    private string timeLimit { get; set; }

    public object AllocationCmd
    {
        get
        {
            var sb = new StringBuilder();
            if (UseCallback && !string.IsNullOrEmpty(_callbackPrepCommands))
            {
                sb.Append(_callbackPrepCommands);
                sb.Append(" && ");
            }
            sb.Append("ml HyperQueue");
            sb.Append(" && ");
            sb.Append("(nohup hq server start &)"); // Assuming this needs to run in the background
            sb.Append(" && ");
            sb.Append(" sleep 1 "); // Wait 1s when HQ Server starts
            sb.Append(" && ");
            sb.Append($"hq alloc add slurm {timeLimit} --{_hqAutoAllocParametersBuilder}");
            sb.Append(" && ");
            sb.Append(_taskBuilder);
            var commandLine = sb.ToString();
            return commandLine.Last().Equals(';') ? commandLine : $"{commandLine};";
        }
    }

    public TaskPriority Priority
    {
        set => _taskBuilder.Append($" --priority={value}");
    }

    public string Queue
    {
        set
        {
            if (!string.IsNullOrEmpty(value)) _hqAutoAllocParametersBuilder.Append($" -p {value}");
        }
    }

    public string QualityOfService { get; set; }
    public string ClusterAllocationName { get; set; }
    public string Reservation
    {
        set
        {
            if (!string.IsNullOrEmpty(value)) _hqAutoAllocParametersBuilder.Append($" --reservation={value}");
        }
    }
    public bool CpuHyperThreading { get; set; }

    public string JobArrays
    {
        set
        {
            if (!string.IsNullOrEmpty(value)) _taskBuilder.Append($" --array={value}");
        }
    }

    public string Name
    {
        set
        {
            if (!string.IsNullOrEmpty(value)) _taskBuilder.Append($" --name={value}");
        }
    }

    public string Project
    {
        set
        {
            if (!string.IsNullOrEmpty(value)) _hqAutoAllocParametersBuilder.Append($" -A {value}");
        }
    }

    public IEnumerable<TaskDependency> DependsOn { get; set; }
    public bool IsExclusive { get; set; }
    public bool IsRerunnable { get; set; }

    public int Runtime
    {
        set
        {
            _taskBuilder.Append($" --time-limit={value}s");
            timeLimit = $"--time-limit={value}s";
        }
    }

    public string StdErrFilePath
    {
        set
        {
            if (!string.IsNullOrEmpty(value)) _taskBuilder.Append($" --stderr={value}");
        }
    }

    public string StdInFilePath
    {
        set
        {
            if (!string.IsNullOrEmpty(value)) _taskBuilder.Append($" --stdin={value}");
        }
    }

    public string StdOutFilePath
    {
        set
        {
            if (!string.IsNullOrEmpty(value)) _taskBuilder.Append($" --stdout={value}");
        }
    }

    public string WorkDirectory
    {
        set
        {
            if (!string.IsNullOrEmpty(value)) _taskBuilder.Append($" --cwd={value}");
        }
    }

    public string ExtendedAllocationCommand { get; set; }

    public long? Memory { set => throw new NotImplementedException(); }

    public long? MemoryPerCPU { set => throw new NotImplementedException(); }

    public long? MemoryPerGPU { set => throw new NotImplementedException(); }

    public bool UseCallback { get; set; }
    public int GracefulTimeoutSeconds { get; set; }
    public string CallbackSecret { get; set; }
    public string CallbackUrl { get; set; }
    public string WrapperScriptPath { get; set; }
    private string _callbackPrepCommands;

    public void SetRequestedResourceNumber(IEnumerable<string> requestedNodeGroups, ICollection<string> requiredNodes,
        string placementPolicy,
        IEnumerable<TaskParalizationSpecification> paralizationSpecs, int? minCores,
        int? maxCores, int? gpuCores, int? gpuNodes, int coresPerNode, ClusterNodeTypeAggregation aggregation)
    {
        if ((placementPolicy != null && placementPolicy.Contains("gpus", StringComparison.OrdinalIgnoreCase)) || (aggregation != null && (aggregation.AllocationType.Contains("ACN", StringComparison.OrdinalIgnoreCase) || aggregation.AllocationType.Contains("GPU", StringComparison.OrdinalIgnoreCase))))
        {
            // only temporary solution until LEXIS systems implement new gpu core/node parameters
            // then remove this and use logic in else statement
            if (maxCores.HasValue)
            {
                _hqAutoAllocParametersBuilder.Append($" --gpus={maxCores}");
                _taskBuilder.Append($" --resource gpus={maxCores}");
            }
            else
            {
                if (!gpuCores.HasValue || gpuCores <= 0)
                    throw new ArgumentException("Argument 'gpuCores' have to be specified for HyperQueue ACN/GPU task.");

                _hqAutoAllocParametersBuilder.Append($" --gpus={gpuCores}");
                _taskBuilder.Append($" --resource gpus={gpuCores}");
            }  
        }
        else
        {
            if (!maxCores.HasValue || maxCores <= 0)
                throw new ArgumentException("Argument 'maxCores' have to be specified for HyperQueue CPU task.");

            var nodeCount = maxCores / coresPerNode;
            nodeCount += maxCores % coresPerNode > 0 ? 1 : 0;

            _taskBuilder.Append($" --nodes={nodeCount}");
        }
    }

    public void SetEnvironmentVariablesToTask(IEnumerable<EnvironmentVariable> variables)
    {
        foreach (var variable in variables)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(variable.Name, @"^[a-zA-Z_][a-zA-Z0-9_]*\z"))
                throw new ArgumentException($"Invalid environment variable name: {variable.Name}");

            var escapedValue = SchedulerDataConvertor.EscapeEnvironmentValueForDoubleQuotes(variable.Value);
            _taskBuilder.Append($" --env {variable.Name}={escapedValue}");
        }
    }

    public static string NormalizeShellPath(string path) => SchedulerDataConvertor.NormalizeShellPath(path);

    public void SetPreparationAndCommand(string workDir, string preparationScript, string commandLine,
        string stdOutFile,
        string stdErrFile, string recursiveSymlinkCommand)
    {
        var normWorkDir = NormalizeShellPath(workDir);
        var normStdOut = NormalizeShellPath(stdOutFile);
        var normStdErr = NormalizeShellPath(stdErrFile);
        var normWrapper = NormalizeShellPath(WrapperScriptPath);

        if (UseCallback)
        {
            _taskBuilder.Append($" bash \"{normWrapper}\" \"{CallbackUrl}\" \"hq\"");
            
            var hereDoc = HEAppE.HpcConnectionFramework.SchedulerAdapters.SchedulerDataConvertor.CreateHereDocTerminator(preparationScript, commandLine);
            _callbackPrepCommands = $"cd \"{normWorkDir}\"; " +
                                    "mkdir -p .heappe; " +
                                    $"echo \"{CallbackSecret}\" > .heappe/callback_token; chmod 600 .heappe/callback_token; " +
                                    (string.IsNullOrEmpty(recursiveSymlinkCommand) ? "" : (recursiveSymlinkCommand.Last() == ';' ? recursiveSymlinkCommand : recursiveSymlinkCommand + ";")) +
                                    $"cat << \"{hereDoc}\" > .heappe/heappe_user_task.sh\n" +
                                    (string.IsNullOrEmpty(preparationScript) ? "" : (preparationScript.Last() == '\n' ? preparationScript.Replace("'", "'\\''") : preparationScript.Replace("'", "'\\''") + "\n")) +
                                    (string.IsNullOrEmpty(commandLine) ? "" : (commandLine.Last() == '\n' ? commandLine.Replace("'", "'\\''") : commandLine.Replace("'", "'\\''") + "\n")) +
                                    $"{hereDoc}\n" +
                                    "chmod +x .heappe/heappe_user_task.sh; " +
                                    $"rm -f \"{normStdOut}\" \"{normStdErr}\"; touch \"{normStdOut}\" \"{normStdErr}\";";
            return;
        }

        _taskBuilder.Append(
            string.IsNullOrEmpty(commandLine)
                ? string.Empty
                : commandLine.Last().Equals(';')
                    ? $" {commandLine}"
                    : $" {commandLine};");
    }
}