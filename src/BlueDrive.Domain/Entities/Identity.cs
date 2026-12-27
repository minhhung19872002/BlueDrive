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
    public bool IsActive { get; set; } = true;
    /// <summary>Last seen with a BlueID token (at most 5 minutes stale).</summary>
    public DateTime? LastLoginAt { get; set; }
    public long QuotaBytes { get; set; }
    public long UsedBytes { get; set; }
    /// <summary>Guest from outside (spec 2): a BlueID guest of the tenant (<c>acct = guest</c>), sees only what is shared with them.</summary>
    public bool IsGuest { get; set; }
    /// <summary>
    /// BlueID: the licences of the person for this product (claim "lic": "drive.standard", "site.standard"), kept from their tokens and
    /// licence events so a licence can be checked for anyone, not only the signed-in user (IProductEntitlements). Empty with local sign-in.
    /// </summary>
    public List<string> Licenses { get; set; } = [];
    /// <summary>Emails the person turned off in "Thông báo" (<c>share</c>: someone shared an item with me). In-app notifications stay.</summary>
    public List<string> EmailOptOuts { get; set; } = [];
    /// <summary>OD-171: the person asked for a morning email of the notifications they have not read (off unless they turn it on).</summary>
    public bool EmailDailyDigest { get; set; }
    /// <summary>When the last daily digest went to this person (a rerun of the job the same day sends nothing).</summary>
    public DateTime? EmailDigestSentAt { get; set; }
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

public class UserGroup : AuditableEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>BlueID: a security group of the BlueID directory (id = the BlueID group id), kept by the directory sync.</summary>
    public bool FromBlueId { get; set; }
    /// <summary>
    /// A BlueID collaboration group (contract 1.84): it has its own site (<see cref="Site.GroupId"/>). Its owners add people by themselves, so it
    /// never carries roles, licences or other rights an administrator gives to security groups.
    /// </summary>
    public bool Collaboration { get; set; }
    /// <summary>Collaboration groups: guests may be members.</summary>
    public bool AllowGuests { get; set; }
    /// <summary>
    /// Collaboration groups: the organisation shows guests no group content (BlueID contract 1.89 <c>guestAccess = false</c>). Guests stay
    /// members and count again when it is lifted; <see cref="AllowGuests"/> only says whether new ones may join.
    /// </summary>
    public bool GuestsBlocked { get; set; }
    /// <summary>Collaboration groups: visibility PUBLIC at BlueID, everyone in the organisation reads the site.</summary>
    public bool OpenToOrganization { get; set; }
    /// <summary>Collaboration groups deleted at BlueID that can still be restored there: their members count for nothing meanwhile.</summary>
    public DateTime? RemovedAt { get; set; }
    /// <summary>Collaboration groups: when the owners were last read from BlueID; null = to be read.</summary>
    public DateTime? OwnersReadAt { get; set; }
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

