using HEAppE.Utils.Validation;

namespace HEAppE.HpcConnectionFramework.Configuration;

/// <summary>
///     Cluster scripts configuration
/// </summary>
public sealed class ScriptsConfiguration
{
    #region Instances

    private string _instanceIdentifier = "Identifier";
    private string _instanceIdentifierPath = "Identifier";
    private string _subExecutionPath = "HEAppE/Executions";
    private string _jobLogArchiveSubPath = "HEAppE/JobLogs";
    private string _subScriptsPath = "HEAppE/Scripts";
    private string _scriptsBasePath = "~/.key_scripts";

    #endregion

    #region Properties

    /// <summary>
    ///     Cluster HEAppE Scripts GIT repository URI
    /// </summary>
    public string ClusterScriptsRepository { get; set; }

    public string ClusterScriptsRepositoryBranch { get; set; } = "master";

    /// <summary>
    ///     Optional commit hash (7-40 hex characters) the cluster scripts are pinned to.
    ///     When set, the checked-out scripts must match this commit or initialisation fails.
    /// </summary>
    public string? ClusterScriptsRepositoryCommit { get; set; }

    /// <summary>
    ///     .key_scripts HEAppE Scripts repository path
    /// </summary>
    public string KeyScriptsDirectoryInRepository { get; set; }

    /// <summary>
    ///     HEAppE instance identifier as a directory path on the cluster. Setting it stores the
    ///     configured value in <see cref="InstanceIdentifier" />; reading it returns a variant in
    ///     which characters unsafe for file paths and shell commands are replaced with '_'.
    /// </summary>
    public string InstanceIdentifierPath
    {
        get => _instanceIdentifierPath;
        set
        {
            if (string.IsNullOrEmpty(value)) return;

            _instanceIdentifier = value.Replace("\\", "/").TrimStart('/').TrimEnd('/');
            _instanceIdentifierPath = RemotePathGuard.SanitizeIdentifierPath(_instanceIdentifier);
        }
    }

    /// <summary>
    ///     HEAppE instance identifier exactly as configured. Use it wherever the instance is named
    ///     towards other services; use <see cref="InstanceIdentifierPath" /> for file paths.
    /// </summary>
    public string InstanceIdentifier => _instanceIdentifier;

    /// <summary>
    ///     Sub Execution Path
    /// </summary>
    public string SubExecutionsPath
    {
        get => _subExecutionPath;
        set
        {
            if (!string.IsNullOrEmpty(value)) _subExecutionPath = value.Replace("\\", "/").TrimStart('/').TrimEnd('/');
        }
    }

    public string JobLogArchiveSubPath
    {
        get => _jobLogArchiveSubPath;
        set
        {
            if (!string.IsNullOrEmpty(value)) _jobLogArchiveSubPath = value.Replace("\\", "/").TrimStart('/').TrimEnd('/');
        }
    }

    /// <summary>
    ///     Sub Script Path
    /// </summary>
    public string SubScriptsPath
    {
        get => _subScriptsPath;
        set
        {
            if (!string.IsNullOrEmpty(value)) _subScriptsPath = value.Replace("\\", "/").TrimStart('/').TrimEnd('/');
        }
    }

    /// <summary>
    ///     Script Base Path
    /// </summary>
    public string ScriptsBasePath
    {
        get => _scriptsBasePath;
        set
        {
            if (!string.IsNullOrEmpty(value)) _scriptsBasePath = value.Replace("\\", "/").TrimEnd('/');
        }
    }

    /// <summary>
    ///     Command scripts path configuration
    /// </summary>
    public CommandScriptPathConfiguration CommandScriptsPathSettings { get; } = new();

    /// <summary>
    ///     Linux local command scripts path configuration
    /// </summary>
    public LinuxLocalCommandScriptPathConfiguration LinuxLocalCommandScriptPathSettings { get; } = new();

    /// <summary>
    ///     Eventual consistency retry count for scheduler queries
    /// </summary>
    public int EventualConsistencyRetryCount { get; set; } = 3;

    /// <summary>
    ///     Eventual consistency retry delay in milliseconds for scheduler queries
    /// </summary>
    public int EventualConsistencyRetryDelayMs { get; set; } = 1000;

    /// <summary>
    ///     Enable callback mode for job state updates across all schedulers (HPC, Quantum, etc.)
    /// </summary>
    public bool EnableCallback { get; set; } = false;

