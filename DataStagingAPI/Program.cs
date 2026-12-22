using System.Globalization;
using System.Net;
using System.Reflection;
using AspNetCoreRateLimit;
using FluentValidation;
using Microsoft.Extensions.Caching.Memory;
using HEAppE.Authentication;
using HEAppE.BackgroundThread;
using HEAppE.BackgroundThread.Configuration;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.BusinessLogicTier.Configuration;
using HEAppE.BusinessLogicTier.Factory;
using HEAppE.CertificateGenerator.Configuration;
using HEAppE.DataAccessTier;
using HEAppE.DataAccessTier.Configuration;
using HEAppE.DataAccessTier.Vault.Settings;
using HEAppE.DataStagingAPI;
using HEAppE.DataStagingAPI.API.AbstractTypes;
using HEAppE.DataStagingAPI.Configuration;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.ExtModels;
using HEAppE.FileTransferFramework;
using HEAppE.HpcConnectionFramework.Configuration;
using HEAppE.OpenStackAPI.Configuration;
using HEAppE.RestApi.Configuration;
using HEAppE.RestApi.Logging;
using HEAppE.RestUtils;
using HEAppE.Services.AuthMiddleware;
using HEAppE.Services.Expirio;
using HEAppE.Services.Expirio.Configuration;
using HEAppE.Services.UserOrg;
using HEAppE.Services.FirecRest;
using HEAppE.Services.TokenExchange;
using HEAppE.Services.TokenExchange.Strategies;
using HEAppE.ServiceTier.FileTransfer;
using log4net;
using MicroKnights.Log4NetHelper;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Polly;
using Polly.Extensions.Http;
using SshCaAPI;
using SshCaAPI.Configuration;

System.Threading.ThreadPool.SetMinThreads(100, 100);

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMemoryCache();
builder.Logging.ClearProviders();

if (Environment.GetEnvironmentVariable("ASPNETCORE_RUNTYPE_ENVIRONMENT") == "Docker")
{
    builder.Logging.AddLog4Net("Logging/log4netDocker.config");
    builder.Configuration.AddJsonFile("/opt/heappe/confs/appsettings.json", false, false);
    builder.Configuration.AddJsonFile("/opt/heappe/confs/appsettings-data.json", false, false);
}
else
{
    builder.Logging.AddLog4Net("Logging/log4net.config");
    if (!HEAppE.Utils.FileSystemUtils.AddConfigurationFiles(
        confsDirs: [
            Directory.GetCurrentDirectory(),
            "/opt/heappe/confs",
            "P:\\source\\localHEAppE\\confs"
        ],
        confFiles: [
            ("appsettings.json", true),
            ("appsettings-data.json", true)
        ],
        addJsonFile: confPath => builder.Configuration.AddJsonFile(confPath, false, false))
    )
        throw new Exception("Configuration files not found!");
}

builder.Configuration.Bind("BusinessLogicSettings", new BusinessLogicConfiguration());
builder.Configuration.Bind("RoleAssignments", new RoleAssignmentConfiguration());
builder.Configuration.Bind("CertificateGeneratorSettings", new CertificateGeneratorConfiguration());
MiddlewareContextSettings.Clear();
builder.Configuration.Bind("MiddlewareContextSettings", new MiddlewareContextSettings());
MiddlewareContextSettings.ConnectionString = builder.Configuration.GetConnectionString("MiddlewareContext");
DatabaseMigrationSettings.AutoMigrateDatabase = builder.Configuration.GetValue<bool>("DatabaseMigrationSettings:AutoMigrateDatabase");
builder.Configuration.GetSection("HPCConnectionFrameworkSettings:TunnelSettings").Bind(HPCConnectionFrameworkConfiguration.TunnelSettings);
builder.Configuration.GetSection("HPCConnectionFrameworkSettings:ClustersConnectionPoolSettings").Bind(HPCConnectionFrameworkConfiguration.ClustersConnectionPoolSettings);
builder.Configuration.GetSection("HPCConnectionFrameworkSettings:SshClientSettings").Bind(HPCConnectionFrameworkConfiguration.SshClientSettings);
builder.Configuration.GetSection("HPCConnectionFrameworkSettings:ScriptsSettings").Bind(HPCConnectionFrameworkConfiguration.ScriptsSettings);
builder.Configuration.Bind("HPCConnectionFrameworkSettings", new HPCConnectionFrameworkConfiguration());
builder.Configuration.Bind("ApplicationAPISettings", new ApplicationAPIConfiguration());
builder.Configuration.Bind("ExternalAuthenticationSettings", new ExternalAuthConfiguration());
var userRoleSourceSection = builder.Configuration.GetSection("ExternalAuthenticationSettings:UserRoleSource");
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
builder.Configuration.Bind("OpenStackSettings", new OpenStackSettings());
builder.Configuration.Bind("VaultConnectorSettings", new VaultConnectorSettings());
builder.Configuration.Bind("SshCaSettings", new SshCaSettings());
VaultConnectorSettings.ValidateDeploymentMode();
builder.Configuration.Bind("HealthCheckSettings", new HealthCheckSettings());
builder.Configuration.Bind("ExpirioSettings", new ExpirioSettings());
builder.Configuration.Bind("JwtTokenIntrospectionConfiguration", new JwtTokenIntrospectionConfiguration());

