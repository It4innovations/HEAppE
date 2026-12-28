using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using HEAppE.Exceptions.Internal;
using HEAppE.HpcConnectionFramework.Configuration;
using HEAppE.HpcConnectionFramework.SchedulerAdapters.ConversionAdapter;
using HEAppE.HpcConnectionFramework.SchedulerAdapters.Interfaces;
using HEAppE.Utils;
using HEAppE.Utils.Validation;
using Microsoft.Extensions.Logging;

namespace HEAppE.HpcConnectionFramework.SchedulerAdapters;

/// <summary>
///     Scheduler data convertor
/// </summary>
public abstract class SchedulerDataConvertor : ISchedulerDataConvertor
{
    #region Constructors

    /// <summary>
    ///     Constructor
    /// </summary>
    /// <param name="conversionAdapterFactory">Conversion adapter factory</param>
    public SchedulerDataConvertor(ConversionAdapterFactory conversionAdapterFactory, ILogger logger)
    {
        _conversionAdapterFactory = conversionAdapterFactory;
        _logger = logger;
    }

    #endregion

    #region Instances

    /// <summary>
    ///     Conversion factory
    /// </summary>
    protected ConversionAdapterFactory _conversionAdapterFactory;

    /// <summary>
    ///     Script Configuration
    /// </summary>
    protected static readonly ScriptsConfiguration _scripts = HPCConnectionFrameworkConfiguration.ScriptsSettings;

    /// <summary>
    ///     Logger
    /// </summary>
    protected readonly ILogger _logger;

    #endregion

    #region ISchedulerDataConvertor Members

    /// <summary>
    ///     Convert job specification to job
    /// </summary>
    /// <param name="jobSpecification">Job specification</param>
    /// <param name="schedulerAllocationCmd">Scheduler allocation command</param>
    /// <returns></returns>
    public virtual object ConvertJobSpecificationToJob(JobSpecification jobSpecification, object schedulerAllocationCmd)
    {
        var jobAdapter = _conversionAdapterFactory.CreateJobAdapter();
        jobAdapter.SetNotifications(jobSpecification.NotificationEmail, jobSpecification.NotifyOnStart,
            jobSpecification.NotifyOnFinish, jobSpecification.NotifyOnAbort);

        // Setting global parameters for all tasks
        var globalJobParameters = (string)jobAdapter.AllocationCmd;
        var tasks = new List<object>();
        if (jobSpecification.Tasks is not null && jobSpecification.Tasks.Any())
            foreach (var task in jobSpecification.Tasks)
                tasks.Add(
                    $"_{task.Id}=$({(string)ConvertTaskSpecificationToTask(jobSpecification, task, schedulerAllocationCmd)}{globalJobParameters});echo $_{task.Id};");

        jobAdapter.SetTasks(tasks);
        return jobAdapter.AllocationCmd;
    }

