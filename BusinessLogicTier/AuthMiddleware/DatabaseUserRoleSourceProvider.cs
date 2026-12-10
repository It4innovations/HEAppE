using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using HEAppE.DataAccessTier.UnitOfWork;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.Exceptions.External;
using HEAppE.ExternalAuthentication.Configuration;
using HEAppE.Utils;
using Microsoft.Extensions.Logging;

namespace HEAppE.BusinessLogicTier.AuthMiddleware;

/// <summary>
/// User and role provider where identity is validated via OIDC, but projects and roles
/// are managed exclusively by HEAppE administrators in the HEAppE database.
/// </summary>
public class DatabaseUserRoleSourceProvider : IUserRoleSourceProvider
{
    public UserRoleSourceType ProviderType => UserRoleSourceType.Database;

    public async Task<AdaptorUser> ResolveAndSyncUserAsync(
        ClaimsPrincipal? claimsPrincipal,
        string? rawToken,
        IUnitOfWork unitOfWork,
        ILogger logger)
    {
        logger.LogInformation("[DatabaseUserRoleSourceProvider] Resolving user identity for local DB role management.");

        string? username = claimsPrincipal?.FindFirst(ClaimTypes.Name)?.Value
                           ?? claimsPrincipal?.FindFirst("preferred_username")?.Value
                           ?? claimsPrincipal?.FindFirst("username")?.Value;
        string? email = claimsPrincipal?.FindFirst(ClaimTypes.Email)?.Value
                        ?? claimsPrincipal?.FindFirst("email")?.Value;
        string? idpSub = claimsPrincipal?.FindFirst("sub")?.Value
                         ?? claimsPrincipal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrWhiteSpace(username))
        {
            if (!string.IsNullOrWhiteSpace(email))
                username = email;
            else if (!string.IsNullOrWhiteSpace(idpSub))
                username = idpSub;
            else
                throw new AuthenticationTypeException("InvalidToken");
        }

        if (claimsPrincipal == null || !claimsPrincipal.Claims.Any())
        {
            logger.LogWarning("[DatabaseUserRoleSourceProvider] No validated claims principal is available; refusing the request.");
            throw new AuthenticationTypeException("InvalidToken");
        }

        var emailVerified = string.Equals(claimsPrincipal.FindFirst("email_verified")?.Value, "true", StringComparison.OrdinalIgnoreCase);
        var user = await ExternalIdentityLinker.FindUserAsync(idpSub, username, email, emailVerified,
            UserRoleSourceConfiguration.StrictIdentityLinking, unitOfWork, logger, "[DatabaseUserRoleSourceProvider]");

        if (user == null)
        {
            if (!DatabaseSourceConfiguration.AutoCreateUser)
            {
                logger.LogWarning($"[DatabaseUserRoleSourceProvider] User with IdP sub '{LogSanitizer.Sanitize(idpSub)}' does not exist in HEAppE and AutoCreateUser is false.");
                throw new AuthenticationTypeException("UserNotRegisteredInHEAppE", username);
            }

            logger.LogInformation($"[DatabaseUserRoleSourceProvider] Creating new AdaptorUser for IdP sub '{LogSanitizer.Sanitize(idpSub)}'.");
            user = new AdaptorUser
            {
                Username = username,
                Email = email ?? string.Empty,
                IdpSub = idpSub,
                CreatedAt = DateTime.UtcNow,
                ModifiedAt = null,
                UserType = AdaptorUserType.OpenId,
                Synchronize = false,
                IsDeleted = false
            };

            unitOfWork.AdaptorUserRepository.Insert(user);
            await unitOfWork.SaveAsync();
        }
        else if (string.IsNullOrEmpty(user.IdpSub) && ExternalIdentityLinker.HasSubject(idpSub))
        {
            // First sign-in of a pre-provisioned account: bind it to this subject
            user.IdpSub = idpSub;
            user.ModifiedAt = DateTime.UtcNow;
            unitOfWork.AdaptorUserRepository.Update(user);
            await unitOfWork.SaveAsync();
        }

        if (user.IsBlocked)
        {
            logger.LogWarning($"[DatabaseUserRoleSourceProvider] User with Id '{user.Id}' is blocked.");
            throw new UnauthorizedAccessException($"User '{user.Username}' is blocked.");
        }

        // Check if user has active roles if AllowUnassignedUsers is false
        if (!DatabaseSourceConfiguration.AllowUnassignedUsers)
        {
            bool hasRoles = user.AdaptorUserUserGroupRoles.Any(r => !r.IsDeleted);
            if (!hasRoles)
            {
                logger.LogWarning($"[DatabaseUserRoleSourceProvider] User with Id '{user.Id}' has no assigned project roles in HEAppE.");
                throw new AuthenticationTypeException("NoUserGroup", user.Username);
            }
        }

        return user;
    }
}
