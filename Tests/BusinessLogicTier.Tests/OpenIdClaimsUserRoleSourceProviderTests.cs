using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using HEAppE.DataAccessTier.IRepository.JobManagement;
using HEAppE.DataAccessTier.IRepository.UserAndLimitationManagement;
using HEAppE.DataAccessTier.UnitOfWork;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.Exceptions.External;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.Services.Expirio;
using HEAppE.Services.UserOrg;
using Microsoft.Extensions.Logging;
using Moq;
using SshCaAPI;
using Xunit;

namespace HEAppE.BusinessLogicTier.Tests;

[Trait("Category", "Unit")]
public class OpenIdClaimsUserRoleSourceProviderTests : IDisposable
{
    private readonly Mock<IUnitOfWork> _mockUnitOfWork = new();
    private readonly Mock<IAdaptorUserRepository> _mockUserRepo = new();
    private readonly Mock<IProjectRepository> _mockProjectRepo = new();
    private readonly Mock<IAdaptorUserGroupRepository> _mockGroupRepo = new();
    private readonly Mock<ILogger> _mockLogger = new();

    public OpenIdClaimsUserRoleSourceProviderTests()
    {
        ResetConfiguration();
        _mockUnitOfWork.Setup(u => u.AdaptorUserRepository).Returns(_mockUserRepo.Object);
        _mockUnitOfWork.Setup(u => u.ProjectRepository).Returns(_mockProjectRepo.Object);
        _mockUnitOfWork.Setup(u => u.AdaptorUserGroupRepository).Returns(_mockGroupRepo.Object);
    }

    public void Dispose()
    {
        ResetConfiguration();
    }

    private static void ResetConfiguration()
    {
        UserRoleSourceConfiguration.OnBehalfOfClaim = string.Empty;
        JwtTokenIntrospectionConfiguration.AllowedClientIds = new List<string>();
        UserRoleSourceConfiguration.Provider = UserRoleSourceType.UserOrg;
        OpenIdClaimsConfiguration.AutoCreateUser = true;
        OpenIdClaimsConfiguration.UsernameClaim = "preferred_username";
        OpenIdClaimsConfiguration.EmailClaim = "email";
        OpenIdClaimsConfiguration.GroupClaimName = "groups";
        OpenIdClaimsConfiguration.GroupRegexPattern = null;
        OpenIdClaimsConfiguration.NotationPattern = null;
        OpenIdClaimsConfiguration.DefaultRoles = new List<string> { "Submitter", "Reporter" };
        OpenIdClaimsConfiguration.AssignToAllActiveProjects = false;
        OpenIdClaimsConfiguration.RoleMapping = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        DatabaseSourceConfiguration.AutoCreateUser = true;
        DatabaseSourceConfiguration.AllowUnassignedUsers = false;

        JwtTokenIntrospectionConfiguration.IsEnabled = false;
        LexisAuthenticationConfiguration.BaseAddress = null;
    }

    #region Provider Resolver Tests

    [Fact]
    public void Resolver_WhenConfiguredOpenIdClaims_ReturnsOpenIdClaimsProvider()
    {
        UserRoleSourceConfiguration.Provider = UserRoleSourceType.OpenIdClaims;

        var provider = UserRoleSourceProviderResolver.Resolve(
            null,
            Mock.Of<IUserOrgService>(),
            Mock.Of<ISshCertificateAuthorityService>(),
            Mock.Of<IHttpContextKeys>(),
            Mock.Of<IExpirioService>());

        provider.Should().BeOfType<OpenIdClaimsUserRoleSourceProvider>();
        provider.ProviderType.Should().Be(UserRoleSourceType.OpenIdClaims);
    }

    [Fact]
    public void Resolver_WhenConfiguredDatabase_ReturnsDatabaseProvider()
    {
        UserRoleSourceConfiguration.Provider = UserRoleSourceType.Database;

        var provider = UserRoleSourceProviderResolver.Resolve(
            null,
            Mock.Of<IUserOrgService>(),
            Mock.Of<ISshCertificateAuthorityService>(),
            Mock.Of<IHttpContextKeys>(),
            Mock.Of<IExpirioService>());

        provider.Should().BeOfType<DatabaseUserRoleSourceProvider>();
        provider.ProviderType.Should().Be(UserRoleSourceType.Database);
    }

