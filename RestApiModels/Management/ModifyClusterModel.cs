using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.Serialization;
using HEAppE.ExtModels.Management.Models;
using HEAppE.RestApiModels.AbstractModels;

namespace HEAppE.RestApiModels.Management;

/// <summary>
/// Modify cluster model
/// </summary>
[DataContract(Name = "ModifyClusterModel")]
[Description("Modify cluster model")]
public class ModifyClusterModel : SessionCodeModel
{
    /// <summary>
    /// Id
    /// </summary>
    [DataMember(Name = "Id", IsRequired = true)]
    [Description("Id")]
    public long Id { get; set; }

    /// <summary>
    /// Name
    /// </summary>
    [DataMember(Name = "Name", IsRequired = true)]
    [StringLength(250)]
    [Description("Name")]
    public string Name { get; set; }

    /// <summary>
    /// Description
    /// </summary>
    [DataMember(Name = "Description", IsRequired = false)]
    [StringLength(200)]
    [Description("Description")]
    public string Description { get; set; }

    /// <summary>
    /// Master node name
    /// </summary>
    [DataMember(Name = "MasterNodeName", IsRequired = true)]
    [StringLength(250)]
    [Description("Master node name")]
    public string MasterNodeName { get; set; }

    /// <summary>
    /// Scheduler type
    /// </summary>
    [DataMember(Name = "SchedulerType", IsRequired = true)]
    [Description("Scheduler type")]
    public SchedulerTypeExt SchedulerType { get; set; }

    /// <summary>
    /// Connection protocol
    /// </summary>
    [DataMember(Name = "ConnectionProtocol", IsRequired = true)]
    [Description("Connection protocol")]
    public ClusterConnectionProtocolExt ConnectionProtocol { get; set; }

    /// <summary>
    /// Time zone
    /// </summary>
    [DataMember(Name = "TimeZone", IsRequired = true)]
    [StringLength(10)]
    [Description("Time zone")]
    public string TimeZone { get; set; }

    /// <summary>
    /// Port
    /// </summary>
    [DataMember(Name = "Port", IsRequired = false)]
    [Description("Port")]
    public int? Port { get; set; }

    /// <summary>
    /// Update job state by service account
    /// </summary>
    [DataMember(Name = "UpdateJobStateByServiceAccount", IsRequired = true)]
    [Description("Update job state by service account")]
    public bool UpdateJobStateByServiceAccount { get; set; }

    /// <summary>
    /// Domain name
    /// </summary>
    [DataMember(Name = "DomainName", IsRequired = true)]
    [StringLength(250)]
    [Description("Domain name")]
    public string DomainName { get; set; }

    /// <summary>
    /// Proxy connection id
    /// </summary>
    [DataMember(Name = "ProxyConnectionId", IsRequired = true)]
    [Description("Proxy connection id")]
    public long? ProxyConnectionId { get; set; }

    /// <summary>
    /// Custom configuration
    /// </summary>
    [DataMember(Name = "CustomConfiguration", IsRequired = false)]
    [Description("Custom configuration")]
    public System.Collections.Generic.Dictionary<string, string?>? CustomConfiguration { get; set; }

    /// <summary>
    /// Custom configuration vault toggles
    /// </summary>
    [DataMember(Name = "CustomConfigurationVaultToggles", IsRequired = false)]
    [Description("Custom configuration vault toggles")]
    public System.Collections.Generic.Dictionary<string, bool>? CustomConfigurationVaultToggles { get; set; }
}