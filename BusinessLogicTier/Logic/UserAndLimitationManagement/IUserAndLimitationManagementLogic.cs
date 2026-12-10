using System.Collections.Generic;
using System.Threading.Tasks;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Authentication;
using HEAppE.DomainObjects.UserAndLimitationManagement.Wrapper;
using HEAppE.OpenStackAPI.DTO;

namespace HEAppE.BusinessLogicTier.Logic.UserAndLimitationManagement;

public interface IUserAndLimitationManagementLogic
{
    AdaptorUser GetUserForSessionCode(string sessionCode);
    AdaptorUser GetUserById(long id);
    Task<string> AuthenticateUserAsync(AuthenticationCredentials credentials);
    Task<AdaptorUser> AuthenticateUserToOpenIdAsync(OpenIdCredentials credentials);
    Task<ApplicationCredentialsDTO> AuthenticateOpenIdUserToOpenStackAsync(AdaptorUser adaptorUser, long projectId);
    IList<ResourceUsage> GetCurrentUsageAndLimitationsForUser(AdaptorUser loggedUser, IEnumerable<Project> projects);

    IList<ProjectResourceUsage> CurrentUsageAndLimitationsForUserByProject(AdaptorUser loggedUser,
        IEnumerable<Project> projects);

    /// <param name="lexisCredentials">Token used to read the user and roles from UserOrg.</param>
    /// <param name="verifiedSub">
    ///     Subject (<c>sub</c>) of a token that passed introspection in this request, or null. When set, the
    ///     account is matched by it first; never pass a value read from an unverified token.
    /// </param>
    public Task<AdaptorUser> HandleTokenAsApiKeyAuthenticationAsync(LexisCredentials lexisCredentials, string verifiedSub = null);
    bool AuthorizeUserForJobInfo(AdaptorUser loggedUser, SubmittedJobInfo jobInfo, bool isAdminOverride = false);
    bool AuthorizeUserForTaskInfo(AdaptorUser loggedUser, SubmittedTaskInfo taskInfo, bool checkSharedJobInfoAccess = false);
    AdaptorUserGroup GetDefaultSubmitterGroup(AdaptorUser loggedUser, long projectId);
    IEnumerable<ProjectReference> ProjectsForCurrentUser(AdaptorUser loggedUser, IEnumerable<Project> projects);
}