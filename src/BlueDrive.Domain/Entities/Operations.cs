using BlueDrive.Domain.Common;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Domain.Entities;

/// <summary>Append-only audit trail with a hash chain (Hash = SHA256(PrevHash + canonical record)).</summary>
public class AuditLog
{
    public long Id { get; set; }
    public Guid? UserId { get; set; }
    public string? Username { get; set; }
    public Guid? OrganizationId { get; set; }
    public AuditAction Action { get; set; }
    public ResourceType? ResourceType { get; set; }
    public Guid? ResourceId { get; set; }
    public string? ResourceName { get; set; }
    public Guid? WorkspaceId { get; set; }
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public string? Detail { get; set; }
    public DateTime OccurredAt { get; set; }
    public string? PrevHash { get; set; }
    public string Hash { get; set; } = "";
}

public class Alert : Entity
{
    public AlertType Type { get; set; }
    public AlertSeverity Severity { get; set; }
    public string Message { get; set; } = "";
    public Guid? RelatedUserId { get; set; }
    public Guid? RelatedWorkspaceId { get; set; }
    public bool IsAcknowledged { get; set; }
    public Guid? AcknowledgedBy { get; set; }
    public DateTime? AcknowledgedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>A setting of the platform (step B7e): the only value of a platform key, and the default of every tenant for the other keys.</summary>
public class SystemSetting
{
    public string Key { get; set; } = "";
    public string ValueJson { get; set; } = "null";
    public DateTime UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>A tenant's own value of a setting (step B7e): its policies (sharing, guests, branding, BlueSite…) override the platform's.</summary>
public class TenantSetting
{
    public string Key { get; set; } = "";
    public string ValueJson { get; set; } = "null";
    public DateTime UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

public class BackupJob : Entity
{
    public BackupType Type { get; set; }
    public JobStatus Status { get; set; }
    /// <summary>"full" or "incremental" for the file archive part.</summary>
    public string Mode { get; set; } = "full";
    public DateTime CreatedAt { get; set; }
    public Guid? RequestedBy { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? DbDumpKey { get; set; }
    public string? FilesArchiveKey { get; set; }
    public string? ManifestKey { get; set; }
    public long SizeBytes { get; set; }
    public string? Checksum { get; set; }
    public string? Error { get; set; }
}

public class SupportTicket : Entity
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public TicketPriority Priority { get; set; }
    public TicketStatus Status { get; set; } = TicketStatus.Moi;
    public Guid ReporterId { get; set; }
    public Guid? AssigneeId { get; set; }
    public List<Guid> AttachmentFileIds { get; set; } = [];
    public DateTime ReceivedAt { get; set; }
    public DateTime DueAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public string? Resolution { get; set; }
    public List<TicketEvent> Events { get; set; } = [];
}

public class TicketEvent : Entity
{
    public Guid TicketId { get; set; }
    public Guid? UserId { get; set; }
    public string EventType { get; set; } = "";
    public string? Note { get; set; }
    public DateTime OccurredAt { get; set; }
}

public class ChangeLog : Entity
{
    public string Version { get; set; } = "";
    public string ChangeType { get; set; } = "";
    public string Description { get; set; } = "";
    public Guid? AppliedBy { get; set; }
    public DateTime AppliedAt { get; set; }
}

/// <summary>
/// A request of the BlueAdmin administration contract (section 6 offboarding, section 8 long operations): what was asked, each step's
/// result, progress. Also the idempotency record of the request (<see cref="RequestId"/> answered again for 24 hours).
/// </summary>
public class AdminOperation : Entity
{
    /// <summary>"offboarding".</summary>
    public string Kind { get; set; } = "";
    /// <summary>The UUID BlueAdmin sent with the request.</summary>
    public Guid RequestId { get; set; }
    /// <summary>The person the operation is about (the leaver).</summary>
    public Guid SubjectId { get; set; }
    public Guid RequestedBy { get; set; }
    /// <summary>The steps and their parameters (JSON).</summary>
    public string RequestJson { get; set; } = "[]";
    /// <summary>Each step's <c>{ id, status, messageKey, args }</c> (JSON).</summary>
    public string ResultsJson { get; set; } = "[]";
    /// <summary>RUNNING, SUCCEEDED, FAILED, PARTIAL.</summary>
    public string Status { get; set; } = "RUNNING";
    public int Progress { get; set; }
    /// <summary>Answered with 202 and this operation (a long step), or 200 with the results.</summary>
    public bool Background { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Background report/export job (#5 non-functional: large exports run async).</summary>
public class ReportJob : Entity
{
    public Guid RequestedBy { get; set; }
    public string ReportType { get; set; } = "";
    public string Format { get; set; } = "xlsx";
    public string ParametersJson { get; set; } = "{}";
    /// <summary>"vi" or "en": the language of the person who asked, for the headings and labels of the file (built later, by the Worker).</summary>
    public string Language { get; set; } = "en";
    /// <summary>What it is about, when it belongs to something: the eDiscovery case of an export.</summary>
    public Guid? SubjectId { get; set; }
    public JobStatus Status { get; set; }
    public int Progress { get; set; }
    public string? ResultKey { get; set; }
    public string? ResultFileName { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
}

public class SystemLog
{
    public long Id { get; set; }
    public DateTime Timestamp { get; set; }
    public string Level { get; set; } = "";
    public string Message { get; set; } = "";
    public string? Exception { get; set; }
    public string? Source { get; set; }
    public string? Properties { get; set; }
}

/// <summary>Information-security incident record (HSMT 3.4): detection, handling, coordination and conclusion.</summary>
public class SecurityIncident : Entity
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public IncidentCategory Category { get; set; }
    public IncidentSeverity Severity { get; set; }
    public IncidentStatus Status { get; set; } = IncidentStatus.Reported;
    public DateTime DetectedAt { get; set; }
    public DateTime ReportedAt { get; set; }
    public Guid ReporterId { get; set; }
    public Guid? HandlerId { get; set; }
    /// <summary>Monitoring alert the incident was opened from, if any.</summary>
    public Guid? AlertId { get; set; }
    public string? AffectedSystems { get; set; }
    public string? Cause { get; set; }
    public string? CoordinatingParties { get; set; }
    public string? Remediation { get; set; }
    public string? Conclusion { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public List<IncidentEvent> Events { get; set; } = [];
}

public class IncidentEvent : Entity
{
    public Guid IncidentId { get; set; }
    public Guid? UserId { get; set; }
    public string EventType { get; set; } = "";
    public string? Note { get; set; }
    public DateTime OccurredAt { get; set; }
}

/// <summary>Announcement shown as a banner to every signed-in user between StartsAt and EndsAt (5.2).</summary>
public class SystemAnnouncement : Entity
{
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public AnnouncementLevel Level { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>When "Báo cho tôi" of a folder or library sends: as soon as something changes, or one summary a day.</summary>
public enum FolderAlertFrequency { Immediate, Daily }

/// <summary>
/// SharePoint's "Notify me" on a library or folder (SP-182): a person's own subscription to changes of the files under it. The Worker reads
/// the audit log after <see cref="LastAuditId"/> and tells the person about what others changed and they may still see.
/// </summary>
/// <summary>
/// One search, for the administrators' search report (SP-263): the words (normalised), how many results and where it was searched.
/// Who searched is not kept; rows go after 90 days.
/// </summary>
public class SearchQueryLog : Entity
{
    public string Query { get; set; } = "";
    /// <summary>"files" (BlueDrive search) or "sites" (BlueSite search).</summary>
    public string Scope { get; set; } = "";
    public int Results { get; set; }
    public DateTime At { get; set; }
}

/// <summary>A workspace (group or site library) a person pinned to "Quick access" in the side menu (OneDrive's Quick access, OD-167).</summary>
public class QuickAccessPin : Entity
{
    public Guid UserId { get; set; }
    public Guid WorkspaceId { get; set; }
    public DateTime PinnedAt { get; set; }
}

public class FolderAlert : Entity
{
    public Guid UserId { get; set; }
    public Guid WorkspaceId { get; set; }
    /// <summary>Null: the whole library / workspace.</summary>
    public Guid? FolderId { get; set; }
    public FolderAlertFrequency Frequency { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>The last audit entry already looked at (entries are numbered in order).</summary>
    public long LastAuditId { get; set; }
    public DateTime? LastSentAt { get; set; }
}
