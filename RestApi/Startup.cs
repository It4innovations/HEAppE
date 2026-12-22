using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using Microsoft.Extensions.Http;
using Polly;
using Polly.Extensions.Http;
using AspNetCoreRateLimit;
using HEAppE.Authentication;
using HEAppE.BackgroundThread;
using HEAppE.BackgroundThread.Configuration;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.Configuration;
using HEAppE.BusinessLogicTier.Factory;
using HEAppE.BusinessLogicTier.Logic.UserAndLimitationManagement;
using HEAppE.CertificateGenerator.Configuration;
using HEAppE.DataAccessTier;
using HEAppE.DataAccessTier.Configuration;
using HEAppE.DataAccessTier.Vault.Settings;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Authentication;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.ExtModels.UserAndLimitationManagement.Models;
using HEAppE.FileTransferFramework;
using HEAppE.HpcConnectionFramework.Configuration;
using HEAppE.OpenStackAPI.Configuration;
using HEAppE.RestApi.Authentication;
using HEAppE.RestApi.Configuration;
using HEAppE.RestApi.Events;
using HEAppE.RestApi.Logging;
using HEAppE.ServiceTier.UserAndLimitationManagement;
using IdentityModel.AspNetCore.OAuth2Introspection;
using IdentityModel.Client;
using log4net;
using MicroKnights.Log4NetHelper;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Models;
using SshCaAPI;
using SshCaAPI.Configuration;
using JwtTokenIntrospectionConfiguration = HEAppE.ExternalAuthentication.Configuration.JwtTokenIntrospectionConfiguration;
using HEAppE.Services.Expirio;
using HEAppE.Services.Expirio.Configuration;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.Services.AuthMiddleware;
using HEAppE.Services.UserOrg;
using HEAppE.Services.FirecRest;
using HEAppE.Services.TokenExchange;
using HEAppE.Services.TokenExchange.Strategies;
using HEAppE.RestUtils;
using Microsoft.Extensions.Caching.Memory;

namespace HEAppE.RestApi;

public class Startup
{
    private readonly string _allowSpecificOrigins = "HEAppEDefaultOrigins";

    public Startup(IConfiguration configuration)
    {
        Configuration = configuration;
    }

    public IConfiguration Configuration { get; }

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddBackgroundServices(Configuration);
        services.AddMemoryCache();

        services.Configure<IpRateLimitOptions>(Configuration.GetSection("IpRateLimiting"));
        services.Configure<IpRateLimitPolicies>(Configuration.GetSection("IpRateLimitPolicies"));

