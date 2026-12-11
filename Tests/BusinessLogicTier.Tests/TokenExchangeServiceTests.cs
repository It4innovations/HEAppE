using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.Services.TokenExchange;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace BusinessLogicTier.Tests;

[Trait("Category", "Unit")]
public class TokenExchangeServiceTests
{
    private readonly Mock<ILogger<TokenExchangeService>> _loggerMock = new();

    private IConfiguration CreateConfiguration(Dictionary<string, string?> values)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }

    [Fact]
    public async Task ExchangeAsync_WithValidTargetAndStrategy_ReturnsSuccess()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "sshca",
            IsEnabled = true,
            Strategy = "Rfc8693",
            Audience = "ssh-ca-service"
        };

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, "subject-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("sshca", "exchanged-sshca-token"));

        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            config,
            _loggerMock.Object);

        // Act
        var result = await service.ExchangeAsync("sshca", "subject-token");

        // Assert
        result.Should().NotBeNull();
        result.Success.Should().BeTrue();
        result.AccessToken.Should().Be("exchanged-sshca-token");
        result.TargetName.Should().Be("sshca");
    }

    [Fact]
    public async Task ExchangeAsync_WhenTargetDisabled_ReturnsFailed()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "disabled-target",
            IsEnabled = false,
            Strategy = "Rfc8693"
        };

        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            Array.Empty<ITokenExchangeStrategy>(),
            new[] { target },
            config,
            _loggerMock.Object);

        // Act
        var result = await service.ExchangeAsync("disabled-target", "subject-token");

        // Assert
        result.Success.Should().BeFalse();
        result.Error.Should().Contain("disabled");
    }

    [Fact]
    public async Task ExchangeAsync_WhenTargetNotConfigured_ReturnsFailed()
    {
        // Arrange
        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            Array.Empty<ITokenExchangeStrategy>(),
            Array.Empty<TokenExchangeTargetConfiguration>(),
            config,
            _loggerMock.Object);

        // Act
        var result = await service.ExchangeAsync("non-existent", "subject-token");

        // Assert
        result.Success.Should().BeFalse();
        result.Error.Should().Contain("not configured");
    }

    [Fact]
    public async Task ExecuteAutoExchangesAsync_ResolvesChainedDependenciesInCorrectOrder()
    {
        // Arrange
        // Graph: incoming -> idp -> sshca
        //                  \-> userorg
        var executionOrder = new List<string>();

        var idpTarget = new TokenExchangeTargetConfiguration
        {
            Name = "idp",
            IsEnabled = true,
            Strategy = "KeycloakBroker",
            SubjectTokenSource = "incoming",
            AutoExchange = true,
            AutoExchangePhase = "PreAuth"
        };

        var sshcaTarget = new TokenExchangeTargetConfiguration
        {
            Name = "sshca",
            IsEnabled = true,
            Strategy = "Rfc8693",
            SubjectTokenSource = "idp",
            AutoExchange = true,
            AutoExchangePhase = "PreAuth"
        };

        var userorgTarget = new TokenExchangeTargetConfiguration
        {
            Name = "userorg",
            IsEnabled = true,
            Strategy = "Rfc8693",
            SubjectTokenSource = "idp",
            AutoExchange = true,
            AutoExchangePhase = "PreAuth"
        };

        var brokerStrategy = new Mock<ITokenExchangeStrategy>();
        brokerStrategy.Setup(s => s.StrategyName).Returns("KeycloakBroker");
        brokerStrategy.Setup(s => s.ExchangeAsync(idpTarget, "raw-bearer-token", It.IsAny<CancellationToken>()))
            .Callback(() => executionOrder.Add("idp"))
            .ReturnsAsync(TokenExchangeResult.Succeeded("idp", "exchanged-idp-token"));

        var rfcStrategy = new Mock<ITokenExchangeStrategy>();
        rfcStrategy.Setup(s => s.StrategyName).Returns("Rfc8693");
        rfcStrategy.Setup(s => s.ExchangeAsync(sshcaTarget, "exchanged-idp-token", It.IsAny<CancellationToken>()))
            .Callback(() => executionOrder.Add("sshca"))
            .ReturnsAsync(TokenExchangeResult.Succeeded("sshca", "exchanged-sshca-token"));
        rfcStrategy.Setup(s => s.ExchangeAsync(userorgTarget, "exchanged-idp-token", It.IsAny<CancellationToken>()))
            .Callback(() => executionOrder.Add("userorg"))
            .ReturnsAsync(TokenExchangeResult.Succeeded("userorg", "exchanged-userorg-token"));

        // Shuffle targets deliberately to verify topological sort orders them correctly
        var targets = new[] { userorgTarget, sshcaTarget, idpTarget };
        var config = CreateConfiguration(new());

        var service = new TokenExchangeService(
            new[] { brokerStrategy.Object, rfcStrategy.Object },
            targets,
            config,
            _loggerMock.Object);

        var exchangedTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Act
        var results = await service.ExecuteAutoExchangesAsync("PreAuth", "raw-bearer-token", exchangedTokens);

        // Assert
        results.Should().HaveCount(3);
        results["idp"].Success.Should().BeTrue();
        results["sshca"].Success.Should().BeTrue();
        results["userorg"].Success.Should().BeTrue();

        // "idp" MUST execute before both "sshca" and "userorg"
        executionOrder.IndexOf("idp").Should().BeLessThan(executionOrder.IndexOf("sshca"));
        executionOrder.IndexOf("idp").Should().BeLessThan(executionOrder.IndexOf("userorg"));

        // Tokens should be stored in the dictionary
        exchangedTokens["idp"].Should().Be("exchanged-idp-token");
        exchangedTokens["sshca"].Should().Be("exchanged-sshca-token");
        exchangedTokens["userorg"].Should().Be("exchanged-userorg-token");
    }

    [Fact]
    public async Task ExecuteAutoExchangesAsync_CircularDependency_ThrowsInvalidOperationException()
    {
        // Arrange
        // A depends on B, B depends on A
        var targetA = new TokenExchangeTargetConfiguration
        {
            Name = "targetA",
            IsEnabled = true,
            Strategy = "Rfc8693",
            SubjectTokenSource = "targetB",
            AutoExchange = true,
            AutoExchangePhase = "PostAuth"
        };

        var targetB = new TokenExchangeTargetConfiguration
        {
            Name = "targetB",
            IsEnabled = true,
            Strategy = "Rfc8693",
            SubjectTokenSource = "targetA",
            AutoExchange = true,
            AutoExchangePhase = "PostAuth"
        };

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");

        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { targetA, targetB },
            config,
            _loggerMock.Object);

        var exchangedTokens = new Dictionary<string, string>();

        // Act & Assert
        var act = async () => await service.ExecuteAutoExchangesAsync("PostAuth", "incoming", exchangedTokens);
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Circular dependency*");
    }

    [Fact]
    public async Task ExecuteAutoExchangesAsync_RespectsAutoExchangeCondition()
    {
        // Arrange
        var targetEnabled = new TokenExchangeTargetConfiguration
        {
            Name = "targetEnabled",
            IsEnabled = true,
            Strategy = "Rfc8693",
            SubjectTokenSource = "incoming",
            AutoExchange = true,
            AutoExchangePhase = "PostAuth",
            AutoExchangeCondition = "FeatureA:IsEnabled"
        };

        var targetDisabled = new TokenExchangeTargetConfiguration
        {
            Name = "targetDisabled",
            IsEnabled = true,
            Strategy = "Rfc8693",
            SubjectTokenSource = "incoming",
            AutoExchange = true,
            AutoExchangePhase = "PostAuth",
            AutoExchangeCondition = "FeatureB:IsEnabled"
        };

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(targetEnabled, "incoming", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("targetEnabled", "tokenA"));

        var config = CreateConfiguration(new()
        {
            ["FeatureA:IsEnabled"] = "true",
            ["FeatureB:IsEnabled"] = "false"
        });

        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { targetEnabled, targetDisabled },
            config,
            _loggerMock.Object);

        var exchangedTokens = new Dictionary<string, string>();

        // Act
        var results = await service.ExecuteAutoExchangesAsync("PostAuth", "incoming", exchangedTokens);

        // Assert
        results.Should().ContainKey("targetEnabled");
        results.Should().NotContainKey("targetDisabled");
        exchangedTokens.Should().ContainKey("targetEnabled");
        exchangedTokens.Should().NotContainKey("targetDisabled");
    }

    [Fact]
    public void HasAutoExchangeTargets_ReturnsTrueOnlyWhenTargetActiveForPhase()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "postAuthTarget",
            IsEnabled = true,
            AutoExchange = true,
            AutoExchangePhase = "PostAuth",
            AutoExchangeCondition = "Feature:Enabled"
        };

        var configActive = CreateConfiguration(new() { ["Feature:Enabled"] = "true" });
        var configInactive = CreateConfiguration(new() { ["Feature:Enabled"] = "false" });

        var serviceActive = new TokenExchangeService(
            Array.Empty<ITokenExchangeStrategy>(),
            new[] { target },
            configActive,
            _loggerMock.Object);

        var serviceInactive = new TokenExchangeService(
            Array.Empty<ITokenExchangeStrategy>(),
            new[] { target },
            configInactive,
            _loggerMock.Object);

        // Act & Assert
        serviceActive.HasAutoExchangeTargets("PostAuth").Should().BeTrue();
        serviceActive.HasAutoExchangeTargets("PreAuth").Should().BeFalse();
        serviceInactive.HasAutoExchangeTargets("PostAuth").Should().BeFalse();
    }

    [Fact]
    public void RequestContext_ExchangedTokens_BackwardCompatibility()
    {
        // Arrange
        var context = new RequestContext();

        // Act & Assert - SshCaToken getter/setter integrates with ExchangedTokens
        context.SshCaToken = "custom-ssh-token";
        context.GetExchangedToken("sshca").Should().Be("custom-ssh-token");
        context.ExchangedTokens["sshca"].Should().Be("custom-ssh-token");

        // Act & Assert - IdpToken getter/setter integrates with ExchangedTokens
        context.IdpToken = "custom-idp-token";
        context.GetExchangedToken("idp").Should().Be("custom-idp-token");
        context.ExchangedTokens["idp"].Should().Be("custom-idp-token");

        // Act & Assert - Direct ExchangedTokens insertion reflects in properties
        context.ExchangedTokens["sshca"] = "new-ssh-token";
        context.SshCaToken.Should().Be("new-ssh-token");

        // Case-insensitivity check
        context.GetExchangedToken("SSHCA").Should().Be("new-ssh-token");
        context.GetExchangedToken("IDP").Should().Be("custom-idp-token");
    }

    [Fact]
    public async Task ExchangeAsync_WithIntrospectSubjectTokenEnabled_WhenActive_ExecutesExpirioExchange()
    {
        // Arrange
        var callOrder = new List<string>();
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "fip",
            IsEnabled = true,
            Strategy = "Expirio",
            IntrospectSubjectToken = true,
            IntrospectionAuthority = "https://aai.lexis.tech/auth/realms/LEXIS_AAI",
            IntrospectionClientId = "heappe",
            IntrospectionClientSecret = "secret",
            ExpirioProviderName = "efp-provider",
            ExpirioClientName = "efp-client"
        };

        var introspectionStrategy = new Mock<ITokenExchangeStrategy>();
        introspectionStrategy.Setup(s => s.StrategyName).Returns("Introspection");
        introspectionStrategy.Setup(s => s.ExchangeAsync(target, "lexis-token", It.IsAny<CancellationToken>()))
            .Callback(() => callOrder.Add("introspect"))
            .ReturnsAsync(TokenExchangeResult.Succeeded("fip", "lexis-token"));

        var expirioStrategy = new Mock<ITokenExchangeStrategy>();
        expirioStrategy.Setup(s => s.StrategyName).Returns("Expirio");
        expirioStrategy.Setup(s => s.ExchangeAsync(target, "lexis-token", It.IsAny<CancellationToken>()))
            .Callback(() => callOrder.Add("expirio"))
            .ReturnsAsync(TokenExchangeResult.Succeeded("fip", "fip-token-123"));

        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { introspectionStrategy.Object, expirioStrategy.Object },
            new[] { target },
            config,
            _loggerMock.Object);

        // Act
        var result = await service.ExchangeAsync("fip", "lexis-token");

        // Assert
        result.Success.Should().BeTrue();
        result.AccessToken.Should().Be("fip-token-123");
        callOrder.Should().Equal("introspect", "expirio");
        service.HasPreIntrospectionConfigured("PostAuth").Should().BeFalse();
    }

    [Fact]
    public async Task ExchangeAsync_WithIntrospectSubjectTokenEnabled_WhenInactive_FailsWithoutCallingExpirio()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "fip",
            IsEnabled = true,
            Strategy = "Expirio",
            IntrospectSubjectToken = true,
            AutoExchange = true,
            AutoExchangePhase = "PreAuth"
        };

        var introspectionStrategy = new Mock<ITokenExchangeStrategy>();
        introspectionStrategy.Setup(s => s.StrategyName).Returns("Introspection");
        introspectionStrategy.Setup(s => s.ExchangeAsync(target, "invalid-lexis-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Failed("fip", "Token introspection failed: token is not active."));

        var expirioStrategy = new Mock<ITokenExchangeStrategy>();
        expirioStrategy.Setup(s => s.StrategyName).Returns("Expirio");

        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { introspectionStrategy.Object, expirioStrategy.Object },
            new[] { target },
            config,
            _loggerMock.Object);

        // Act
        var result = await service.ExchangeAsync("fip", "invalid-lexis-token");

        // Assert
        result.Success.Should().BeFalse();
        result.Error.Should().Contain("Subject token introspection failed");
        expirioStrategy.Verify(
            s => s.ExchangeAsync(It.IsAny<TokenExchangeTargetConfiguration>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        service.HasPreIntrospectionConfigured("PreAuth").Should().BeTrue();
    }

    [Fact]
    public async Task ExchangeAsync_WhenCachingEnabled_CachesResultAndReusesOnSubsequentCall()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "userorg",
            IsEnabled = true,
            Strategy = "Rfc8693",
            EnableCaching = true
        };

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, "subject-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("userorg", "exchanged-userorg-token", expiresIn: 3600));

        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            config,
            _loggerMock.Object,
            memoryCache);

        // Act - First call should invoke strategy and cache result
        var result1 = await service.ExchangeAsync("userorg", "subject-token");

        // Act - Second call should hit cache
        var result2 = await service.ExchangeAsync("userorg", "subject-token");

        // Assert
        result1.Success.Should().BeTrue();
        result1.AccessToken.Should().Be("exchanged-userorg-token");

        result2.Success.Should().BeTrue();
        result2.AccessToken.Should().Be("exchanged-userorg-token");

        strategyMock.Verify(
            s => s.ExchangeAsync(target, "subject-token", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExchangeAsync_WhenCachingDisabled_DoesNotCache()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "userorg",
            IsEnabled = true,
            Strategy = "Rfc8693",
            EnableCaching = false
        };

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, "subject-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("userorg", "exchanged-userorg-token", expiresIn: 3600));

        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            config,
            _loggerMock.Object,
            memoryCache);

        // Act
        await service.ExchangeAsync("userorg", "subject-token");
        await service.ExchangeAsync("userorg", "subject-token");

        // Assert - Strategy invoked twice since caching is disabled
        strategyMock.Verify(
            s => s.ExchangeAsync(target, "subject-token", It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task ExchangeAsync_WithDifferentSubjectTokens_CachesSeparately()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "sshca",
            IsEnabled = true,
            Strategy = "Rfc8693",
            EnableCaching = true
        };

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, "token-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("sshca", "exchanged-token-1", expiresIn: 3600));
        strategyMock.Setup(s => s.ExchangeAsync(target, "token-2", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("sshca", "exchanged-token-2", expiresIn: 3600));

        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            config,
            _loggerMock.Object,
            memoryCache);

        // Act
        var res1 = await service.ExchangeAsync("sshca", "token-1");
        var res2 = await service.ExchangeAsync("sshca", "token-2");
        var res1Cached = await service.ExchangeAsync("sshca", "token-1");

        // Assert
        res1.AccessToken.Should().Be("exchanged-token-1");
        res2.AccessToken.Should().Be("exchanged-token-2");
        res1Cached.AccessToken.Should().Be("exchanged-token-1");

        strategyMock.Verify(s => s.ExchangeAsync(target, "token-1", It.IsAny<CancellationToken>()), Times.Once);
        strategyMock.Verify(s => s.ExchangeAsync(target, "token-2", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InvalidateCache_EvictsCachedToken()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "expirio",
            IsEnabled = true,
            Strategy = "Rfc8693",
            EnableCaching = true
        };

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, "token-a", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("expirio", "exchanged-expirio-token", expiresIn: 3600));

        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            config,
            _loggerMock.Object,
            memoryCache);

        // Act
        await service.ExchangeAsync("expirio", "token-a");
        service.InvalidateCache("expirio", "token-a");
        await service.ExchangeAsync("expirio", "token-a");

        // Assert - Eviction caused strategy to be invoked again
        strategyMock.Verify(s => s.ExchangeAsync(target, "token-a", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task ExecuteAutoExchangesAsync_ReusesCachedTokensAcrossCalls()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "userorg",
            IsEnabled = true,
            Strategy = "Rfc8693",
            SubjectTokenSource = "incoming",
            AutoExchange = true,
            AutoExchangePhase = "PostAuth",
            EnableCaching = true
        };

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, "bearer-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("userorg", "exchanged-userorg-token", expiresIn: 3600));

        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            config,
            _loggerMock.Object,
            memoryCache);

        var exchanged1 = new Dictionary<string, string>();
        var exchanged2 = new Dictionary<string, string>();

        // Act
        await service.ExecuteAutoExchangesAsync("PostAuth", "bearer-token", exchanged1);
        await service.ExecuteAutoExchangesAsync("PostAuth", "bearer-token", exchanged2);

        // Assert
        exchanged1["userorg"].Should().Be("exchanged-userorg-token");
        exchanged2["userorg"].Should().Be("exchanged-userorg-token");
        strategyMock.Verify(s => s.ExchangeAsync(target, "bearer-token", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExchangeAsync_ConcurrentRequestsWithSameToken_OnlyExecutesStrategyOnce()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "userorg",
            IsEnabled = true,
            Strategy = "Rfc8693",
            EnableCaching = true
        };

        int invocationCount = 0;
        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, "shared-token", It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                Interlocked.Increment(ref invocationCount);
                await Task.Delay(50); // Simulate network latency to Keycloak
                return TokenExchangeResult.Succeeded("userorg", "exchanged-shared-token", expiresIn: 3600);
            });

        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            config,
            _loggerMock.Object,
            memoryCache);

        // Act - 10 concurrent requests arrive simultaneously with the same token
        var tasks = Enumerable.Range(0, 10)
            .Select(_ => service.ExchangeAsync("userorg", "shared-token"))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        // Assert - all 10 got the token, but strategy was executed exactly ONCE
        results.Should().HaveCount(10);
        foreach (var res in results)
        {
            res.Success.Should().BeTrue();
            res.AccessToken.Should().Be("exchanged-shared-token");
        }

        invocationCount.Should().Be(1);
        strategyMock.Verify(s => s.ExchangeAsync(target, "shared-token", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExchangeAsync_CacheByUser_UnverifiedIncomingToken_DoesNotShareCacheBySub()
    {
        // A token from the request that was not introspected must never hit a per-user cache entry:
        // its 'sub' claim is read without checking the signature.
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "idp",
            IsEnabled = true,
            Strategy = "Rfc8693",
            EnableCaching = true,
            CacheByUser = true
        };

        var genuineToken = CreateTestJwt("victim-sub", DateTime.UtcNow.AddMinutes(10));
        var forgedToken = CreateTestJwt("victim-sub", DateTime.UtcNow.AddMinutes(30));

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, genuineToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("idp", "victims-idp-token", expiresIn: 3600));
        strategyMock.Setup(s => s.ExchangeAsync(target, forgedToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Failed("idp", "invalid token"));

        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            CreateConfiguration(new()),
            _loggerMock.Object,
            new MemoryCache(new MemoryCacheOptions()));

        var genuineResult = await service.ExchangeAsync("idp", genuineToken);
        var forgedResult = await service.ExchangeAsync("idp", forgedToken);

        genuineResult.Success.Should().BeTrue();
        forgedResult.Success.Should().BeFalse();
        forgedResult.AccessToken.Should().NotBe("victims-idp-token");
        strategyMock.Verify(s => s.ExchangeAsync(target, forgedToken, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExchangeAsync_IntrospectSubjectToken_RunsBeforeCacheOnEveryCall()
    {
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "idp",
            IsEnabled = true,
            Strategy = "Expirio",
            IntrospectSubjectToken = true,
            EnableCaching = true,
            CacheByUser = true
        };

        var token = CreateTestJwt("user-abc-123", DateTime.UtcNow.AddMinutes(10));

        var introspectionStrategy = new Mock<ITokenExchangeStrategy>();
        introspectionStrategy.Setup(s => s.StrategyName).Returns("Introspection");
        introspectionStrategy.Setup(s => s.ExchangeAsync(target, token, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("idp", token));

        var expirioStrategy = new Mock<ITokenExchangeStrategy>();
        expirioStrategy.Setup(s => s.StrategyName).Returns("Expirio");
        expirioStrategy.Setup(s => s.ExchangeAsync(target, token, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("idp", "idp-token", expiresIn: 3600));

        var service = new TokenExchangeService(
            new[] { introspectionStrategy.Object, expirioStrategy.Object },
            new[] { target },
            CreateConfiguration(new()),
            _loggerMock.Object,
            new MemoryCache(new MemoryCacheOptions()));

        (await service.ExchangeAsync("idp", token)).AccessToken.Should().Be("idp-token");
        (await service.ExchangeAsync("idp", token)).AccessToken.Should().Be("idp-token");

        // The exchange is served from the cache the second time, the introspection is not.
        expirioStrategy.Verify(s => s.ExchangeAsync(target, token, It.IsAny<CancellationToken>()), Times.Once);
        introspectionStrategy.Verify(s => s.ExchangeAsync(target, token, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task ExchangeAsync_IntrospectSubjectToken_ForgedTokenWithCachedSub_IsRejected()
    {
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "idp",
            IsEnabled = true,
            Strategy = "Expirio",
            IntrospectSubjectToken = true,
            EnableCaching = true,
            CacheByUser = true
        };

        var genuineToken = CreateTestJwt("victim-sub", DateTime.UtcNow.AddMinutes(10));
        var forgedToken = CreateTestJwt("victim-sub", DateTime.UtcNow.AddMinutes(30));

        var introspectionStrategy = new Mock<ITokenExchangeStrategy>();
        introspectionStrategy.Setup(s => s.StrategyName).Returns("Introspection");
        introspectionStrategy.Setup(s => s.ExchangeAsync(target, genuineToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("idp", genuineToken));
        introspectionStrategy.Setup(s => s.ExchangeAsync(target, forgedToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Failed("idp", "Token introspection failed: token is not active."));

        var expirioStrategy = new Mock<ITokenExchangeStrategy>();
        expirioStrategy.Setup(s => s.StrategyName).Returns("Expirio");
        expirioStrategy.Setup(s => s.ExchangeAsync(target, genuineToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("idp", "victims-idp-token", expiresIn: 3600));

        var service = new TokenExchangeService(
            new[] { introspectionStrategy.Object, expirioStrategy.Object },
            new[] { target },
            CreateConfiguration(new()),
            _loggerMock.Object,
            new MemoryCache(new MemoryCacheOptions()));

        (await service.ExchangeAsync("idp", genuineToken)).Success.Should().BeTrue();
        var forgedResult = await service.ExchangeAsync("idp", forgedToken);

        forgedResult.Success.Should().BeFalse();
        forgedResult.AccessToken.Should().BeNullOrEmpty();
        expirioStrategy.Verify(s => s.ExchangeAsync(target, forgedToken, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExchangeAsync_CacheByUser_MultipleDifferentTokensForSameUser_SharesCache()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "userorg",
            IsEnabled = true,
            Strategy = "Rfc8693",
            EnableCaching = true,
            CacheByUser = true,
            SubjectTokenSource = "idp" // trusted: produced by another exchange target
        };

        var token1 = CreateTestJwt("user-abc-123", DateTime.UtcNow.AddMinutes(10));
        var token2 = CreateTestJwt("user-abc-123", DateTime.UtcNow.AddMinutes(20)); // Different token string, same user sub

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, token1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("userorg", "exchanged-token-for-user", expiresIn: 3600));

        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            config,
            _loggerMock.Object,
            memoryCache);

        // Act - Client 1 makes request with token1
        var result1 = await service.ExchangeAsync("userorg", token1);

        // Act - Client 2 (or refreshed token) makes request with token2 for the SAME user
        var result2 = await service.ExchangeAsync("userorg", token2);

        // Assert - Both receive the exchanged token, but strategy was only invoked ONCE
        result1.Success.Should().BeTrue();
        result1.AccessToken.Should().Be("exchanged-token-for-user");
        result2.Success.Should().BeTrue();
        result2.AccessToken.Should().Be("exchanged-token-for-user");

        strategyMock.Verify(s => s.ExchangeAsync(target, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExchangeAsync_CacheByUserDisabled_DifferentTokensForSameUser_DoesNotShareCache()
    {
        // Arrange
        var target = new TokenExchangeTargetConfiguration
        {
            Name = "userorg",
            IsEnabled = true,
            Strategy = "Rfc8693",
            EnableCaching = true,
            CacheByUser = false // Disabled: strictly cache by raw token
        };

        var token1 = CreateTestJwt("user-xyz", DateTime.UtcNow.AddMinutes(10));
        var token2 = CreateTestJwt("user-xyz", DateTime.UtcNow.AddMinutes(20));

        var strategyMock = new Mock<ITokenExchangeStrategy>();
        strategyMock.Setup(s => s.StrategyName).Returns("Rfc8693");
        strategyMock.Setup(s => s.ExchangeAsync(target, token1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("userorg", "exchanged-1", expiresIn: 3600));
        strategyMock.Setup(s => s.ExchangeAsync(target, token2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(TokenExchangeResult.Succeeded("userorg", "exchanged-2", expiresIn: 3600));

        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var config = CreateConfiguration(new());
        var service = new TokenExchangeService(
            new[] { strategyMock.Object },
            new[] { target },
            config,
            _loggerMock.Object,
            memoryCache);

        // Act
        var result1 = await service.ExchangeAsync("userorg", token1);
        var result2 = await service.ExchangeAsync("userorg", token2);

        // Assert - Strategy called twice because CacheByUser is false
        result1.AccessToken.Should().Be("exchanged-1");
        result2.AccessToken.Should().Be("exchanged-2");
        strategyMock.Verify(s => s.ExchangeAsync(target, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    private static string CreateTestJwt(string sub, DateTime? exp = null)
    {
        var token = new JwtSecurityToken(
            claims: new[] { new System.Security.Claims.Claim("sub", sub) },
            expires: exp ?? DateTime.UtcNow.AddMinutes(30));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
