using System;
using HEAppE.DomainObjects.ClusterInformation;

namespace HEAppE.ConnectionPool;

public class ConnectionInfo
{
    public object Connection { get; set; }

    public DateTime LastUsed { get; set; }

    public ClusterAuthenticationCredentials AuthCredentials { get; set; }

    /// <summary>
    ///     User the connection belongs to when ephemeral SSH keys are used; null otherwise.
    /// </summary>
    public string UserPartition { get; set; }
}