        Configuration.Bind("BusinessLogicSettings", new BusinessLogicConfiguration());
        Configuration.Bind("RoleAssignments", new RoleAssignmentConfiguration());
        Configuration.Bind("CertificateGeneratorSettings", new CertificateGeneratorConfiguration());
        MiddlewareContextSettings.Clear();
        Configuration.Bind("MiddlewareContextSettings", new MiddlewareContextSettings());
        MiddlewareContextSettings.ConnectionString = Configuration.GetConnectionString("MiddlewareContext");
        DatabaseMigrationSettings.AutoMigrateDatabase = Configuration.GetValue<bool>("DatabaseMigrationSettings:AutoMigrateDatabase");
        Configuration.GetSection("HPCConnectionFrameworkSettings:TunnelSettings").Bind(HPCConnectionFrameworkConfiguration.TunnelSettings);
        Configuration.GetSection("HPCConnectionFrameworkSettings:ClustersConnectionPoolSettings").Bind(HPCConnectionFrameworkConfiguration.ClustersConnectionPoolSettings);
        Configuration.GetSection("HPCConnectionFrameworkSettings:SshClientSettings").Bind(HPCConnectionFrameworkConfiguration.SshClientSettings);
        Configuration.GetSection("HPCConnectionFrameworkSettings:ScriptsSettings").Bind(HPCConnectionFrameworkConfiguration.ScriptsSettings);
        Configuration.Bind("HPCConnectionFrameworkSettings", new HPCConnectionFrameworkConfiguration());
        ClusterRuntimeConfiguration.GlobalConfiguration = Configuration; // enables per-cluster appsettings override at runtime
        Configuration.Bind("ApplicationAPISettings", new ApplicationAPIConfiguration());
        Configuration.Bind("ExternalAuthenticationSettings", new ExternalAuthConfiguration());
        var userRoleSourceSection = Configuration.GetSection("ExternalAuthenticationSettings:UserRoleSource");
        if (userRoleSourceSection.Exists())
        {
            if (Enum.TryParse<UserRoleSourceType>(userRoleSourceSection["Provider"], true, out var providerType))
            {
                UserRoleSourceConfiguration.Provider = providerType;
            }
            UserRoleSourceConfiguration.OnBehalfOfClaim = userRoleSourceSection["OnBehalfOfClaim"] ?? string.Empty;
            userRoleSourceSection.GetSection("OpenIdClaims").Bind(UserRoleSourceConfiguration.OpenIdClaims);
            userRoleSourceSection.GetSection("Database").Bind(UserRoleSourceConfiguration.Database);
        }
        Configuration.Bind("OpenStackSettings", new OpenStackSettings());
        Configuration.Bind("VaultConnectorSettings", new VaultConnectorSettings());
        Configuration.Bind("MigrationSettings", new MigrationSettings());
        Configuration.Bind("SshCaSettings", new SshCaSettings());
        Configuration.Bind("HealthCheckSettings", new HealthCheckSettings());
        Configuration.Bind("ExpirioSettings", new ExpirioSettings());
        Configuration.Bind("JwtTokenIntrospectionConfiguration", new JwtTokenIntrospectionConfiguration());
        // Checked once all the settings it reads are bound
        VaultConnectorSettings.ValidateDeploymentMode(JwtTokenIntrospectionConfiguration.IsEnabled);

        // Unified Token Exchange: bind targets from configuration
        var tokenExchangeTargets = new List<TokenExchangeTargetConfiguration>();
        Configuration.GetSection("TokenExchangeTargets").Bind(tokenExchangeTargets);
        services.AddSingleton<IEnumerable<TokenExchangeTargetConfiguration>>(tokenExchangeTargets);

        services.AddSingleton<IIpPolicyStore, MemoryCacheIpPolicyStore>();
        services.AddSingleton<IRateLimitCounterStore, MemoryCacheRateLimitCounterStore>();
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();
        services.AddSingleton<IProcessingStrategy, AsyncKeyLockProcessingStrategy>();
        services.AddSingleton<ISshCertificateAuthorityService>(sp => new SshCertificateAuthorityService(
            sp.GetRequiredService<IHttpClientFactory>(),
            SshCaSettings.BaseUri,
            SshCaSettings.CAName,
            SshCaSettings.ConnectionTimeoutInSeconds,
            sp.GetService<IMemoryCache>()
        ));
        
        services.AddSingleton<SqlServerHealthCheck>();
        services.AddSingleton<VaultHealthCheck>();

        services.ConfigureAll<HttpClientFactoryOptions>(options =>
        {
            options.HttpMessageHandlerBuilderActions.Add(builder =>
            {
                builder.AdditionalHandlers.Add(new PolicyHttpMessageHandler(HEAppE.RestUtils.ResiliencePolicies.TransientRetryPolicy));
            });
        });