    /// <summary>
    ///     Convert task specification to task
    /// </summary>
    /// <param name="jobSpecification">Job specification</param>
    /// <param name="taskSpecification">Task specification</param>
    /// <param name="schedulerAllocationCmd">Scheduler allocation cmd</param>
    /// <returns></returns>
    /// <exception cref="SchedulerException"></exception>
    public virtual object ConvertTaskSpecificationToTask(JobSpecification jobSpecification,
        TaskSpecification taskSpecification, object schedulerAllocationCmd)
    {
        // User-supplied values that become scheduler options. They are validated when the job is
        // created; the check is repeated here because the values are read back from the database.
        EnsureSchedulerOptionValue("Quality of service", taskSpecification.QualityOfService);
        EnsureSchedulerOptionValue("Placement policy", taskSpecification.PlacementPolicy);
        EnsureSchedulerOptionValue("Standard input file", taskSpecification.StandardInputFile);
        EnsureSchedulerOptionValue("Standard output file", taskSpecification.StandardOutputFile);
        EnsureSchedulerOptionValue("Standard error file", taskSpecification.StandardErrorFile);
        foreach (var requiredNode in taskSpecification.RequiredNodes ?? [])
            EnsureSchedulerOptionValue("Required node", requiredNode?.NodeName);

        var taskAdapter = _conversionAdapterFactory.CreateTaskAdapter(schedulerAllocationCmd);
        taskAdapter.DependsOn = taskSpecification.DependsOn;
        taskAdapter.SetEnvironmentVariablesToTask(taskSpecification.EnvironmentVariables);
        taskAdapter.IsExclusive = taskSpecification.IsExclusive;
        taskAdapter.SetRequestedResourceNumber(
            taskSpecification.ClusterNodeType.RequestedNodeGroups.Select(s => s.Name).ToList(),
            taskSpecification.RequiredNodes.Select(s => s.NodeName).ToList(),
            taskSpecification.PlacementPolicy,
            taskSpecification.TaskParalizationSpecifications,
            taskSpecification.MinCores,
            taskSpecification.MaxCores,
            taskSpecification.GpuCores,
            taskSpecification.GpuNodes,
            taskSpecification.ClusterNodeType.CoresPerNode,
            taskSpecification.ClusterNodeType.ClusterNodeTypeAggregation);

        // Do not change!!! Task name on the cluster is set as ID of the used task specification to enable pairing of cluster task info with DB task info.
        taskAdapter.Name = taskSpecification.Id.ToString(CultureInfo.InvariantCulture);
        taskAdapter.Project = taskSpecification.Project.UseAccountingStringForScheduler
            ? taskSpecification.Project.AccountingString
            : null;

        if (Convert.ToInt32(taskSpecification.WalltimeLimit) > 0)
            taskAdapter.Runtime = Convert.ToInt32(taskSpecification.WalltimeLimit);

        var clusterConfig = ClusterRuntimeConfiguration.For(taskSpecification.JobSpecification.Cluster.CustomConfiguration);
        var workDirectory = FileSystemUtils.GetTaskClusterDirectoryPath(taskSpecification, clusterConfig.InstanceIdentifierPath, clusterConfig.SubExecutionsPath);

        var stdErrFilePath = FileSystemUtils.ConcatenatePaths(workDirectory, taskSpecification.StandardErrorFile);
        taskAdapter.StdErrFilePath = workDirectory.Equals(stdErrFilePath) ? string.Empty : stdErrFilePath;

        var stdInFilePath = FileSystemUtils.ConcatenatePaths(workDirectory, taskSpecification.StandardInputFile);
        taskAdapter.StdInFilePath = workDirectory.Equals(stdInFilePath) ? string.Empty : stdInFilePath;

        var stdOutFilePath = FileSystemUtils.ConcatenatePaths(workDirectory, taskSpecification.StandardOutputFile);
        taskAdapter.StdOutFilePath = workDirectory.Equals(stdOutFilePath) ? string.Empty : stdOutFilePath;

        taskAdapter.WorkDirectory = workDirectory;
        taskAdapter.JobArrays = taskSpecification.JobArrays;
        taskAdapter.IsRerunnable = !string.IsNullOrEmpty(taskSpecification.JobArrays) || taskSpecification.IsRerunnable;

        taskAdapter.Queue = taskSpecification.ClusterNodeType.Queue;
        taskAdapter.QualityOfService = !string.IsNullOrEmpty(taskSpecification.QualityOfService)
            ? taskSpecification.QualityOfService
            : taskSpecification.ClusterNodeType.QualityOfService;
        taskAdapter.ClusterAllocationName = taskSpecification.ClusterNodeType.ClusterAllocationName;
        if (!string.IsNullOrEmpty(jobSpecification.Reservation) &&
            !RemotePathGuard.IsSafeSchedulerReservation(jobSpecification.Reservation))
            throw new ArgumentException("Reservation contains illegal characters.");
        taskAdapter.Reservation = jobSpecification.Reservation;
        taskAdapter.CpuHyperThreading = taskSpecification.CpuHyperThreading ?? false;

        taskAdapter.Memory = taskSpecification.Memory;
        taskAdapter.MemoryPerCPU = taskSpecification.MemoryPerCPU;
        taskAdapter.MemoryPerGPU = taskSpecification.MemoryPerGPU;

        if (taskAdapter is HEAppE.HpcConnectionFramework.SchedulerAdapters.Slurm.Generic.ConversionAdapter.SlurmTaskAdapter slurmTaskAdapter)
        {
            if (taskSpecification.JobSpecification.Cluster.CustomConfiguration != null &&
                taskSpecification.JobSpecification.Cluster.CustomConfiguration.TryGetValue("SlurmGpuRequestStyle", out var gpuStyle))
            {
                slurmTaskAdapter.SlurmGpuRequestStyle = gpuStyle;
            }
        }

        var template = taskSpecification.CommandTemplate ?? throw new SchedulerException("NotExistingCommandTemplate",
            taskSpecification.CommandTemplate.Name, taskSpecification.Name);

        // Extended allocation parameters from command template
        taskAdapter.ExtendedAllocationCommand = template.ExtendedAllocationCommand;


        var templateParameters = CreateTemplateParameterValuesDictionary(jobSpecification, taskSpecification,
            template.TemplateParameters, taskSpecification.CommandParameterValues);

        // Set callback parameters
        taskAdapter.UseCallback = clusterConfig.EnableCallback;
        taskAdapter.GracefulTimeoutSeconds = clusterConfig.EnableGracefulTimeout ? clusterConfig.GracefulTimeoutSeconds : 0;
        taskAdapter.CallbackSecret = taskSpecification.CallbackSecret;
        taskAdapter.CallbackUrl = clusterConfig.Scripts.CallbackUrl;
        taskAdapter.WrapperScriptPath = clusterConfig.GetPathToScript(
            taskSpecification.Project.AccountingString, "task_wrapper.sh", 
            taskSpecification.JobSpecification.ClusterUser?.Username);

        var executableFile = ResolveExecutableFile(template, jobSpecification);
        taskAdapter.SetPreparationAndCommand(workDirectory,
            ReplaceTemplateDirectivesInCommand(template.PreparationScript, templateParameters),
            ReplaceTemplateDirectivesInCommand($"{executableFile} {template.CommandParameters}",
                templateParameters),
            stdOutFilePath, stdErrFilePath, CreateTaskDirectorySymlinkCommand(taskSpecification));

        return taskAdapter.AllocationCmd;
    }

