using System;
using System.Collections.Generic;
using System.Data.SqlTypes;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HEAppE.BusinessLogicTier;
using HEAppE.BusinessLogicTier.AuthMiddleware;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using HEAppE.BusinessLogicTier.Factory;
using HEAppE.BusinessLogicTier.Logic.UserAndLimitationManagement;
using HEAppE.DataAccessTier.Factory.UnitOfWork;
using HEAppE.DataAccessTier.UnitOfWork;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.BusinessLogicTier.Configuration;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Authentication;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.Exceptions.External;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.ExtModels.JobManagement.Converts;
using HEAppE.ExtModels.UserAndLimitationManagement.Converts;
using HEAppE.ExtModels.UserAndLimitationManagement.Models;
using HEAppE.OpenStackAPI.Configuration;
using HEAppE.Services.UserOrg;
using HEAppE.Utils;
using SshCaAPI;
using HEAppE.Services.Expirio;

namespace HEAppE.ServiceTier.UserAndLimitationManagement;

public class UserAndLimitationManagementService : IUserAndLimitationManagementService
{
    private ISshCertificateAuthorityService _sshCertificateAuthorityService;
    private readonly IHttpContextKeys _httpContextKeys = null;
    private readonly IUserOrgService _userOrgService = null;
    private readonly IExpirioService _expirioService = null;

    public UserAndLimitationManagementService(IMemoryCache memoryCache, IUserOrgService userOrgService, ISshCertificateAuthorityService sshCertificateAuthorityService, 
                                              IHttpContextKeys httpContextKeys, IExpirioService expirioService, ILogger logger)
    {
        _sshCertificateAuthorityService = sshCertificateAuthorityService ?? throw new ArgumentNullException(nameof(sshCertificateAuthorityService));
        _httpContextKeys = httpContextKeys ?? throw new ArgumentNullException(nameof(httpContextKeys));
        _cacheProvider = memoryCache;
        _userOrgService = userOrgService;
        _logger = logger;
        _expirioService = expirioService;
    }

