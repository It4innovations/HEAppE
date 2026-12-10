using System.Collections.Generic;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.FileTransfer;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using HEAppE.DomainObjects.OpenStack;
using HEAppE.DomainObjects.UserAndLimitationManagement;

namespace HEAppE.DataAccessTier;

public class MiddlewareContextSettings
{
    private static string _connectionString;
    public static string ConnectionString
    {
        get => _connectionString;
        set => _connectionString = NormalizeConnectionString(value);
    }

    public static string NormalizeConnectionString(string connectionString, int defaultMaxPoolSize = 250, int defaultConnectTimeout = 30)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return connectionString;
        try
        {
            var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
            if (!builder.ContainsKey("Max Pool Size") || builder.MaxPoolSize <= 100)
            {
                builder.MaxPoolSize = defaultMaxPoolSize;
            }
            if (!builder.ContainsKey("Connect Timeout") || builder.ConnectTimeout < defaultConnectTimeout)
            {
                builder.ConnectTimeout = defaultConnectTimeout;
            }
            if (!builder.MultipleActiveResultSets)
            {
                builder.MultipleActiveResultSets = true;
            }
            // Default to trusting the server certificate (self-signed SQL Server in Docker) only when the
            // connection string does not say otherwise; an explicit "TrustServerCertificate=False" is kept.
            if (!System.Text.RegularExpressions.Regex.IsMatch(connectionString, @"Trust\s*Server\s*Certificate\s*=", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                builder.TrustServerCertificate = true;
            }
            return builder.ConnectionString;
        }
        catch
        {
            return connectionString;
        }
    }

    public static List<AdaptorUser> AdaptorUsers { get; set; } = new();

    public static List<AdaptorUserRole> AdaptorUserRoles { get; set; } = new();

    public static List<AdaptorUserGroup> AdaptorUserGroups { get; set; } = new();

    public static List<AdaptorUserUserGroupRole> AdaptorUserUserGroupRoles { get; set; } = new();

    public static List<OpenStackInstance> OpenStackInstances { get; set; } = new();

    public static List<OpenStackDomain> OpenStackDomains { get; set; } = new();

    public static List<OpenStackProjectDomain> OpenStackProjectDomains { get; set; } = new();

    public static List<OpenStackProject> OpenStackProjects { get; set; } = new();

    public static List<OpenStackAuthenticationCredential> OpenStackAuthenticationCredentials { get; set; } = new();

    public static List<OpenStackAuthenticationCredentialDomain> OpenStackAuthenticationCredentialDomains { get; set; } =
        new();

    public static List<OpenStackAuthenticationCredentialProject>
        OpenStackAuthenticationCredentialProjects { get; set; } = new();

    public static List<ClusterProxyConnection> ClusterProxyConnections { get; set; } = new();

    public static List<Cluster> Clusters { get; set; } = new();

    public static List<ClusterAuthenticationCredentials> ClusterAuthenticationCredentials { get; set; } = new();

    public static List<ClusterNodeType> ClusterNodeTypes { get; set; } = new();

    public static List<CommandTemplate> CommandTemplates { get; set; } = new();

    public static List<CommandTemplateParameter> CommandTemplateParameters { get; set; } = new();

    public static List<FileTransferMethod> FileTransferMethods { get; set; } = new();

    public static List<Contact> Contacts { get; set; } = new();

    public static List<Project> Projects { get; set; } = new();
    public static List<SubProject> SubProjects { get; set; } = new();
    public static List<Accounting> Accountings { get; set; } = new();
    public static List<AccountingState> AccountingStates { get; set; } = new();
    public static List<ClusterNodeTypeAggregation> ClusterNodeTypeAggregations { get; set; } = new();
    public static List<ClusterNodeTypeAggregationAccounting> ClusterNodeTypeAggregationAccounting { get; set; } = new();
    public static List<ProjectClusterNodeTypeAggregation> ProjectClusterNodeTypeAggregations { get; set; } = new();
    public static List<ProjectContact> ProjectContacts { get; set; } = new();

    public static List<ClusterProject> ClusterProjects { get; set; } = new();

    public static List<ClusterProjectCredential> ClusterProjectCredentials { get; set; } = new();

    public static void Clear()
    {
        AdaptorUsers.Clear();
        AdaptorUserRoles.Clear();
        AdaptorUserGroups.Clear();
        AdaptorUserUserGroupRoles.Clear();
        OpenStackInstances.Clear();
        OpenStackDomains.Clear();
        OpenStackProjectDomains.Clear();
        OpenStackProjects.Clear();
        OpenStackAuthenticationCredentials.Clear();
        OpenStackAuthenticationCredentialDomains.Clear();
        OpenStackAuthenticationCredentialProjects.Clear();
        ClusterProxyConnections.Clear();
        Clusters.Clear();
        ClusterAuthenticationCredentials.Clear();
        ClusterNodeTypes.Clear();
        CommandTemplates.Clear();
        CommandTemplateParameters.Clear();
        FileTransferMethods.Clear();
        Contacts.Clear();
        Projects.Clear();
        SubProjects.Clear();
        Accountings.Clear();
        AccountingStates.Clear();
        ClusterNodeTypeAggregations.Clear();
        ClusterNodeTypeAggregationAccounting.Clear();
        ProjectClusterNodeTypeAggregations.Clear();
        ProjectContacts.Clear();
        ClusterProjects.Clear();
        ClusterProjectCredentials.Clear();
    }
}