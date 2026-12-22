#pragma warning disable CA2200
﻿using System;
using HEAppE.HpcConnectionFramework.SystemConnectors.SSH;
using System.IO;
using System.Text;
using HEAppE.CertificateGenerator;
using HEAppE.ConnectionPool;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.Exceptions.Internal;
using HEAppE.HpcConnectionFramework.Configuration;
using HEAppE.Utils;
using Microsoft.Extensions.Logging;
using Renci.SshNet;
using Renci.SshNet.Common;
using SshCaAPI;
using SshCaAPI.Configuration;
using ConnectionInfo = Renci.SshNet.ConnectionInfo;
using HEAppE.Services.Expirio;
using HEAppE.Services.Expirio.Models;
using System.Threading.Tasks;
using HEAppE.Services.Expirio.Configuration;

namespace HEAppE.FileTransferFramework.Sftp;

public class SftpFileSystemConnector : IPoolableAdapter
{
    #region Instances

    private readonly ILogger _logger;
    private ISshCertificateAuthorityService _sshCaService;
    private IExpirioService _expirio;

    #endregion

    #region Constructors

    public SftpFileSystemConnector(ILogger logger, ISshCertificateAuthorityService sshCertificateAuthorityService, IExpirioService expirio)
    {
        _logger = logger;
        _sshCaService = sshCertificateAuthorityService;
        _expirio = expirio;
    }

    #endregion

    #region Methods

