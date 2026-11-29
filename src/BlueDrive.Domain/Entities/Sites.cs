using BlueDrive.Domain.Common;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Domain.Entities;

// BlueSite: sites, their requests, navigation, themes, templates and follows (PROMPT_BlueSite_ClaudeCode.md section 5,
// docs/00-quyet-dinh-ky-thuat-bluesite.md). Every table carries tenant_id and the standard audit columns.

/// <summary>Standard columns of every BlueSite table (spec 5): v7 id, tenant, created / updated, soft delete.</summary>
public abstract class TenantEntity : AuditableEntity
{
    public Guid TenantId { get; set; } = StableGuid.Tenant;
    public DateTime? DeletedAt { get; set; }
}

/// <summary>
/// The site part of a Space (1-1). The Space itself (name, description, members, quota, status, trash) stays in the workspace it is
/// projected from; <see cref="SpaceId"/> is that workspace's id.
/// </summary>
public class Site : TenantEntity
{
    public Guid SpaceId { get; set; }
    public SiteType Type { get; set; }
    /// <summary>Lower-case address part: /sites/{alias}. Unique in the tenant, deleted sites included (their address stays reserved until purged).</summary>
    public string UrlAlias { get; set; } = "";
    /// <summary>Earlier aliases: opening one redirects to the current address.</summary>
    public List<string> PreviousAliases { get; set; } = [];
    public SitePrivacy Privacy { get; set; }
    public Guid? HubId { get; set; }
    public bool IsHub { get; set; }
    public bool IsHomeSite { get; set; }
    public bool IsOrgNewsSite { get; set; }
    public Guid? HomePageId { get; set; }
    public Guid? ThemeId { get; set; }
    public Guid? LogoFileId { get; set; }
    /// <summary>jsonb: layout (minimal|compact|standard|extended), background (theme colour or image + overlay, focal point), hideTitle, navigation (horizontal|vertical, cascading|mega).</summary>
    public string Header { get; set; } = "{}";
    /// <summary>jsonb: enabled, layout (simple|extended), displayName, logoFileId (communication sites).</summary>
    public string Footer { get; set; } = "{}";
    /// <summary>jsonb: { "default": "en", "translations": ["vi", …] }.</summary>
    public string Languages { get; set; } = "{}";
    /// <summary>jsonb: timeZone (IANA), locale, firstDayOfWeek, workDays, workStart, workEnd, time24.</summary>
    public string Regional { get; set; } = "{}";
    public Guid? TemplateId { get; set; }
    public SiteLockState LockState { get; set; }
    public Guid? ClassificationLabelId { get; set; }
    public Guid? CreatedFromRequestId { get; set; }
    /// <summary>Node (<c>securables</c>, kind Library) of the "Trang của site" library; its settings row is in <c>library_settings</c>.</summary>
    public Guid PagesLibraryId { get; set; }
    /// <summary>jsonb: page approval flow (spec 6.2.5): { "enabled": bool, "steps": [ { "approverIds": [user ids] } ] }.</summary>
    public string PageApprovalFlow { get; set; } = "{}";
    /// <summary>Folder (a library of the Space) holding the images and videos of the pages ("Tài sản site").</summary>
    public Guid? AssetsLibraryId { get; set; }
}

/// <summary>Request to create a site when the tenant's policy wants an approval (spec 6.1.2, 7.2).</summary>
public class SiteRequest : TenantEntity
{
    public Guid RequesterId { get; set; }
    public SiteType Type { get; set; }
    public string Title { get; set; } = "";
    public string UrlAlias { get; set; } = "";
    public string? Description { get; set; }
    public string? Reason { get; set; }
    public SitePrivacy Privacy { get; set; }
    public string? TemplateCode { get; set; }
    public string Language { get; set; } = "en";
    public string TimeZone { get; set; } = "UTC";
    public Guid? ClassificationLabelId { get; set; }
    public List<Guid> OwnerIds { get; set; } = [];
    public SiteRequestStatus Status { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public Guid? SiteId { get; set; }
}

/// <summary>A link of a site's navigation, footer, hub navigation or the global navigation; up to 3 levels.</summary>
public class NavigationNode : TenantEntity
{
    public NavigationArea Area { get; set; }
    /// <summary>The site (area Site / Footer) or the hub site (area Hub); null for the global navigation.</summary>
    public Guid? SiteId { get; set; }
    public Guid? ParentId { get; set; }
    public string Title { get; set; } = "";
    /// <summary>jsonb: language → title.</summary>
    public string TitleTranslations { get; set; } = "{}";
    public string? Url { get; set; }
    public NavigationTargetKind TargetKind { get; set; }
    public Guid? TargetId { get; set; }
    public bool OpenInNewTab { get; set; }
    /// <summary>Principal ids (groups, units, users) the link is shown to; empty = everyone who sees the site.</summary>
    public List<Guid> Audiences { get; set; } = [];
    public int SortOrder { get; set; }
}

/// <summary>A colour theme: built-in (tenant null) or the organisation's own; hidden themes are not offered to sites.</summary>
public class SiteTheme : AuditableEntity
{
    public Guid? TenantId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>jsonb: primary, accent, background, text, neutral (CSS colours).</summary>
    public string Palette { get; set; } = "{}";
    public bool IsDark { get; set; }
    public bool Hidden { get; set; }
    public DateTime? DeletedAt { get; set; }
}

/// <summary>Site template (site script): a declared list of actions run on a new or an existing site (spec 6.1.3).</summary>
public class SiteTemplate : AuditableEntity
{
    public Guid? TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>The site type it is made for; null = both.</summary>
    public SiteType? Type { get; set; }
    public Guid? ThumbnailFileId { get; set; }
    /// <summary>jsonb array of actions: { "verb": "createLibrary" | "createFolder" | "addNavigationLink" | "applyTheme" | "setHeader" | …, … }.</summary>
    public string Actions { get; set; } = "[]";
    public int Version { get; set; } = 1;
    public bool IsBuiltIn { get; set; }
    public DateTime? DeletedAt { get; set; }
}

/// <summary>One run of a template on a site, with the outcome of each action.</summary>
public class SiteTemplateApplication : TenantEntity
{
    public Guid SiteId { get; set; }
    public Guid TemplateId { get; set; }
    public int Version { get; set; }
    public TemplateApplicationStatus Status { get; set; }
    /// <summary>jsonb array: { "verb", "target", "outcome": "done" | "skipped" | "failed", "message" }.</summary>
    public string Log { get; set; } = "[]";
}

/// <summary>"Theo dõi" a site, a page or a news post.</summary>
public class SiteFollow : TenantEntity
{
    public Guid UserId { get; set; }
    public FollowTargetKind TargetKind { get; set; }
    public Guid TargetId { get; set; }
}

/// <summary>Who may associate sites with a hub (spec 6.7.1, site.hub_permissions); none = anyone who can read the hub.</summary>
public class HubPermission
{
    public Guid HubSiteId { get; set; }
    public Guid PrincipalId { get; set; }
}
