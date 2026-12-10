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
        string? idpSub,
        string username,
        string? email,
        bool emailVerified,
        bool strict,
        IUnitOfWork unitOfWork,
        ILogger logger,
        string logPrefix)
    {
        if (HasSubject(idpSub))
        {
            var user = await unitOfWork.AdaptorUserRepository.GetByIdpSubIgnoreQueryFiltersAsync(idpSub);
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
                logger.LogWarning($"{logPrefix} Username of IdP sub '{LogSanitizer.Sanitize(idpSub)}' belongs to account Id '{byName.Id}', which cannot be linked to it.");
                throw new AuthenticationTypeException("ExternalIdentityConflict", username);
            }

            logger.LogWarning($"{logPrefix} Username of IdP sub '{LogSanitizer.Sanitize(idpSub)}' matched account Id '{byName.Id}', a local account or an account bound to another subject; StrictIdentityLinking would refuse this sign-in.");
            return byName;
        }

        if (string.IsNullOrEmpty(email)) return null;
        if (strict && !emailVerified) return null;

        var byEmail = await unitOfWork.AdaptorUserRepository.GetByEmailIgnoreQueryFiltersAsync(email);
        if (byEmail == null || CanLink(byEmail)) return byEmail;
        if (strict) return null;

        logger.LogWarning($"{logPrefix} E-mail of IdP sub '{LogSanitizer.Sanitize(idpSub)}' matched account Id '{byEmail.Id}', a local account or an account bound to another subject; StrictIdentityLinking would not use it.");
        return byEmail;
    }

    /// <summary>
    ///     Finds the account of a user reported by an external directory (UserOrg). The sub of an introspected
    ///     token is matched first; the subject reported by the directory is only a fallback for accounts linked
    ///     before the token sub became the key and for flows without introspection.
    /// </summary>
    /// <param name="verifiedSub">Sub of a token that passed introspection, or null. Never an unverified value.</param>
    /// <param name="directorySubject">Subject of the user as reported by the external directory.</param>
    public static async Task<AdaptorUser?> FindUserBySubjectsAsync(
        string? verifiedSub,
        string? directorySubject,
        IUnitOfWork unitOfWork,
        ILogger logger,
        string logPrefix)
    {
        bool hasVerifiedSub = HasSubject(verifiedSub);
        if (hasVerifiedSub)
        {
            var bySub = await unitOfWork.AdaptorUserRepository.GetByIdpSubIgnoreQueryFiltersAsync(verifiedSub);
            if (bySub != null) return bySub;
        }

        if (!HasSubject(directorySubject) || directorySubject == verifiedSub) return null;

        var byDirectorySubject = await unitOfWork.AdaptorUserRepository.GetByIdpSubIgnoreQueryFiltersAsync(directorySubject);
        if (byDirectorySubject != null && hasVerifiedSub)
        {
            logger.LogWarning($"{logPrefix} Account Id '{byDirectorySubject.Id}' is linked to subject '{LogSanitizer.Sanitize(directorySubject)}' reported by the directory, which differs from the token sub '{LogSanitizer.Sanitize(verifiedSub)}'; the stored subject is kept.");
        }

        return byDirectorySubject;
    }

    public static bool HasSubject(string? idpSub)
    {
        return !string.IsNullOrWhiteSpace(idpSub) && idpSub != Guid.Empty.ToString();
    }

    /// <summary>
    ///     True for an external account that was never bound to a subject. Only such accounts may be linked
    ///     by username or e-mail in strict mode.
    /// </summary>
    public static bool CanLink(AdaptorUser user)
    {
        return string.IsNullOrEmpty(user.IdpSub) && user.UserType != AdaptorUserType.Default;
    }
}
