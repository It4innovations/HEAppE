using System;
using System.Diagnostics;
using HEAppE.Exceptions.Internal;
using Microsoft.Extensions.Logging;
using Renci.SshNet;
using HEAppE.Utils;

namespace HEAppE.HpcConnectionFramework.SystemConnectors.SSH;

/// <summary>
///     Ssh agent client
/// </summary>
public class NoAuthenticationSshClient : SshClient
{
    #region Constructors

    /// <summary>
    ///     Constructor
    /// </summary>
    /// <param name="masterNodeName">Master node name</param>
    /// <param name="port"></param>
    /// <param name="userName">Username</param>
    /// <exception cref="ArgumentException"></exception>
    public NoAuthenticationSshClient(string masterNodeName, int? port, string userName, ILogger logger) : base(
        new ConnectionInfo(masterNodeName, userName,
            new PasswordAuthenticationMethod("notUsed", "notUsed"))) //cannot be null
    {
        if (string.IsNullOrWhiteSpace(masterNodeName))
            throw new SshClientArgumentException("NullArgument", "masterNodeName");

        if (string.IsNullOrWhiteSpace(userName)) throw new SshClientArgumentException("NullArgument", "userName");

        _masterNodeName = masterNodeName;
        _port = port;
        _userName = userName;

        _logger = logger;
    }

    #endregion

    #region Instances

    /// <summary>
    ///     Master node name
    /// </summary>
    private readonly string _masterNodeName;

    /// <summary>
    ///     Port
    /// </summary>
    private readonly int? _port;

    /// <summary>
    ///     Username
    /// </summary>
    private readonly string _userName;

    /// <summary>
    ///     Logger
    /// </summary>
    protected ILogger _logger;

    #endregion

    #region Methods

    /// <summary>
    ///     Execute shell command
    /// </summary>
    /// <param name="commandText">Command text</param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    /// <exception cref="SshCommandException"></exception>
    public SshCommandWrapper RunShellCommand(string commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText)) throw new SshClientArgumentException("NullArgument", "commandText");

        if (!CheckIsAgentHasIdentities()) throw new SshCommandException("NoIdentities");
        ;

        var sshCommand = new SshCommandWrapper
        {
            CommandText = commandText
        };

        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "ssh",
                WorkingDirectory = "/usr/bin/",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            },
            EnableRaisingEvents = true
        };

        if (_port.HasValue)
        {
            proc.StartInfo.ArgumentList.Add("-p");
            proc.StartInfo.ArgumentList.Add(_port.Value.ToString());
        }

        proc.StartInfo.ArgumentList.Add("-q");
        foreach (var hostKeyOption in SshHostKeyVerifier.GetOpenSshHostKeyOptions())
            proc.StartInfo.ArgumentList.Add(hostKeyOption);
        // "--" ends the options, so the destination is never read as an ssh option.
        proc.StartInfo.ArgumentList.Add("--");
        proc.StartInfo.ArgumentList.Add($"{_userName}@{_masterNodeName}");
        proc.StartInfo.ArgumentList.Add(commandText);

        proc.Start();
        _logger.LogInformation($"{LogSanitizer.Sanitize(proc.StartInfo.FileName)} {LogSanitizer.Sanitize(string.Join(" ", proc.StartInfo.ArgumentList))}");
        var result = proc.StandardOutput.ReadToEnd();
        var error = proc.StandardError.ReadToEnd();
        proc.WaitForExit();

        if (proc.ExitCode != 0)
        {
            sshCommand.ExitStatus = proc.ExitCode;
            sshCommand.Error = error;
        }

        //still can contain error from ssh
        sshCommand.Result = result;
        return sshCommand;
    }

    /// <summary>
    ///     Check if Ssh agent has identities
    /// </summary>
    /// <returns></returns>
    private static bool CheckIsAgentHasIdentities()
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "ssh-add",
                WorkingDirectory = "/usr/bin/",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            },
            EnableRaisingEvents = true
        };
        proc.StartInfo.ArgumentList.Add("-l");

        proc.Start();
        var result = proc.StandardOutput.ReadToEnd();
        var error = proc.StandardError.ReadToEnd();
        proc.WaitForExit();

        return !result.Contains("The agent has no identities.") && proc.ExitCode == 0;
    }

    #endregion
}