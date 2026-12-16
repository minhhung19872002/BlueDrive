using BlueDrive.Domain.Enums;

namespace BlueDrive.Domain.Entities;

// BlueSite pages (PROMPT_BlueSite_ClaudeCode.md 5, 6.2): a page is a node of the permission tree (its id is its securable id) in the
// site's "Trang của site" library. Content is canonical JSON with a schema version (spec 2.2).

public class Page : TenantEntity
{
    public Guid SiteId { get; set; }
    /// <summary>The "Trang của site" library node.</summary>
    public Guid LibraryId { get; set; }
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public PageLayout Layout { get; set; }
    /// <summary>jsonb: the working copy (last saved or auto-saved), as editors see it.</summary>
    public string Content { get; set; } = "{}";
    public PageStatus Status { get; set; }
    public int Major { get; set; }
    public int Minor { get; set; }
    /// <summary>The version readers see (null: never published or unpublished).</summary>
    public Guid? PublishedVersionId { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? ScheduledAt { get; set; }
    public bool IsNews { get; set; }
    /// <summary>Private draft (S-201, like SharePoint): until first published only its author sees it, whatever others' rights on the site.</summary>
    public bool IsPrivateDraft { get; set; }
    public NewsKind NewsKind { get; set; }
    public string? NewsLinkUrl { get; set; }
    public int? BoostOrder { get; set; }
    public DateTime? BoostUntil { get; set; }
    public bool IsTemplate { get; set; }
    public string Language { get; set; } = "en";
    public Guid? TranslationOfId { get; set; }
    /// <summary>Who translates this translation (spec 6.2.8); told when the source page changes.</summary>
    public Guid? TranslatorId { get; set; }
    /// <summary>Audiences of the page (spec 6.2.9): principals; empty = everyone. Filtered on the server for readers.</summary>
    public List<Guid> Audiences { get; set; } = [];
    public TranslationStatus? TranslationStatus { get; set; }
    public Guid? ThumbnailFileId { get; set; }
    /// <summary>jsonb: author shown in the title area (user id or a free name).</summary>
    public string AuthorByline { get; set; } = "{}";
    public string? TopicHeader { get; set; }
    public bool CommentsEnabled { get; set; } = true;
    /// <summary>jsonb: values of the pages library's metadata columns (key → JSON), checked by the shared column engine.</summary>
    public string Properties { get; set; } = "{}";
    /// <summary>Live editing session (Phase 11): the last editor to show a sign of life and when (join, heartbeat, update, auto-save).
    /// Several people edit together; the columns only tell readers someone is editing and when the session went quiet.</summary>
    public Guid? CheckedOutBy { get; set; }
    public DateTime? CheckedOutAt { get; set; }
    /// <summary>Live session generation: bumped when the working copy changes outside the session (discard, restore, idle restart);
    /// updates of an older generation are refused and the editors join again.</summary>
    public int LiveEpoch { get; set; }
    /// <summary>Last update number of the current generation (one counter per page: editors see every number).</summary>
    public int LiveSeq { get; set; }
    /// <summary>Last update number an auto-save of the current generation contained: the log above it is not in <see cref="Content"/> yet.</summary>
    public int LiveSavedSeq { get; set; }
}

/// <summary>One change of a live editing session (Phase 11): a Yjs update (binary, opaque to the server) of the page's shared document.
/// The log lets a joining editor catch up; the working copy (<see cref="Page.Content"/>, checked and cleaned) stays what readers and versions use.</summary>
public class PageLiveUpdate
{
    public Guid PageId { get; set; }
    public int Epoch { get; set; }
    public int Seq { get; set; }
    public byte[] Data { get; set; } = [];
    public Guid? UserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class PageVersion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PageId { get; set; }
    public int Major { get; set; }
    public int Minor { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string Content { get; set; } = "{}";
    public Guid? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? Comment { get; set; }
}

public class PageLike
{
    public Guid PageId { get; set; }
    public Guid UserId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>"Lưu để đọc sau" (spec 6.2.10).</summary>
public class SavedForLater : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid PageId { get; set; }
}

/// <summary>Multi-step page approval (spec 6.2.5): named approvers per step, reasons, notifications.</summary>
public class PageApproval : TenantEntity
{
    public Guid PageId { get; set; }
    /// <summary>The version submitted.</summary>
    public Guid VersionId { get; set; }
    public Guid RequestedBy { get; set; }
    /// <summary>jsonb array of steps: { "approvers": [user ids], "decision": null|"approved"|"rejected", "decidedBy", "decidedAt", "comment" }.</summary>
    public string Steps { get; set; } = "[]";
    public int CurrentStep { get; set; }
    public PageApprovalStatus Status { get; set; }
    /// <summary>Publish at this time once approved (scheduled publishing that needs approval).</summary>
    public DateTime? PublishAt { get; set; }
    /// <summary>Optimistic concurrency (PostgreSQL xmin): two approvers deciding at once → one decision.</summary>
    public uint RowVersion { get; set; }
}

/// <summary>A view of a page (analytics, spec 6.9). Partitioned by month; the user is kept only when the tenant allows it.</summary>
public class PageView
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PageId { get; set; }
    public Guid SiteId { get; set; }
    public Guid? UserId { get; set; }
    public DateTime ViewedAt { get; set; }
    public ViewDevice Device { get; set; }
    public string? ReferrerKind { get; set; }
    public int? DurationBucket { get; set; }
}

/// <summary>A file of a site's library opened in the viewer (analytics, spec 6.9 "tệp được xem nhiều"). Partitioned by month like page views.</summary>
public class FileView
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid FileId { get; set; }
    public Guid SiteId { get; set; }
    public Guid? UserId { get; set; }
    public DateTime ViewedAt { get; set; }
}

/// <summary>
/// SharePoint's automatic news digest (SP-149): a site's digest goes out daily or weekly at 08:00 (Vietnam time) with the news
/// published since the last one; each recipient gets only the news they can open, nothing when there is no news. One per site.
/// </summary>
public class NewsDigestSchedule : TenantEntity
{
    public Guid SiteId { get; set; }
    public bool Enabled { get; set; }
    /// <summary>"daily" or "weekly".</summary>
    public string Frequency { get; set; } = "weekly";
    /// <summary>Weekly: 0 = Sunday … 6 = Saturday.</summary>
    public int DayOfWeek { get; set; } = 1;
    public string Subject { get; set; } = "";
    public string? Intro { get; set; }
    /// <summary>jsonb: { "userIds": [...], "groupIds": [...] }.</summary>
    public string Recipients { get; set; } = "{}";
    public DateTime? LastSentAt { get; set; }
    public DateTime NextRunAt { get; set; }
}

/// <summary>"Thư tóm tắt tin" (spec 6.5.4): chosen news, an introduction, recipients; each recipient gets only the news they can open.</summary>
public class NewsDigest : TenantEntity
{
    public Guid SiteId { get; set; }
    public string Subject { get; set; } = "";
    public string? Intro { get; set; }
    /// <summary>jsonb array of page ids, in the order shown.</summary>
    public string PageIds { get; set; } = "[]";
    /// <summary>jsonb: { "userIds": [...], "groupIds": [...] }.</summary>
    public string Recipients { get; set; } = "{}";
    public DateTime? SentAt { get; set; }
    public int SentCount { get; set; }
}

