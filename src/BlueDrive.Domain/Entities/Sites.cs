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
    /// <summary>Hub sites: joining waits for the hub's owners, unless one of them joins the site (SP-047).</summary>
    public bool HubRequiresApproval { get; set; }
    /// <summary>Hub sites: the hub's visitors (<see cref="HubVisitor"/>) read the hub and the joined sites that accept them (SP-049).</summary>
    public bool SyncsHubVisitors { get; set; }
    /// <summary>Joined sites: the owners let the hub's visitors read the site. Asked again after joining another hub.</summary>
    public bool AcceptsHubVisitors { get; set; }
    public bool IsHomeSite { get; set; }
    public bool IsOrgNewsSite { get; set; }
    public Guid? HomePageId { get; set; }
    public Guid? ThemeId { get; set; }
    public Guid? LogoFileId { get; set; }
    /// <summary>jsonb: layout (minimal|compact|standard|extended), background (theme colour or image + overlay, focal point), hideTitle, navigation (horizontal|vertical, cascading|mega).</summary>
    public string Header { get; set; } = "{}";
    /// <summary>jsonb: enabled, layout (simple|extended), displayName, logoFileId (communication sites).</summary>
    public string Footer { get; set; } = "{}";
    /// <summary>Managed navigation (SP-284): the site's links are the terms of this set instead of <see cref="NavigationNode"/> rows, which stay for switching back.</summary>
    public Guid? NavigationTermSetId { get; set; }
    /// <summary>jsonb: package (built-in set of fonts), headingFileId, bodyFileId (fonts of the organisation's asset libraries) — SP-025.</summary>
    public string Fonts { get; set; } = "{}";
    /// <summary>jsonb: { "default": "en", "translations": ["vi", …] }.</summary>
    public string Languages { get; set; } = "{}";
    /// <summary>jsonb: timeZone (IANA), locale, firstDayOfWeek, workDays, workStart, workEnd, time24.</summary>
    public string Regional { get; set; } = "{}";
    public Guid? TemplateId { get; set; }
    public SiteLockState LockState { get; set; }
    /// <summary>Restricted access (SP-310): when set, only members of one of these groups get in, whatever else they were granted.</summary>
    public List<Guid> AccessGroupIds { get; set; } = [];
    /// <summary>Restricted discovery (SP-310): the site's content stays out of organisation-wide search, except for people who visited it lately.</summary>
    public bool RestrictDiscovery { get; set; }
    /// <summary>SP-296: devices that are not the organisation's in this site; the stricter of this and the organisation's setting counts.</summary>
    public UnmanagedDeviceAccess UnmanagedDevices { get; set; }
    public Guid? ClassificationLabelId { get; set; }
    public Guid? CreatedFromRequestId { get; set; }
    /// <summary>Node (<c>securables</c>, kind Library) of the "Trang của site" library; its settings row is in <c>library_settings</c>.</summary>
    public Guid PagesLibraryId { get; set; }
    /// <summary>jsonb: page approval flow (spec 6.2.5): { "enabled": bool, "steps": [ { "approverIds": [user ids] } ] }.</summary>
    public string PageApprovalFlow { get; set; } = "{}";
    /// <summary>Folder (a library of the Space) holding the images and videos of the pages ("Tài sản site").</summary>
    public Guid? AssetsLibraryId { get; set; }
    /// <summary>Latest content change, page view or administration in the site (refreshed daily; null = since creation).</summary>
    public DateTime? LastActivityAt { get; set; }
    /// <summary>Lifecycle policies (spec 7.2): when the owners were told the site is inactive / the administrators that it has no owner.</summary>
    public DateTime? InactiveNotifiedAt { get; set; }
    public DateTime? OwnerlessNotifiedAt { get; set; }
    /// <summary>
    /// SP-231: the hidden site holding this person's own lists ("My lists"), at most one per person. It is left out of every listing of sites and
    /// Spaces, for administrators too; null for ordinary sites.
    /// </summary>
    public Guid? PersonalOwnerId { get; set; }
    /// <summary>The BlueID collaboration group this is the site of, at most one site per group; null for ordinary sites.</summary>
    public Guid? GroupId { get; set; }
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

