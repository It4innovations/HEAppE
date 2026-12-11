using HEAppE.HpcConnectionFramework.SystemConnectors.SSH;
using System.Diagnostics;
using HEAppE.Exceptions.Internal;
using HEAppE.FileTransferFramework.Sftp.Commands;
using Microsoft.Extensions.Logging;
using Renci.SshNet;

namespace HEAppE.FileTransferFramework.Sftp;

public class NoAuthenticationSftpClient : SftpClient
{
    #region Constructors

    public NoAuthenticationSftpClient(ILogger logger, string masterNodeName, string userName, int? port)
        : base(new ConnectionInfo(masterNodeName, port ?? 22, userName,
            new PasswordAuthenticationMethod(userName, string.Empty)))
    {
        _masterNodeName = masterNodeName;
        _userName = userName;
        _port = port ?? 22;
        _logger = logger;

        CheckInputParameters();
    }

    #endregion

    #region Instances

    private readonly string _masterNodeName;
    private readonly string _userName;
    private readonly int _port;
    private readonly ILogger _logger;

    #endregion

    #region Methods

    public TResult RunCommand<TResult>(ICommand<TResult> command)
    {
        var result = RunCommand(command.Command);
        return command.ProcessResult(result);
    }

    public void RunCommand(ICommand command)
    {
        var result = RunCommand(command.Command);
        command.ProcessResult(result);
    }

    #endregion

    #region Local Methods

    private SftpCommandResult RunCommand(string command)
    {
        var sshCommand = new SftpCommandResult
        {
            CommandText = command
        };

        var output = string.Empty;
        var error = string.Empty;
        using (var proc = new Process())
        {
            proc.StartInfo.FileName = "sftp";
            proc.StartInfo.WorkingDirectory = "/usr/bin/";
            proc.StartInfo.ArgumentList.Add("-P");
            proc.StartInfo.ArgumentList.Add(_port.ToString());
            proc.StartInfo.ArgumentList.Add("-q");
            foreach (var hostKeyOption in SshHostKeyVerifier.GetOpenSshHostKeyOptions())
                proc.StartInfo.ArgumentList.Add(hostKeyOption);
            // "--" ends the options, so the destination is never read as an sftp option.
            proc.StartInfo.ArgumentList.Add("--");
            proc.StartInfo.ArgumentList.Add($"{_userName}@{_masterNodeName}");
            proc.StartInfo.UseShellExecute = false;
            proc.StartInfo.RedirectStandardInput = true;
            proc.StartInfo.RedirectStandardOutput = true;
            proc.StartInfo.RedirectStandardError = true;
            proc.StartInfo.CreateNoWindow = true;
            proc.EnableRaisingEvents = true;

            _logger.LogInformation(string.Join(" ", proc.StartInfo.ArgumentList));
            proc.Start();
            proc.StandardInput.WriteLine(command);
            proc.StandardInput.WriteLine("quit");
            output = proc.StandardOutput.ReadToEnd();
            error = proc.StandardError.ReadToEnd();

            proc.WaitForExit();

            if (proc.ExitCode != 0)
            {
                sshCommand.ExitStatus = proc.ExitCode;
                sshCommand.Error = error;
            }
        }

        sshCommand.Output = output;
        return sshCommand;
    }

    private void CheckInputParameters()
    {
        if (string.IsNullOrWhiteSpace(_masterNodeName))
            throw new SftpClientArgumentException("NullArgument", "masterNodeName");

        if (string.IsNullOrWhiteSpace(_userName)) throw new SftpClientArgumentException("NullArgument", "userName");
    }

    #endregion
}