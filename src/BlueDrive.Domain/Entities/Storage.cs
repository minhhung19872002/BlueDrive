using BlueDrive.Domain.Common;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Domain.Entities;

public class Catalog : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsSystem { get; set; }
    public int SortOrder { get; set; }
    public List<CatalogItem> Items { get; set; } = [];
    // BlueSite term store (spec 6.6): a catalog in a term group is a term set.
    public Guid? TermGroupId { get; set; }
    /// <summary>jsonb { lang: name } — names of the set in other languages.</summary>
    public string? Labels { get; set; }
    /// <summary>Terms in the order chosen by its managers (else by name).</summary>
    public bool CustomSort { get; set; }
}

public class CatalogItem : AuditableEntity
{
    public Guid CatalogId { get; set; }
    public Catalog? Catalog { get; set; }
    public Guid? ParentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    // BlueSite term store (spec 6.6).
    /// <summary>jsonb { lang: label } — the term in other languages.</summary>
    public string? Labels { get; set; }
    public List<string> Synonyms { get; set; } = [];
    /// <summary>Deprecated: kept on items that have it, not offered any more.</summary>
    public bool IsDeprecated { get; set; }
    /// <summary>A reused term: shown in this set, its name and labels follow the source term.</summary>
    public Guid? SourceTermId { get; set; }
    /// <summary>Where the term leads in a site's managed navigation (SP-284); none = a heading.</summary>
    public string? NavigationUrl { get; set; }
}

public class Workspace : AuditableEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public Guid? OrganizationId { get; set; }
    public Organization? Organization { get; set; }
    public Guid OwnerId { get; set; }
    public User? Owner { get; set; }
    public long QuotaBytes { get; set; }
    public long UsedBytes { get; set; }
    public bool IsLocked { get; set; }
    public WorkspaceType Type { get; set; }
    public List<WorkspaceMember> Members { get; set; } = [];
    /// <summary>Sharing outside the organization for this Space / drive (null = as the system allows; can only be stricter).</summary>
    public ExternalSharing? ExternalSharing { get; set; }
    /// <summary>Members may share with people who are not in the Space.</summary>
    public bool MembersShareOutside { get; set; } = true;
    /// <summary>Single files and folders may be shared (given their own permissions).</summary>
    public bool AllowItemSharing { get; set; } = true;
    public AccessRequestDeciders AccessRequestDeciders { get; set; }
    /// <summary>Spec 6: active → archived (read only, hidden from the default list, still found by search) → deleted (system trash, 93 days).</summary>
    public SpaceStatus Status { get; set; }
    public DateTime? StatusChangedAt { get; set; }
    /// <summary>Cover image: an image file of the Space.</summary>
    public Guid? CoverFileId { get; set; }
    /// <summary>Template the Space was created from (blank, department, project, campaign).</summary>
    public string? Template { get; set; }
    /// <summary>People who do not manage the Space may download / print / copy.</summary>
    public bool AllowDownload { get; set; } = true;
    /// <summary>The Space may be synced to computers (BlueDrive Desktop).</summary>
    public bool AllowSync { get; set; } = true;
    /// <summary>Days items stay in the Space's trash (null = as the system).</summary>
    public int? TrashRetentionDays { get; set; }
    /// <summary>Members see the Activity tab (otherwise only who manages the Space).</summary>
    public bool ActivityForMembers { get; set; } = true;
    /// <summary>Default sensitivity label of what is in the Space (spec 7.1).</summary>
    public Guid? DefaultLabelId { get; set; }
    /// <summary>Who manages the Space may move items out of it (spec 1.1 "có thể bị cấm").</summary>
    public bool AllowMoveOut { get; set; } = true;
}

/// <summary>A user group or a unit (with its sub-units) in one of the Space's member groups (spec 6 "Thành viên").</summary>
public class WorkspaceGroupMember
{
    public Guid WorkspaceId { get; set; }
    public PrincipalKind PrincipalKind { get; set; }
    public Guid PrincipalId { get; set; }
    public WorkspaceMemberRole MemberRole { get; set; }
    public DateTime AddedAt { get; set; }
}