    /// <summary>
    ///     Filling scheduler job result object from scheduler attribute
    /// </summary>
    /// <param name="cluster">Cluster</param>
    /// <param name="schedulerResultObj">Scheduler</param>
    /// <param name="parsedParameters">Parsed parameters</param>
    public void FillingSchedulerJobResultObjectFromSchedulerAttribute(Cluster cluster, object schedulerResultObj,
        Dictionary<string, string> parsedParameters)
    {
        var properties = schedulerResultObj.GetType()
            .GetProperties();

        foreach (var property in properties)
        {
            var schedulerAttribute = property.GetCustomAttributes(typeof(SchedulerAttribute), true)
                .Cast<SchedulerAttribute>()
                .FirstOrDefault();

            foreach (var schedulerPropertyName in schedulerAttribute?.Names ?? Enumerable.Empty<string>())
                if (parsedParameters.ContainsKey(schedulerPropertyName))
                {
                    if (property.CanWrite)
                    {
                        var value = ChangeType(cluster, parsedParameters[schedulerPropertyName], property.PropertyType,
                            schedulerAttribute?.Format);
                        property.SetValue(schedulerResultObj, value, null);
                    }

                    break;
                }
        }
    }

    #region Abstract Members

    /// <summary>
    ///     Read queue actual information
    /// </summary>
    /// <param name="nodeType">Node type</param>
    /// <param name="responseMessage">Scheduler response message</param>
    /// <returns></returns>
    public abstract ClusterNodeUsage ReadQueueActualInformation(ClusterNodeType nodeType, object responseMessage);

    /// <summary>
    ///     Read job parameters from scheduler
    /// </summary>
    /// <param name="responseMessage">Scheduler response message</param>
    /// <returns></returns>
    public abstract IEnumerable<string> GetJobIds(string responseMessage);

    /// <summary>
    ///     Convert HPC task information from IScheduler job information object
    /// </summary>
    /// <param name="jobInfo">Scheduler job information</param>
    /// <returns></returns>
    public abstract SubmittedTaskInfo ConvertTaskToTaskInfo(ISchedulerJobInfo jobInfo);

