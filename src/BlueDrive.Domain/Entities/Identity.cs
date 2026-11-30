using BlueDrive.Domain.Common;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Domain.Entities;

public class Organization : AuditableEntity
{
    public Guid? ParentId { get; set; }
    public Organization? Parent { get; set; }
    public List<Organization> Children { get; set; } = [];
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public OrganizationType Type { get; set; } = OrganizationType.PhongBan;
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Materialized path of ids, e.g. "/{root}/{child}/".</summary>
    public string Path { get; set; } = "/";
    /// <summary>BlueID: an organisational unit of the BlueID directory (id = the BlueID unit id), kept by the directory sync.</summary>
    public bool FromBlueId { get; set; }
    /// <summary>Spec 8.2: Drive quota of new users of the unit (and its sub-units without one), GB.</summary>
    public double? DefaultQuotaGb { get; set; }
}

public class User : AuditableEntity
{
    public string Username { get; set; } = "";
    /// <summary>Encrypted at rest via Data Protection.</summary>
    public string? Email { get; set; }
    /// <summary>Lowercase SHA-256 of the email, used for lookup since Email is encrypted.</summary>
    public string? EmailHash { get; set; }
    public string FullName { get; set; } = "";
    /// <summary>Encrypted at rest via Data Protection.</summary>
    public string? Phone { get; set; }
    public Guid? OrganizationId { get; set; }
    public Organization? Organization { get; set; }
    public string? Position { get; set; }
    /// <summary>
    /// Name, position and username unaccented and lower case, computed and stored by the database (people search reads it with one LIKE
    /// per term instead of unaccenting every row of every search). Never written by the application.
    /// </summary>
    public string? SearchText { get; private set; }
    /// <summary>BlueSite: the person's manager in the directory (org chart web part).</summary>
    public Guid? ManagerId { get; set; }
    public Guid? AvatarFileId { get; set; }
    public string PasswordHash { get; set; } = "";
    public DateTime? PasswordChangedAt { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsLocked { get; set; }
    public DateTime? LockoutEnd { get; set; }
    public int FailedLoginCount { get; set; }
    public bool MustChangePassword { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public long QuotaBytes { get; set; }
    public long UsedBytes { get; set; }
    /// <summary>Bumped on "revoke all access" so outstanding access tokens become invalid.</summary>
    public int SecurityStamp { get; set; }
    /// <summary>Guest from outside (spec 2): invited by email, signs in with a one-time code, sees only what is shared with them.</summary>
    public bool IsGuest { get; set; }
    /// <summary>
    /// BlueID: the licences of the person for this product (claim "lic": "drive.standard", "site.standard"), kept from their tokens and
    /// licence events so a licence can be checked for anyone, not only the signed-in user (IProductEntitlements). Empty with local sign-in.
    /// </summary>
    public List<string> Licenses { get; set; } = [];
    /// <summary>
    /// BlueID: when (the event's <c>toe</c>, UTC) a BlueID event last changed this person's licences, roles or state. A token issued at or
    /// before it carries the older picture and no longer overwrites them (events arrive before the next token).
    /// </summary>
    public DateTime? BlueIdChangedAt { get; set; }
    /// <summary>BlueID: deleted for good at BlueID (user.deleted, permanent): the person's data waits for the offboarding hand-over.</summary>
    public DateTime? BlueIdDeletedAt { get; set; }
    /// <summary>BlueID: a person of the BlueID directory (id = sub), kept by sign-in, events and the directory sync.</summary>
    public bool FromBlueId { get; set; }
    /// <summary>
    /// BlueID: an application of the tenant (client credentials, <c>idtyp = app</c>; id = its service principal) calling the BlueSite public
    /// API (step B6). Not a person: never listed among people, never signs in to the web.
    /// </summary>
    public bool IsApp { get; set; }
    public List<UserRole> UserRoles { get; set; } = [];
    public List<UserGroupMember> GroupMemberships { get; set; } = [];
}

/// <summary>Guest account details (spec 9 "guests"): who invited them, until when the account lives (pushed on every sign-in).</summary>
public class Guest
{
    public Guid UserId { get; set; }
    public Guid? InvitedBy { get; set; }
    public DateTime InvitedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

/// <summary>One-time sign-in code sent by email to a guest (only its hash is kept).</summary>
public class GuestOtp : Entity
{
    public Guid UserId { get; set; }
    public string CodeHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTime? UsedAt { get; set; }
}

public class PasswordHistory : Entity
{
    public Guid UserId { get; set; }
    public string PasswordHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public class UserGroup : AuditableEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>BlueID: a security group of the BlueID directory (id = the BlueID group id), kept by the directory sync.</summary>
    public bool FromBlueId { get; set; }
    public List<UserGroupMember> Members { get; set; } = [];
}

public class UserGroupMember
{
    public Guid GroupId { get; set; }
    public UserGroup? Group { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public DateTime AddedAt { get; set; }
}

public class Role : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsSystem { get; set; }
    /// <summary>Spec 8.2: Drive quota of new users holding the role (the largest of their roles wins over the unit's), GB.</summary>
    public double? DefaultQuotaGb { get; set; }
    public List<RolePermission> Permissions { get; set; } = [];
}

/// <summary>
/// A BlueDrive role given to a group (step B3, BlueID groups): every member — directly or through nested groups — has the role's functions.
/// </summary>
public class GroupRole
{
    public Guid GroupId { get; set; }
    public UserGroup? Group { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
}

public class UserRole
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
}

public class Permission
{
    /// <summary>"module.action", e.g. "doc.upload".</summary>
    public string Code { get; set; } = "";
    public string Module { get; set; } = "";
    public string ModuleName { get; set; } = "";
    public string Action { get; set; } = "";
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
}

public class RolePermission
{
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
    public string PermissionCode { get; set; } = "";
}

public class RefreshToken : Entity
{
    public Guid UserId { get; set; }
    public Guid SessionId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? ReplacedById { get; set; }
}

public class UserSession : Entity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string? Device { get; set; }
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }
    /// <summary>Desktop sync device this session belongs to (long-lived, no idle timeout, revoked with the device).</summary>
    public Guid? DeviceId { get; set; }
}

public class PasswordResetToken : Entity
{
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}
