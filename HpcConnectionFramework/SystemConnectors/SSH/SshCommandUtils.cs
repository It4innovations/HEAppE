using System;
using System.Threading;
using System.Threading.Tasks;
using HEAppE.Exceptions.External;
using HEAppE.Exceptions.Internal;
using HEAppE.HpcConnectionFramework.Configuration;
using Microsoft.Extensions.Logging;
using HEAppE.Utils;

namespace HEAppE.HpcConnectionFramework.SystemConnectors.SSH;

/// <summary>
/// Utility class for executing SSH commands with optimized retry logic.
/// </summary>
public static class SshCommandUtils
{    
    /// <summary>
    /// Maximum number of attempts for a single command execution.
    /// Loaded dynamically from configuration (with a safe minimum of 3).
    /// </summary>
    private static int MaxRetries => Math.Max(3, HPCConnectionFrameworkConfiguration.SshClientSettings.ConnectionRetryAttempts);
    
    /// <summary>
    /// Base delay for exponential backoff in milliseconds.
    /// Using a lower value (1s) than the connection timeout (30s) to speed up recovery.
    /// </summary>
    private const int CommandRetryBaseDelayMs = 1000; 

    static SshCommandUtils()
    {
    }


    /// <summary>
    /// Runs an SSH command asynchronously with automatic retries.
    /// </summary>
    public static async Task<SshCommandWrapper> RunSshCommandAsync(object client, string command, ILogger logger)
    {
        var adapter = client as SshClientAdapter ?? new SshClientAdapter((Renci.SshNet.SshClient)client);
        int attempt = 0;

        while (true)
        {
            attempt++;
            try
            {
                return await ExecuteInternalAsync(adapter, command, attempt, logger);
            }
            catch (Exception ex) when (IsTransient(ex) && attempt < MaxRetries)
            {
                int delay = (int)Math.Pow(2, attempt - 1) * CommandRetryBaseDelayMs;
                delay = Math.Min(delay, 10000); 
                
                logger.LogWarning("SSH transient error on attempt {Attempt}/{MaxRetries}. Retrying in {Delay}ms. Error: {Error}", attempt, MaxRetries, delay, ex.Message);
                
                await Task.Delay(delay);
            }
            catch (Exception ex)
            {
                logger.LogError("SSH command failed after {Attempt} attempts. Error: {Error}, Command: {Command}", attempt, LogSanitizer.Sanitize(ex.Message), LogSanitizer.SanitizeCommand(command));
                throw;
            }
        }
    }


    /// <summary>
    /// Internal async execution logic.
    /// </summary>
    private static async Task<SshCommandWrapper> ExecuteInternalAsync(SshClientAdapter client, string command, int attempt, ILogger logger)
    {
        logger.LogDebug("Executing SSH command async (Attempt {Attempt}). Command: {Command}, Client: {Client}", attempt, LogSanitizer.SanitizeCommand(command), LogSanitizer.Sanitize(client));
        
        var startTime = DateTime.UtcNow;
        var sshCommand = await client.RunCommandAsync(command); 
        var duration = DateTime.UtcNow - startTime;

        logger.LogDebug("SSH command executed async. Command: {Command}, Duration: {Duration}ms, Exit Code: {ExitCode}", LogSanitizer.SanitizeCommand(command), duration.TotalMilliseconds, sshCommand.ExitStatus);
        
        try
        {
            HEAppE.Services.Monitoring.ExternalServiceTelemetryService.Instance.Record(new HEAppE.DomainObjects.Monitoring.ExternalServiceHealthLog
            {
                ServiceName = client.Host ?? "cluster",
                ServiceType = "cluster",
                Protocol = "ssh",
                EndpointOrHost = client.Host,
                Port = client.Port,
                CommandOrPath = command.Length > 200 ? command.Substring(0, 197) + "..." : command,
                ResponseTimeMs = (long)duration.TotalMilliseconds,
                IsAvailable = sshCommand.ExitStatus == 0,
                StatusCode = sshCommand.ExitStatus.ToString(),
                ErrorMessage = sshCommand.ExitStatus != 0 ? (!string.IsNullOrEmpty(sshCommand.Error) ? sshCommand.Error : sshCommand.Result) : null,
                JobId = HEAppE.Utils.JobExecutionContext.CurrentJobId,
                TaskId = HEAppE.Utils.JobExecutionContext.CurrentTaskId,
                ClusterId = HEAppE.Utils.JobExecutionContext.CurrentClusterId,
                RequestId = HEAppE.Utils.JobExecutionContext.CurrentRequestId,
                Source = "Execution",
                Timestamp = DateTime.UtcNow
            });
        }
        catch
        {
            // Ignore telemetry recording failures
        }

        return ProcessResult(sshCommand, logger);
    }

