#pragma warning disable CS8600, CS8602, CS8603, CS8604, CS8625, CS8632
using System;
using System.Collections.Generic;
using System.Data.SqlTypes;
using System.Dynamic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using HEAppE.DataAccessTier;
using HEAppE.DataAccessTier.Vault.Settings;
using HEAppE.ExtModels.UserAndLimitationManagement.Models;
using HEAppE.HpcConnectionFramework.Configuration;
using HEAppE.RestApi.Configuration;
using Microsoft.Extensions.Logging;

namespace HEAppE.RestApi;

public class HEAppEHealth
{
    public static HealthExt.HealthComponent_.Vault_.VaultInfo_ ConstructExtVaultInfo_(dynamic vaultInfo)
    {
        HealthExt.HealthComponent_.Vault_.VaultInfo_ result = null;
        if (vaultInfo != null)
            try {
                bool? authHealthy = null;
                try
                {
                    authHealthy = (bool?)vaultInfo.auth_healthy;
                }
                catch
                {
                    authHealthy = null;
                }

                result = new()
                {
                    Initialized = vaultInfo.initialized,
                    Sealed = vaultInfo.@sealed,
                    StandBy = vaultInfo.standby,
                    PerformanceStandby = vaultInfo.performance_standby,
                    AuthHealthy = authHealthy
                };
            } catch {
                result = null;
            }
        return result;
    }

    public static HealthExt ConstructHealthExt(bool isHealthy, bool databaseIsHealthy, bool vaultIsHealthy, DateTime timestamp, HealthExt.HealthComponent_.Vault_.VaultInfo_ vaultInfo)
    {
        return new HealthExt
        {
            IsHealthy = isHealthy,
            Timestamp = timestamp,
            Version = DeploymentInformationsConfiguration.Version,
            InstanceIdentifier = HPCConnectionFrameworkConfiguration.ScriptsSettings.InstanceIdentifier,
            Component = new HealthExt.HealthComponent_ {
                Database = new HealthExt.HealthComponent_.Database_ {
                    IsHealthy = databaseIsHealthy
                },
                Vault = new HealthExt.HealthComponent_.Vault_ {
                    IsHealthy = vaultIsHealthy,
                    Info = vaultInfo
                }
            }
        };
    }

    public static DateTime GetCurrentTimestamp()
    {
        return DateTime.SpecifyKind(new SqlDateTime(DateTime.UtcNow).Value, DateTimeKind.Utc);
    }

    public static async Task<HealthExt> GetHealth(ILogger logger)
    {
        bool isHealthy = false, databaseIsHealthy = false, vaultIsHealthy = false;
        dynamic vaultInfo = null;
        int? timeoutMs = 5000;
        using var cts = new CancellationTokenSource(timeoutMs.Value);
        var cancellationToken = cts.Token;
        var taskDatabaseCanConnect = SqlServerHealthCheck.DatabaseCanConnectAsync(logger, MiddlewareContextSettings.ConnectionString, cancellationToken);
        // Without Vault there is nothing to check, so only the database decides.
        var taskGetVaultHealth = VaultConnectorSettings.Enabled
            ? VaultHealthCheck.GetVaultHealth(logger, VaultConnectorSettings.VaultBaseAddress, timeoutMs.Value)
            : Task.FromResult<object>(null);
        await Task.WhenAll(taskDatabaseCanConnect, taskGetVaultHealth);

        if (taskDatabaseCanConnect.IsCompletedSuccessfully && taskDatabaseCanConnect.Result)
            databaseIsHealthy = true;

        if (!VaultConnectorSettings.Enabled)
        {
            vaultIsHealthy = true;
        }
        else if (taskGetVaultHealth.IsCompletedSuccessfully)
        {
            vaultInfo = taskGetVaultHealth.Result;
            bool authHealthy = true;
            try
            {
                if (vaultInfo != null && vaultInfo.auth_healthy != null)
                    authHealthy = (bool)vaultInfo.auth_healthy;
            }
            catch
            {
                authHealthy = true;
            }

            if (vaultInfo != null && vaultInfo.initialized == true && vaultInfo.@sealed == false && vaultInfo.standby == false && vaultInfo.performance_standby == false && authHealthy)
                vaultIsHealthy = true;
        }

        if (databaseIsHealthy && vaultIsHealthy)
            isHealthy = true;

        return ConstructHealthExt(
            isHealthy,
            databaseIsHealthy,
            vaultIsHealthy,
            GetCurrentTimestamp(),
            ConstructExtVaultInfo_(vaultInfo)
        );
    }