        services.AddControllers(options =>
        {
            options.Filters.Add<LogRequestModelFilter>();
            options.Filters.Add(new AuthorizeFilter());
        }).AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.PropertyNamingPolicy = null;
            options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
        });

        var telemetrySettings = new HEAppE.Services.Monitoring.ExternalServiceTelemetrySettings();
        Configuration.GetSection("ExternalServiceTelemetrySettings").Bind(telemetrySettings);
        services.AddSingleton(telemetrySettings);
        services.AddSingleton<HEAppE.Services.Monitoring.IExternalServiceTelemetryService, HEAppE.Services.Monitoring.ExternalServiceTelemetryService>();

        services.AddSingleton<IUserOrgService, UserOrgService>();

        services.AddHttpClient("userOrgApi", conf =>
        {
            if (!string.IsNullOrEmpty(LexisAuthenticationConfiguration.BaseAddress))
            {
                conf.BaseAddress = new Uri(LexisAuthenticationConfiguration.BaseAddress);
                conf.Timeout = TimeSpan.FromSeconds(LexisAuthenticationConfiguration.ConnectionTimeoutInSeconds);
            }
        })
        .ConfigureHighThroughputSocketsHandler()
        .AddHttpMessageHandler(() => new HEAppE.Services.Monitoring.ExternalServiceTelemetryDelegatingHandler("userorg", "identity"))
        .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);

        services.AddSingleton<IExpirioService, ExpirioService>();
        services.AddSingleton<IFirecRestTokenService, FirecRestTokenService>();

        services.AddHttpClient("ExpirioClient", conf =>
        {
            // Expirio is optional; without a base URL the client is registered but never used.
            if (!string.IsNullOrWhiteSpace(ExpirioSettings.BaseUrl))
                conf.BaseAddress = new Uri(ExpirioSettings.BaseUrl);
            conf.Timeout = TimeSpan.FromSeconds(ExpirioSettings.TimeoutSeconds);
            conf.DefaultRequestHeaders.Add("Accept", "application/json");
        })
        .ConfigureHighThroughputSocketsHandler()
        .AddHttpMessageHandler(() => new HEAppE.Services.Monitoring.ExternalServiceTelemetryDelegatingHandler("expirio", "accounting"))
        .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);

        services.AddHttpClient("SshCaClient")
            .ConfigureHighThroughputSocketsHandler()
            .AddHttpMessageHandler(() => new HEAppE.Services.Monitoring.ExternalServiceTelemetryDelegatingHandler("ssh ca", "certificateauthority"))
            .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);

        services.AddHttpClient("FirecREST")
            .ConfigureHighThroughputSocketsHandler()
            .AddHttpMessageHandler(() => new HEAppE.Services.Monitoring.ExternalServiceTelemetryDelegatingHandler("firecrest", "cluster"))
            .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);
        
        services.AddScoped<IRequestContext, RequestContext>();
        services.AddScoped<IHttpContextKeys, HttpContextKeys>();
        services.AddSingleton<IHEAppEEventHub, HEAppEEventHub>();

        // Unified Token Exchange: register strategies and service
        services.AddSingleton<Rfc8693ExchangeStrategy>();
        services.AddSingleton<ITokenExchangeStrategy>(sp => sp.GetRequiredService<Rfc8693ExchangeStrategy>());
        services.AddSingleton<ITokenExchangeStrategy, ExpirioExchangeStrategy>();
        services.AddSingleton<ITokenExchangeStrategy, ClientCredentialsExchangeStrategy>();
        services.AddSingleton<ITokenExchangeStrategy, KeycloakBrokerExchangeStrategy>();
        services.AddSingleton<ITokenExchangeStrategy, IntrospectionExchangeStrategy>();
        services.AddScoped<ITokenExchangeService, TokenExchangeService>();

        services.AddHttpClient("TokenExchangeClient")
            .ConfigureHighThroughputSocketsHandler()
            .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.TransientRetryPolicy)
            .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);

        services.AddSmartAuthentication(Configuration);

        services.AddCors(options =>
        {
            options.AddPolicy(_allowSpecificOrigins, builder =>
            {
                if (ApplicationAPIConfiguration.AllowedHosts != null && ApplicationAPIConfiguration.AllowedHosts.Length > 0)
                {
                    builder.WithOrigins(ApplicationAPIConfiguration.AllowedHosts)
                        .AllowAnyHeader()
                        .AllowAnyMethod();
                }
                else
                {
                    builder.AllowAnyOrigin()
                        .AllowAnyHeader()
                        .AllowAnyMethod();
                }
            });
        });
        
        services.AddHttpClient("LexisTokenExchangeClient", conf => 
        {
            conf.Timeout = TimeSpan.FromSeconds(JwtTokenIntrospectionConfiguration.LexisTokenFlowConfiguration.ConnectionTimeoutInSeconds);
        })
        .ConfigureHighThroughputSocketsHandler();
        services.AddSingleton<ILexisTokenService, LexisTokenService>();   

        services.AddSwaggerGen(gen =>
        {
            gen.AddSecurityDefinition("ServiceApiKey", new OpenApiSecurityScheme
            {
                Name = "X-API-Key",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.ApiKey,
                Scheme = "ApiKeyScheme"
            });

            gen.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "ServiceApiKey" }
                    },
                    Array.Empty<string>()
                }
            });
            
            gen.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.ApiKey,
                Scheme = "Bearer",
                BearerFormat = "JWT"
            });

            gen.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
                    },
                    Array.Empty<string>()
                }
            });
            
            gen.ParameterFilter<PascalCaseParameterFilter>();
            gen.SwaggerDoc(SwaggerConfiguration.Version, new OpenApiInfo { Title = SwaggerConfiguration.Title, Version = SwaggerConfiguration.Version });
            gen.SwaggerDoc("DetailedJobReporting", new OpenApiInfo { Title = SwaggerConfiguration.DetailedJobReportingTitle, Version = SwaggerConfiguration.Version });
            gen.SwaggerDoc("Dictionary", new OpenApiInfo { Title = SwaggerConfiguration.DictionaryTitle, Version = SwaggerConfiguration.Version });
            gen.SwaggerDoc("py4heappe", new OpenApiInfo { Title = "py4heappe API", Version = SwaggerConfiguration.Version });
            
            gen.DocInclusionPredicate((documentName, apiDescription) =>
            {
                if (documentName == "DetailedJobReporting") return apiDescription.GroupName == "DetailedJobReporting";
                if (documentName == "Dictionary") return apiDescription.GroupName == "Dictionary";
                if (documentName == SwaggerConfiguration.Version) return string.IsNullOrEmpty(apiDescription.GroupName);
                if (documentName == "py4heappe") return true;
                return false;
            });
                
            var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
            var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
            gen.IncludeXmlComments(xmlPath);
        });

        services.AddRazorPages();
        services.AddLocalization();
        services.Configure<RequestLocalizationOptions>(options =>
        {
            var supportedCultures = new List<CultureInfo> { new("en"), new("cs") };
            options.DefaultRequestCulture = new RequestCulture("en");
            options.SupportedCultures = supportedCultures;
        });

        services.AddHealthChecks()
            .AddCheck<SqlServerHealthCheck>("sql")
            .AddCheck<VaultHealthCheck>("vault");
    }

    public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
    {
        LogicFactory.ServiceProvider = app.ApplicationServices;
        var lifetime = app.ApplicationServices.GetService<IHostApplicationLifetime>();
        lifetime?.ApplicationStopping.Register(() =>
        {
            if (ReferenceEquals(LogicFactory.ServiceProvider, app.ApplicationServices))
            {
                LogicFactory.ServiceProvider = null;
            }
        });
        var logRepository = LogManager.GetRepository(Assembly.GetEntryAssembly());
        GlobalContext.Properties["instanceName"] = DeploymentInformationsConfiguration.Name;
        GlobalContext.Properties["instanceVersion"] = DeploymentInformationsConfiguration.Version;
        GlobalContext.Properties["ip"] = DeploymentInformationsConfiguration.DeployedIPAddress;

        // log4net is already added in Program.Main before InitializeDatabase to capture seeding logs.
        // Calling AddLog4Net again here would register a duplicate provider and cause every log
        // message to appear twice. We only update the log level and DB connection string.
        ConfigureLog4NetLevel();

        var rawLoggingConnString = Configuration.GetConnectionString("Logging");
        var loggingConnString = HEAppE.DataAccessTier.MiddlewareContextSettings.NormalizeConnectionString(rawLoggingConnString, defaultMaxPoolSize: 100);
        AdoNetAppenderHelper.SetConnectionString(loggingConnString);


        ServiceActivator.Configure(app.ApplicationServices);
        if (env.IsDevelopment()) app.UseDeveloperExceptionPage();

        app.UseRequestLocalization();
        app.UseMiddleware<RequestResponseLoggingMiddleware>(false);
        app.UseMiddleware<ExceptionMiddleware>();
        // The client-address header is set by the reverse proxy. Sent by any other peer it comes from
        // the client itself and would let it choose the address that the rate limits are counted for.
        var realIpHeader = Configuration["IpRateLimiting:RealIpHeader"];
        if (!string.IsNullOrWhiteSpace(realIpHeader))
        {
            app.Use((context, next) =>
            {
                if (context.Request.Headers.ContainsKey(realIpHeader) &&
                    !HEAppE.Utils.Security.TrustedProxy.IsTrusted(context.Connection.RemoteIpAddress, ApplicationAPIConfiguration.TrustedProxyNetworks))
                    context.Request.Headers.Remove(realIpHeader);
                return next(context);
            });
        }

        app.UseIpRateLimiting();
        app.UseStatusCodePages();
        app.UseStaticFiles();
        
        // Swagger exposes the whole API surface; it can be switched off for production deployments.
        if (SwaggerConfiguration.Enabled)
        {
            app.UseSwagger(swagger =>
            {
                swagger.PreSerializeFilters.Add((swaggerDoc, httpReq) =>
                {
                    swaggerDoc.Servers = new List<OpenApiServer> { new() { Url = $"{SwaggerConfiguration.Host}/{SwaggerConfiguration.HostPostfix}" } };
                });
                swagger.RouteTemplate = $"/{SwaggerConfiguration.PrefixDocPath}/{{documentname}}/swagger.json";
                swagger.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
            });
        
            app.UseSwaggerUI(swaggerUI =>
            {
                var hostPrefix = string.IsNullOrEmpty(SwaggerConfiguration.HostPostfix) ? string.Empty : "/" + SwaggerConfiguration.HostPostfix;
                swaggerUI.SwaggerEndpoint($"{hostPrefix}/{SwaggerConfiguration.PrefixDocPath}/{SwaggerConfiguration.Version}/swagger.json", SwaggerConfiguration.Title);
                swaggerUI.SwaggerEndpoint($"{hostPrefix}/{SwaggerConfiguration.PrefixDocPath}/DetailedJobReporting/swagger.json", SwaggerConfiguration.DetailedJobReportingTitle);
                swaggerUI.SwaggerEndpoint($"{hostPrefix}/{SwaggerConfiguration.PrefixDocPath}/Dictionary/swagger.json", SwaggerConfiguration.DictionaryTitle);
                swaggerUI.SwaggerEndpoint($"{hostPrefix}/{SwaggerConfiguration.PrefixDocPath}/py4heappe/swagger.json", "py4heappe API");
                swaggerUI.RoutePrefix = SwaggerConfiguration.PrefixDocPath;
                swaggerUI.EnableTryItOutByDefault();
            });
        }

        app.UseWebSockets();
        app.UseRouting();
        app.UseCors(_allowSpecificOrigins);

        app.UseMiddleware<LexisTokenExchangeMiddleware>();
        app.UseAuthentication();
        app.UseMiddleware<LexisAuthMiddleware>();
        app.UseMiddleware<LogUserContextMiddleware>();
        app.UseMiddleware<RequestResponseLoggingMiddleware>(true);
        app.UseAuthorization();

        app.UseEndpoints(endpoints =>
        {
            endpoints.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
            endpoints.MapRazorPages();
        });

        if (SwaggerConfiguration.Enabled)
        {
            var option = new RewriteOptions();
            option.AddRedirect("^$", $"{SwaggerConfiguration.HostPostfix}/swagger/index.html");
            app.UseRewriter(option);
        }
    }

    private void ConfigureLog4NetLevel()
    {
        var logLevel = Configuration["Logging:LogLevel:Default"];
        if (string.IsNullOrEmpty(logLevel)) return;

        var repository = LogManager.GetRepository(Assembly.GetEntryAssembly()) as log4net.Repository.Hierarchy.Hierarchy;
        if (repository == null) return;

        string mappedLevel = logLevel.ToUpper() switch
        {
            "INFORMATION" => "INFO",
            "WARNING" => "WARN",
            "CRITICAL" => "FATAL",
            _ => logLevel.ToUpper()
        };

        log4net.Core.Level level = repository.LevelMap[mappedLevel] ?? log4net.Core.Level.Info;
        repository.Root.Level = level;
        repository.RaiseConfigurationChanged(EventArgs.Empty);
    }
}