    /// <summary>
    ///     Create SFTP connection object
    /// </summary>
    /// <param name="masterNodeName">Master node name</param>
    /// <param name="credentials">Credentials</param>
    /// <param name="cluster">Cluster</param>
    /// <param name="port">Port</param>
    /// <returns></returns>
    public async Task<object> CreateConnectionObjectAsync(string masterNodeName, ClusterAuthenticationCredentials credentials,
        Cluster cluster, string sshCaToken, string lexisToken, int? port)
    {
        ClusterProxyConnection proxy = cluster.ProxyConnection;
        var authType = credentials.AuthenticationType;

        // Auto-heal / correct authentication type: if PrivateKey is present (e.g. loaded from Vault),
        // we must NEVER fall back to local ssh-agent which would fail.
        if (!string.IsNullOrEmpty(credentials.PrivateKey) &&
            authType is ClusterAuthenticationCredentialsAuthType.PrivateKeyInSshAgent
                     or ClusterAuthenticationCredentialsAuthType.PrivateKeyInVaultAndInSshAgent
                     or ClusterAuthenticationCredentialsAuthType.Unknown)
        {
            authType = proxy is null
                ? ClusterAuthenticationCredentialsAuthType.PrivateKey
                : ClusterAuthenticationCredentialsAuthType.PrivateKeyViaProxy;
            credentials.AuthenticationType = authType;
        }

        if ((!string.IsNullOrEmpty(sshCaToken) || SshCaSettings.UseCertificateAuthorityForAuthentication) &&
            (authType is ClusterAuthenticationCredentialsAuthType.PrivateKey
                     or ClusterAuthenticationCredentialsAuthType.PrivateKeyViaProxy
                     or ClusterAuthenticationCredentialsAuthType.SshCertificate
                     or ClusterAuthenticationCredentialsAuthType.SshCertificateViaProxy
             // With ephemeral keys there is no stored key and no SSH agent to fall back to.
             || (SshCaSettings.UseEphemeralKeys &&
                 authType is ClusterAuthenticationCredentialsAuthType.Unknown
                          or ClusterAuthenticationCredentialsAuthType.PrivateKeyInSshAgent
                          or ClusterAuthenticationCredentialsAuthType.PrivateKeyInVaultAndInSshAgent)))
        {
            authType = proxy is null
                ? ClusterAuthenticationCredentialsAuthType.SshCertificate
                : ClusterAuthenticationCredentialsAuthType.SshCertificateViaProxy;
            credentials.AuthenticationType = authType;
        }

        var sftpClient = (SftpClient)(authType switch
        {
            ClusterAuthenticationCredentialsAuthType.Password
                => CreateConnectionObjectUsingPasswordAuthentication(masterNodeName, credentials.Username,
                    credentials.Password, port),

            ClusterAuthenticationCredentialsAuthType.PasswordInteractive
                => CreateConnectionObjectUsingPasswordAuthenticationWithKeyboardInteractive(masterNodeName,
                    credentials.Username, credentials.Password),

            ClusterAuthenticationCredentialsAuthType.PasswordAndPrivateKey
                => CreateConnectionObjectUsingPrivateKeyAndPasswordAuthentication(masterNodeName, credentials.Username,
                    credentials.Password, credentials.PrivateKey, credentials.PrivateKeyPassphrase, port),

            ClusterAuthenticationCredentialsAuthType.PrivateKey
                => CreateConnectionObjectUsingPrivateKeyAuthentication(masterNodeName, credentials.Username,
                    credentials.PrivateKey, credentials.PrivateKeyPassphrase, port),

            ClusterAuthenticationCredentialsAuthType.PasswordViaProxy
                => CreateConnectionObjectUsingPasswordAuthenticationViaProxy(proxy.Host, proxy.Type, proxy.Port,
                    proxy.Username, proxy.Password, masterNodeName, credentials.Username, credentials.Password, port),

            ClusterAuthenticationCredentialsAuthType.PasswordInteractiveViaProxy
                => CreateConnectionObjectUsingPasswordAuthenticationWithKeyboardInteractiveViaProxy(proxy.Host,
                    proxy.Type, proxy.Port, proxy.Username, proxy.Password, masterNodeName, credentials.Username,
                    credentials.Password, port),

            ClusterAuthenticationCredentialsAuthType.PasswordAndPrivateKeyViaProxy
                => CreateConnectionObjectUsingPrivateKeyAndPasswordAuthenticationViaProxy(proxy.Host, proxy.Type,
                    proxy.Port, proxy.Username, proxy.Password, masterNodeName, credentials.Username,
                    credentials.Password, credentials.PrivateKey, credentials.PrivateKeyPassphrase, port),

            ClusterAuthenticationCredentialsAuthType.PrivateKeyViaProxy
                => CreateConnectionObjectUsingPrivateKeyAuthenticationViaProxy(proxy.Host, proxy.Type, proxy.Port,
                    proxy.Username, proxy.Password, masterNodeName, credentials.Username, credentials.PrivateKey,
                    credentials.PrivateKeyPassphrase, port),

            ClusterAuthenticationCredentialsAuthType.PrivateKeyInSshAgent
                => await CreateConnectionObjectUsingNoAuthenticationAsync(masterNodeName, credentials.Username, port),

            ClusterAuthenticationCredentialsAuthType.PrivateKeyInVaultAndInSshAgent
                => await CreateConnectionObjectUsingNoAuthenticationAsync(masterNodeName, credentials.Username, port),
            
            ClusterAuthenticationCredentialsAuthType.Kerberos
                => await CreateConnectionObjectUsingKerberosAuthenticationAsync(masterNodeName, credentials.Username, cluster, lexisToken, port),
            
            ClusterAuthenticationCredentialsAuthType.SshCertificate => 
                await CreateConnectionObjectUsingSshCertificateAsync(masterNodeName, credentials, sshCaToken, port),
            
            ClusterAuthenticationCredentialsAuthType.SshCertificateViaProxy => 
                await CreateConnectionObjectUsingSshCertificateViaProxyAsync(proxy.Host, proxy.Type,
                    proxy.Port, proxy.Username, proxy.Password, masterNodeName, credentials, sshCaToken, port),

            _ => throw new NotImplementedException(
                "SFTP authentication credentials authentication type is not allowed!")
        });
        sftpClient.ConnectionInfo.RetryAttempts = HPCConnectionFrameworkConfiguration.SshClientSettings.ConnectionRetryAttempts;
        sftpClient.ConnectionInfo.Timeout = TimeSpan.FromMilliseconds(HPCConnectionFrameworkConfiguration.SshClientSettings.ConnectionTimeout);
        sftpClient.KeepAliveInterval = TimeSpan.FromSeconds(30);
        return sftpClient;
    }