    [Fact]
    public void Resolver_WhenConfiguredUserOrgWithBaseAddress_ReturnsUserOrgProvider()
    {
        UserRoleSourceConfiguration.Provider = UserRoleSourceType.UserOrg;
        LexisAuthenticationConfiguration.BaseAddress = "https://userorg.example.com";

        var provider = UserRoleSourceProviderResolver.Resolve(
            null,
            Mock.Of<IUserOrgService>(),
            Mock.Of<ISshCertificateAuthorityService>(),
            Mock.Of<IHttpContextKeys>(),
            Mock.Of<IExpirioService>());

        provider.Should().BeOfType<UserOrgUserRoleSourceProvider>();
        provider.ProviderType.Should().Be(UserRoleSourceType.UserOrg);
    }

    [Fact]
    public void Resolver_WhenUserOrgConfiguredButBaseAddressEmptyAndIntrospectionEnabled_AutoFallbacksToOpenIdClaims()
    {
        UserRoleSourceConfiguration.Provider = UserRoleSourceType.UserOrg;
        LexisAuthenticationConfiguration.BaseAddress = ""; // Empty UserOrg
        JwtTokenIntrospectionConfiguration.IsEnabled = true; // Introspection enabled

        var provider = UserRoleSourceProviderResolver.Resolve(
            null,
            Mock.Of<IUserOrgService>(),
            Mock.Of<ISshCertificateAuthorityService>(),
            Mock.Of<IHttpContextKeys>(),
            Mock.Of<IExpirioService>());

        provider.Should().BeOfType<OpenIdClaimsUserRoleSourceProvider>();
    }

    #endregion

    #region OpenIdClaims Claims Resolution & User Registration Tests

