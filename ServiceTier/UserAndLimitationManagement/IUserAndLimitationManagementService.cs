using System.Collections.Generic;
using System.Threading.Tasks;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.ExtModels.UserAndLimitationManagement.Models;


namespace HEAppE.ServiceTier.UserAndLimitationManagement;

public interface IUserAndLimitationManagementService
{
    Task<string> AuthenticateUserAsync(AuthenticationCredentialsExt credentials);

    Task<OpenStackApplicationCredentialsExt> AuthenticateUserToOpenStackAsync(AuthenticationCredentialsExt credentials,
        long projectId);

    IEnumerable<ProjectResourceUsageExt> CurrentUsageAndLimitationsForCurrentUserByProject();
    IEnumerable<ProjectReferenceExt> ProjectsForCurrentUser();
    bool ValidateUserPermissions(AdaptorUserRoleType requestedRole);
    AdaptorUserExt GetCurrentUserInfo();
}