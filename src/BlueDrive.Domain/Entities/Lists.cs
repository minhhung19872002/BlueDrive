using BlueDrive.Domain.Enums;

namespace BlueDrive.Domain.Entities;

// BlueSite lists (PROMPT_BlueSite_ClaudeCode.md 5, 6.4). A list and each of its items are nodes of the permission tree (same id as their
// securable). Columns and views are the shared column engine (library_columns / library_views, owner kind "list") — decision Z2.

public class SiteList : TenantEntity
{
    public Guid SiteId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public ListTemplate Template { get; set; }
    /// <summary>jsonb: versioning, attachments, contentApproval, comments, showInNavigation, itemRead (all|own), itemEdit (all|own).</summary>
    public string Settings { get; set; } = "{}";
    /// <summary>Recomputed from the items (never incremented, spec 11).</summary>
    public int ItemCount { get; set; }
    /// <summary>Last item number handed out (items are numbered 1, 2, 3… like SharePoint's ID; numbers are never reused).</summary>
    public int LastItemNumber { get; set; }
}

/// <summary>An item: its column values (jsonb, keyed by column key; decision Z3: indexed columns get expression indexes).</summary>
public class ListItem : TenantEntity
{
    public Guid ListId { get; set; }
    /// <summary>The item's number in its list (shown as ID).</summary>
    public int Number { get; set; }
    public string Values { get; set; } = "{}";
    /// <summary>With content approval: the last approved values, shown to readers while a later edit waits for approval.</summary>
    public string? PublishedValues { get; set; }
    public Guid? ContentTypeId { get; set; }
    public int VersionMajor { get; set; } = 1;
    public int VersionMinor { get; set; }
    public ItemApprovalStatus ApprovalStatus { get; set; }
}

public class ListItemVersion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ItemId { get; set; }
    public int Major { get; set; }
    public int Minor { get; set; }
    public string Values { get; set; } = "{}";
    public Guid? ModifiedBy { get; set; }
    public DateTime ModifiedAt { get; set; }
}

/// <summary>A file attached to an item (stored by the file content service, encrypted at rest like documents).</summary>
public class ListAttachment : TenantEntity
{
    public Guid ItemId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public string StorageKey { get; set; } = "";
    public bool IsEncrypted { get; set; }
    public string? WrappedKey { get; set; }
}

/// <summary>"Quy tắc" of a list (spec 6.4.7); a person's own "báo cho tôi khi có thay đổi" is a rule owned by them.</summary>
public class ListRule : TenantEntity
{
    public Guid ListId { get; set; }
    public ListRuleTrigger Trigger { get; set; }
    /// <summary>jsonb: { "column": key, "equals": JSON value } (ColumnChanged), { "column": date key, "offsetDays": n } (DateReached).</summary>
    public string Condition { get; set; } = "{}";
    public ListRuleAction Action { get; set; }
    /// <summary>jsonb: { "userIds": [...], "personColumn": key, "email": true } (Notify) or { "column": key, "value": JSON } (SetValue).</summary>
    public string Recipients { get; set; } = "{}";
    public bool Enabled { get; set; } = true;
    /// <summary>A personal alert ("báo cho tôi") — only its owner sees and changes it.</summary>
    public Guid? OwnerUserId { get; set; }
    public string? Name { get; set; }
}

/// <summary>The item form of a list (spec 6.4.5): column order, groups, show / hide formulas, header and footer.</summary>
public class ListForm : TenantEntity
{
    public Guid ListId { get; set; }
    public Guid? ContentTypeId { get; set; }
    /// <summary>jsonb: { "sections": [ { "title", "columns": [key] } ], "conditions": { key: formula }, "header": text, "footer": text }.</summary>
    public string Layout { get; set; } = "{}";
}

/// <summary>
/// "Danh sách của tôi" (SP-230, the Lists home): one row per person and list — the last visit and/or the mark "yêu thích". Only rows that
/// are not favourites are trimmed.
/// </summary>
public class ListVisit
{
    public Guid UserId { get; set; }
    public Guid ListId { get; set; }
    /// <summary>Null: marked as favourite, never opened.</summary>
    public DateTime? VisitedAt { get; set; }
    public DateTime? FavoritedAt { get; set; }
}

/// <summary>Dates already handled by a "date reached" rule (one notification per item, rule and day).</summary>
public class ListRuleFiring
{
    public Guid RuleId { get; set; }
    public Guid ItemId { get; set; }
    public DateOnly Day { get; set; }
}

/// <summary>"Đăng ký tham dự" an event (an item of an Events list, spec 6.5.6).</summary>
public class EventRegistration
{
    public Guid ItemId { get; set; }
    public Guid UserId { get; set; }
    public DateTime RegisteredAt { get; set; }
}

/// <summary>A group of term sets with its own managers (spec 6.6, taxonomy.term_groups).</summary>
public class TermGroup : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Principals who manage the group: its name, description and contributors, and everything contributors do (besides site administrators).</summary>
    public List<Guid> ManagerIds { get; set; } = [];
    /// <summary>SharePoint's term group contributors (SP-240): they edit the group's term sets and terms, not the group itself.</summary>
    public List<Guid> ContributorIds { get; set; } = [];
    /// <summary>SharePoint's site collection term group (SP-239): only that site sees and uses it, and its owners manage it.</summary>
    public Guid? SiteId { get; set; }
}

/// <summary>
/// A content type (spec 6.6): organisation, hub or site scope, inherits its parent's columns and adds its own, may carry a document template;
/// published versions are synced to the lists and libraries that use it by the Worker.
/// </summary>
public class ContentType : TenantEntity
{
    public ContentTypeScope Scope { get; set; }
    /// <summary>The hub or site of a hub/site content type.</summary>
    public Guid? ScopeId { get; set; }
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>jsonb array of column definitions (key, name, type, required, choices, termSetId, multi, currency).</summary>
    public string Columns { get; set; } = "[]";
    public Guid? DocumentTemplateFileId { get; set; }
    /// <summary>Changes since creation; the published version is what lists and libraries receive.</summary>
    public int Version { get; set; } = 1;
    public int PublishedVersion { get; set; }
}

/// <summary>
/// SP-246: a site column — one column definition kept at organisation, hub or site scope and added to many lists and libraries (each gets
/// its own copy, linked by <see cref="LibraryColumn.SiteColumnId"/>, so a change can be pushed to them).
/// </summary>
public class SiteColumn : TenantEntity
{
    public ContentTypeScope Scope { get; set; }
    /// <summary>The hub or site of a hub/site column.</summary>
    public Guid? ScopeId { get; set; }
    /// <summary>The group it is listed under ("Custom columns" when none is given).</summary>
    public string? Group { get; set; }
    /// <summary>jsonb: the column definition (same shape as a content type's column).</summary>
    public string Definition { get; set; } = "{}";
}

/// <summary>A content type used by a list or a library, and the version last synced into its columns.</summary>
public class ContentTypeLink
{
    public Guid ContainerId { get; set; }
    public ColumnOwnerKind ContainerKind { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ContentTypeId { get; set; }
    public int SyncedVersion { get; set; }
    public bool IsDefault { get; set; }
}

