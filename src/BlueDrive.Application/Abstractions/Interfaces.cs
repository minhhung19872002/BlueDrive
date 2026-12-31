using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace BlueDrive.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Organization> Organizations { get; }
    // BlueSite
    DbSet<Site> Sites { get; }
    DbSet<SiteRequest> SiteRequests { get; }
    DbSet<NavigationNode> NavigationNodes { get; }
    DbSet<SiteTheme> SiteThemes { get; }
    DbSet<SiteTemplate> SiteTemplates { get; }
    DbSet<SiteTemplateApplication> SiteTemplateApplications { get; }
    DbSet<SiteFollow> SiteFollows { get; }
    DbSet<HubPermission> HubPermissions { get; }
    DbSet<HubVisitor> HubVisitors { get; }
    DbSet<HubJoinRequest> HubJoinRequests { get; }
    DbSet<SearchBookmark> SearchBookmarks { get; }
    DbSet<SiteAccessReview> SiteAccessReviews { get; }
    DbSet<OrgAssetLibrary> OrgAssetLibraries { get; }
    DbSet<CustomWebPart> CustomWebParts { get; }
    DbSet<ListWebhook> ListWebhooks { get; }
    DbSet<SearchVertical> SearchVerticals { get; }
    DbSet<Page> Pages { get; }
    DbSet<PageVersion> PageVersions { get; }
    DbSet<PageLiveUpdate> PageLiveUpdates { get; }
    DbSet<PageLike> PageLikes { get; }
    DbSet<SavedForLater> SavedForLater { get; }
    DbSet<PageApproval> PageApprovals { get; }
    DbSet<PageView> PageViews { get; }
    DbSet<ProductFeedback> ProductFeedback { get; }
    DbSet<NpsAnswer> NpsAnswers { get; }
    DbSet<NpsPerson> NpsPeople { get; }
    DbSet<FileView> FileViews { get; }
    DbSet<NewsDigest> NewsDigests { get; }
    DbSet<NewsDigestSchedule> NewsDigestSchedules { get; }
    DbSet<EventRegistration> EventRegistrations { get; }
    DbSet<SiteList> Lists { get; }
    DbSet<ListItem> ListItems { get; }
    DbSet<ListItemVersion> ListItemVersions { get; }
    DbSet<ListAttachment> ListAttachments { get; }
    DbSet<ListRule> ListRules { get; }
    DbSet<ListForm> ListForms { get; }
    DbSet<ListRuleFiring> ListRuleFirings { get; }
    DbSet<ListVisit> ListVisits { get; }
    DbSet<TermGroup> TermGroups { get; }
    DbSet<ContentType> ContentTypes { get; }
    DbSet<SiteColumn> SiteColumns { get; }
    DbSet<ContentTypeLink> ContentTypeLinks { get; }
    DbSet<FileText> FileTexts { get; }
    DbSet<PictureLabelSet> PictureLabels { get; }
    DbSet<Space> Spaces { get; }
    DbSet<PersonalDrive> PersonalDrives { get; }
    DbSet<Library> Libraries { get; }
    DbSet<Securable> Securables { get; }
    DbSet<Principal> Principals { get; }
    DbSet<PrincipalMembership> PrincipalMemberships { get; }
    DbSet<MembershipVersion> MembershipVersions { get; }
    DbSet<GroupNesting> GroupNestings { get; }
    DbSet<GroupRole> GroupRoles { get; }
    DbSet<BlueIdDeltaToken> BlueIdDeltaTokens { get; }
    DbSet<Tenant> Tenants { get; }
    DbSet<SpaceGroup> SpaceGroups { get; }
    DbSet<SpaceGroupMember> SpaceGroupMembers { get; }
    DbSet<PermissionLevel> PermissionLevels { get; }
    DbSet<AclScope> AclScopes { get; }
    DbSet<AclEntry> AclEntries { get; }
    DbSet<ScopeGrant> ScopeGrants { get; }
    DbSet<AccessRequest> AccessRequests { get; }
    DbSet<User> Users { get; }
    DbSet<UserGroup> UserGroups { get; }
    DbSet<UserGroupMember> UserGroupMembers { get; }
    DbSet<Role> Roles { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<Catalog> Catalogs { get; }
    DbSet<CatalogItem> CatalogItems { get; }
    DbSet<Workspace> Workspaces { get; }
    DbSet<WorkspaceMember> WorkspaceMembers { get; }
    DbSet<Folder> Folders { get; }
    DbSet<StoredFile> Files { get; }
    DbSet<FileVersion> FileVersions { get; }
    DbSet<FileCatalogItem> FileCatalogItems { get; }
    DbSet<UserFavorite> UserFavorites { get; }
    DbSet<RecentItem> RecentItems { get; }
    DbSet<WopiLock> WopiLocks { get; }
    DbSet<DesktopLink> DesktopLinks { get; }
    DbSet<VaultSession> VaultSessions { get; }
    DbSet<PushDevice> PushDevices { get; }
    DbSet<ResourcePermission> ResourcePermissions { get; }
    DbSet<Share> Shares { get; }
    DbSet<ShareLink> ShareLinks { get; }
    DbSet<FolderAlert> FolderAlerts { get; }
    DbSet<QuickAccessPin> QuickAccessPins { get; }
    DbSet<SearchQueryLog> SearchQueryLogs { get; }
    DbSet<LibraryRule> LibraryRules { get; }
    DbSet<ShareLinkMember> ShareLinkMembers { get; }
    DbSet<ShareLinkInvite> ShareLinkInvites { get; }
    DbSet<Shortcut> Shortcuts { get; }
    DbSet<LibrarySettings> LibrarySettings { get; }
    DbSet<SensitivityLabel> SensitivityLabels { get; }
    DbSet<RetentionPolicy> RetentionPolicies { get; }
    DbSet<LegalHold> LegalHolds { get; }
    DbSet<EdiscoveryCase> EdiscoveryCases { get; }
    DbSet<OffboardingRecord> OffboardingRecords { get; }
    DbSet<EmergencyAccess> EmergencyAccesses { get; }
    DbSet<LibraryColumn> LibraryColumns { get; }
    DbSet<FileColumnValue> FileColumnValues { get; }
    DbSet<FolderColumnDefault> FolderColumnDefaults { get; }
    DbSet<DocumentSetValue> DocumentSetValues { get; }
    DbSet<DocumentSetVersion> DocumentSetVersions { get; }
    DbSet<LibraryView> LibraryViews { get; }
    DbSet<LibraryTemplate> LibraryTemplates { get; }
    DbSet<OwnershipTransfer> OwnershipTransfers { get; }
    DbSet<WorkspaceGroupMember> WorkspaceGroupMembers { get; }
    DbSet<Comment> Comments { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<SavedSearch> SavedSearches { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<Alert> Alerts { get; }
    DbSet<SystemSetting> SystemSettings { get; }
    DbSet<TenantSetting> TenantSettings { get; }
    DbSet<BackupJob> BackupJobs { get; }
    DbSet<SupportTicket> SupportTickets { get; }
    DbSet<TicketEvent> TicketEvents { get; }
    DbSet<ChangeLog> ChangeLogs { get; }
    DbSet<SecurityIncident> SecurityIncidents { get; }
    DbSet<IncidentEvent> IncidentEvents { get; }
    DbSet<SystemAnnouncement> SystemAnnouncements { get; }
    DbSet<ReportJob> ReportJobs { get; }
    DbSet<AdminOperation> AdminOperations { get; }
    DbSet<M365Connection> M365Connections { get; }
    DbSet<M365Migration> M365Migrations { get; }
    DbSet<M365Source> M365Sources { get; }
    DbSet<M365Item> M365Items { get; }
    DbSet<CloudConnection> CloudConnections { get; }
    DbSet<CloudMigration> CloudMigrations { get; }
    DbSet<CloudMigrationItem> CloudMigrationItems { get; }
    DbSet<SystemLog> SystemLogs { get; }
    DbSet<ChangeJournalEntry> ChangeJournal { get; }
    DbSet<SuspiciousChange> SuspiciousChanges { get; }
    DbSet<PhotoAlbum> PhotoAlbums { get; }
    DbSet<PhotoAlbumItem> PhotoAlbumItems { get; }
    DbSet<PhotoAlbumMember> PhotoAlbumMembers { get; }
    DbSet<PhotoAlbumGrant> PhotoAlbumGrants { get; }
    DbSet<SyncDevice> Devices { get; }
    DatabaseFacade Database { get; }
    Microsoft.EntityFrameworkCore.ChangeTracking.ChangeTracker ChangeTracker { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// The tenant of this context (step B7). EF adds it to every query by itself; hand-written SQL must say <c>tenant_id = {TenantId}</c>
    /// (checked by <c>RawSqlTenantScanTests</c>).
    /// </summary>
    Guid TenantId { get; }
}

/// <summary>The authenticated caller of the current request (or a system principal in jobs).</summary>
/// <param name="SessionId">Claim <c>sid</c>.</param>
/// <param name="Assurance">Claim <c>acr</c>: how strongly the person proved who they are.</param>
/// <param name="At">Claim <c>auth_time</c>, UTC.</param>
public sealed record SignInInfo(string SessionId, string? Assurance, DateTime At);

public interface ICurrentUser
{
    Guid? UserId { get; }
    string? Username { get; }
    /// <summary>Desktop sync device of the session (claim "did"); null for web/mobile sessions and jobs.</summary>
    Guid? DeviceId => null;
    /// <summary>The product acting for the person (BlueID Token Exchange, claim <c>act.client_id</c>), e.g. <c>bluemail</c>; null otherwise.</summary>
    string? ActingClient => null;
    /// <summary>The person's own sign-in at BlueID; null for jobs, links, app tokens and products acting for them.</summary>
    SignInInfo? SignIn => null;
    /// <summary>BlueID's claim <c>managed_device</c>: whether the sign-in came from a device of the organisation; null = not known.</summary>
    bool? ManagedDevice => null;
    /// <summary>The person is here on a device not known to be the organisation's (OD-086): "not known" counts as "no". False for jobs, links and app tokens.</summary>
    bool OnUnmanagedDevice => false;
    string? Ip { get; }
    string? UserAgent { get; }
    bool IsAuthenticated { get; }
    Guid RequireUserId();
}

/// <summary>
/// Lets a request without a person act for one, for the rest of the request (a file request upload is saved as the person who asked for the
/// files). Only for flows whose own checks decided that person's rights apply.
/// </summary>
public interface IActingUser
{
    void ActAs(Guid userId);
}

/// <summary>
/// The tenant of the current request or job (docs/chuyen-sang-blueid.md 3.7, step B7). With BlueID it comes only from the <c>tid</c> of the
/// token or BFF session — never from configuration or a request parameter; with the built-in sign-in there is one tenant,
/// <see cref="Tenancy.DefaultTenantId"/>. A request without a tenant (anonymous) has none: asking for it throws, it never means "every tenant".
/// </summary>
public interface ITenantContext
{
    bool HasTenant { get; }

    /// <summary>The tenant; throws when there is none.</summary>
    Guid TenantId { get; }
}

/// <summary>
/// Sets the tenant of the current DI scope (step B8c), for platform code that works for one tenant at a time: a BlueID event or directory
/// round of a tenant, a sign-in before its token becomes the request's user. Set once, before the scope reads or writes anything.
/// </summary>
public interface ITenantSwitch
{
    void Use(Guid tenantId);
}

public static class Tenancy
{
    /// <summary>The only tenant of an installation with the built-in sign-in (and of the data that existed before BlueID).</summary>
    /// <remarks>The id the permission model already gave its single tenant (<see cref="Domain.Common.StableGuid.Tenant"/>).</remarks>
    public static readonly Guid DefaultTenantId = Domain.Common.StableGuid.Tenant;

    /// <summary>
    /// Name of EF's tenant query filter. Lifted only where a lookup must cross tenants on purpose — a global code (token hash) that tells
    /// which tenant the request is for, or a platform task — and the tenant of what is found is then checked or carried.
    /// </summary>
    public const string QueryFilter = "tenant";

    /// <summary>A BlueID tenant id (<c>tid</c>) as the tenant id of BlueDrive (<see cref="BlueIdIds"/>).</summary>
    public static Guid? FromBlueId(string? tid) => BlueIdIds.TryParse(tid, out var id) && id != Guid.Empty ? id : null;
}

/// <summary>
/// Identifiers BlueID gives (<c>sub</c>, <c>tid</c>, ids of people/groups/units, <c>sub_id.id</c> of events) are opaque strings, compared
/// whole and case-sensitively (contract docs/05 section 1 rule 4, R14). BlueDrive keeps them in uuid columns, which the contract allows when
/// what is written back and compared is exactly the string BlueID sent: only a string that reads back the same from its Guid (lowercase,
/// hyphenated, as BlueID sends them today) is taken; any other form is refused rather than normalised.
/// </summary>
public static class BlueIdIds
{
    public static bool TryParse(string? value, out Guid id)
    {
        if (Guid.TryParseExact(value, "D", out id) && string.Equals(id.ToString("D"), value, StringComparison.Ordinal)) return true;
        id = Guid.Empty;
        return false;
    }
}

/// <summary>
/// The platform's own tenant (step B8e): its administrators operate the platform — platform settings, the list of tenants. With BlueID, the
/// configured <c>BlueId:TenantId</c>; with the built-in sign-in, the default tenant.
/// </summary>
public sealed record PlatformTenant(Guid Id)
{
    /// <summary>Whether the current request is in the platform tenant (an administrator there is a platform operator).</summary>
    public bool IsCurrent(ITenantContext tenant) => tenant.HasTenant && tenant.TenantId == Id;
}

public sealed class MissingTenantException() : InvalidOperationException("Yêu cầu không gắn với tổ chức nào (thiếu tenant).");

public sealed record TenantInfo(Guid Id, string Name, TenantStatus Status, DateTime CreatedAt, DateTime? ProvisionedAt = null);

/// <summary>Where a tenant's data lives (docs/chuyen-sang-blueid.md 3.8). Today every tenant shares the database and the file store.</summary>
/// <param name="ConnectionString">Null: the shared database.</param>
/// <param name="StoragePrefix">Prefix of the tenant's objects in the file store ("" for the default tenant: files stored before tenants).</param>
/// <param name="WrappedDataKey">The tenant's data key wrapped by the master key (step B7d); null until then.</param>
public sealed record TenantPlacement(string? ConnectionString, string StoragePrefix, byte[]? WrappedDataKey);

/// <summary>
/// The one place that knows where a tenant is kept (docs/chuyen-sang-blueid.md 3.8): business code never reads connection strings or store
/// paths itself, so a large tenant can later move to its own database or bucket without changing it.
/// </summary>
public interface ITenantStore
{
    ValueTask<TenantInfo?> FindAsync(Guid tenantId, CancellationToken ct);

    /// <summary>The tenant row, created the first time the tenant is met (lazy provisioning, idempotent across API nodes).</summary>
    ValueTask<TenantInfo> EnsureAsync(Guid tenantId, string? name, CancellationToken ct);

    ValueTask<TenantPlacement> PlacementAsync(Guid tenantId, CancellationToken ct);

    /// <summary>Every tenant, the deleted ones included (the platform operators' list).</summary>
    Task<IReadOnlyList<TenantInfo>> ListAsync(CancellationToken ct);

    /// <summary>Provisioned tenants that are not deleted (suspended included: BlueID may resume them), for platform rounds.</summary>
    Task<IReadOnlyList<Guid>> ProvisionedAsync(CancellationToken ct);

    /// <summary>Records that the tenant's reference data is made (step B8b).</summary>
    Task MarkProvisionedAsync(Guid tenantId, CancellationToken ct);

    /// <summary>tenant.suspended / tenant.resumed / tenant.deleted (contract 7.2): the tenant's state here follows BlueID's.</summary>
    Task SetStatusAsync(Guid tenantId, TenantStatus status, CancellationToken ct);
}

public interface IAuditLogger
{
    Task LogAsync(AuditEntry entry, CancellationToken ct = default);
}

public sealed record AuditEntry(
    AuditAction Action,
    ResourceType? ResourceType = null,
    Guid? ResourceId = null,
    string? ResourceName = null,
    Guid? WorkspaceId = null,
    object? Detail = null,
    Guid? UserId = null,
    string? Username = null);

/// <summary>Marker for MediatR requests that should be audited automatically by the pipeline.</summary>
public interface IAuditableRequest
{
    AuditEntry? ToAuditEntry(object? response);
}

/// <summary>Blob storage abstraction. Keys are opaque; the real path is never exposed to clients.</summary>
public interface IFileStorage
{
    Task WriteAsync(string key, Stream content, CancellationToken ct = default);
    Task<Stream> OpenReadAsync(string key, CancellationToken ct = default);
    /// <summary>Opens the blob positioned at <paramref name="offset"/> (ranged GET for S3, seek for local files).</summary>
    Task<Stream> OpenReadAtAsync(string key, long offset, CancellationToken ct = default);
    Task<bool> ExistsAsync(string key, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
    Task<long> GetSizeAsync(string key, CancellationToken ct = default);
    /// <summary>Every blob under <paramref name="prefix"/> ("" = all), with size and last write time (incremental backups).</summary>
    IAsyncEnumerable<StoredObject> ListAsync(string prefix, CancellationToken ct = default);
}

public sealed record StoredObject(string Key, long Size, DateTime LastModifiedUtc);

public interface IPermissionService
{
    Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken ct = default);
    Task<bool> HasAsync(Guid userId, string permission, CancellationToken ct = default);
    void Invalidate(Guid? userId = null);
}

public interface ISettingsService
{
    Task<T> GetAsync<T>(string key, T defaultValue, CancellationToken ct = default);
    Task SetAsync<T>(string key, T value, CancellationToken ct = default);
    Task<Dictionary<string, string>> GetAllAsync(CancellationToken ct = default);
}

public interface IUserNotifier
{
    Task NotifyUserAsync(Guid userId, string type, string title, string? body, string? link, CancellationToken ct = default);
    Task NotifyPermissionAsync(string permission, string type, string title, string? body, string? link, CancellationToken ct = default);
    Task BroadcastToGroupAsync(string group, string method, object payload, CancellationToken ct = default);
}

/// <summary>
/// An email to a person of the tenant, sent by the Worker: the address is read (and decrypted) there, never stored in the job, and a slow
/// mail server never holds up the request that caused it (a share with a whole group mails everyone in it).
/// </summary>
public interface IUserEmailQueue
{
    void Enqueue(Guid userId, string subject, string htmlBody);

    /// <summary>To someone who is no user of the tenant; address and text are encrypted in the job (a text may carry a code).</summary>
    void EnqueueOutside(string address, string subject, string htmlBody);
}

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default);
}

public interface ISensitiveDataProtector
{
    string? Protect(string? plain);
    string? Unprotect(string? cipher);
    string? Hash(string? plain);
}

/// <summary>Minimal file visibility check used by realtime subscriptions.</summary>
public interface IResourceAccessChecker
{
    Task<bool> CanViewFileAsync(Guid userId, Guid fileId, CancellationToken ct = default);
}