    /// <summary>
    ///     Read job parameters from scheduler
    /// </summary>
    /// <param name="cluster">Cluster</param>
    /// <param name="responseMessage">Scheduler response message</param>
    /// <returns></returns>
    public abstract IEnumerable<SubmittedTaskInfo> ReadParametersFromResponse(Cluster cluster, object responseMessage);

    #endregion

    #endregion

    #region Local Methods

    /// <summary>
    ///     Create template parameter values dictionary
    /// </summary>
    /// <param name="jobSpecification">Job specification</param>
    /// <param name="taskSpecification">Task specification</param>
    /// <param name="templateParameters">Template parameters</param>
    /// <param name="taskParametersValues">Task parameters values</param>
    /// <returns></returns>
    protected static Dictionary<string, string> CreateTemplateParameterValuesDictionary(
        JobSpecification jobSpecification, TaskSpecification taskSpecification,
        ICollection<CommandTemplateParameter> templateParameters,
        ICollection<CommandTemplateParameterValue> taskParametersValues)
    {
        var finalParameters = new Dictionary<string, string>();
        foreach (var templateParameter in templateParameters.Where(x => x.IsEnabled))
        {
            var taskParametersValue = taskParametersValues
                .Where(w => w.TemplateParameter.Identifier == templateParameter.Identifier)
                .FirstOrDefault();
            if (taskParametersValue is not null)
            {
                EnsureNoControlCharacters(templateParameter.Identifier, taskParametersValue.Value);

                // A list of generic key-value pairs is used as it is; anything else is escaped as one argument.
                var isStringOfGenericParameters = templateParameter.CommandTemplate.IsGeneric &&
                                                  IsGenericParameterList(taskParametersValue.Value);
                finalParameters.Add(templateParameter.Identifier,
                    isStringOfGenericParameters ? taskParametersValue.Value : ShellEscape(taskParametersValue.Value));
            }
            else
            {
                var templateParameterValueFromQuery = templateParameter.Query;
                if (!string.IsNullOrEmpty(templateParameter.Query))
                {
                    if (templateParameter.Query.StartsWith("Job."))
                        templateParameterValueFromQuery =
                            EscapeQueryValue(templateParameter.Identifier, GetPropertyValueForQuery(jobSpecification, templateParameter.Query));

                    else if (templateParameter.Query == "Task.Workdir")
                    {
                        var clusterConfig = ClusterRuntimeConfiguration.For(taskSpecification.JobSpecification.Cluster.CustomConfiguration);
                        templateParameterValueFromQuery =
                            FileSystemUtils.GetTaskClusterDirectoryPath(taskSpecification, clusterConfig.InstanceIdentifierPath, clusterConfig.SubExecutionsPath);
                    }

                    else if (templateParameter.Query.StartsWith("Task."))
                        templateParameterValueFromQuery =
                            EscapeQueryValue(templateParameter.Identifier, GetPropertyValueForQuery(taskSpecification, templateParameter.Query));
                }
                finalParameters.Add(templateParameter.Identifier, templateParameterValueFromQuery ?? string.Empty);
            }
        }

        return finalParameters;
    }

    /// <summary>
    ///     Replace template directives in Command
    /// </summary>
    /// <param name="commandLine">Command line</param>
    /// <param name="templateParameters">Template parameters</param>
    /// <returns></returns>
    /// <exception cref="SchedulerException"></exception>
    protected static string ReplaceTemplateDirectivesInCommand(string commandLine,
        Dictionary<string, string> templateParameters)
    {
        if (string.IsNullOrEmpty(commandLine)) return null;

        var replacedCommandLine = Regex.Replace(commandLine, @"%%\{([\w\.]+)\}", delegate(Match match)
        {
            var parameterIdentifier = match.Groups[1].Value;
            if (templateParameters != null && templateParameters.ContainsKey(parameterIdentifier))
                return templateParameters[parameterIdentifier];
            throw new SchedulerException("NotValidCommandTemplateParameter", parameterIdentifier, commandLine);
        });
        return replacedCommandLine;
    }

