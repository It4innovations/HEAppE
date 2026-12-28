using System;
using System.Security.Claims;
using System.Text.Json;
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
///     Links external (OIDC) identities to HEAppE accounts. An account is found only by the subject of the
///     validated token: the configured on-behalf-of claim (<c>UserRoleSource:OnBehalfOfClaim</c>) when the
///     token carries it, otherwise <c>sub</c>. Username and e-mail are never used to find an account.
/// </summary>
public static class ExternalIdentityLinker
{
    /// <summary>
    ///     Returns the account linked to the subject, or null when there is none and a new account may be
    ///     created. Throws when the token has no subject, or when the username of an unknown subject is
    ///     already used by another account (it can neither be linked nor registered again).
    /// </summary>
    public static async Task<AdaptorUser?> FindUserAsync(
        string? subject,
        string? username,
        IUnitOfWork unitOfWork,
        ILogger logger,
        string logPrefix)
    {
        if (!HasSubject(subject))
        {
            logger.LogWarning($"{logPrefix} Token has no subject (sub) claim; refusing to resolve a user.");
            throw new AuthenticationTypeException("InvalidToken");
        }

        var user = await unitOfWork.AdaptorUserRepository.GetByIdpSubIgnoreQueryFiltersAsync(subject);
        if (user != null)
        {
            // The lookup ignores the soft-delete filter so that a deleted account is not registered
            // again under the same subject. A deleted account must not sign in.
            if (user.IsDeleted)
            {
                logger.LogWarning($"{logPrefix} Account Id '{user.Id}' linked to IdP sub '{LogSanitizer.Sanitize(subject)}' is deleted; access was rejected.");
                throw new AuthenticationTypeException("InvalidToken");
            }

            return user;
        }

        var byName = string.IsNullOrEmpty(username)
            ? null
            : await unitOfWork.AdaptorUserRepository.GetByNameIgnoreQueryFiltersAsync(username);
        if (byName == null) return null;

        logger.LogWarning($"{logPrefix} No account is linked to IdP sub '{LogSanitizer.Sanitize(subject)}' and its username belongs to account Id '{byName.Id}'; accounts are linked by subject only.");
        throw new AuthenticationTypeException("ExternalIdentityConflict", username);
    }

    /// <summary>
    ///     Returns the subject that identifies the user of a validated token: the value of the configured
    ///     on-behalf-of claim (<c>UserRoleSource:OnBehalfOfClaim</c>) when the token carries it, otherwise
    ///     the <c>sub</c> claim. Only a principal produced by token introspection may be passed in.
    /// </summary>
    public static string? ResolveSubject(ClaimsPrincipal? principal, ILogger logger, string logPrefix)
    {
        var tokenSub = principal?.FindFirst("sub")?.Value
                       ?? principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        var claimPath = UserRoleSourceConfiguration.OnBehalfOfClaim;
        if (principal == null || string.IsNullOrWhiteSpace(claimPath)) return tokenSub;

        var onBehalfOfSub = ReadClaim(principal, claimPath.Trim());
        if (!HasSubject(onBehalfOfSub)) return tokenSub;

        // Whoever may issue this claim can act as any user, so it is trusted only from the clients
        // that the operator listed. Without the list the token is refused rather than mapped to
        // the identity in its sub.
        var allowedClients = JwtTokenIntrospectionConfiguration.AllowedClientIds;
        if (allowedClients == null || allowedClients.Count == 0)
        {
            logger.LogError($"{logPrefix} The token carries the on-behalf-of claim '{LogSanitizer.Sanitize(claimPath)}', but JwtTokenIntrospectionConfiguration:AllowedClientIds is empty; the token is refused.");
            throw new AuthenticationTypeException("InvalidToken");
        }

        logger.LogInformation($"{logPrefix} Token of sub '{LogSanitizer.Sanitize(tokenSub)}' acts on behalf of sub '{LogSanitizer.Sanitize(onBehalfOfSub)}'.");
        return onBehalfOfSub;
    }

    /// <summary>
    ///     Reads a claim by name. "name.property" reads a string property of a claim whose value is a JSON object.
    /// </summary>
    private static string? ReadClaim(ClaimsPrincipal principal, string claimPath)
    {
        var direct = principal.FindFirst(claimPath)?.Value;
        if (!string.IsNullOrWhiteSpace(direct)) return direct.Trim();

        var separator = claimPath.IndexOf('.');
        if (separator <= 0 || separator == claimPath.Length - 1) return null;

        var json = principal.FindFirst(claimPath[..separator])?.Value;
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            using var document = JsonDocument.Parse(json);
            var element = document.RootElement;
            foreach (var property in claimPath[(separator + 1)..].Split('.'))
            {
                if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out element))
                    return null;
            }

            return element.ValueKind == JsonValueKind.String ? element.GetString()?.Trim() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool HasSubject(string? idpSub)
    {
        return !string.IsNullOrWhiteSpace(idpSub) && idpSub != Guid.Empty.ToString();
    }
}