    private async Task<SftpClient> CreateConnectionObjectUsingSshCertificateViaProxyAsync(string proxyHost,
        ProxyType proxyType, int proxyPort, string proxyUsername, string proxyPassword, string masterNodeName,
        ClusterAuthenticationCredentials credentials, string sshCaToken, int? port){
        try
        {
            using var keyMaterial = ClusterAuthenticationCredentialsUtils.GetSshCaKeyMaterial(credentials, masterNodeName, sshCaToken, _logger);
            var response = await _sshCaService.SignAsync(keyMaterial.PublicKey, sshCaToken, masterNodeName, _logger);
            using var stream = new MemoryStream(keyMaterial.PrivateKey);
            string passphrase = keyMaterial.IsEphemeral ? null : credentials.PrivateKeyPassphrase;
            using var certificateStream = new MemoryStream(Encoding.UTF8.GetBytes(response.SshCert));
            var connectionInfo = port switch
            {
                null => new PrivateKeyConnectionInfo(
                    masterNodeName,
                    !SshCaSettings.UsePosixAccountFromCertificate || string.IsNullOrEmpty(response.PosixUsername) ? credentials.Username : response.PosixUsername,
                    proxyType.Map(),
                    proxyHost,
                    proxyPort,
                    proxyUsername ?? string.Empty,
                    proxyPassword ?? string.Empty,
                    new PrivateKeyFile(stream, passphrase, certificateStream)),
                _ => new PrivateKeyConnectionInfo(
                    masterNodeName,
                    port.Value,
                    !SshCaSettings.UsePosixAccountFromCertificate || string.IsNullOrEmpty(response.PosixUsername) ? credentials.Username : response.PosixUsername,
                    proxyType.Map(),
                    proxyHost,
                    proxyPort,
                    proxyUsername ?? string.Empty,
                    proxyPassword ?? string.Empty,
                    new PrivateKeyFile(stream, passphrase, certificateStream)),
            };

            var client = new SftpClient(connectionInfo);
            client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
            return client;
        }
        catch (Exception e)
        {
            throw new SshCommandException("NotCorrespondingPasswordForPrivateKey", e, masterNodeName);
        }
        
    }

    private async Task<SftpClient> CreateConnectionObjectUsingSshCertificateAsync(string masterNodeName, ClusterAuthenticationCredentials credentials, string sshCaToken, int? port)
    {
        try
        {
            using var keyMaterial = ClusterAuthenticationCredentialsUtils.GetSshCaKeyMaterial(credentials, masterNodeName, sshCaToken, _logger);
            var response = await _sshCaService.SignAsync(keyMaterial.PublicKey, sshCaToken, masterNodeName, _logger);
            using var stream = new MemoryStream(keyMaterial.PrivateKey);
            string passphrase = keyMaterial.IsEphemeral ? null : credentials.PrivateKeyPassphrase;
            using var certificateStream = new MemoryStream(Encoding.UTF8.GetBytes(response.SshCert));
            var connectionInfo = port switch
            {
                null => new PrivateKeyConnectionInfo(
                    masterNodeName,
                    !SshCaSettings.UsePosixAccountFromCertificate || string.IsNullOrEmpty(response.PosixUsername) ? credentials.Username : response.PosixUsername,
                    new PrivateKeyFile(stream, passphrase, certificateStream)),
                _ => new PrivateKeyConnectionInfo(
                    masterNodeName,
                    port.Value,
                    !SshCaSettings.UsePosixAccountFromCertificate || string.IsNullOrEmpty(response.PosixUsername) ? credentials.Username : response.PosixUsername,
                    new PrivateKeyFile(stream, passphrase, certificateStream))
            };

            var client = new SftpClient(connectionInfo);
            client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
            return client;
        }
        catch (Exception e)
        {
            throw e;
        }
        
    }



    public async Task ConnectAsync(object connectorClient)
    {
        var adapter = connectorClient as SftpClientAdapter ?? new SftpClientAdapter((SftpClient)connectorClient);
        await adapter.ConnectAsync();
    }

    public async Task DisconnectAsync(object connectorClient)
    {
        var adapter = connectorClient as SftpClientAdapter ?? new SftpClientAdapter((SftpClient)connectorClient);
        await adapter.DisconnectAsync();
    }
    