    public static HealthExt DoProcessHealthReport(HealthReport healthReport)
    {
        var sqlEntry = healthReport.Entries["sql"];
        var sqlCanConnect = sqlEntry.Data.ContainsKey("canConnect") ? (bool)sqlEntry.Data["canConnect"] : false;
        bool databaseIsHealthy = sqlEntry.Status == HealthStatus.Healthy;

        var vaultEntry = healthReport.Entries["vault"];

        var vaultInfo = vaultEntry.Data.ContainsKey("vaultInfo") ? (HealthExt.HealthComponent_.Vault_.VaultInfo_)vaultEntry.Data["vaultInfo"] : null;
        bool vaultIsHealthy = vaultEntry.Status == HealthStatus.Healthy;

        bool isHealthy = databaseIsHealthy && vaultIsHealthy;

        DateTime timestamp = DateTime.MinValue;
        if (sqlEntry.Data.ContainsKey("timestamp"))
            if ((DateTime)sqlEntry.Data["timestamp"] > timestamp)
                timestamp = (DateTime)sqlEntry.Data["timestamp"];

        if (vaultEntry.Data.ContainsKey("timestamp"))
            if ((DateTime)vaultEntry.Data["timestamp"] > timestamp)
                timestamp = (DateTime)vaultEntry.Data["timestamp"];

        if (timestamp == DateTime.MinValue)
            timestamp = GetCurrentTimestamp();

        var healthExt = ConstructHealthExt(isHealthy, databaseIsHealthy, vaultIsHealthy,
            timestamp,
            vaultInfo
        );
        return healthExt;
    }

    public static Task ResponseWriter(HttpContext context, HealthReport healthReport)
    {
        context.Response.ContentType = "application/json";

        HealthExt healthExt = DoProcessHealthReport(healthReport);
        var result = JsonConvert.SerializeObject(healthExt);

        return context.Response.WriteAsync(result);
    }
}

public class SqlServerHealthCheck(IMemoryCache cacheProvider, ILoggerFactory loggerFactory) : IHealthCheck
{
    IMemoryCache _cacheProvider = cacheProvider;
    const string _cacheKey = "HealthCheck/SQL";
    readonly ILogger _logger = loggerFactory.CreateLogger("HEAppE.RestApi.SqlServerHealthCheck");

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        HealthCheckResult result;
        IReadOnlyDictionary<string, object>? cacheEntry = null;
        try {
            if (_cacheProvider == null || !_cacheProvider.TryGetValue(_cacheKey, out cacheEntry))
            {
                using var cts = new CancellationTokenSource(5000);
                cacheEntry = new Dictionary<string, object> {
                    {"canConnect", await DatabaseCanConnectAsync(_logger, MiddlewareContextSettings.ConnectionString, cts.Token) },
                    {"timestamp", HEAppEHealth.GetCurrentTimestamp() }
                };
                _cacheProvider?.Set(_cacheKey, cacheEntry, TimeSpan.FromMilliseconds(HealthCheckSettings.HealthChecksCacheExpirationMs));
            }
            result = (bool)cacheEntry["canConnect"] ? HealthCheckResult.Healthy(null, cacheEntry) : HealthCheckResult.Unhealthy("Cannot connect to the database.", null, cacheEntry);
        } catch (Exception e) {
            result = HealthCheckResult.Unhealthy(null, e, cacheEntry);
        }
        return result;
    }

    public static async Task<bool> DatabaseCanConnectAsync(ILogger logger, string connectionString, CancellationToken cancellationToken)
    {
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString)
            {
                ConnectTimeout = 5,
                CommandTimeout = 5
            };

            using (var connection = new SqlConnection(builder.ConnectionString))
            using (var command = new SqlCommand("SELECT 1", connection))
            {
                await connection.OpenAsync(cancellationToken);
                try
                {
                    _ = await command.ExecuteScalarAsync(cancellationToken);
                }
                finally
                {
                    connection.Close();
                }
            }
        }
        catch (Exception e)
        {
            logger.LogError(e, $"Database connection health check failed.");
            return false;
        }
        return true;
    }
}