    [Fact]
    public async Task ResolveAndSyncUserAsync_WithPreferredUsername_CreatesAndReturnsUser()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("preferred_username", "testuser01"),
            new Claim("email", "testuser@example.com"),
            new Claim("sub", "keycloak-user-guid-1234"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter")
        }));

        SetupMockProjectAndGroup("proj01", 101, 201);

        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("keycloak-user-guid-1234"))
            .ReturnsAsync((AdaptorUser?)null);
        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("testuser01"))
            .ReturnsAsync((AdaptorUser?)null);
        _mockUserRepo.Setup(r => r.GetByEmailIgnoreQueryFiltersAsync("testuser@example.com"))
            .ReturnsAsync((AdaptorUser?)null);

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.Should().NotBeNull();
        user.Username.Should().Be("testuser01");
        user.Email.Should().Be("testuser@example.com");
        user.IdpSub.Should().Be("keycloak-user-guid-1234");
        user.UserType.Should().Be(AdaptorUserType.OpenId);

        _mockUserRepo.Verify(r => r.Insert(It.Is<AdaptorUser>(u => u.Username == "testuser01")), Times.Once);
        _mockUnitOfWork.Verify(u => u.SaveAsync(), Times.AtLeastOnce);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenUsernameMissing_FallsBackToEmail()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("email", "fallbackuser@example.com"),
            new Claim("sub", "sub-guid-123"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter")
        }));

        SetupMockProjectAndGroup("proj01", 101, 201);

        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("sub-guid-123"))
            .ReturnsAsync((AdaptorUser?)null);
        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("fallbackuser@example.com"))
            .ReturnsAsync((AdaptorUser?)null);
        _mockUserRepo.Setup(r => r.GetByEmailIgnoreQueryFiltersAsync("fallbackuser@example.com"))
            .ReturnsAsync((AdaptorUser?)null);

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.Username.Should().Be("fallbackuser@example.com");
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenUsernameAndEmailMissing_FallsBackToSub()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "sub-guid-456"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter")
        }));

        SetupMockProjectAndGroup("proj01", 101, 201);

        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("sub-guid-456"))
            .ReturnsAsync((AdaptorUser?)null);
        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("sub-guid-456"))
            .ReturnsAsync((AdaptorUser?)null);

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.Username.Should().Be("sub-guid-456");
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenNoIdentityClaims_ThrowsAuthenticationTypeException()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity());

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var act = () => provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        await act.Should().ThrowAsync<AuthenticationTypeException>();
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenUserNotFoundAndAutoCreateFalse_ThrowsAuthenticationTypeException()
    {
        OpenIdClaimsConfiguration.AutoCreateUser = false;

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "unknown_user"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter")
        }));

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("unknown_user"))
            .ReturnsAsync((AdaptorUser?)null);

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var act = () => provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        await act.Should().ThrowAsync<AuthenticationTypeException>();
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenUserBlocked_ThrowsUnauthorizedAccessException()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "blocked_user"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter")
        }));

        var blockedUser = new AdaptorUser
        {
            Id = 1,
            Username = "blocked_user",
            IsBlocked = true
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("blocked_user"))
            .ReturnsAsync(blockedUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { blockedUser.IdpSub = "test-sub"; return blockedUser; });

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var act = () => provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        await act.Should().ThrowAsync<UnauthorizedAccessException>()
            .WithMessage("*blocked*");
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenUserFoundBySubHasUpdatedEmail_UpdatesEmail()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("preferred_username", "existing_user"),
            new Claim("email", "new_email@example.com"),
            new Claim("sub", "old-sub-guid"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter")
        }));

        SetupMockProjectAndGroup("proj01", 101, 201);

        var existingUser = new AdaptorUser
        {
            Id = 42,
            Username = "existing_user",
            Email = "old_email@example.com",
            IdpSub = "old-sub-guid",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };

        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("old-sub-guid"))
            .ReturnsAsync(existingUser);

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.Email.Should().Be("new_email@example.com");
        user.IdpSub.Should().Be("old-sub-guid");
        _mockUserRepo.Verify(r => r.Update(existingUser), Times.Once);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenUsernameBelongsToAccountLinkedToOtherSub_ThrowsConflict()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("preferred_username", "existing_user"),
            new Claim("email", "new_email@example.com"),
            new Claim("sub", "new-sub-guid"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter")
        }));

        var existingUser = new AdaptorUser
        {
            Id = 42,
            Username = "existing_user",
            Email = "old_email@example.com",
            IdpSub = "old-sub-guid",
            UserType = AdaptorUserType.OpenId,
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };

        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("new-sub-guid"))
            .ReturnsAsync((AdaptorUser?)null);
        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("existing_user"))
            .ReturnsAsync(existingUser);

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var act = () => provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        await act.Should().ThrowAsync<AuthenticationTypeException>();
        existingUser.IdpSub.Should().Be("old-sub-guid");
        _mockUserRepo.Verify(r => r.Update(It.IsAny<AdaptorUser>()), Times.Never);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenUsernameBelongsToLocalAccount_ThrowsConflict()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("preferred_username", "admin"),
            new Claim("sub", "attacker-sub"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter")
        }));

        var localAdmin = new AdaptorUser { Id = 1, Username = "admin", UserType = AdaptorUserType.Default };
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("attacker-sub"))
            .ReturnsAsync((AdaptorUser?)null);
        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("admin"))
            .ReturnsAsync(localAdmin);

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var act = () => provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        await act.Should().ThrowAsync<AuthenticationTypeException>();
        localAdmin.IdpSub.Should().BeNull();
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenNoPrincipal_DoesNotDecodeRawToken()
    {
        // Unsigned token (alg "none") with a "sub" and username claim; must be ignored.
        // Built at run time so that no token literal is stored in the repository.
        static string Segment(string json) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var unsignedToken = $"{Segment("{\"alg\":\"none\"}")}.{Segment("{\"sub\":\"x\",\"preferred_username\":\"admin\"}")}.";

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var act = () => provider.ResolveAndSyncUserAsync(null, unsignedToken, _mockUnitOfWork.Object, _mockLogger.Object);

        await act.Should().ThrowAsync<AuthenticationTypeException>();
    }

    #endregion

    #region OpenIdClaims Role & Project Synchronization Tests

    [Theory]
    [InlineData("/hpda/heappe-proj01-Submitter", "proj01", AdaptorUserRoleType.Submitter)]
    [InlineData("/heappe/proj01-Manager", "proj01", AdaptorUserRoleType.Manager)]
    [InlineData("/heappe-proj01-Reporter", "proj01", AdaptorUserRoleType.Reporter)]
    [InlineData("/projects/PROJECT-00/Submitter", "PROJECT-00", AdaptorUserRoleType.Submitter)]
    [InlineData("/dss/PROJECT-01/Manager", "PROJECT-01", AdaptorUserRoleType.Manager)]
    public async Task ResolveAndSyncUserAsync_PrefixedGroupConventions_AssignsExpectedProjectAndRole(
        string groupClaim, string expectedProject, AdaptorUserRoleType expectedRole)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "testuser"),
            new Claim("groups", groupClaim)
        }));

        SetupMockProjectAndGroup(expectedProject, 10, 20);

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "testuser",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("testuser"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.AdaptorUserUserGroupRoles.Should().ContainSingle(r =>
            r.AdaptorUserGroupId == 20 &&
            r.AdaptorUserRoleId == (long)expectedRole &&
            !r.IsDeleted);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_MultipleGroups_AssignsMultipleRoles()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "testuser01"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter"),
            new Claim("groups", "/hpda/heappe-proj01-Manager")
        }));

        SetupMockProjectAndGroup("proj01", 101, 201);

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "testuser01",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("testuser01"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.AdaptorUserUserGroupRoles.Should().HaveCount(2);
        user.AdaptorUserUserGroupRoles.Should().Contain(r => r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Submitter && !r.IsDeleted);
        user.AdaptorUserUserGroupRoles.Should().Contain(r => r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Manager && !r.IsDeleted);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_CustomNotationPattern_MapsProjectAndRoleCorrectly()
    {
        OpenIdClaimsConfiguration.NotationPattern = "/{root}/heappe-{project}-{role}";

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "testuser"),
            new Claim("groups", "/customroot/heappe-myproject-Manager")
        }));

        SetupMockProjectAndGroup("myproject", 10, 20);

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "testuser",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("testuser"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.AdaptorUserUserGroupRoles.Should().ContainSingle(r =>
            r.AdaptorUserGroupId == 20 &&
            r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Manager &&
            !r.IsDeleted);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_RoleMappingAliases_MapsConfiguredAliases()
    {
        OpenIdClaimsConfiguration.RoleMapping["member"] = new List<string> { "Submitter", "Reporter" };

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "testuser"),
            new Claim("groups", "/projects/proj01/member")
        }));

        SetupMockProjectAndGroup("proj01", 10, 20);

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "testuser",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("testuser"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.AdaptorUserUserGroupRoles.Should().HaveCount(2);
        user.AdaptorUserUserGroupRoles.Should().Contain(r => r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Submitter && !r.IsDeleted);
        user.AdaptorUserUserGroupRoles.Should().Contain(r => r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Reporter && !r.IsDeleted);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_AssignToAllActiveProjects_AssignsDefaultRolesToAllActiveProjects()
    {
        OpenIdClaimsConfiguration.AssignToAllActiveProjects = true;
        OpenIdClaimsConfiguration.DefaultRoles = new List<string> { "Submitter", "Reporter" };

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "testuser")
        }));

        var p1 = new Project { Id = 10, Name = "P1", AccountingString = "P1", StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) };
        var p2 = new Project { Id = 20, Name = "P2", AccountingString = "P2", StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(1) };
        _mockProjectRepo.Setup(r => r.GetAllActiveProjectsAsync()).ReturnsAsync(new List<Project> { p1, p2 });

        var g1 = new AdaptorUserGroup { Id = 101, ProjectId = 10, Name = "G1" };
        var g2 = new AdaptorUserGroup { Id = 102, ProjectId = 20, Name = "G2" };
        _mockGroupRepo.Setup(r => r.GetAllWithAdaptorUserGroupsAndActiveProjectsAsync()).ReturnsAsync(new List<AdaptorUserGroup> { g1, g2 });

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "testuser",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("testuser"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.AdaptorUserUserGroupRoles.Should().HaveCount(4); // 2 projects * 2 default roles
        user.AdaptorUserUserGroupRoles.Should().Contain(r => r.AdaptorUserGroupId == 101 && r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Submitter);
        user.AdaptorUserUserGroupRoles.Should().Contain(r => r.AdaptorUserGroupId == 101 && r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Reporter);
        user.AdaptorUserUserGroupRoles.Should().Contain(r => r.AdaptorUserGroupId == 102 && r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Submitter);
        user.AdaptorUserUserGroupRoles.Should().Contain(r => r.AdaptorUserGroupId == 102 && r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Reporter);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_OptimisticCheck_WhenRolesUnchanged_SkipsDbSave()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "testuser"),
            new Claim("groups", "/hpda/heappe-proj01-Submitter")
        }));

        var (_, group) = SetupMockProjectAndGroup("proj01", 10, 20);

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "testuser",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };
        existingUser.CreateSpecificUserRoleForUser(group, AdaptorUserRoleType.Submitter);

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("testuser"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        // SaveAsync should NOT be called for roles because roles were already identical
        _mockUnitOfWork.Verify(u => u.SaveAsync(), Times.Never);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenRolesChanged_RevokesOldRoleAndAssignsNewRole()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "testuser"),
            new Claim("groups", "/hpda/heappe-proj01-Manager")
        }));

        var (_, group) = SetupMockProjectAndGroup("proj01", 10, 20);

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "testuser",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };
        // Currently has Submitter
        existingUser.CreateSpecificUserRoleForUser(group, AdaptorUserRoleType.Submitter);

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("testuser"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        // Submitter should now be marked IsDeleted
        var submitterRole = user.AdaptorUserUserGroupRoles.First(r => r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Submitter);
        submitterRole.IsDeleted.Should().BeTrue();

        // Manager should be active
        var managerRole = user.AdaptorUserUserGroupRoles.First(r => r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Manager);
        managerRole.IsDeleted.Should().BeFalse();

        _mockUnitOfWork.Verify(u => u.SaveAsync(), Times.Once);
    }

    [Fact]
    public async Task ResolveAndSyncUserAsync_WhenNoMatchingProjects_ThrowsAuthenticationTypeException()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "testuser"),
            new Claim("groups", "/hpda/heappe-unknownProject-Submitter")
        }));

        SetupMockProjectAndGroup("otherProject", 10, 20);

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "testuser",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("testuser"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new OpenIdClaimsUserRoleSourceProvider();
        var act = () => provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        await act.Should().ThrowAsync<AuthenticationTypeException>();
    }

    #endregion

    #region DatabaseUserRoleSourceProvider Tests

    [Fact]
    public async Task DatabaseProvider_WhenUserExistsWithRoles_ReturnsUserWithoutModifyingRoles()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "dbuser")
        }));

        var group = new AdaptorUserGroup { Id = 50, Name = "DbGroup" };
        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "dbuser",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>()
        };
        existingUser.CreateSpecificUserRoleForUser(group, AdaptorUserRoleType.Submitter);

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("dbuser"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new DatabaseUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.Should().BeSameAs(existingUser);
        user.AdaptorUserUserGroupRoles.Should().ContainSingle(r => !r.IsDeleted);
        _mockUnitOfWork.Verify(u => u.SaveAsync(), Times.Never);
    }

    [Fact]
    public async Task DatabaseProvider_WhenAllowUnassignedUsersFalseAndNoRoles_ThrowsAuthenticationTypeException()
    {
        DatabaseSourceConfiguration.AllowUnassignedUsers = false;

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "unassigned_user")
        }));

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "unassigned_user",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>() // No roles
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("unassigned_user"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new DatabaseUserRoleSourceProvider();
        var act = () => provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        await act.Should().ThrowAsync<AuthenticationTypeException>();
    }

    [Fact]
    public async Task DatabaseProvider_WhenAllowUnassignedUsersTrueAndNoRoles_Succeeds()
    {
        DatabaseSourceConfiguration.AllowUnassignedUsers = true;

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "unassigned_user")
        }));

        var existingUser = new AdaptorUser
        {
            Id = 1,
            Username = "unassigned_user",
            AdaptorUserUserGroupRoles = new List<AdaptorUserUserGroupRole>() // No roles
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("unassigned_user"))
            .ReturnsAsync(existingUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { existingUser.IdpSub = "test-sub"; return existingUser; });

        var provider = new DatabaseUserRoleSourceProvider();
        var user = await provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        user.Should().BeSameAs(existingUser);
    }

    [Fact]
    public async Task DatabaseProvider_WhenUserBlocked_ThrowsUnauthorizedAccessException()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", "test-sub"),
            new Claim("preferred_username", "blocked_user")
        }));

        var blockedUser = new AdaptorUser
        {
            Id = 1,
            Username = "blocked_user",
            IsBlocked = true
        };

        _mockUserRepo.Setup(r => r.GetByNameIgnoreQueryFiltersAsync("blocked_user"))
            .ReturnsAsync(blockedUser);
        _mockUserRepo.Setup(r => r.GetByIdpSubIgnoreQueryFiltersAsync("test-sub"))
            .ReturnsAsync(() => { blockedUser.IdpSub = "test-sub"; return blockedUser; });

        var provider = new DatabaseUserRoleSourceProvider();
        var act = () => provider.ResolveAndSyncUserAsync(principal, null, _mockUnitOfWork.Object, _mockLogger.Object);

        await act.Should().ThrowAsync<UnauthorizedAccessException>()
            .WithMessage("*blocked*");
    }

    #endregion

    private (Project Project, AdaptorUserGroup Group) SetupMockProjectAndGroup(string projectName, long projectId, long groupId)
    {
        var project = new Project
        {
            Id = projectId,
            Name = projectName,
            AccountingString = projectName,
            StartDate = DateTime.UtcNow.AddDays(-10),
            EndDate = DateTime.UtcNow.AddDays(10)
        };

        var group = new AdaptorUserGroup
        {
            Id = groupId,
            ProjectId = projectId,
            Name = $"Group-{projectName}",
            Project = project
        };

        _mockProjectRepo.Setup(r => r.GetAllActiveProjectsAsync())
            .ReturnsAsync(new List<Project> { project });

        _mockGroupRepo.Setup(r => r.GetAllWithAdaptorUserGroupsAndActiveProjectsAsync())
            .ReturnsAsync(new List<AdaptorUserGroup> { group });

        return (project, group);
    }

    private static ClaimsPrincipal PrincipalWith(params (string Type, string Value)[] claims)
    {
        return new ClaimsPrincipal(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "introspection"));
    }

    [Fact]
    public void ResolveSubject_WithoutConfiguredClaim_ReturnsTokenSub()
    {
        var principal = PrincipalWith(("sub", "pat-sub"), ("heappe_test_obo", "user-sub"));

        ExternalIdentityLinker.ResolveSubject(principal, _mockLogger.Object, "[test]").Should().Be("pat-sub");
    }

    [Fact]
    public void ResolveSubject_WithClaimAndAllowedClients_ReturnsOnBehalfOfSub()
    {
        UserRoleSourceConfiguration.OnBehalfOfClaim = "heappe_test_obo";
        JwtTokenIntrospectionConfiguration.AllowedClientIds = new List<string> { "portal" };
        var principal = PrincipalWith(("sub", "pat-sub"), ("heappe_test_obo", "user-sub"));

        ExternalIdentityLinker.ResolveSubject(principal, _mockLogger.Object, "[test]").Should().Be("user-sub");
    }

    [Fact]
    public void ResolveSubject_WithJsonClaimPath_ReturnsNestedSub()
    {
        UserRoleSourceConfiguration.OnBehalfOfClaim = "heappe_test_obo.sub";
        JwtTokenIntrospectionConfiguration.AllowedClientIds = new List<string> { "portal" };
        var principal = PrincipalWith(("sub", "pat-sub"), ("heappe_test_obo", "{\"sub\":\"user-sub\",\"name\":\"x\"}"));

        ExternalIdentityLinker.ResolveSubject(principal, _mockLogger.Object, "[test]").Should().Be("user-sub");
    }

    [Fact]
    public void ResolveSubject_WhenTokenHasNoOnBehalfOfClaim_ReturnsTokenSub()
    {
        UserRoleSourceConfiguration.OnBehalfOfClaim = "heappe_test_obo";
        var principal = PrincipalWith(("sub", "user-sub"));

        ExternalIdentityLinker.ResolveSubject(principal, _mockLogger.Object, "[test]").Should().Be("user-sub");
    }

    [Fact]
    public void ResolveSubject_WithClaimButNoAllowedClients_RefusesToken()
    {
        UserRoleSourceConfiguration.OnBehalfOfClaim = "heappe_test_obo";
        var principal = PrincipalWith(("sub", "pat-sub"), ("heappe_test_obo", "user-sub"));

        var act = () => ExternalIdentityLinker.ResolveSubject(principal, _mockLogger.Object, "[test]");

        act.Should().Throw<AuthenticationTypeException>();
    }
}