    /// <summary>
    /// Is connected
    /// </summary>
    /// <param name="connection"></param>
    /// <returns></returns>
    public bool IsConnected(object connection)
    {
        if (connection is SftpClient sshClient)
        {
            try
            {
                return sshClient.IsConnected; 
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    public bool HasActiveForwardedPorts(object connection) => false;

    #endregion

    #region Local Methods

    /// <summary>
    ///     Create connection object using password authentication
    /// </summary>
    /// <param name="masterNodeName">Master host name</param>
    /// <param name="username">Username</param>
    /// <param name="password">Password</param>
    /// <param name="port">Port</param>
    /// <returns></returns>
    private static object CreateConnectionObjectUsingPasswordAuthentication(string masterNodeName, string username,
        string password, int? port)
    {
        var connectionInfo = port switch
        {
            null => new ConnectionInfo(
                masterNodeName,
                username,
                new PasswordAuthenticationMethod(username, password)),
            _ => new ConnectionInfo(
                masterNodeName,
                port.Value,
                username,
                new PasswordAuthenticationMethod(username, password))
        };

        var client = new SftpClient(connectionInfo);
        client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
        return client;
    }

    /// <summary>
    ///     Create connection object using password authentication via Proxy
    /// </summary>
    /// <param name="proxyHost">Proxy host</param>
    /// <param name="proxyType">Proxy type</param>
    /// <param name="proxyPort">Proxy port</param>
    /// <param name="proxyUsername">Proxy username</param>
    /// <param name="proxyPassword">Proxy password</param>
    /// <param name="masterNodeName">Master host name</param>
    /// <param name="username">Username</param>
    /// <param name="password">Password</param>
    /// <param name="port">Port</param>
    /// <returns></returns>
    private static object CreateConnectionObjectUsingPasswordAuthenticationViaProxy(string proxyHost,
        ProxyType proxyType, int proxyPort, string proxyUsername, string proxyPassword, string masterNodeName,
        string username, string password, int? port)
    {
        var connectionInfo = new ConnectionInfo(
            masterNodeName,
            port ?? 22,
            username,
            proxyType.Map(),
            proxyHost,
            proxyPort,
            proxyUsername,
            proxyPassword,
            new PasswordAuthenticationMethod(username, password));
        var client = new SftpClient(connectionInfo);
        client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
        return client;
    }

    /// <summary>
    ///     Create connection object using password authentication with keyboard interactive
    /// </summary>
    /// <param name="masterNodeName">Master host name</param>
    /// <param name="username">Username</param>
    /// <param name="password">Password</param>
    /// <returns></returns>
    private static object CreateConnectionObjectUsingPasswordAuthenticationWithKeyboardInteractive(
        string masterNodeName, string username, string password)
    {
        var connectionInfo = new KeyboardInteractiveConnectionInfo(masterNodeName, username);
        connectionInfo.AuthenticationPrompt += delegate(object sender, AuthenticationPromptEventArgs e)
        {
            foreach (var prompt in e.Prompts) prompt.Response = password;
        };
        var client = new SftpClient(connectionInfo);
        client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
        return client;
    }

    /// <summary>
    ///     Create connection object using password authentication with keyboard interactive via Proxy
    /// </summary>
    /// <param name="proxyHost">Proxy host</param>
    /// <param name="proxyType">Proxy type</param>
    /// <param name="proxyPort">Proxy port</param>
    /// <param name="proxyUsername">Proxy username</param>
    /// <param name="proxyPassword">Proxy password</param>
    /// <param name="masterNodeName">Master host name</param>
    /// <param name="username">Username</param>
    /// <param name="password">Password</param>
    /// <returns></returns>
    private static object CreateConnectionObjectUsingPasswordAuthenticationWithKeyboardInteractiveViaProxy(
        string proxyHost, ProxyType proxyType, int proxyPort, string proxyUsername, string proxyPassword,
        string masterNodeName, string username, string password, int? port)
    {
        var connectionInfo = port switch
        {
            null => new KeyboardInteractiveConnectionInfo(
                masterNodeName,
                username,
                proxyType.Map(),
                proxyHost,
                proxyPort,
                proxyUsername ?? string.Empty,
                proxyPassword ?? string.Empty),
            _ => new KeyboardInteractiveConnectionInfo(
                masterNodeName,
                port.Value,
                username,
                proxyType.Map(),
                proxyHost,
                proxyPort,
                proxyUsername ?? string.Empty,
                proxyPassword ?? string.Empty)
        };

        connectionInfo.AuthenticationPrompt += delegate(object sender, AuthenticationPromptEventArgs e)
        {
            foreach (var prompt in e.Prompts) prompt.Response = password;
        };
        var client = new SftpClient(connectionInfo);
        client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
        return client;
    }

    /// <summary>
    ///     Create connection object using private key authentication
    /// </summary>
    /// <param name="masterNodeName">Master host name</param>
    /// <param name="username">Username</param>
    /// <param name="privateKeyFile">Private key file</param>
    /// <param name="privateKeyPassword">Private key password</param>
    /// <param name="port">Port</param>
    /// <returns></returns>
    private static object CreateConnectionObjectUsingPrivateKeyAuthentication(string masterNodeName, string username,
        string privateKey, string privateKeyPassword, int? port)
    {
        if (string.IsNullOrWhiteSpace(privateKey))
        {
            throw new SshClientArgumentException("UnknownPrivateKeyException");
        }

        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(privateKey));
            var pkFile = string.IsNullOrEmpty(privateKeyPassword)
                ? new PrivateKeyFile(stream)
                : new PrivateKeyFile(stream, privateKeyPassword);
            var connectionInfo = port switch
            {
                null => new PrivateKeyConnectionInfo(
                    masterNodeName,
                    username,
                    pkFile),
                _ => new PrivateKeyConnectionInfo(
                    masterNodeName,
                    port.Value,
                    username,
                    pkFile)
            };

            var client = new SftpClient(connectionInfo);
            client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
            return client;
        }
        catch (SshClientArgumentException)
        {
            throw;
        }
        catch (Exception e)
        {
            throw new SFTPCommandException("NotCorrespondingPasswordForPrivateKey", e, masterNodeName);
        }
    }

    /// <summary>
    ///     Create connection object using private key authentication via Proxy
    /// </summary>
    /// <param name="proxyHost">Proxy host</param>
    /// <param name="proxyType">Proxy type</param>
    /// <param name="proxyPort">Proxy port</param>
    /// <param name="proxyUsername">Proxy username</param>
    /// <param name="proxyPassword">Proxy password</param>
    /// <param name="masterNodeName">Master host name</param>
    /// <param name="username">Username</param>
    /// <param name="privateKeyFile">Private key file</param>
    /// <param name="privateKeyPassword">Private key password</param>
    /// <param name="port">Port</param>
    /// <returns></returns>
    private static object CreateConnectionObjectUsingPrivateKeyAuthenticationViaProxy(string proxyHost,
        ProxyType proxyType, int proxyPort, string proxyUsername, string proxyPassword, string masterNodeName,
        string username, string privateKey, string privateKeyPassword, int? port)
    {
        if (string.IsNullOrWhiteSpace(privateKey))
        {
            throw new SshClientArgumentException("UnknownPrivateKeyException");
        }

        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(privateKey));
            var pkFile = string.IsNullOrEmpty(privateKeyPassword)
                ? new PrivateKeyFile(stream)
                : new PrivateKeyFile(stream, privateKeyPassword);
            var connectionInfo = port switch
            {
                null => new PrivateKeyConnectionInfo(
                    masterNodeName,
                    username,
                    proxyType.Map(),
                    proxyHost,
                    proxyPort,
                    proxyUsername ?? string.Empty,
                    proxyPassword ?? string.Empty,
                    pkFile),
                _ => new PrivateKeyConnectionInfo(
                    masterNodeName,
                    port.Value,
                    username,
                    proxyType.Map(),
                    proxyHost,
                    proxyPort,
                    proxyUsername ?? string.Empty,
                    proxyPassword ?? string.Empty,
                    pkFile)
            };

            var client = new SftpClient(connectionInfo);
            client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
            return client;
        }
        catch (SshClientArgumentException)
        {
            throw;
        }
        catch (Exception e)
        {
            throw new SFTPCommandException("NotCorrespondingPasswordForPrivateKey", e, masterNodeName);
        }
    }

    /// <summary>
    ///     Create connection object using private key and password authentication
    /// </summary>
    /// <param name="masterNodeName">Master host name</param>
    /// <param name="username">Username</param>
    /// <param name="password">Password</param>
    /// <param name="privateKeyFile">Private key file</param>
    /// <param name="privateKeyPassword">Private key password</param>
    /// <param name="port">Port</param>
    /// <returns></returns>
    private static object CreateConnectionObjectUsingPrivateKeyAndPasswordAuthentication(string masterNodeName,
        string username, string password, string privateKey, string privateKeyPassword, int? port)
    {
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(privateKey));
            var connectionInfo = port switch
            {
                null => new ConnectionInfo(
                    masterNodeName,
                    username,
                    new PasswordAuthenticationMethod(username, password),
                    new PrivateKeyAuthenticationMethod(username, new PrivateKeyFile(stream, privateKeyPassword))),
                _ => new ConnectionInfo(
                    masterNodeName,
                    port.Value,
                    username,
                    new PasswordAuthenticationMethod(username, password),
                    new PrivateKeyAuthenticationMethod(username, new PrivateKeyFile(stream, privateKeyPassword)))
            };

            var client = new SftpClient(connectionInfo);
            client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
            return client;
        }
        catch (Exception e)
        {
            throw new SFTPCommandException("NotCorrespondingPasswordForPrivateKey", e, masterNodeName);
        }
    }

    /// <summary>
    ///     Create connection object using private key and password authentication via Proxy
    /// </summary>
    /// <param name="proxyHost">Proxy host</param>
    /// <param name="proxyType">Proxy type</param>
    /// <param name="proxyPort">Proxy port</param>
    /// <param name="proxyUsername">Proxy username</param>
    /// <param name="proxyPassword">Proxy password</param>
    /// <param name="masterNodeName">Master host name</param>
    /// <param name="username">Username</param>
    /// <param name="password">Password</param>
    /// <param name="privateKeyFile">Private key file</param>
    /// <param name="privateKeyPassword">Private key password</param>
    /// <param name="port">Port</param>
    /// <returns></returns>
    private static object CreateConnectionObjectUsingPrivateKeyAndPasswordAuthenticationViaProxy(string proxyHost,
        ProxyType proxyType, int proxyPort, string proxyUsername, string proxyPassword, string masterNodeName,
        string username, string password, string privateKey, string privateKeyPassword, int? port)
    {
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(privateKey));
            var connectionInfo = new ConnectionInfo(
                masterNodeName,
                port ?? 22,
                username,
                proxyType.Map(),
                proxyHost,
                proxyPort,
                proxyUsername ?? string.Empty,
                proxyPassword ?? string.Empty,
                new PasswordAuthenticationMethod(username, password),
                new PrivateKeyAuthenticationMethod(username, new PrivateKeyFile(stream, privateKeyPassword)));

            var client = new SftpClient(connectionInfo);
            client.HostKeyReceived += SshHostKeyVerifier.OnHostKeyReceived;
            return client;
        }
        catch (Exception e)
        {
            throw new SFTPCommandException("NotCorrespondingPasswordForPrivateKey", e, masterNodeName);
        }
    }

    private async Task<NoAuthenticationSftpClient> CreateConnectionObjectUsingNoAuthenticationAsync(string masterNodeName,
        string username, int? port)
    {
        return new NoAuthenticationSftpClient(_logger, masterNodeName, username, port);
    }

    private async Task<KerberosSftpClient> CreateConnectionObjectUsingKerberosAuthenticationAsync(string masterNodeName,
        string username, Cluster cluster, string lexisToken, int? port)
    {
        HEAppE.HpcConnectionFramework.SystemConnectors.SSH.KerberosConfigHelper.VerifyKrb5ConfigExists();

        if (Tmds.Ssh.KrbLibSim.HasTicket(username) == false)
        {
            byte[] krbtkt = await GetKernelTicketAsync(lexisToken);
            Tmds.Ssh.KrbLibSim.AddOrUpdateTicketCache(krbtkt);
        }

        string host = !string.IsNullOrEmpty(masterNodeName) ? masterNodeName : cluster.DomainName;
        int? connectionPort = cluster.Port ?? port;
        string address = connectionPort.HasValue ? $"{host}:{connectionPort.Value}" : host;
        return new KerberosSftpClient(_logger, masterNodeName, address, username);
    }

    private async Task<byte[]> GetKernelTicketAsync(string lexisToken)
    {
        return await GetKerberosTicket(lexisToken);
    }

    /// <summary>
    ///     Get the kerberos ticket for a user given the LEXIS token.
    /// </summary>
    /// <param name="lexisToken"></param>
    /// <returns></returns>
    private async Task<byte[]> GetKerberosTicket(string lexisToken)
    {
        KerberosExchangeRequest request = new() { ProviderName = ExpirioSettings.ProviderName };
        string ticket = await _expirio.ExchangeTokenForKerberosAsync(request, lexisToken, _logger);
        return Convert.FromBase64String(ticket);
    }

    #endregion
}