public class VaultHealthCheck(IMemoryCache cacheProvider, ILoggerFactory loggerFactory) : IHealthCheck
{
    IMemoryCache _cacheProvider = cacheProvider;
    const string _cacheKey = "HealthCheck/Vault";
    readonly ILogger _logger = loggerFactory.CreateLogger("HEAppE.RestApi.VaultHealthCheck");

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        HealthCheckResult result;
        IReadOnlyDictionary<string, object>? _cacheEntry = null;
        if (!VaultConnectorSettings.Enabled)
            return HealthCheckResult.Healthy("Vault is disabled.", new Dictionary<string, object>
            {
                { "timestamp", HEAppEHealth.GetCurrentTimestamp() }
            });

        try {
            dynamic vaultInfo;

            if (_cacheProvider == null || !_cacheProvider.TryGetValue(_cacheKey, out _cacheEntry))
            {
                vaultInfo = await GetVaultHealth(_logger, VaultConnectorSettings.VaultBaseAddress, 1000);
                if (vaultInfo != null)
                    vaultInfo = HEAppEHealth.ConstructExtVaultInfo_(vaultInfo);
                _cacheEntry = new Dictionary<string, object>() {
                    { "vaultInfo",  vaultInfo},
                    { "timestamp", HEAppEHealth.GetCurrentTimestamp() }
                };
                _cacheProvider?.Set(_cacheKey, _cacheEntry, TimeSpan.FromMilliseconds(HealthCheckSettings.HealthChecksCacheExpirationMs));
            } else {
                vaultInfo = _cacheEntry["vaultInfo"];
            }

            if (vaultInfo != null && vaultInfo.Initialized == true && vaultInfo.@Sealed == false && vaultInfo.StandBy == false && vaultInfo.PerformanceStandby == false && (vaultInfo.AuthHealthy == null || vaultInfo.AuthHealthy == true))
                result = HealthCheckResult.Healthy(null, _cacheEntry);
            else
                result = HealthCheckResult.Unhealthy(DescribeUnhealthyVault(vaultInfo), null, _cacheEntry);

        } catch (Exception e) {
            result = HealthCheckResult.Unhealthy(null, e, _cacheEntry);
        }
        return result;
    }

    /// <summary>
    ///     Human readable reason of an unhealthy Vault state, so the health check log entry says why it failed.
    /// </summary>
    private static string DescribeUnhealthyVault(HealthExt.HealthComponent_.Vault_.VaultInfo_ vaultInfo)
    {
        if (vaultInfo == null)
            return "Vault health endpoint is unreachable or returned an unparsable response.";

        var reasons = new List<string>();
        if (vaultInfo.Initialized != true) reasons.Add("not initialized");
        if (vaultInfo.Sealed != false) reasons.Add("sealed");
        if (vaultInfo.StandBy != false) reasons.Add("standby");
        if (vaultInfo.PerformanceStandby != false) reasons.Add("performance standby");
        if (vaultInfo.AuthHealthy == false) reasons.Add("token lookup failed (auth unhealthy)");
        return reasons.Count > 0 ? $"Vault is {string.Join(", ", reasons)}." : "Vault reported an unhealthy state.";
    }

    private static readonly HttpClient _healthHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectTimeout = TimeSpan.FromSeconds(3)
    });

    public static async Task<object> GetVaultHealth(ILogger logger, string vaultBaseAddress, int timeoutMs)
    {
        try
        {
            var baseUri = new Uri(vaultBaseAddress.TrimEnd('/') + "/");
            var uri = new Uri(baseUri, "v1/sys/health/");
            using var cts = new CancellationTokenSource(timeoutMs);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _healthHttpClient.SendAsync(request, cts.Token);
            var result = await response.Content.ReadAsStringAsync(cts.Token);
            var responseObj = JsonConvert.DeserializeObject<ExpandoObject>(result, new ExpandoObjectConverter());
            logger.LogDebug("Obtained health information");

            if (responseObj != null)
            {
                var dict = (IDictionary<string, object>)responseObj;
                try
                {
                    var tokenUri = new Uri(baseUri, "v1/auth/token/lookup-self");
                    using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, tokenUri);
                    using var tokenResponse = await _healthHttpClient.SendAsync(tokenRequest, cts.Token);
                    dict["auth_healthy"] = tokenResponse.IsSuccessStatusCode;
                }
                catch
                {
                    dict["auth_healthy"] = false;
                }
            }

            return responseObj;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Vault health check failed.");
        }

        return null;
    }
}
