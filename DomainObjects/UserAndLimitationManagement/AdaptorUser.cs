using HEAppE.DomainObjects.Logging;
using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.DomainObjects.UserAndLimitationManagement.Extensions;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Text;

namespace HEAppE.DomainObjects.UserAndLimitationManagement
{
    [Table("AdaptorUser")]
    public class AdaptorUser : IdentifiableDbEntity, ILogUserIdentification, ISoftDeletableEntity
    {
        [Required]
        [StringLength(250)]
        public string Username { get; set; }

        [StringLength(128)]
        public string Password { get; set; }

        [Column(TypeName = "text")]
        public string PublicKey { get; set; }

        [StringLength(250)]
        public string Email { get; set; }

        [StringLength(250)]
        [Column("IdpSid")]
        public string? IdpSub { get; set; }
        public bool Synchronize { get; set; }

        public bool IsDeleted { get; set; } = false;

        public bool IsBlocked { get; set; } = false;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? ModifiedAt { get; set; }

        [Required]
        public AdaptorUserType UserType { get; set; } = AdaptorUserType.Default;

        public virtual List<AdaptorUserUserGroupRole> AdaptorUserUserGroupRoles { get; set; } = new List<AdaptorUserUserGroupRole>();

        [NotMapped]
        public List<AdaptorUserGroup> Groups => AdaptorUserUserGroupRoles?.Select(g => g.AdaptorUserGroup).ToList();

        /// <summary>
        ///     True when the user holds the role in any group through an assignment that was not removed.
        ///     The role collection can contain soft-deleted rows, so they have to be skipped here.
        /// </summary>
        public bool HasActiveRole(AdaptorUserRoleType roleType)
        {
            return AdaptorUserUserGroupRoles?.Any(r => !r.IsDeleted && r.AdaptorUserRoleId == (long)roleType) ?? false;
        }

        /// <summary>
        ///     True when the user holds the Administrator role through an assignment that was not removed.
        /// </summary>
        public bool IsAdministrator()
        {
            return HasActiveRole(AdaptorUserRoleType.Administrator);
        }

        /// <summary>
        ///     True when the user holds the Administrator role in a group of the given project
        ///     through an assignment that was not removed.
        /// </summary>
        public bool IsAdministratorOfProject(long? projectId)
        {
            if (projectId is null or 0) return false;
            return AdaptorUserUserGroupRoles?.Any(r =>
                !r.IsDeleted &&
                r.AdaptorUserRoleId == (long)AdaptorUserRoleType.Administrator &&
                r.AdaptorUserGroup != null &&
                r.AdaptorUserGroup.ProjectId == projectId) ?? false;
        }

        public string GetLogIdentification()
        {
            if (!string.IsNullOrEmpty(this.Username))
            {
                return Username;
            }
            if (!string.IsNullOrEmpty(this.IdpSub))
            {
                return IdpSub;
            }
            return Id.ToString();
        }

        /// <summary>
        /// Create Specific User Role for User
        /// </summary>
        /// <param name="group">User Group</param>
        /// <param name="roleType">Role</param>
        /// <returns></returns>
        public void CreateSpecificUserRoleForUser(AdaptorUserGroup group, AdaptorUserRoleType roleType)
        {
            long roleId = (long)roleType;
            AdaptorUserUserGroupRole existingRole = AdaptorUserUserGroupRoles
                .FirstOrDefault(f => f.AdaptorUserGroupId == group.Id && f.AdaptorUserRoleId == roleId);

            if (existingRole is null)
            {
                var adaptorUserUserGroupRole = new AdaptorUserUserGroupRole()
                {
                    AdaptorUserId = Id,
                    AdaptorUserGroup = group,
                    AdaptorUserGroupId = group.Id,
                    AdaptorUserRoleId = roleId,
                    IsDeleted = false
                };

                AdaptorUserUserGroupRoles.Add(adaptorUserUserGroupRole);
            }
            else
            {
                existingRole.IsDeleted = false;
            }
        }

        public override string ToString()
        {
            return string.Format("AdaptorUser: Id={0}, Username={1}, IdpSub={2}", Id, Username, IdpSub);
        }
    }
}