// Unified Token Exchange: bind targets from configuration
var tokenExchangeTargets = new List<TokenExchangeTargetConfiguration>();
builder.Configuration.GetSection("TokenExchangeTargets").Bind(tokenExchangeTargets);
builder.Services.AddSingleton<IEnumerable<TokenExchangeTargetConfiguration>>(tokenExchangeTargets);

builder.Services.ConfigureAll<HttpClientFactoryOptions>(options =>
{
    options.HttpMessageHandlerBuilderActions.Add(builder =>
    {
        builder.AdditionalHandlers.Add(new PolicyHttpMessageHandler(HEAppE.RestUtils.ResiliencePolicies.TransientRetryPolicy));
    });
});

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 2L * 1024 * 1024 * 1024;
});

builder.WebHost.ConfigureKestrel(serverOptions =>
{
    // The multipart limit above plus room for the multipart framing. The default minimum request
    // data rate of Kestrel stays in force.
    serverOptions.Limits.MaxRequestBodySize = 2L * 1024 * 1024 * 1024 + 16L * 1024 * 1024;
    serverOptions.Limits.MinResponseDataRate = null;
});

builder.Services.Configure<IpRateLimitOptions>(builder.Configuration.GetSection("IpRateLimiting"));
builder.Services.Configure<IpRateLimitPolicies>(builder.Configuration.GetSection("IpRateLimitPolicies"));

builder.Services.AddInMemoryRateLimiting();
builder.Services.AddSingleton<IIpPolicyStore, MemoryCacheIpPolicyStore>();
builder.Services.AddSingleton<IRateLimitCounterStore, MemoryCacheRateLimitCounterStore>();
builder.Services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
builder.Services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();
builder.Services.AddSingleton<IProcessingStrategy, AsyncKeyLockProcessingStrategy>();

builder.Services.AddSingleton<ISshCertificateAuthorityService>(sp => new SshCertificateAuthorityService(
    sp.GetRequiredService<IHttpClientFactory>(),
    SshCaSettings.BaseUri,
    SshCaSettings.CAName,
    SshCaSettings.ConnectionTimeoutInSeconds,
    sp.GetService<IMemoryCache>()
));

builder.Services.AddScoped<IHttpContextKeys, HttpContextKeys>();
builder.Services.AddScoped<IRequestContext, RequestContext>();

// Unified Token Exchange: register strategies and service
builder.Services.AddSingleton<Rfc8693ExchangeStrategy>();
builder.Services.AddSingleton<ITokenExchangeStrategy>(sp => sp.GetRequiredService<Rfc8693ExchangeStrategy>());
builder.Services.AddSingleton<ITokenExchangeStrategy, ExpirioExchangeStrategy>();
builder.Services.AddSingleton<ITokenExchangeStrategy, ClientCredentialsExchangeStrategy>();
builder.Services.AddSingleton<ITokenExchangeStrategy, KeycloakBrokerExchangeStrategy>();
builder.Services.AddSingleton<ITokenExchangeStrategy, IntrospectionExchangeStrategy>();
builder.Services.AddScoped<ITokenExchangeService, TokenExchangeService>();

builder.Services.AddHttpClient("TokenExchangeClient")
    .ConfigureHighThroughputSocketsHandler()
    .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.TransientRetryPolicy)
    .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);

builder.Services.AddSingleton<ILexisTokenService, LexisTokenService>();
builder.Services.AddOptions<ApplicationAPIOptions>().BindConfiguration("ApplicationAPIConfiguration");

var APIAdoptions = new ApplicationAPIOptions();
builder.Configuration.GetSection("ApplicationAPIConfiguration").Bind(APIAdoptions);

builder.Services.AddScoped<IExpirioService, ExpirioService>();
builder.Services.AddScoped<IFirecRestTokenService, FirecRestTokenService>();

