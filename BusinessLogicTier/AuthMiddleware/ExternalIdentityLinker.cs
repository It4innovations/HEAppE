using System;
using System.Threading.Tasks;
using HEAppE.DataAccessTier.UnitOfWork;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.Exceptions.External;
using HEAppE.Utils;
using Microsoft.Extensions.Logging;

namespace HEAppE.BusinessLogicTier.AuthMiddleware;

/// <summary>
///     Finds the HEAppE account for an external (OIDC) identity: by its immutable subject (<c>sub</c>),
///     then by username, then by e-mail.
///     In strict mode (<c>UserRoleSource:StrictIdentityLinking</c>) username or e-mail may only link a
///     pre-provisioned external account that has never been bound to a subject; local (password) accounts
///     and accounts bound to another subject are never taken over. Without strict mode such matches are
///     still used, as in previous versions, and a warning is logged.
/// </summary>
public static class ExternalIdentityLinker
{
    /// <summary>
    ///     Returns the linked account, or null when no account exists for this identity and a new one may be created.
    ///     In strict mode throws when the username belongs to an account that this identity must not use.
    /// </summary>
    public static async Task<AdaptorUser?> FindUserAsync(
        string? idpSid,
        string username,
        string? email,
        bool emailVerified,
        bool strict,
        IUnitOfWork unitOfWork,
        ILogger logger,
        string logPrefix)
    {
        if (HasSubject(idpSid))
        {
            var user = await unitOfWork.AdaptorUserRepository.GetByIdpSidIgnoreQueryFiltersAsync(idpSid);
            if (user != null) return user;
        }
        else if (strict)
        {
            logger.LogWarning($"{logPrefix} Token has no subject (sub) claim; refusing to resolve a user.");
            throw new AuthenticationTypeException("InvalidToken");
        }
        else
        {
            logger.LogWarning($"{logPrefix} Token has no subject (sub) claim; the user is resolved by username or e-mail only.");
        }

        var byName = string.IsNullOrEmpty(username)
            ? null
            : await unitOfWork.AdaptorUserRepository.GetByNameIgnoreQueryFiltersAsync(username);
        if (byName != null)
        {
            if (CanLink(byName)) return byName;
            if (strict)
            {
                logger.LogWarning($"{logPrefix} Username of IdP sub '{LogSanitizer.Sanitize(idpSid)}' belongs to account Id '{byName.Id}', which cannot be linked to it.");
                throw new AuthenticationTypeException("ExternalIdentityConflict", username);
            }

            logger.LogWarning($"{logPrefix} Username of IdP sub '{LogSanitizer.Sanitize(idpSid)}' matched account Id '{byName.Id}', a local account or an account bound to another subject; StrictIdentityLinking would refuse this sign-in.");
            return byName;
        }

        if (string.IsNullOrEmpty(email)) return null;
        if (strict && !emailVerified) return null;

        var byEmail = await unitOfWork.AdaptorUserRepository.GetByEmailIgnoreQueryFiltersAsync(email);
        if (byEmail == null || CanLink(byEmail)) return byEmail;
        if (strict) return null;

        logger.LogWarning($"{logPrefix} E-mail of IdP sub '{LogSanitizer.Sanitize(idpSid)}' matched account Id '{byEmail.Id}', a local account or an account bound to another subject; StrictIdentityLinking would not use it.");
        return byEmail;
    }

    public static bool HasSubject(string? idpSid)
    {
        return !string.IsNullOrWhiteSpace(idpSid) && idpSid != Guid.Empty.ToString();
    }

    /// <summary>
    ///     True for an external account that was never bound to a subject. Only such accounts may be linked
    ///     by username or e-mail in strict mode.
    /// </summary>
    public static bool CanLink(AdaptorUser user)
    {
        return string.IsNullOrEmpty(user.IdpSid) && user.UserType != AdaptorUserType.Default;
    }
}