    /// <summary>
    ///     Create task directory sym link
    /// </summary>
    /// <param name="taskSpecification">Task specification</param>
    /// <returns></returns>
    protected static string CreateTaskDirectorySymlinkCommand(TaskSpecification taskSpecification)
    {
        var symlinkCommand = string.Empty;
        if (taskSpecification.DependsOn.Any())
        {
            var dependsOnIdLast = taskSpecification.DependsOn.Max(x => x.ParentTaskSpecificationId);
            return taskSpecification.DependsOn.FirstOrDefault(x => x.ParentTaskSpecificationId == dependsOnIdLast) ==
                   null
                ? symlinkCommand
                : symlinkCommand = $"ln -s ../{dependsOnIdLast}/* .";
        }

        return symlinkCommand;
    }

    /// <summary>
    ///     Get property value for query
    /// </summary>
    /// <param name="objectForQuery">Query object</param>
    /// <param name="query">Query</param>
    /// <returns></returns>
    /// <summary>
    ///     A value read from the job or task specification can come from the user (a name, a file
    ///     name), so it is put into the command as one quoted argument. An empty value stays empty.
    /// </summary>
    private static string EscapeQueryValue(string identifier, string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        EnsureNoControlCharacters(identifier, value);
        return ShellEscape(value);
    }

    private static string GetPropertyValueForQuery(object objectForQuery, string query)
    {
        var property = objectForQuery.GetType().GetProperty(query[(query.IndexOf('.') + 1)..]);
        if (property == null) return null;

        var propertyValue = property.GetValue(objectForQuery, null);
        return propertyValue != null ? propertyValue.ToString() : string.Empty;
    }

    /// <summary>
    ///     Change type from object
    /// </summary>
    /// <param name="cluster">Cluster</param>
    /// <param name="obj">Value for converting</param>
    /// <param name="type">Type for converting</param>
    /// <param name="format">Format for converting</param>
    /// <returns></returns>
    private object ChangeType(Cluster cluster, object obj, Type type, string format)
    {
        try
        {
            type = Nullable.GetUnderlyingType(type) is null ? type : Nullable.GetUnderlyingType(type);
            switch (type.Name)
            {
                case "Boolean":
                {
                    var parsedText = Convert.ToString(obj);
                    if (string.IsNullOrEmpty(parsedText)) return null;

                    return int.TryParse(parsedText, out var value)
                        ? Convert.ChangeType(value, type)
                        : Convert.ChangeType(parsedText, type);
                }
                case "TimeSpan":
                {
                    var parsedText = Convert.ToString(obj);
                    if (string.IsNullOrEmpty(parsedText)) return null;

                    if (TimeSpan.TryParse(parsedText, out var timeSpan)) return timeSpan;

                    return default;
                }
                case "DateTime":
                {
                    var parsedText = Convert.ToString(obj)?.Replace("  ", " ");
                    if (string.IsNullOrEmpty(parsedText)) return null;

                    DateTime date;
                    try
                    {
                        if (string.IsNullOrEmpty(format))
                        {
                            if (!DateTime.TryParse(parsedText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out date) &&
                                !DateTime.TryParse(parsedText, CultureInfo.CurrentCulture, DateTimeStyles.None, out date))
                            {
                                throw new FormatException($"Unable to parse DateTime: '{parsedText}'");
                            }
                        }
                        else
                        {
                            date = DateTime.ParseExact(parsedText, format, CultureInfo.InvariantCulture);
                        }

                        return DateTime.SpecifyKind(date, DateTimeKind.Utc);
                    }
                    catch (Exception ex) when (ex is not SchedulerException)
                    {
                        throw new SchedulerException("ConvertingError", ex, type, obj, format);
                    }
                }
                default:
                {
                    return obj is null ? null : Convert.ChangeType(obj, type);
                }
            }
        }
        catch
        {
            throw new SchedulerException("ConvertingError", type, obj, format);
        }
    }