    /// <summary>
    ///     Enable graceful timeout warning signal before walltime expiration for Slurm and PBS (optional)
    /// </summary>
    public bool EnableGracefulTimeout { get; set; } = false;

    /// <summary>
    ///     Graceful timeout signal warning delay in seconds before walltime limit (default: 30s)
    /// </summary>
    public int GracefulTimeoutSeconds { get; set; } = 30;

    /// <summary>
    ///     HPC callback URL
    /// </summary>
    public string CallbackUrl { get; set; }

    /// <summary>
    ///     Custom command prefix prepended to all executed SSH commands on the cluster
    /// </summary>
    public string? SshCommandPrefix { get; set; }

    /// <summary>
    ///     Upload script templates to the cluster via SFTP instead of running git clone/pull on the cluster
    /// </summary>
    public bool SyncScriptsViaSftp { get; set; } = false;

    #endregion

    #region Methods

    /// <summary>
    ///     Creates a deep copy of the configuration, including nested command script settings.
    /// </summary>
    public ScriptsConfiguration Clone()
    {
        var clone = new ScriptsConfiguration
        {
            ClusterScriptsRepository = ClusterScriptsRepository,
            ClusterScriptsRepositoryBranch = ClusterScriptsRepositoryBranch,
            ClusterScriptsRepositoryCommit = ClusterScriptsRepositoryCommit,
            KeyScriptsDirectoryInRepository = KeyScriptsDirectoryInRepository,
            InstanceIdentifierPath = InstanceIdentifier,
            SubExecutionsPath = SubExecutionsPath,
            JobLogArchiveSubPath = JobLogArchiveSubPath,
            SubScriptsPath = SubScriptsPath,
            ScriptsBasePath = ScriptsBasePath,
            EventualConsistencyRetryCount = EventualConsistencyRetryCount,
            EventualConsistencyRetryDelayMs = EventualConsistencyRetryDelayMs,
            EnableCallback = EnableCallback,
            EnableGracefulTimeout = EnableGracefulTimeout,
            GracefulTimeoutSeconds = GracefulTimeoutSeconds,
            CallbackUrl = CallbackUrl,
            SshCommandPrefix = SshCommandPrefix,
            SyncScriptsViaSftp = SyncScriptsViaSftp
        };

        if (CommandScriptsPathSettings != null)
        {
            clone.CommandScriptsPathSettings.AddFiletransferKeyCmdScriptName = CommandScriptsPathSettings.AddFiletransferKeyCmdScriptName;
            clone.CommandScriptsPathSettings.RemoveFiletransferKeyCmdScriptName = CommandScriptsPathSettings.RemoveFiletransferKeyCmdScriptName;
            clone.CommandScriptsPathSettings.CreateJobDirectoryCmdScriptName = CommandScriptsPathSettings.CreateJobDirectoryCmdScriptName;
            clone.CommandScriptsPathSettings.ExecuteCmdScriptName = CommandScriptsPathSettings.ExecuteCmdScriptName;
            clone.CommandScriptsPathSettings.CopyDataFromTempCmdScriptName = CommandScriptsPathSettings.CopyDataFromTempCmdScriptName;
            clone.CommandScriptsPathSettings.CopyDataToTempCmdScriptName = CommandScriptsPathSettings.CopyDataToTempCmdScriptName;
        }

        if (LinuxLocalCommandScriptPathSettings != null)
        {
            clone.LinuxLocalCommandScriptPathSettings.ScriptsBasePath = LinuxLocalCommandScriptPathSettings.ScriptsBasePath;
            clone.LinuxLocalCommandScriptPathSettings.PrepareJobDirCmdScriptName = LinuxLocalCommandScriptPathSettings.PrepareJobDirCmdScriptName;
            clone.LinuxLocalCommandScriptPathSettings.RunLocalCmdScriptName = LinuxLocalCommandScriptPathSettings.RunLocalCmdScriptName;
            clone.LinuxLocalCommandScriptPathSettings.GetJobInfoCmdScriptName = LinuxLocalCommandScriptPathSettings.GetJobInfoCmdScriptName;
            clone.LinuxLocalCommandScriptPathSettings.CountJobsCmdScriptName = LinuxLocalCommandScriptPathSettings.CountJobsCmdScriptName;
            clone.LinuxLocalCommandScriptPathSettings.CancelJobCmdScriptName = LinuxLocalCommandScriptPathSettings.CancelJobCmdScriptName;
        }

        return clone;
    }

    #endregion
}