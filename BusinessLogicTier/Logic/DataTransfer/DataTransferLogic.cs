using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.BusinessLogicTier.Configuration;
using HEAppE.BusinessLogicTier.Factory;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.BusinessLogicTier.Logic.JobManagement;
using HEAppE.DataAccessTier.UnitOfWork;
using HEAppE.DomainObjects.DataTransfer;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.Exceptions.External;
using HEAppE.HpcConnectionFramework.SchedulerAdapters;
using HEAppE.HpcConnectionFramework.SchedulerAdapters.Interfaces;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using Microsoft.Extensions.Logging;
using RestSharp;
using SshCaAPI;
using HEAppE.Utils;

namespace HEAppE.BusinessLogicTier.Logic.DataTransfer;

public class DataTransferLogic : IDataTransferLogic
{
    private readonly ILogger _logger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IJobManagementLogic _managementLogic;
    private readonly IUserOrgService _userOrgService;
    private readonly ISshCertificateAuthorityService _sshCertificateAuthorityService;
    private readonly IHttpContextKeys _httpContextKeys;
    private readonly IExpirioService _expirioService;

    private static readonly ConcurrentDictionary<long, List<ActiveTunnelState>> _activeTunnels = new();
    private static readonly AsyncKeyedLock<long> _taskLocks = new();
    private static readonly HttpClient _nodeStreamHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public DataTransferLogic(IUnitOfWork unitOfWork, IUserOrgService userOrgService, 
        ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, IExpirioService expirioService, ILogger logger)
    {
        _logger = logger;
        _unitOfWork = unitOfWork;
        _sshCertificateAuthorityService = sshCertificateAuthorityService;
        _httpContextKeys = httpContextKeys;
        _userOrgService = userOrgService;
        _expirioService = expirioService;
        _managementLogic = LogicFactory.GetLogicFactory().CreateJobManagementLogic(_unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
    }

    private class ActiveTunnelState
    {
        public long OwnerUserId { get; set; }
        public int LocalPort { get; set; }
        public int RemotePort { get; set; }
        public string NodeIP { get; set; }
    }

    private int GetUserSpecificLocalPort(long taskId, string nodeIP, int nodePort, long userId)
    {
        if (_activeTunnels.TryGetValue(taskId, out var tunnels))
        {
            var userTunnel = tunnels.LastOrDefault(t => 
                t.NodeIP == nodeIP && 
                t.RemotePort == nodePort && 
                t.OwnerUserId == userId);
            
            if (userTunnel != null) return userTunnel.LocalPort;
        }
        throw new UnableToCreateConnectionException("NoActiveConnectionForUser", taskId, nodeIP);
    }

    public async Task<DataTransferMethod> GetDataTransferMethod(string nodeIPAddress, int nodePort, long submittedTaskInfoId, AdaptorUser loggedUser)
    {
        var taskInfo = _managementLogic.GetSubmittedTaskInfoById(submittedTaskInfoId, loggedUser, true);
        if (taskInfo.State != TaskState.Running)
            throw new UnableToCreateConnectionException("NotRunningTask", taskInfo.Id);

        using (await _taskLocks.LockAsync(submittedTaskInfoId))
        {
            var cluster = taskInfo.Specification.ClusterNodeType.Cluster;
            var scheduler = SchedulerFactory.GetInstance(cluster.SchedulerType)
                .CreateScheduler(cluster, taskInfo.Project, _sshCertificateAuthorityService, adaptorUserId: loggedUser.Id, _expirioService, _expirioToken, _logger);

            if (_activeTunnels.TryGetValue(submittedTaskInfoId, out var existingTunnels))
            {
                var existingUserTunnel = existingTunnels.FirstOrDefault(t => 
                    t.OwnerUserId == loggedUser.Id &&
                    t.NodeIP == nodeIPAddress &&
                    t.RemotePort == nodePort);

                if (existingUserTunnel != null)
                {
                    // Verify that the underlying SSH forwarded port is still alive
                    var activeTunnelInfo = scheduler.GetTunnelsInfos(taskInfo, nodeIPAddress)
                        .FirstOrDefault(t => t.LocalPort == existingUserTunnel.LocalPort && t.ForwardedPort.IsStarted);

                    if (activeTunnelInfo != null)
                    {
                        return new DataTransferMethod {
                            SubmittedTaskId = submittedTaskInfoId,
                            Port = existingUserTunnel.LocalPort,
                            NodeIPAddress = existingUserTunnel.NodeIP,
                            NodePort = existingUserTunnel.RemotePort
                        };
                    }

                    // Stale tunnel state detected — remove it so a fresh tunnel can be created
                    existingTunnels.Remove(existingUserTunnel);
                    if (!existingTunnels.Any())
                    {
                        _activeTunnels.TryRemove(submittedTaskInfoId, out _);
                    }
                    _logger.LogWarning($"Stale tunnel on port {existingUserTunnel.LocalPort} for task {submittedTaskInfoId} detected and removed. Recreating tunnel.");
                }
            }

            // Tunnels may only target nodes allocated to this task
            await EnsureNodeAllocatedToTaskAsync(scheduler, cluster, taskInfo, nodeIPAddress);

            await scheduler.CreateTunnelAsync(taskInfo, nodeIPAddress, nodePort, _httpContextKeys.Context.SshCaToken, _expirioToken);

            var tunnelInfo = scheduler.GetTunnelsInfos(taskInfo, nodeIPAddress)
                .OrderByDescending(t => t.LocalPort)
                .FirstOrDefault(w => w.RemotePort == nodePort);

            if (tunnelInfo?.LocalPort == null)
                throw new UnableToCreateConnectionException("CreationFailed", submittedTaskInfoId, nodeIPAddress, nodePort);

            var tunnelState = new ActiveTunnelState {
                OwnerUserId = loggedUser.Id,
                LocalPort = tunnelInfo.LocalPort.Value,
                RemotePort = nodePort,
                NodeIP = nodeIPAddress
            };

            _activeTunnels.AddOrUpdate(submittedTaskInfoId, 
                new List<ActiveTunnelState> { tunnelState }, 
                (id, list) => { 
                    list.Add(tunnelState); 
                    return list; 
                });

            return new DataTransferMethod {
                SubmittedTaskId = taskInfo.Id,
                Port = tunnelInfo.LocalPort,
                NodeIPAddress = tunnelInfo.NodeHost,
                NodePort = tunnelInfo.RemotePort
            };
        }
    }

    public async Task EndDataTransfer(DataTransferMethod transferMethod, AdaptorUser loggedUser)
    {
        using (await _taskLocks.LockAsync(transferMethod.SubmittedTaskId))
        {
            if (!_activeTunnels.TryGetValue(transferMethod.SubmittedTaskId, out var tunnels))
            {
                throw new UnableToCreateConnectionException("NoActiveConnection", transferMethod.SubmittedTaskId);
            }

            var tunnel = tunnels.FirstOrDefault(t => t.LocalPort == transferMethod.Port);
        
            if (tunnel == null)
            {
                throw new UnableToCreateConnectionException("ConnectionNotFound", transferMethod.SubmittedTaskId);
            }

            if (tunnel.OwnerUserId != loggedUser.Id)
            {
                _logger.LogWarning($"User {loggedUser.Id} attempted to close tunnel on port {transferMethod.Port} owned by user {tunnel.OwnerUserId}");
                throw new UnauthorizedAccessException($"Access denied: You do not have permission to close this tunnel. It belongs to user ID {tunnel.OwnerUserId}.");
            }

            var taskInfo = _managementLogic.GetSubmittedTaskInfoById(transferMethod.SubmittedTaskId, loggedUser, true);
            var cluster = taskInfo.Specification.ClusterNodeType.Cluster;
        
            await SchedulerFactory.GetInstance(cluster.SchedulerType)
                .CreateScheduler(cluster, taskInfo.Project, _sshCertificateAuthorityService, adaptorUserId: loggedUser.Id, _expirioService, _expirioToken, _logger)
                .RemoveTunnelAsync(taskInfo, _httpContextKeys.Context.SshCaToken, _expirioToken);

            tunnels.Remove(tunnel);
        
            if (!tunnels.Any())
            {
                _activeTunnels.TryRemove(transferMethod.SubmittedTaskId, out _);
            }
        
            _logger.LogInformation($"Tunnel on port {transferMethod.Port} for task {transferMethod.SubmittedTaskId} successfully closed by owner {loggedUser.Id}.");
        }
    }

    public async Task<JobNodeHttpResponse> HttpGetToJobNodeAsync(string httpRequest, IEnumerable<HTTPHeader> headers, long submittedTaskInfoId, string nodeIPAddress, int nodePort, AdaptorUser loggedUser)
    {
        EnsureRelativeHttpRequest(httpRequest);
        int localPort = GetUserSpecificLocalPort(submittedTaskInfoId, nodeIPAddress, nodePort, loggedUser.Id);

        var options = new RestClientOptions($"http://localhost:{localPort}") {
            Encoding = Encoding.UTF8,
            Timeout = TimeSpan.FromSeconds(BusinessLogicConfiguration.HTTPRequestConnectionTimeoutInSeconds)
        };
        using var client = new RestClient(options);
        var request = new RestRequest(httpRequest);
        foreach (var h in headers) request.AddHeader(h.Name, h.Value);

        var response = await client.ExecuteAsync(request);
        if ((int)response.StatusCode == 0)
        {
            var errorMsg = !string.IsNullOrWhiteSpace(response.ErrorMessage)
                ? response.ErrorMessage
                : (!string.IsNullOrWhiteSpace(response.ErrorException?.Message)
                    ? response.ErrorException.Message
                    : "Unable to connect to local forwarded port");
            throw new UnableToCreateConnectionException("ResponseNotOk", errorMsg);
        }

        return new JobNodeHttpResponse((int)response.StatusCode, response.Content, response.ContentType);
    }

    public async Task<JobNodeHttpResponse> HttpPostToJobNodeAsync(string httpRequest, IEnumerable<HTTPHeader> headers, string httpPayload, long submittedTaskInfoId, string nodeIPAddress, int nodePort, AdaptorUser loggedUser)
    {
        EnsureRelativeHttpRequest(httpRequest);
        int localPort = GetUserSpecificLocalPort(submittedTaskInfoId, nodeIPAddress, nodePort, loggedUser.Id);

        var options = new RestClientOptions($"http://localhost:{localPort}") {
            Encoding = Encoding.UTF8,
            Timeout = TimeSpan.FromSeconds(BusinessLogicConfiguration.HTTPRequestConnectionTimeoutInSeconds)
        };
        using var client = new RestClient(options);
        var request = new RestRequest(httpRequest, Method.Post);
        foreach (var h in headers) request.AddHeader(h.Name, h.Value);
        
        if (headers.Any(h => h.Name.ToLower() == "content-type" && h.Value.ToLower().Contains("json")))
            request.AddStringBody(httpPayload, DataFormat.Json);
        else
            request.AddBody(Encoding.UTF8.GetBytes(httpPayload));

        var response = await client.ExecuteAsync(request);
        if ((int)response.StatusCode == 0)
        {
            var errorMsg = !string.IsNullOrWhiteSpace(response.ErrorMessage)
                ? response.ErrorMessage
                : (!string.IsNullOrWhiteSpace(response.ErrorException?.Message)
                    ? response.ErrorException.Message
                    : "Unable to connect to local forwarded port");
            throw new UnableToCreateConnectionException("ResponseNotOk", errorMsg);
        }

        return new JobNodeHttpResponse((int)response.StatusCode, response.Content, response.ContentType);
    }

    public async Task HttpPostToJobNodeStreamAsync(string httpRequest, IEnumerable<HTTPHeader> headers, string httpPayload, long submittedTaskInfoId, string nodeIPAddress, int nodePort, AdaptorUser loggedUser, Stream responseStream, CancellationToken cancellationToken)
    {
        EnsureRelativeHttpRequest(httpRequest);
        int localPort = GetUserSpecificLocalPort(submittedTaskInfoId, nodeIPAddress, nodePort, loggedUser.Id);

        var baseUri = new Uri($"http://localhost:{localPort}/");
        var targetUri = new Uri(baseUri, (httpRequest ?? string.Empty).TrimStart('/'));
        if (targetUri.Host != baseUri.Host || targetUri.Port != baseUri.Port)
            throw new InputValidationException("NotRelativeHttpRequest", httpRequest);
        var requestMessage = new HttpRequestMessage(HttpMethod.Post, targetUri);
        
        string contentType = null;
        foreach (var h in headers) {
            if (h.Name.Equals("content-type", StringComparison.OrdinalIgnoreCase))
                contentType = h.Value;
            else
                requestMessage.Headers.TryAddWithoutValidation(h.Name, h.Value);
        }
        requestMessage.Content = CreateJobNodeRequestContent(httpPayload, contentType);

        using var response = await _nodeStreamHttpClient.SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[8192];
        int bytesRead;
        while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
        {
            await responseStream.WriteAsync(buffer, 0, bytesRead, cancellationToken);
            await responseStream.FlushAsync(cancellationToken);
        }
    }

    /// <summary>
    ///     Builds the body of a request forwarded to a job node. The payload is sent as UTF-8 bytes
    ///     with the caller's media type; an unparsable media type falls back to application/json.
    /// </summary>
    private static HttpContent CreateJobNodeRequestContent(string httpPayload, string contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType) || !MediaTypeHeaderValue.TryParse(contentType, out var mediaType))
            mediaType = new MediaTypeHeaderValue("application/json");
        mediaType.CharSet = Encoding.UTF8.WebName;

        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(httpPayload ?? string.Empty));
        content.Headers.ContentType = mediaType;
        return content;
    }

    public IEnumerable<long> GetTaskIdsWithOpenTunnels() => _activeTunnels.Keys;

    /// <summary>
    ///     Refuses a tunnel target that is not one of the nodes allocated to the task. The target may be given
    ///     as the node's IP address (as returned by AllocatedNodesIPs), its node name or its FQDN.
    ///     When the scheduler cannot report allocated nodes (e.g. HyperQueue, QScheduler) the target cannot be
    ///     verified; the tunnel is then refused unless BusinessLogicSettings:AllowUnverifiedTunnelTargets is set.
    /// </summary>
    private async Task EnsureNodeAllocatedToTaskAsync(IRexScheduler scheduler, Cluster cluster, SubmittedTaskInfo taskInfo, string nodeIPAddress)
    {
        var target = nodeIPAddress?.Trim() ?? string.Empty;
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var node in taskInfo.TaskAllocationNodes ?? Enumerable.Empty<SubmittedTaskAllocationNodeInfo>())
        {
            if (string.IsNullOrWhiteSpace(node.AllocationNodeId)) continue;
            known.Add(node.AllocationNodeId.Trim());
            var domain = cluster.DomainName ?? cluster.MasterNodeName;
            if (!string.IsNullOrWhiteSpace(domain)) known.Add($"{node.AllocationNodeId.Trim()}.{domain}");
        }

        if (known.Contains(target)) return;

        try
        {
            var allocatedNodes = await scheduler.GetAllocatedNodesAsync(taskInfo, _httpContextKeys.Context.SshCaToken, _expirioToken);
            foreach (var node in allocatedNodes ?? Enumerable.Empty<string>())
                if (!string.IsNullOrWhiteSpace(node)) known.Add(node.Trim());
        }
        catch (Exception ex) when (ex is NotImplementedException or NotSupportedException)
        {
            // Scheduler has no way to report allocated nodes
        }

        if (known.Count == 0)
        {
            _logger.LogWarning($"Nodes allocated to task {taskInfo.Id} are not known for scheduler {cluster.SchedulerType}; tunnel target \"{LogSanitizer.Sanitize(target)}\" could not be verified.");
            if (BusinessLogicConfiguration.AllowUnverifiedTunnelTargets) return;
            throw new UnableToCreateConnectionException("NodeNotAllocatedToTask", nodeIPAddress, taskInfo.Id);
        }

        if (known.Contains(target)) return;

        _logger.LogWarning($"Tunnel request for task {taskInfo.Id} to a node that is not allocated to the task was refused.");
        throw new UnableToCreateConnectionException("NodeNotAllocatedToTask", nodeIPAddress, taskInfo.Id);
    }

    /// <summary>
    ///     The request must be a relative path on the tunnelled node; an absolute URL would make HEAppE
    ///     send the request to an arbitrary host.
    /// </summary>
    private static void EnsureRelativeHttpRequest(string httpRequest)
    {
        var value = httpRequest?.Trim() ?? string.Empty;
        if (value.StartsWith("//", StringComparison.Ordinal) || value.StartsWith("\\\\", StringComparison.Ordinal) ||
            value.Contains("://", StringComparison.Ordinal) || value.Any(char.IsControl) ||
            (Uri.TryCreate(value, UriKind.Absolute, out var uri) && !uri.IsFile))
            throw new InputValidationException("NotRelativeHttpRequest", httpRequest);
    }

    public async Task CloseAllTunnelsForTask(SubmittedTaskInfo taskInfo)
    {
        using (await _taskLocks.LockAsync(taskInfo.Id))
        {
            var submitterId = taskInfo.Specification.JobSpecification.Submitter?.Id ?? 0;
            var scheduler = SchedulerFactory.GetInstance(taskInfo.Specification.JobSpecification.Cluster.SchedulerType)
                .CreateScheduler(taskInfo.Specification.JobSpecification.Cluster, taskInfo.Project, _sshCertificateAuthorityService, adaptorUserId: submitterId, _expirioService, _expirioToken, _logger);
            await scheduler.RemoveTunnelAsync(taskInfo, _httpContextKeys.Context.SshCaToken, _expirioToken);
            _activeTunnels.TryRemove(taskInfo.Id, out _);
        }
    }

#pragma warning disable IDE1006
    private string _expirioToken
    {
        get => _httpContextKeys.Context.ExpirioToken;
    }
#pragma warning restore IDE1006
}