public class WorkspaceMember
{
    public Guid WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public WorkspaceMemberRole MemberRole { get; set; }
    public DateTime AddedAt { get; set; }
}

public class Folder : AuditableEntity, ISoftDeletable
{
    /// <summary>SharePoint's "Pin to top" (SP-177): shown as a card above the list of its folder, at most three per folder.</summary>
    public DateTime? PinnedAt { get; set; }
    public Guid WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public Guid? ParentId { get; set; }
    public Folder? Parent { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Materialized path of ancestor ids incl. self: "/{a}/{b}/{self}/".</summary>
    public string Path { get; set; } = "/";
    public bool RequiresApproval { get; set; }
    public bool BreakInheritance { get; set; }
    /// <summary>Sharing outside the organization for this item and what is below it (null = as above; can only be stricter).</summary>
    public ExternalSharing? ExternalSharing { get; set; }
    /// <summary>A top folder that is a document library of its own (spec 1.4), with its own settings.</summary>
    public bool IsLibrary { get; set; }
    /// <summary>Sensitivity label of the folder (what is below follows unless labelled itself).</summary>
    public Guid? LabelId { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public Guid? DeletedBy { get; set; }
    public Guid? OriginalParentId { get; set; }
    /// <summary>True when the folder itself was deleted (not as a descendant of a deleted folder).</summary>
    public bool IsTrashRoot { get; set; }
    /// <summary>Spec 8.1: removed from the trash by the user — in the second stage (managers and administrators), until the trash time ends.</summary>
    public DateTime? SecondStageAt { get; set; }
    /// <summary>Names of the folders above a trash root ("Hồ sơ/2025"): restoring makes missing ones again.</summary>
    public string? OriginalPath { get; set; }
    /// <summary>Purged while kept by a retention policy: in the preservation store (spec 7.2), hidden from the trash.</summary>
    public DateTime? PreservedAt { get; set; }
    /// <summary>Incremented on every change recorded in the change journal; the sync ETag.</summary>
    public long Revision { get; set; } = 1;
    /// <summary>SP-172: a document set — its files share column values (<see cref="DocumentSetValue"/>) and it has versions of its own.</summary>
    public bool IsDocumentSet { get; set; }
    public string? SetDescription { get; set; }
}

public class StoredFile : AuditableEntity, ISoftDeletable
{
    /// <summary>SharePoint's "Pin to top" (SP-177): shown as a card above the list of its folder, at most three per folder.</summary>
    public DateTime? PinnedAt { get; set; }
    public Guid WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }
    public Guid? FolderId { get; set; }
    public Folder? Folder { get; set; }
    public string Name { get; set; } = "";
    public string Extension { get; set; } = "";
    public string MimeType { get; set; } = "application/octet-stream";
    public MediaType MediaType { get; set; }
    public long SizeBytes { get; set; }
    public Guid? CurrentVersionId { get; set; }
    /// <summary>Latest major (published) version: what people who may not see drafts get (spec 1.4); null = never published.</summary>
    public Guid? PublishedVersionId { get; set; }
    /// <summary>Checked out (spec 1.4): only this person changes it until it is checked in.</summary>
    public Guid? CheckedOutBy { get; set; }
    public DateTime? CheckedOutAt { get; set; }
    /// <summary>Sensitivity label of the file itself (spec 7.1).</summary>
    public Guid? LabelId { get; set; }
    public string? ChecksumSha256 { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public List<string> Tags { get; set; } = [];
    public ApprovalStatus ApprovalStatus { get; set; } = ApprovalStatus.Approved;
    public Guid? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public ScanStatus ScanStatus { get; set; } = ScanStatus.Pending;
    public int? Width { get; set; }
    public int? Height { get; set; }
    public double? DurationSeconds { get; set; }
    /// <summary>Photo details read from EXIF when the image was processed (OD-147): when it was taken (camera clock, no zone), camera, place.</summary>
    public DateTime? TakenAt { get; set; }
    public string? Camera { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? ThumbnailKey { get; set; }
    public string? PreviewKey { get; set; }
    /// <summary>Organization of the uploader at upload time ("đơn vị đăng tải").</summary>
    public Guid? UploaderOrganizationId { get; set; }
    /// <summary>Unique permissions (like SharePoint "Stop inheriting permissions"): folder grants no longer reach this file.</summary>
    public bool BreakInheritance { get; set; }
    /// <summary>Sharing outside the organization for this item and what is below it (null = as above; can only be stricter).</summary>
    public ExternalSharing? ExternalSharing { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public Guid? DeletedBy { get; set; }
    public Guid? OriginalFolderId { get; set; }
    public bool IsTrashRoot { get; set; }
    /// <summary>Spec 8.1: removed from the trash by the user — in the second stage (managers and administrators), until the trash time ends.</summary>
    public DateTime? SecondStageAt { get; set; }
    /// <summary>Names of the folders above a trash root ("Hồ sơ/2025"): restoring makes missing ones again.</summary>
    public string? OriginalPath { get; set; }
    /// <summary>Purged while kept by a retention policy: in the preservation store (spec 7.2), hidden from the trash.</summary>
    public DateTime? PreservedAt { get; set; }
    /// <summary>Incremented on every change recorded in the change journal; the sync ETag.</summary>
    public long Revision { get; set; } = 1;
    public List<FileVersion> Versions { get; set; } = [];
    public List<FileCatalogItem> CatalogItems { get; set; } = [];
}

public class FileVersion : Entity
{
    public Guid FileId { get; set; }
    public StoredFile? File { get; set; }
    public int VersionNo { get; set; }
    /// <summary>Major.Minor label (1.0, 1.1 …); a minor version is a draft.</summary>
    public int Major { get; set; }
    public int Minor { get; set; }
    public bool IsPublished { get; set; } = true;
    public string StorageKey { get; set; } = "";
    public long SizeBytes { get; set; }
    public string? Checksum { get; set; }
    public string? ChangeNote { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsEncrypted { get; set; }
    /// <summary>Per-file data key wrapped by the master key (envelope encryption), base64.</summary>
    public string? WrappedKey { get; set; }
}

public class FileCatalogItem
{
    public Guid FileId { get; set; }
    public Guid CatalogItemId { get; set; }
    public CatalogItem? CatalogItem { get; set; }
}

public class UserFavorite : Entity
{
    public Guid UserId { get; set; }
    public FavoriteItemType ItemType { get; set; }
    public Guid ItemId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>The WOPI lock of a file held by a WOPI client (BlueOffice, docs/wopi-bluedrive.md 5): one per file, 30 minutes unless refreshed.</summary>
public class WopiLock : Entity
{
    public Guid FileId { get; set; }
    public string Lock { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
}

/// <summary>
/// OD-130: the private address a desktop program (Word, Excel, PowerPoint) opens a file by. It stands for one person and one file; their
/// rights are checked at every request.
/// </summary>
public class DesktopLink : Entity
{
    public Guid UserId { get; set; }
    public Guid FileId { get; set; }
    public string TokenHash { get; set; } = "";
    /// <summary>The file's name in the address, as it was when the link was made.</summary>
    public string Name { get; set; } = "";
    /// <summary>The version the program last read or saved: it may only save over that one.</summary>
    public Guid? VersionId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

/// <summary>OD-013: a sign-in session in which the person opened their vault.</summary>
public class VaultSession : Entity
{
    public Guid UserId { get; set; }
    /// <summary>The BlueID session (claim <c>sid</c>).</summary>
    public string SessionId { get; set; } = "";
    /// <summary>The sign-in it was opened with (claim <c>auth_time</c>): used once.</summary>
    public DateTime SignedInAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

/// <summary>OD-172: the phone app of one sign-in, reached through Google (FCM) or Apple (APNs).</summary>
public class PushDevice : Entity
{
    public const string Android = "android", Ios = "ios";

    public Guid UserId { get; set; }
    /// <summary>The BlueID session (claim <c>sid</c>): when it ends, so do the notifications.</summary>
    public string SessionId { get; set; } = "";
    public string Platform { get; set; } = Android;
    /// <summary>The token of the service, encrypted.</summary>
    public string Token { get; set; } = "";
    /// <summary>SHA-256 of the token: one row a phone.</summary>
    public string TokenHash { get; set; } = "";
    /// <summary>Language of the app there: "vi" or "en".</summary>
    public string Language { get; set; } = "en";
    /// <summary>iOS: a development build, reached through Apple's sandbox.</summary>
    public bool Sandbox { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>The app was last started.</summary>
    public DateTime LastSeenAt { get; set; }
}

public class RecentItem : Entity
{
    public Guid UserId { get; set; }
    public Guid ItemId { get; set; }
    public string Action { get; set; } = "view";
    public DateTime AccessedAt { get; set; }
}

public class ResourcePermission : AuditableEntity
{
    public ResourceType ResourceType { get; set; }
    public Guid ResourceId { get; set; }
    public PrincipalType PrincipalType { get; set; }
    public Guid PrincipalId { get; set; }
    public AccessLevel AccessLevel { get; set; }
    public bool Inherit { get; set; } = true;
    public DateTime? ExpiresAt { get; set; }
}

public class Share : Entity
{
    public ResourceType ResourceType { get; set; }
    public Guid ResourceId { get; set; }
    public Guid SharedBy { get; set; }
    public PrincipalType SharedWithType { get; set; }
    public Guid SharedWithId { get; set; }
    public AccessLevel AccessLevel { get; set; }
    public string? Message { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Text of the current version (Word, Excel, PowerPoint, OpenDocument, PDF, plain text), extracted after the malware scan for
/// searching inside documents. Kept apart from <see cref="StoredFile"/> so listings never load it.
/// </summary>
public class FileText
{
    public Guid FileId { get; set; }
    public Guid VersionId { get; set; }
    public string Text { get; set; } = "";
    /// <summary>A picture or a scanned PDF whose words have not been recognised yet (OcrJob).</summary>
    public bool NeedsOcr { get; set; }
    /// <summary>The label the content put on the file; no longer on the file = a person took it off, and it is not put back.</summary>
    public Guid? AutoLabelId { get; set; }
    public DateTime ExtractedAt { get; set; }
}

/// <summary>What the current version of a picture shows (OD-142): codes of PictureLabels.txt, best first. A row also marks the version as looked at.</summary>
public class PictureLabelSet
{
    public Guid FileId { get; set; }
    public Guid VersionId { get; set; }
    public List<string> Labels { get; set; } = [];
    /// <summary>Labels a person took off; they do not come back with a newer version.</summary>
    public List<string> Removed { get; set; } = [];
    /// <summary>Names of the labels in every language, for the search.</summary>
    public string Words { get; set; } = "";
}

public class ShareLink : AuditableEntity
{
    /// <summary>SHA-256 (hex) of the token; the token itself is never stored (new links: derived from the id with a server key).</summary>
    public string TokenHash { get; set; } = "";
    public ShareLinkScope Scope { get; set; }
    /// <summary>Level the link gives (Organization / Specific: through the model, the link is a principal; Anyone: the visitor's rights).</summary>
    public Guid? LevelId { get; set; }
    /// <summary>When "sắp hết hạn" was announced to who made it (spec 5.5); cleared when it is extended.</summary>
    public DateTime? ReminderSentAt { get; set; }
    public ResourceType ResourceType { get; set; }
    public Guid ResourceId { get; set; }
    public bool AllowDownload { get; set; }
    public bool AllowView { get; set; } = true;
    public DateTime? ExpiresAt { get; set; }
    public int? MaxAccessCount { get; set; }
    public int AccessCount { get; set; }
    public bool IsRevoked { get; set; }
    public bool RequireLogin { get; set; }
    /// <summary>Anyone with the link may edit Office documents in the online editor (co-editing with signed-in users).</summary>
    public bool AllowEdit { get; set; }
    /// <summary>
    /// A file request (OneDrive "Request files"): an anyone link to a folder that only takes uploads — visitors see nothing of the folder, the
    /// files are saved as the person who made the request (with the visitor's name in front), within that person's own right to upload there.
    /// </summary>
    public bool FileRequest { get; set; }
}

/// <summary>
/// Settings of a document library (spec 1.4). The Space's default library ("Tài liệu") has the id <c>PermissionProjection.LibraryOf(space)</c>;
/// other libraries are top folders flagged <see cref="Folder.IsLibrary"/> and use the folder's id.
/// </summary>
public class LibrarySettings
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public string Name { get; set; } = "Tài liệu";
    public bool IsDefault { get; set; }
    public VersioningMode Versioning { get; set; }
    public int MajorLimit { get; set; } = 100;
    public int MinorLimit { get; set; } = 10;
    /// <summary>Versions older than this many days are deleted (null = kept); the current and the published version always stay.</summary>
    public int? DeleteVersionsOlderThanDays { get; set; }
    public bool RequireCheckout { get; set; }
    public bool ContentApproval { get; set; }
    public DraftVisibility DraftVisibility { get; set; } = DraftVisibility.Editors;
    /// <summary>File types allowed in this library (empty = as the system); never wider than the system.</summary>
    public List<string> AllowedExtensions { get; set; } = [];
    public int? MaxFileSizeMb { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>A metadata column of a library (spec 1.4): type, required, default, unique, validation.</summary>
public class LibraryColumn : Entity
{
    public Guid LibraryId { get; set; }
    public Guid WorkspaceId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Stable key used in views and the API (latin, lower case).</summary>
    public string Key { get; set; } = "";
    public ColumnType Type { get; set; }
    public bool Required { get; set; }
    public bool Unique { get; set; }
    /// <summary>Default value as JSON (string, number, true/false, array).</summary>
    public string? DefaultValue { get; set; }
    /// <summary>Text: a regular expression; Number: "min..max".</summary>
    public string? Validation { get; set; }
    public string? ValidationMessage { get; set; }
    public List<string> Choices { get; set; } = [];
    /// <summary>Type Catalog: the shared catalog whose items are offered.</summary>
    public Guid? CatalogId { get; set; }
    public int SortOrder { get; set; }

    // BlueSite (decision Z2): the same engine serves lists — LibraryId is then the list's id.
    public ColumnOwnerKind OwnerKind { get; set; }
    public string? Description { get; set; }
    /// <summary>jsonb: declarative column formatting (colours of choices, data bars, icons).</summary>
    public string? Format { get; set; }
    /// <summary>An expression index exists for this column (lists).</summary>
    public bool IsIndexed { get; set; }
    /// <summary>jsonb: { "en": "...", "vi": "..." }.</summary>
    public string? TitleTranslations { get; set; }
    /// <summary>Calculated: the formula; other types: a column validation formula (true = valid).</summary>
    public string? Formula { get; set; }
    public ColumnType? ResultType { get; set; }
    public Guid? LookupListId { get; set; }
    /// <summary>Key of the looked-up list's column that is shown (title by default).</summary>
    public string? LookupColumn { get; set; }
    /// <summary>jsonb array of more columns of the target list shown next to the lookup.</summary>
    public string? LookupExtra { get; set; }
    public LookupDeleteBehavior LookupDelete { get; set; }
    public Guid? TermSetId { get; set; }
    /// <summary>Several values (person, lookup, term, image not).</summary>
    public bool Multi { get; set; }
    /// <summary>SP-246: the site column this column was added from (its changes can be pushed here).</summary>
    public Guid? SiteColumnId { get; set; }
    /// <summary>ISO 4217 code of a currency column.</summary>
    public string? Currency { get; set; }
    /// <summary>Hidden from forms and new views (system columns of a template).</summary>
    public bool Hidden { get; set; }
}

/// <summary>A file's value in a column; the typed copies serve sorting and filtering.</summary>
public class FileColumnValue
{
    public Guid FileId { get; set; }
    public Guid ColumnId { get; set; }
    /// <summary>The value as JSON.</summary>
    public string Value { get; set; } = "null";
    public string? TextValue { get; set; }
    public decimal? NumberValue { get; set; }
    public DateTime? DateValue { get; set; }
}

/// <summary>A column's default for what is added in a folder (and below it) — spec 1.4 "giá trị mặc định theo thư mục".</summary>
public class FolderColumnDefault
{
    public Guid FolderId { get; set; }
    public Guid ColumnId { get; set; }
    public string Value { get; set; } = "null";
}

/// <summary>SP-172: a column all files of a document set share, with the set's value ("null" = shared but not filled in).</summary>
public class DocumentSetValue
{
    public Guid FolderId { get; set; }
    public Guid ColumnId { get; set; }
    public string Value { get; set; } = "null";
}

/// <summary>SP-172: the set as it was at a moment: which version each file had, and the shared values.</summary>
public class DocumentSetVersion : Entity
{
    public Guid FolderId { get; set; }
    public int Number { get; set; }
    public string? Comment { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public int FileCount { get; set; }
    /// <summary>jsonb: list of { Id, VersionId, Name, Path }.</summary>
    public string Files { get; set; } = "[]";
    /// <summary>jsonb: column id → value.</summary>
    public string Values { get; set; } = "{}";
}

/// <summary>A view of a library (spec 1.4): columns, sort, filters, grouping, flat; public (owner null) or personal.</summary>
public class LibraryView : Entity
{
    public Guid LibraryId { get; set; }
    public Guid WorkspaceId { get; set; }
    public string Name { get; set; } = "";
    public Guid? OwnerUserId { get; set; }
    public List<string> Columns { get; set; } = [];
    public string? SortBy { get; set; }
    public bool SortDescending { get; set; }
    /// <summary>BlueSite lists (S-403): a second sort column, like SharePoint's "then by".</summary>
    public string? SortBy2 { get; set; }
    public bool SortDescending2 { get; set; }
    /// <summary>JSON list of { column, op, value } (op: eq, ne, contains, gt, lt, empty, notempty).</summary>
    public string Filters { get; set; } = "[]";
    public string? GroupBy { get; set; }
    public bool Flat { get; set; }
    public bool IsDefault { get; set; }
    public DateTime CreatedAt { get; set; }

    // BlueSite (decision Z2): list views.
    public ViewKind Kind { get; set; }
    public string? GroupBy2 { get; set; }
    public bool GroupDescending { get; set; }
    public string? BoardColumn { get; set; }
    public string? CalendarStart { get; set; }
    public string? CalendarEnd { get; set; }
    /// <summary>jsonb: { "image": key, "fields": [keys] } of gallery and board cards.</summary>
    public string? Card { get; set; }
    /// <summary>jsonb: { key: "count"|"sum"|"avg"|"min"|"max" }.</summary>
    public string? Totals { get; set; }
    /// <summary>jsonb: conditional formatting of rows (see ViewFormat).</summary>
    public string? Format { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A document template offered by "Mới" in a library (spec 1.4): a file of the Space copied when used.</summary>
public class LibraryTemplate : Entity
{
    public Guid LibraryId { get; set; }
    public Guid WorkspaceId { get; set; }
    public string Name { get; set; } = "";
    public Guid FileId { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Sensitivity label (spec 7.1): a colour, a description and what it enforces. BlueDrive is not for information classified as state secret.
/// </summary>
public class SensitivityLabel : Entity
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#1677ff";
    public string Description { get; set; } = "";
    /// <summary>Higher = more restrictive; lowering a label needs a reason.</summary>
    public int Priority { get; set; }
    public bool BlockExternal { get; set; }
    public bool BlockAnyoneLinks { get; set; }
    public bool ViewOnlyOutsideSpace { get; set; }
    public bool Watermark { get; set; }
    public bool BlockSync { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Kinds of content (ContentDetectors) that put this label on a file by themselves; so does any of the phrases.</summary>
    public string[] AutoDetectors { get; set; } = [];
    public string[] AutoKeywords { get; set; } = [];
    /// <summary>Different values of one kind a file must hold.</summary>
    public int AutoMinCount { get; set; } = 1;
}

/// <summary>Spec 1.1: an offer to make someone else the owner of an item of one's Drive của tôi; it takes effect when they accept.</summary>
public class OwnershipTransfer : Entity
{
    public Guid ItemId { get; set; }
    public string ItemType { get; set; } = "file";
    public string ItemName { get; set; } = "";
    public Guid FromUserId { get; set; }
    public Guid ToUserId { get; set; }
    public OwnershipTransferStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DecidedAt { get; set; }
}

/// <summary>Spec 1.2: a shortcut to a file or folder in a drive or a Space folder. It carries no rights; deleting it leaves the target.</summary>
public class Shortcut : Entity
{
    public Guid WorkspaceId { get; set; }
    public Guid? FolderId { get; set; }
    public Guid TargetId { get; set; }
    /// <summary>file or folder.</summary>
    public string TargetType { get; set; } = "file";
    /// <summary>Name of the target when the shortcut was made (shown to who may no longer see the target).</summary>
    public string Name { get; set; } = "";
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>A person a link works for: listed ("Người cụ thể") or who opened an organization link — member of the link principal.</summary>
public class ShareLinkMember
{
    public Guid LinkId { get; set; }
    public Guid UserId { get; set; }
    public DateTime AddedAt { get; set; }
}

/// <summary>Someone outside the organisation an "Invited" link works for (OD-067): their address, and the code last sent to it.</summary>
public class ShareLinkInvite
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid LinkId { get; set; }
    public string EmailHash { get; set; } = "";
    /// <summary>Encrypted, like the address of a user.</summary>
    public string Email { get; set; } = "";
    public DateTime AddedAt { get; set; }
    public string? CodeHash { get; set; }
    public DateTime? CodeSentAt { get; set; }
    /// <summary>Tries of the current code.</summary>
    public int Attempts { get; set; }
    public DateTime? VerifiedAt { get; set; }
}

public class Comment : AuditableEntity
{
    public Guid FileId { get; set; }
    public Guid? ParentId { get; set; }
    public string Content { get; set; } = "";
    public List<Guid> Mentions { get; set; } = [];
    /// <summary>Attached files (stored as regular files in the commenter's personal workspace).</summary>
    public List<Guid> AttachmentFileIds { get; set; } = [];
    public bool IsEdited { get; set; }
    public bool IsDeleted { get; set; }
}

public class Notification : Entity
{
    public Guid UserId { get; set; }
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Body { get; set; }
    public string? Link { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class SavedSearch : Entity
{
    public Guid UserId { get; set; }
    public string Name { get; set; } = "";
    public string QueryJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
}

/// <summary>Spec 7.2: keeps what it covers N years (from creation or last change); what is deleted meanwhile goes to the preservation store.</summary>
public class RetentionPolicy : Entity
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public RetentionScope ScopeKind { get; set; }
    /// <summary>Space, library, label or catalog item.</summary>
    public Guid ScopeId { get; set; }
    /// <summary>The Space of a library.</summary>
    public Guid? WorkspaceId { get; set; }
    public int Years { get; set; }
    public RetentionBasis Basis { get; set; }
    public RetentionExpiry OnExpiry { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
}

/// <summary>Spec 7.3: nothing it covers is purged — not even by an administrator — until it is released.</summary>
public class LegalHold : Entity
{
    public string Name { get; set; } = "";
    public string Reason { get; set; } = "";
    public HoldScope ScopeKind { get; set; }
    public Guid ScopeId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public Guid? ReleasedBy { get; set; }
    public string? ReleaseReason { get; set; }
    /// <summary>The eDiscovery case it was placed for (released when the case closes).</summary>
    public Guid? CaseId { get; set; }
}

/// <summary>An eDiscovery case: what is looked for in everyone's files, held and exported, by whom and when.</summary>
public class EdiscoveryCase : Entity
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>The conditions of the search (<c>CaseQuery</c>).</summary>
    public string QueryJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime? ClosedAt { get; set; }
    public Guid? ClosedBy { get; set; }
}

/// <summary>Spec 8.3: what was done when a user left (the handover report).</summary>
public class OffboardingRecord : Entity
{
    public Guid UserId { get; set; }
    public Guid RecipientId { get; set; }
    public Guid PerformedBy { get; set; }
    public DateTime PerformedAt { get; set; }
    public bool RevokedLinks { get; set; }
    /// <summary>The report lines (item, detail).</summary>
    public string ReportJson { get; set; } = "[]";
}

/// <summary>Spec 8.5: an administrator's temporary access (at most 24 hours) to a Drive or a Space, with its reason.</summary>
public class EmergencyAccess : Entity
{
    public Guid AdminId { get; set; }
    public Guid WorkspaceId { get; set; }
    public string Reason { get; set; } = "";
    /// <summary>"Điều tra": the owner and managers are not told (needs the investigation permission).</summary>
    public bool Investigation { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public Guid? EndedBy { get; set; }
    /// <summary>The ACL entries given (the root and the places below it with their own permissions).</summary>
    public List<Guid> EntryIds { get; set; } = [];
}

/// <summary>
/// A content-defined chunk shared by the blobs of one tenant (server-side deduplication, Sync-Phase 12): stored once at
/// <see cref="ObjectKey"/>, named by a keyed hash of its content (HMAC with a key of the tenant: no dedup across tenants), counted by the
/// blobs using it. A chunk nobody uses any more (<see cref="Refs"/> 0 since <see cref="ZeroSince"/>) is removed by the chunk collector.
/// </summary>
public class StorageChunk
{
    public string Id { get; set; } = "";
    public string ObjectKey { get; set; } = "";
    public long Size { get; set; }
    public int Refs { get; set; }
    public DateTime? ZeroSince { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>A deduplicated blob: its manifest at <see cref="Key"/> and the chunks it holds a reference on (comma separated, repeats kept).</summary>
public class StorageBlob
{
    public string Key { get; set; } = "";
    public string ChunkIds { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>What starts a library rule (SP-181).</summary>
public enum LibraryRuleTrigger { FileAdded, FileChanged, FileDeleted, ColumnChanged }

/// <summary>
/// SharePoint's library rules (SP-181): when a file of the library is added, changed or deleted, or a column takes a value, tell the people
/// chosen. Run by the Worker from the audit log after <see cref="LastAuditId"/>.
/// </summary>
public class LibraryRule : Entity
{
    public Guid WorkspaceId { get; set; }
    public Guid LibraryId { get; set; }
    public string Name { get; set; } = "";
    public LibraryRuleTrigger Trigger { get; set; }
    /// <summary>ColumnChanged: the column key.</summary>
    public string? ColumnKey { get; set; }
    /// <summary>ColumnChanged: only when the column's text is this (null = any change).</summary>
    public string? EqualsText { get; set; }
    public List<Guid> UserIds { get; set; } = [];
    public bool Email { get; set; }
    /// <summary>The column to set on the file (null = the rule only notifies).</summary>
    public string? SetColumnKey { get; set; }
    /// <summary>The value to set, as JSON (null = clear the column).</summary>
    public string? SetValue { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Who saved the rule last: values are set with this person's rights.</summary>
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public long LastAuditId { get; set; }
}

/// <summary>OD-010: an album of photos and videos of its owner's drive; the files stay where they are.</summary>
public class PhotoAlbum : AuditableEntity
{
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Null = the first photo.</summary>
    public Guid? CoverFileId { get; set; }
    /// <summary>Being deleted: hidden from everyone while the access it gave is taken back.</summary>
    public DateTime? DeletedAt { get; set; }
}

public class PhotoAlbumItem : Entity
{
    public Guid AlbumId { get; set; }
    public Guid FileId { get; set; }
    public DateTime AddedAt { get; set; }
}

/// <summary>Someone the album is shared with.</summary>
public class PhotoAlbumMember : Entity
{
    public Guid AlbumId { get; set; }
    public Guid UserId { get; set; }
    public DateTime AddedAt { get; set; }
}

/// <summary>A permission the album gave (the person could not see the photo before): only those are taken back when the photo or the person leaves.</summary>
public class PhotoAlbumGrant : Entity
{
    public Guid AlbumId { get; set; }
    public Guid FileId { get; set; }
    public Guid UserId { get; set; }
}
