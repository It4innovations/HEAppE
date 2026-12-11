namespace HEAppE.RestApi.Configuration;

/// <summary>
///     Swagger setting from config
/// </summary>
public sealed class SwaggerConfiguration
{
    #region Instances

    /// <summary>
    ///     Swagger prefix
    /// </summary>
    private static string _prefixDocPath = "swagger";

    #endregion

    #region Properties

    /// <summary>
    ///     API Version
    /// </summary>
    public static string Version => VersionInfo.Version;

    /// <summary>
    ///     API Title
    /// </summary>
    private static string _title = "HEAppE Web API";
    public static string Title
    {
        get => _title;
        set => _title = string.IsNullOrEmpty(value) ? "HEAppE Web API" : value;
    }

    /// <summary>
    ///     Serve the Swagger UI and the OpenAPI documents. Defaults to true; set to false to hide them.
    /// </summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>
    ///     Detailed Job Reporting API Title
    /// </summary>
    public static string DetailedJobReportingTitle { get; set; } = "Detailed Job Reporting";

    /// <summary>
    ///     Dictionary API Title
    /// </summary>
    public static string DictionaryTitle { get; set; } = "Enum Dictionary";

    /// <summary>
    ///     API Description
    /// </summary>
    public static string Description { get; set; }

    /// <summary>
    ///     Host adress with schema
    /// </summary>
    public static string Host => DeploymentInformationsConfiguration.Host;

    /// <summary>
    ///     Host postfix addres
    /// </summary>
    public static string HostPostfix => DeploymentInformationsConfiguration.HostPostfix;

    /// <summary>
    ///     Swagger prefix
    /// </summary>
    public static string PrefixDocPath
    {
        get => string.IsNullOrEmpty(_prefixDocPath) ? "swagger" : _prefixDocPath;
        set => _prefixDocPath = Utils.RemoveCharacterFromBeginAndEnd(value, '/');
    }

    /// <summary>
    ///     API Term of usage
    /// </summary>
    public static string TermOfUsageUrl { get; set; }

    /// <summary>
    ///     API Contact name
    /// </summary>
    public static string ContactName { get; set; }

    /// <summary>
    ///     API Contact email
    /// </summary>
    public static string ContactEmail { get; set; }

    /// <summary>
    ///     API Contact Url
    /// </summary>
    public static string ContactUrl { get; set; }

    /// <summary>
    ///     API License
    /// </summary>
    public static string License { get; set; }

    /// <summary>
    ///     API License Url
    /// </summary>
    public static string LicenseUrl { get; set; }

    #endregion
}