builder.Services.AddHttpClient("ExpirioClient", conf =>
{
    // Expirio is optional; without a base URL the client is registered but never used.
    if (!string.IsNullOrWhiteSpace(ExpirioSettings.BaseUrl))
        conf.BaseAddress = new Uri(ExpirioSettings.BaseUrl);
    conf.Timeout = TimeSpan.FromSeconds(ExpirioSettings.TimeoutSeconds);
    conf.DefaultRequestHeaders.Add("Accept", "application/json");
})
.ConfigureHighThroughputSocketsHandler()
.AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);

builder.Services.AddSingleton<IUserOrgService, UserOrgService>();

builder.Services.AddHttpClient("userOrgApi", conf =>
{
    if (!string.IsNullOrEmpty(LexisAuthenticationConfiguration.BaseAddress))
        conf.BaseAddress = new Uri(LexisAuthenticationConfiguration.BaseAddress);
})
.ConfigureHighThroughputSocketsHandler()
.AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);

builder.Services.AddHttpClient("SshCaClient")
    .ConfigureHighThroughputSocketsHandler()
    .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);

builder.Services.AddHttpClient("FirecREST")
    .ConfigureHighThroughputSocketsHandler()
    .AddPolicyHandler(HEAppE.RestUtils.ResiliencePolicies.DefaultCircuitBreakerPolicy);

builder.Services.AddDistributedMemoryCache();
builder.Services.AddHttpClient("LexisTokenExchangeClient")
    .ConfigureHighThroughputSocketsHandler();
builder.Services.AddAuthentication("Bearer");
builder.Services.AddAuthorization();

if (true)
{
    builder.Services.AddSmartAuthentication(builder.Configuration);
}

#pragma warning disable CS8604
var logRepository = LogManager.GetRepository(Assembly.GetEntryAssembly());
#pragma warning restore CS8604
GlobalContext.Properties["instanceName"] = APIAdoptions.DeploymentConfiguration.Name;
GlobalContext.Properties["instanceVersion"] = APIAdoptions.DeploymentConfiguration.Version;
GlobalContext.Properties["ip"] = APIAdoptions.DeploymentConfiguration.DeployedIPAddress;

AdoNetAppenderHelper.SetConnectionString(builder.Configuration.GetConnectionString("Logging"));

builder.Services.AddSwaggerGen(options =>
{
    options.SchemaFilter<PascalCasingPropertiesFilter>();
    options.SwaggerDoc(APIAdoptions.SwaggerConfiguration.Version, new OpenApiInfo
    {
        Version = APIAdoptions.SwaggerConfiguration.Version,
        Title = APIAdoptions.SwaggerConfiguration.Title,
        Description = APIAdoptions.SwaggerConfiguration.Description,
        TermsOfService = new Uri(APIAdoptions.SwaggerConfiguration.TermOfUsageUrl),
        License = new OpenApiLicense
        {
            Name = APIAdoptions.SwaggerConfiguration.License,
            Url = new Uri(APIAdoptions.SwaggerConfiguration.LicenseUrl)
        },
        Contact = new OpenApiContact
        {
            Name = APIAdoptions.SwaggerConfiguration.ContactName,
            Email = APIAdoptions.SwaggerConfiguration.ContactEmail,
            Url = new Uri(APIAdoptions.SwaggerConfiguration.ContactUrl)
        }
    });

    options.AddSecurityDefinition(APIAdoptions.AuthenticationParamHeaderName, new OpenApiSecurityScheme
    {
        Description = $"{APIAdoptions.AuthenticationParamHeaderName} must appear in header",
        Type = SecuritySchemeType.ApiKey,
        Name = APIAdoptions.AuthenticationParamHeaderName,
        In = ParameterLocation.Header,
        Scheme = $"{APIAdoptions.AuthenticationParamHeaderName}Scheme"
    });

    {
        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Description = "JWT Authorization header using the Bearer scheme",
            Name = "Authorization",
            In = ParameterLocation.Header,
            Type = SecuritySchemeType.ApiKey,
            Scheme = "Bearer",
            BearerFormat = "JWT"
        });
        options.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference
                    {
                        Type = ReferenceType.SecurityScheme,
                        Id = "Bearer"
                    }
                },
                Array.Empty<string>()
            }
        });
    }
    
    var key = new OpenApiSecurityScheme
    {
        Reference = new OpenApiReference
        {
            Type = ReferenceType.SecurityScheme,
            Id = APIAdoptions.AuthenticationParamHeaderName
        },
        In = ParameterLocation.Header
    };
    var requirement = new OpenApiSecurityRequirement
    {
        { key, new List<string>() }
    };
    options.AddSecurityRequirement(requirement);
    
    options.AddSecurityDefinition("ServiceApiKey", new OpenApiSecurityScheme
    {
        Description = "Service API Key authentication. Enter the key below.",
        Name = "X-API-Key",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "ApiKeyScheme"
    });
    
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "ServiceApiKey" }
            },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddLocalization();
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    var supportedCultures = new List<CultureInfo> { new("en"), new("cs") };
    options.DefaultRequestCulture = new RequestCulture("en");
    options.SupportedCultures = supportedCultures;
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("HEAppEDefaultOrigins", b =>
    {
        b.WithOrigins(APIAdoptions.AllowedHosts).AllowAnyHeader().AllowAnyMethod();
    });
});

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = null;
    options.SerializerOptions.PropertyNameCaseInsensitive = true;
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddValidatorsFromAssemblyContaining<IAssemblyMarker>(ServiceLifetime.Singleton);

