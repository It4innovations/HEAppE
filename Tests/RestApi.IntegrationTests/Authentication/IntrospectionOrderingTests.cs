using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.RestApi.IntegrationTests.Infrastructure;
using HEAppE.Services.TokenExchange;
using IdentityModel.AspNetCore.OAuth2Introspection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HEAppE.RestApi.IntegrationTests.Authentication;

/// <summary>
///     Nothing that follows authentication (token exchange, user resolution) may run for a token
///     the identity provider did not confirm, and a configured exchange that fails ends the request.
/// </summary>
[Trait("Category", "Integration")]
public class IntrospectionOrderingTests
{
    private const string Authority = "https://idp.test";
    private const string ProtectedPath = "/heappe/ClusterInformation/ListAvailableClusters";

    [Fact]
    public async Task InactiveToken_IsRejected_AndNoPostAuthExchangeRuns()
    {
        var idp = new FakeIdentityProvider(active: false);
        var exchange = new RecordingTokenExchangeService();

        var response = await SendAsync(idp, exchange);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        idp.IntrospectionCalls.Should().Be(1);
        exchange.Phases.Should().NotContain("PostAuth");
    }

    [Fact]
    public async Task ActiveToken_WithFailingPostAuthExchange_IsRejected()
    {
        var idp = new FakeIdentityProvider(active: true);
        var exchange = new RecordingTokenExchangeService();

        var response = await SendAsync(idp, exchange);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        idp.IntrospectionCalls.Should().Be(1);
        exchange.Phases.Should().Equal("PostAuth");
        (await response.Content.ReadAsStringAsync()).Should().Contain("Token Exchange Failed (userorg)");
    }

    [Fact]
    public async Task UnreachableIdentityProvider_Returns502_WithoutItsAddress()
    {
        var idp = new FakeIdentityProvider(active: true, reachable: false);
        var exchange = new RecordingTokenExchangeService();

        var response = await SendAsync(idp, exchange);

        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("The identity provider is unavailable.");
        body.Should().NotContain("idp.test");
        exchange.Phases.Should().NotContain("PostAuth");
    }

    private static async Task<HttpResponseMessage> SendAsync(FakeIdentityProvider idp, RecordingTokenExchangeService exchange)
    {
        var enabled = JwtTokenIntrospectionConfiguration.IsEnabled;
        var authority = JwtTokenIntrospectionConfiguration.Authority;
        try
        {
            using var factory = new HEAppEWebApplicationFactory().WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["JwtTokenIntrospectionConfiguration:IsEnabled"] = "true",
                    ["JwtTokenIntrospectionConfiguration:Authority"] = Authority,
                    ["JwtTokenIntrospectionConfiguration:ClientId"] = "heappe-test",
                    ["JwtTokenIntrospectionConfiguration:ClientSecret"] = "not-a-real-secret"
                }));
                builder.ConfigureTestServices(services =>
                {
                    services.AddHttpClient(OAuth2IntrospectionDefaults.BackChannelHttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => idp);
                    services.AddScoped<ITokenExchangeService>(_ => exchange);
                });
            });

            var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var request = new HttpRequestMessage(HttpMethod.Get, ProtectedPath);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer opaque-test-token");
            return await client.SendAsync(request);
        }
        finally
        {
            JwtTokenIntrospectionConfiguration.IsEnabled = enabled;
            JwtTokenIntrospectionConfiguration.Authority = authority;
        }
    }

    private sealed class FakeIdentityProvider : HttpMessageHandler
    {
        private readonly bool _active;
        private readonly bool _reachable;
        private int _introspectionCalls;

        public FakeIdentityProvider(bool active, bool reachable = true)
        {
            _active = active;
            _reachable = reachable;
        }

        public int IntrospectionCalls => _introspectionCalls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!_reachable)
            {
                throw new HttpRequestException($"Name or service not known ({request.RequestUri!.Host}:443)");
            }

            var path = request.RequestUri!.AbsolutePath;
            string body;
            if (path.EndsWith("/.well-known/openid-configuration"))
            {
                body = $$"""
                         {"issuer":"{{Authority}}","jwks_uri":"{{Authority}}/jwks",
                          "authorization_endpoint":"{{Authority}}/authorize","token_endpoint":"{{Authority}}/token",
                          "introspection_endpoint":"{{Authority}}/introspect"}
                         """;
            }
            else if (path.EndsWith("/jwks"))
            {
                body = """{"keys":[]}""";
            }
            else if (path.EndsWith("/introspect"))
            {
                Interlocked.Increment(ref _introspectionCalls);
                body = _active
                    ? """{"active":true,"sub":"00000000-0000-0000-0000-000000000001","preferred_username":"introspection-test"}"""
                    : """{"active":false}""";
            }
            else
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }

        // The handler is shared by the clients the factory creates; it must survive their disposal.
        protected override void Dispose(bool disposing)
        {
        }
    }

    private sealed class RecordingTokenExchangeService : ITokenExchangeService
    {
        public List<string> Phases { get; } = new();

        public Task<TokenExchangeResult> ExchangeAsync(string targetName, string subjectToken, CancellationToken cancellationToken = default)
            => Task.FromResult(TokenExchangeResult.Failed(targetName, "not expected"));

        public Task<Dictionary<string, TokenExchangeResult>> ExecuteAutoExchangesAsync(string phase, string incomingToken,
            Dictionary<string, string> exchangedTokens, CancellationToken cancellationToken = default)
        {
            Phases.Add(phase);
            return Task.FromResult(new Dictionary<string, TokenExchangeResult>
            {
                ["userorg"] = TokenExchangeResult.Failed("userorg", "invalid_client")
            });
        }

        public IReadOnlyList<string> GetConfiguredTargets() => new[] { "userorg" };

        public bool IsTargetEnabled(string targetName) => true;

        public bool HasAutoExchangeTargets(string phase) => phase == "PostAuth";

        public bool HasPreIntrospectionConfigured(string phase) => false;

        public void InvalidateCache(string targetName, string subjectToken)
        {
        }
    }
}