    private static SshCommandWrapper ProcessResult(SshCommandWrapper sshCommand, ILogger logger)
    {
        // Handle specific error cases that should NOT be retried (permanent failures)
        if (sshCommand.ExitStatus != 0)
        {
            if (sshCommand.Error.Contains("No such file or directory"))
            {
                logger.LogWarning("SSH command error (No such file or directory). Error: {Error}, Exit Code: {ExitCode}", sshCommand.Error, sshCommand.ExitStatus);
                throw new InputValidationException("NoFileOrDirectory");
            }

            if (sshCommand.Error.Contains("GIT CLONE ERROR"))
            {
                logger.LogWarning("SSH command error (git clone). Error: {Error}, Exit Code: {ExitCode}", sshCommand.Error, sshCommand.ExitStatus);
                throw new InputValidationException("GitCloneCommandError");
            }

            if (IsDiskQuotaExceeded(sshCommand.Error) || IsDiskQuotaExceeded(sshCommand.Result))
            {
                var quotaError = !string.IsNullOrWhiteSpace(sshCommand.Error) ? sshCommand.Error.Trim() : sshCommand.Result.Trim();
                logger.LogWarning("SSH command error (Disk quota exceeded). Error: {Error}, Exit Code: {ExitCode}", quotaError, sshCommand.ExitStatus);
                throw new ClusterStorageQuotaExceededException("DiskQuotaExceeded", quotaError);
            }

            if (IsNoSpaceLeftOnDevice(sshCommand.Error) || IsNoSpaceLeftOnDevice(sshCommand.Result))
            {
                var spaceError = !string.IsNullOrWhiteSpace(sshCommand.Error) ? sshCommand.Error.Trim() : sshCommand.Result.Trim();
                logger.LogWarning("SSH command error (No space left on device). Error: {Error}, Exit Code: {ExitCode}", spaceError, sshCommand.ExitStatus);
                throw new ClusterStorageQuotaExceededException("NoSpaceLeftOnDevice", spaceError);
            }

            // General command failure - throw exception. IsTransient will determine if we retry.
            var errMsg = !string.IsNullOrEmpty(sshCommand.Error) ? sshCommand.Error : sshCommand.Result;
            logger.LogWarning("SSH command execution failed with non-zero exit code. Error: {Error}, Result: {ResultLength} chars, Exit Code: {ExitCode}", LogSanitizer.Sanitize(sshCommand.Error), sshCommand.Result?.Length ?? 0, sshCommand.ExitStatus);
            throw new SshCommandException(errMsg, sshCommand.ExitStatus, LogSanitizer.SanitizeCommand(sshCommand.CommandText));
        }

        // Log warnings if stderr has content even with ExitCode 0
        if (!string.IsNullOrEmpty(sshCommand.Error))
        {
            logger.LogWarning("SSH command finished with warnings. Error: {Error}, Command: {Command}", LogSanitizer.Sanitize(sshCommand.Error), LogSanitizer.SanitizeCommand(sshCommand.CommandText));
        }

        if (!string.IsNullOrEmpty(sshCommand.Result))
        {
            // Truncate extremely large outputs for standard logging to prevent memory pressure and system delays
            // Admin can still access full results via detailed diagnostic logs if needed or directly from the command result object.
            const int maxLogOutputLength = 2000;
            string logOutput = sshCommand.Result.Length > maxLogOutputLength 
                ? sshCommand.Result.Substring(0, maxLogOutputLength) + "... [TRUNCATED]" 
                : sshCommand.Result;
            
            // Output can contain job environment variables (e.g. qstat -f Variable_List); content only at Trace.
            logger.LogDebug("SSH command output: {Length} chars", sshCommand.Result.Length);
            logger.LogTrace("SSH command output (first {Length} chars): {Output}", logOutput.Length, logOutput);
        }

        return sshCommand;
    }

    /// <summary>
    /// Identifies if the exception is a transient network/timeout error that warrants a retry.
    /// </summary>
    private static bool IsTransient(Exception? ex)
    {
        while (ex != null)
        {
            if (ex is System.Net.Sockets.SocketException || 
                ex is TimeoutException || 
                ex is Renci.SshNet.Common.SshConnectionException ||
                ex.Message.Contains("timeout", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("Failed to open a channel", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("administratively prohibited", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("channel open failed", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            ex = ex.InnerException;
        }
        return false;
    }

    public static bool IsDiskQuotaExceeded(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return text.Contains("Disk quota exceeded", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("quota exceeded", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsNoSpaceLeftOnDevice(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return text.Contains("No space left on device", StringComparison.OrdinalIgnoreCase);
    }
}