var app = builder.Build();

if (HEAppE.RestApi.Logging.JsonConsoleLogging.IsEnabled(app.Configuration))
{
    // Resolving the factory makes the log4net provider load its configuration
    app.Services.GetRequiredService<ILoggerFactory>();
    HEAppE.RestApi.Logging.JsonConsoleLogging.Enable();
}
LogicFactory.ServiceProvider = app.Services;

if (app.Environment.IsDevelopment()) app.UseDeveloperExceptionPage();
ServiceActivator.Configure(app.Services);

var pathBase = APIAdoptions.SwaggerConfiguration.HostPostfix;
if (!string.IsNullOrEmpty(pathBase))
{
    if (!pathBase.StartsWith("/")) pathBase = "/" + pathBase;
    app.UsePathBase(pathBase);
}

app.UseCors("HEAppEDefaultOrigins");

app.UseRequestLocalization();
app.UseMiddleware<RequestResponseLoggingMiddleware>(false);
app.UseMiddleware<ExceptionMiddleware>();

app.UseStatusCodePages();
// The client-address header is set by the reverse proxy. Sent by any other peer it comes from
// the client itself and would let it choose the address that the rate limits are counted for.
var realIpHeader = app.Configuration["IpRateLimiting:RealIpHeader"];
if (!string.IsNullOrWhiteSpace(realIpHeader))
{
    var trustedProxyNetworks = app.Configuration.GetSection("ApplicationAPIConfiguration:TrustedProxyNetworks").Get<string[]>();
    app.Use((context, next) =>
    {
        if (context.Request.Headers.ContainsKey(realIpHeader) &&
            !HEAppE.Utils.Security.TrustedProxy.IsTrusted(context.Connection.RemoteIpAddress, trustedProxyNetworks))
            context.Request.Headers.Remove(realIpHeader);
        return next(context);
    });
}

app.UseIpRateLimiting();
app.UseMiddleware<RequestSizeMiddleware>();

app.UseSwagger(swagger =>
{
    swagger.PreSerializeFilters.Add((swaggerDoc, httpReq) =>
    {
        swaggerDoc.Servers = new List<OpenApiServer> { new() { Url = $"{APIAdoptions.SwaggerConfiguration.Host}/{APIAdoptions.SwaggerConfiguration.HostPostfix}" } };
    });
    swagger.RouteTemplate = $"{APIAdoptions.SwaggerConfiguration.PrefixDocPath}/{{documentname}}/swagger.json";
});

app.UseSwaggerUI(swaggerUI =>
{
    var hostPrefix = string.IsNullOrEmpty(APIAdoptions.SwaggerConfiguration.HostPostfix) ? string.Empty : "/" + APIAdoptions.SwaggerConfiguration.HostPostfix;
    swaggerUI.SwaggerEndpoint($"{hostPrefix}/{APIAdoptions.SwaggerConfiguration.PrefixDocPath}/{APIAdoptions.SwaggerConfiguration.Version}/swagger.json", APIAdoptions.SwaggerConfiguration.Title);
    swaggerUI.RoutePrefix = APIAdoptions.SwaggerConfiguration.PrefixDocPath;
});

app.UseMiddleware<LogUserContextMiddleware>();
app.UseMiddleware<RequestResponseLoggingMiddleware>(true);
app.UseMiddleware<LexisTokenExchangeMiddleware>();
app.UseAuthentication();
app.UseMiddleware<LexisAuthMiddleware>();
app.UseAuthorization();

app.RegisterApiRoutes();
app.Run();