    public async Task<string> AuthenticateUserAsync(AuthenticationCredentialsExt credentials)
    {
        AuthenticationCredentials credentialsIn;
        if (credentials is PasswordCredentialsExt)
        {
            credentialsIn = new PasswordCredentials
            {
                Username = credentials.Username,
                Password = ((PasswordCredentialsExt)credentials).Password
            };
        }
        else if (credentials is DigitalSignatureCredentialsExt)
        {
            credentialsIn = new DigitalSignatureCredentials
            {
                Username = credentials.Username,
                DigitalSignature = Array.ConvertAll(((DigitalSignatureCredentialsExt)credentials).DigitalSignature,
                    b => unchecked((byte)b)),
                SignedContent = StringUtils.CombineContentWithSalt(credentials.Username)
            };
        }
        else if (credentials is OpenIdCredentialsExt openIdCredentials)
        {
            //Username is extracted from the access_token later.
            credentialsIn = new OpenIdCredentials
            {
                OpenIdAccessToken = openIdCredentials.OpenIdAccessToken
            };
        }
        else if (credentials is LexisCredentialsExt lexisCredentialsExt)
        {
            //Username is extracted from the access_token later.
            credentialsIn = new LexisCredentials
            {
                OpenIdLexisAccessToken = lexisCredentialsExt.OpenIdAccessToken
            };
        }
        else
        {
            var message =
                $"Credentials of class {credentials.GetType().Name} are not supported. Change the HEAppE.ServiceTier.UserAndLimitationManagementService.AuthenticateUser() method to add support for additional credential types.";
            _logger.LogError(message);
            throw new ArgumentException(message);
        }

        var result = string.Empty;
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var userLogic =
                LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            result = await userLogic.AuthenticateUserAsync(credentialsIn);
            if (!string.IsNullOrEmpty(result))
            { 
                if (string.IsNullOrEmpty(credentials.Username))
                {
                    credentials.Username = credentialsIn.Username;
                }
                _logger.LogInformation("User authenticated successfully.");
            }
        }
        return result;
    }

    public async Task<OpenStackApplicationCredentialsExt> AuthenticateUserToOpenStackAsync(
        AuthenticationCredentialsExt credentials, long projectId)
    {
        if (credentials is OpenIdCredentialsExt openIdCredentials)
            using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
            {
                var userLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
                var user = await userLogic.AuthenticateUserToOpenIdAsync(new OpenIdCredentials
                {
                    OpenIdAccessToken = openIdCredentials.OpenIdAccessToken
                });

                var memoryCacheKey = StringUtils.CreateIdentifierHash(
                    new List<string>
                    {
                        user.Id.ToString(),
                        projectId.ToString(),
                        nameof(AuthenticateUserToOpenStackAsync)
                    }
                );

                if (_cacheProvider.TryGetValue(memoryCacheKey, out OpenStackApplicationCredentialsExt value))
                {
                    _logger.LogInformation($"Using Memory Cache to get value for key.");
                    return value;
                }

                _logger.LogInformation($"Reloading Memory Cache value for key.");
                var appCreds = await userLogic.AuthenticateOpenIdUserToOpenStackAsync(user, projectId);
                _cacheProvider.Set(memoryCacheKey, appCreds.ConvertIntToExt(),
                    TimeSpan.FromSeconds(OpenStackSettings.OpenStackSessionExpiration));
                return appCreds.ConvertIntToExt();
            }

        throw new AuthenticationTypeException("OpenId-NotSupportedAuthentication", credentials.GetType().Name);
    }

    public IEnumerable<ProjectResourceUsageExt> CurrentUsageAndLimitationsForCurrentUserByProject(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var (loggedUser, projects) =
                GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Reporter, _expirioService);
            var userLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return userLogic.CurrentUsageAndLimitationsForUserByProject(loggedUser, projects)
                .Select(s => s.ConvertIntToExt());
        }
    }

    public IEnumerable<ProjectReferenceExt> ProjectsForCurrentUser(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var (loggedUser, projects) =
                GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, _logger, AdaptorUserRoleType.Reporter, _expirioService);
            var userLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            return userLogic.ProjectsForCurrentUser(loggedUser, projects).Select(p => p.ConvertIntToExt());
        }
    }

    public bool ValidateUserPermissions(string sessionCode, AdaptorUserRoleType requestedRole)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            // The Administrator role is requested only for instance-wide operations
            var (loggedUser, _) = requestedRole == AdaptorUserRoleType.Administrator
                ? GetValidatedInstanceAdministrator(sessionCode, unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _logger, _expirioService)
                : GetValidatedUserForSessionCode(sessionCode, unitOfWork, _userOrgService,  _sshCertificateAuthorityService, _httpContextKeys, _logger, requestedRole, _expirioService);
            return loggedUser is not null;
        }
    }

    public AdaptorUserExt GetCurrentUserInfo(string sessionCode)
    {
        using (var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(_logger))
        {
            var userLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, _userOrgService, _sshCertificateAuthorityService, _httpContextKeys, _expirioService, _logger);
            var loggedUser = AuthenticateUser(sessionCode, userLogic, _httpContextKeys);
            return loggedUser.ConvertIntToExt();
        }
    }

    public static AdaptorUser AuthenticateUser(string sessionCode, IUserAndLimitationManagementLogic authLogic, IHttpContextKeys httpContextKeys)
    {
        var isSessionCodeEmpty = string.IsNullOrEmpty(sessionCode) || string.Equals(sessionCode, "HEADER-AUTH-NEEDED", StringComparison.OrdinalIgnoreCase);

        if (httpContextKeys?.Context?.CurrentUser != null && isSessionCodeEmpty)
        {
            if (httpContextKeys.Context.CurrentUser.IsBlocked || httpContextKeys.Context.CurrentUser.IsDeleted)
                throw new UnauthorizedAccessException("Unauthorized");

            return httpContextKeys.Context.CurrentUser;
        }

        if ((JwtTokenIntrospectionConfiguration.IsEnabled || LexisAuthenticationConfiguration.UseBearerAuth) && isSessionCodeEmpty)
        {
            if (httpContextKeys.Context.AdaptorUserId <= 0)
                throw new UnauthorizedAccessException("Unauthorized");

            var userFromContext = authLogic.GetUserById(httpContextKeys.Context.AdaptorUserId);
            if (userFromContext == null || userFromContext.IsBlocked || userFromContext.IsDeleted)
                throw new UnauthorizedAccessException("Unauthorized");

            return userFromContext;
        }

        if (isSessionCodeEmpty)
        {
            if (httpContextKeys?.Context?.AdaptorUserId > 0)
            {
                var userFromContext = authLogic.GetUserById(httpContextKeys.Context.AdaptorUserId);
                if (userFromContext == null || userFromContext.IsBlocked || userFromContext.IsDeleted)
                    throw new UnauthorizedAccessException("Unauthorized");

                return userFromContext;
            }
            
            throw new UnauthorizedAccessException("Unauthorized");
        }

        var user = authLogic.GetUserForSessionCode(sessionCode);
        if (user == null)
            throw new UnauthorizedAccessException("Unauthorized");

        return user;
    }

    public static AdaptorUser GetValidatedUserForSessionCode(
        string sessionCode, IUnitOfWork unitOfWork, IUserOrgService userOrgService, 
        ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys,  ILogger logger,
        AdaptorUserRoleType requiredUserRole, long projectId, IExpirioService expirioService, bool overrideProjectValidityCheck = false)
    {
        var authLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger);
        var loggedUser = AuthenticateUser(sessionCode, authLogic, httpContextKeys);
        if (loggedUser == null)
        {
            throw new UnauthorizedAccessException("Unauthorized");
        }

        CheckUserRoleForProject(logger, loggedUser, requiredUserRole, projectId, overrideProjectValidityCheck);
        return loggedUser;
    }

    public static (AdaptorUser, IEnumerable<Project> projects) GetValidatedUserForSessionCode(
        string sessionCode, IUnitOfWork unitOfWork, IUserOrgService userOrgService, 
        ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, ILogger logger,
        AdaptorUserRoleType allowedRole, IExpirioService expirioService, bool overrideProjectValidityCheck = false)
    {
        var authLogic = LogicFactory.GetLogicFactory().CreateUserAndLimitationManagementLogic(unitOfWork, userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger);
        var loggedUser = AuthenticateUser(sessionCode, authLogic, httpContextKeys);

        if (loggedUser == null)
        {
            throw new UnauthorizedAccessException("Unauthorized");
        }

        var now = DateTime.UtcNow;
        var groups = loggedUser.AdaptorUserUserGroupRoles
            .Where(r =>
                !r.IsDeleted &&
                r.AdaptorUserRole != null &&
                r.AdaptorUserRole.ContainedRoleTypes != null &&
                r.AdaptorUserRole.ContainedRoleTypes.Contains(allowedRole) &&
                r.AdaptorUserGroup != null &&
                (r.AdaptorUserGroup.Project == null || !r.AdaptorUserGroup.Project.IsDeleted) &&
                (overrideProjectValidityCheck || (r.AdaptorUserGroup.Project == null || r.AdaptorUserGroup.Project.EndDate >= now))
            ).ToList();
        //check that at least one project is available
        if (!groups.Any())
        {
            throw new InsufficientRoleException("MissingRole", allowedRole.ToString());
        }
        var projects = groups
            .Select(r => r.AdaptorUserGroup.Project)
            .Where(p => p != null)
            .Distinct()
            .ToList();
        
        
        return (loggedUser, projects);
    }

    
    public static (AdaptorUser User, IEnumerable<Project> Projects) GetValidatedUserForSessionCode(
        string sessionCode,
        IUnitOfWork unitOfWork, IUserOrgService userOrgService, ISshCertificateAuthorityService sshCertificateAuthorityService, 
        IHttpContextKeys httpContextKeys, ILogger logger,
        List<AdaptorUserRoleType> allowedRoles,
        IExpirioService expirioService, bool overrideProjectValidityCheck = false)
    {
        var authenticationLogic = LogicFactory.GetLogicFactory()
            .CreateUserAndLimitationManagementLogic(unitOfWork, userOrgService, sshCertificateAuthorityService, httpContextKeys, expirioService, logger);

        var user = AuthenticateUser(sessionCode, authenticationLogic, httpContextKeys);
        if (user == null)
            throw new UnauthorizedAccessException("Unauthorized");

        var now = DateTime.UtcNow;

        var projects = user.AdaptorUserUserGroupRoles
            .Where(role =>
                !role.IsDeleted &&
                role.AdaptorUserGroup != null &&
                role.AdaptorUserGroup.Project != null &&
                !role.AdaptorUserGroup.Project.IsDeleted &&
                (overrideProjectValidityCheck || role.AdaptorUserGroup.Project.EndDate > now) &&
                role.AdaptorUserRole != null &&
                role.AdaptorUserRole.ContainedRoleTypes != null &&
                role.AdaptorUserRole.ContainedRoleTypes
                    .Any(roleType => allowedRoles.Contains(roleType))
            )
            .Select(role => role.AdaptorUserGroup.Project)
            .Distinct()
            .ToList();


        return (user, projects);
    }


    /// <summary>
    ///     Validates the session and requires an administrator of the whole instance
    ///     (see <see cref="RoleAssignmentConfiguration.IsInstanceAdministrator" />).
    /// </summary>
    public static (AdaptorUser User, IEnumerable<Project> Projects) GetValidatedInstanceAdministrator(
        string sessionCode, IUnitOfWork unitOfWork, IUserOrgService userOrgService,
        ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, ILogger logger,
        IExpirioService expirioService)
    {
        var (loggedUser, projects) = GetValidatedUserForSessionCode(sessionCode, unitOfWork, userOrgService,
            sshCertificateAuthorityService, httpContextKeys, logger, AdaptorUserRoleType.Administrator, expirioService, true);
        if (!RoleAssignmentConfiguration.IsInstanceAdministrator(loggedUser))
            throw new InsufficientRoleException("MissingRole", AdaptorUserRoleType.Administrator.ToString());
        return (loggedUser, projects);
    }

    /// <summary>
    ///     Validates the session and requires an administrator of the given project
    ///     or an administrator of the whole instance.
    /// </summary>
    public static AdaptorUser GetValidatedProjectAdministrator(
        string sessionCode, IUnitOfWork unitOfWork, IUserOrgService userOrgService,
        ISshCertificateAuthorityService sshCertificateAuthorityService, IHttpContextKeys httpContextKeys, ILogger logger,
        long? projectId, IExpirioService expirioService)
    {
        var (loggedUser, _) = GetValidatedUserForSessionCode(sessionCode, unitOfWork, userOrgService,
            sshCertificateAuthorityService, httpContextKeys, logger, AdaptorUserRoleType.Administrator, expirioService, true);
        if (!loggedUser.IsAdministratorOfProject(projectId) && !RoleAssignmentConfiguration.IsInstanceAdministrator(loggedUser))
            throw new InsufficientRoleException("MissingRoleForProject", AdaptorUserRoleType.Administrator.ToString(), projectId ?? 0);
        return loggedUser;
    }

    /// <summary>
    ///     Check whether the user has any of the allowed roles to access given functionality.
    /// </summary>
    /// <param name="user">User account with roles.</param>
    /// <param name="requiredUserRole">Allowed user role.</param>
    /// <param name="projectId">Project Id</param>
    /// <exception cref="InsufficientRoleException">
    ///     is thrown when the user doesn't have any role specified by
    ///     <see cref="requiredUserRole" />
    /// </exception>
    /// <exception cref="RequestedObjectDoesNotExistException">is thrown when the specific project does not exist.</exception>
    private static void CheckUserRoleForProject(ILogger logger, AdaptorUser user, AdaptorUserRoleType requiredUserRole, long projectId,
        bool overrideProjectValidityCheck = false)
    {
        var hasRequiredRole = CheckIfUserHasRoleForProject(user, requiredUserRole, projectId, overrideProjectValidityCheck);
        if (!hasRequiredRole)
        {
            using var unitOfWork = UnitOfWorkFactory.GetUnitOfWorkFactory().CreateUnitOfWork(logger);
            var project = unitOfWork.ProjectRepository.GetById(projectId);
            if (project is null || (!overrideProjectValidityCheck && project.EndDate < DateTime.UtcNow))
                throw new RequestedObjectDoesNotExistException("ProjectNotFound");

            throw new InsufficientRoleException("MissingRoleForProject", requiredUserRole.ToString(), projectId);
        }
    }
    
    public static bool CheckIfUserHasRoleForProject(AdaptorUser user, AdaptorUserRoleType requiredUserRole, long projectId,
        bool overrideProjectValidityCheck = false)
    {
        if (projectId == 0)
            return false;
        if (user is null)
        {
            //unauthorized user, no roles
            return false;
        }
        return user.AdaptorUserUserGroupRoles.Any(x =>
            x.AdaptorUserRole != null &&
            x.AdaptorUserRole.ContainedRoleTypes != null &&
            x.AdaptorUserRole.ContainedRoleTypes.Any(a => a == requiredUserRole) &&
            x.AdaptorUserGroup != null &&
            x.AdaptorUserGroup.ProjectId == projectId &&
            x.AdaptorUserGroup.Project != null &&
            !x.AdaptorUserGroup.Project.IsDeleted &&
            (overrideProjectValidityCheck ||
             x.AdaptorUserGroup.Project.EndDate >= DateTime.UtcNow) &&
            !x.IsDeleted);
    }

    #region Instances

    /// <summary>
    ///     Logger
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    ///     Cache provider
    /// </summary>
    private readonly IMemoryCache _cacheProvider;

    #endregion
}