    protected string ResolveExecutableFile(CommandTemplate template, JobSpecification jobSpecification)
    {
        var executableFile = template.ExecutableFile;
        if (executableFile != null && executableFile.Contains("/.key_scripts/"))
        {
            var parts = executableFile.Split(new[] { "/.key_scripts/" }, StringSplitOptions.None);
            if (parts.Length > 1)
            {
                var scriptName = parts[1];
                var clusterConfig = ClusterRuntimeConfiguration.For(jobSpecification.Cluster.CustomConfiguration);
                executableFile = clusterConfig.GetPathToScript(jobSpecification.Project.AccountingString, scriptName, jobSpecification.ClusterUser?.Username);
                if (scriptName.EndsWith(".sh", StringComparison.OrdinalIgnoreCase) && !executableFile.StartsWith("bash "))
                {
                    executableFile = $"bash {executableFile}";
                }
            }
        }
        return executableFile;
    }

    private static readonly Regex GenericParametersRegex = new(
        @"^\s*(?:[A-Za-z_][A-Za-z0-9_]*=\\?""[^""\\`$;|&<>()'\p{Cc}]*\\?""\s*)+\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    ///     True when <paramref name="value" /> is nothing but a list of <c>name="value"</c> pairs (the
    ///     format of generic command template parameters) whose values contain no shell
    ///     metacharacters. Only such a value may be placed in a command without further escaping.
    /// </summary>
    public static bool IsGenericParameterList(string value)
    {
        return !string.IsNullOrEmpty(value) && GenericParametersRegex.IsMatch(value);
    }

    private static void EnsureSchedulerOptionValue(string description, string value)
    {
        if (!RemotePathGuard.IsSafeSchedulerOptionValue(value))
            throw new ArgumentException($"{description} \"{value}\" is not a valid scheduler option value.");
    }

    /// <summary>
    ///     Creates the terminator line of a here-document. It carries a random suffix and is checked
    ///     against the body, so a line of the body can never end the here-document early.
    /// </summary>
    public static string CreateHereDocTerminator(params string[] bodyParts)
    {
        while (true)
        {
            var terminator = "EOF_HEAPPE_USER_TASK_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            if (bodyParts == null || bodyParts.All(part => string.IsNullOrEmpty(part) || !part.Contains(terminator, StringComparison.Ordinal)))
                return terminator;
        }
    }

    /// <summary>
    ///     Template parameter values are substituted into a command line. Control characters (line
    ///     breaks in particular) are never valid there.
    /// </summary>
    public static void EnsureNoControlCharacters(string identifier, string value)
    {
        if (!string.IsNullOrEmpty(value) && value.Any(char.IsControl))
            throw new ArgumentException($"The value of the command template parameter \"{identifier}\" contains control characters.");
    }

    public static string ShellEscape(string value)
    {
        if (string.IsNullOrEmpty(value)) return "''";
        return "'" + value.Replace("'", "'\\''") + "'";
    }

    /// <summary>
    ///     Escapes an environment-variable value for use inside double quotes. Variable references
    ///     ($NAME) still expand, but command substitution and control characters are rejected.
    /// </summary>
    public static string EscapeEnvironmentValueForDoubleQuotes(string value)
    {
        value ??= string.Empty;
        if (ContainsCommandSubstitution(value))
            throw new ArgumentException("Environment variable value must not contain command substitution or control characters.");
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    /// <summary>
    ///     True when the value contains bash command substitution (backtick or "$(") or control characters.
    /// </summary>
    public static bool ContainsCommandSubstitution(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        return value.Contains('`') || value.Contains("$(") || value.Any(char.IsControl);
    }

    /// <summary>
    ///     Single-quotes a path for bash while keeping a leading home-directory reference
    ///     (<c>~</c>, <c>~/</c>, <c>$HOME/</c>, <c>${HOME}/</c>) expandable.
    /// </summary>
    public static string ShellQuotePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return "''";
        if (path == "~" || path == "$HOME" || path == "${HOME}") return "\"$HOME\"";
        foreach (var prefix in new[] { "~/", "$HOME/", "${HOME}/" })
        {
            if (path.StartsWith(prefix, StringComparison.Ordinal))
            {
                var rest = path.Substring(prefix.Length);
                return string.IsNullOrEmpty(rest) ? "\"$HOME\"/" : "\"$HOME\"/" + ShellEscape(rest);
            }
        }

        return ShellEscape(path);
    }

    public static string NormalizeShellPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        if (path == "~") return "$HOME";
        if (path.StartsWith("~/")) return "$HOME/" + path.Substring(2);
        return path;
    }

    #endregion
}