/// <summary>A visitor of a hub (person, group or unit) who also reads the joined sites that accept it (SP-049).</summary>
public class HubVisitor
{
    public Guid HubSiteId { get; set; }
    public Guid PrincipalId { get; set; }
}

/// <summary>A site asking to join a hub that wants an approval (SP-047).</summary>
public class HubJoinRequest : TenantEntity
{
    public Guid SiteId { get; set; }
    public Guid HubSiteId { get; set; }
    public Guid RequesterId { get; set; }
    public SiteRequestStatus Status { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}

/// <summary>
/// An answer shown above the search results (spec 6.8) for its keywords, within its dates and audiences: a bookmark, a question and answer
/// (SP-256: <see cref="Title"/> asks, <see cref="Description"/> answers, the address is optional) or an acronym (<see cref="Title"/>).
/// </summary>
public class SearchBookmark : TenantEntity
{
    public Enums.SearchAnswerKind Kind { get; set; }
    /// <summary>What an acronym stands for.</summary>
    public string? StandsFor { get; set; }
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Description { get; set; }
    public List<string> Keywords { get; set; } = [];
    public List<Guid> Audiences { get; set; } = [];
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
}

/// <summary>A custom search vertical (spec 6.8): kinds of results and extra query words, for the organisation or one site.</summary>
public class SearchVertical : TenantEntity
{
    public Guid? SiteId { get; set; }
    public string Name { get; set; } = "";
    public List<string> Kinds { get; set; } = [];
    public string? QueryTemplate { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A site access review (spec 7.5): the owners receive the list of who has access and confirm it.</summary>
public class SiteAccessReview : TenantEntity
{
    public Guid SiteId { get; set; }
    public Guid? RequestedBy { get; set; }
    public DateTime DueAt { get; set; }
    public AccessReviewStatus Status { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? Note { get; set; }
    /// <summary>jsonb: the access list when the review started.</summary>
    public string Snapshot { get; set; } = "[]";
    public int Entries { get; set; }
}

/// <summary>A library registered as an organisation asset library (spec 7.3): its files are offered to every site in the pickers.</summary>
public class OrgAssetLibrary : TenantEntity
{
    public Guid SiteId { get; set; }
    public Guid LibraryId { get; set; }
    public OrgAssetKind Kind { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>A third-party web part (Phase 10): a manifest and one self-contained HTML document run in a sandboxed iframe of opaque origin.</summary>
public class CustomWebPart : TenantEntity
{
    /// <summary>The manifest's id (reverse-DNS style, unique), e.g. <c>com.contoso.weather</c>.</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string Version { get; set; } = "1.0.0";
    /// <summary>jsonb: the manifest as submitted (properties, default height…).</summary>
    public string Manifest { get; set; } = "{}";
    public string Html { get; set; } = "";
    /// <summary>API scopes the web part declares; its short-lived token carries only these.</summary>
    public List<string> Scopes { get; set; } = [];
    public CustomWebPartStatus Status { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}

/// <summary>A webhook subscription on a list (Phase 10): notified of item changes, signed with a secret shown once; expires (at most 180 days).</summary>
public class ListWebhook : TenantEntity
{
    public Guid ListId { get; set; }
    public string Url { get; set; } = "";
    public string? ClientState { get; set; }
    /// <summary>The HMAC key is derived from the server secret and the subscription id; only this flag says it was shown.</summary>
    public DateTime ExpiresAt { get; set; }
    public int ConsecutiveFailures { get; set; }
    public DateTime? LastDeliveryAt { get; set; }
    public string? LastError { get; set; }
    public DateTime? DisabledAt { get; set; }
}

