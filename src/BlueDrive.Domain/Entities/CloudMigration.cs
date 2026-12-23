using BlueDrive.Domain.Common;

namespace BlueDrive.Domain.Entities;

// Moving files from Google Workspace, Dropbox Business and Box (SP-307, docs/chuyen-tu-dam-may-khac.md). Read only at the source.

/// <summary>How BlueDrive reads the customer's other cloud: the application the customer registered there.</summary>
public class CloudConnection : Entity
{
    public string Name { get; set; } = "";
    /// <summary>google, dropbox, box.</summary>
    public string Provider { get; set; } = "";
    /// <summary>The application's credential (JSON), protected (<c>ISensitiveDataProtector</c>); null once removed.</summary>
    public string? ProtectedCredential { get; set; }
    /// <summary>What the credential is, to recognise it (service account address, app key, client id); not secret.</summary>
    public string Account { get; set; } = "";
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CheckedAt { get; set; }
    /// <summary>Why the last check failed; null when it worked (or there was none).</summary>
    public string? CheckError { get; set; }
}

public class CloudMigration : Entity
{
    public Guid ConnectionId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>created, dry_running, dry_run_done, running, completed, failed.</summary>
    public string Status { get; set; } = "created";
    /// <summary>What goes where (JSON).</summary>
    public string MappingJson { get; set; } = "[]";
    /// <summary>What goes along with the files (JSON).</summary>
    public string OptionsJson { get; set; } = "{}";
    /// <summary>Results of the last dry run and the last run (JSON).</summary>
    public string StatsJson { get; set; } = "{}";
    public int Progress { get; set; }
    public string? Error { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
}

/// <summary>One folder or file moved: a second run skips what is there and unchanged.</summary>
public class CloudMigrationItem : Entity
{
    public Guid MigrationId { get; set; }
    /// <summary>The person or shared drive it came from (as in the mapping).</summary>
    public string Source { get; set; } = "";
    /// <summary>Id at the source, unique in a migration with <see cref="Source"/>.</summary>
    public string SourceKey { get; set; } = "";
    /// <summary>folder, file.</summary>
    public string Kind { get; set; } = "";
    public string Path { get; set; } = "";
    public Guid? TargetId { get; set; }
    /// <summary>Changes at the source when the content does.</summary>
    public string? Tag { get; set; }
    public long Size { get; set; }
    /// <summary>done, renamed, failed, skipped.</summary>
    public string Status { get; set; } = "done";
    public string? Note { get; set; }
    /// <summary>Who has access at the source and is not in BlueDrive, a line each; empty: everybody was found; null: sharing has not been moved.</summary>
    public string? Unshared { get; set; }
    public DateTime UpdatedAt { get; set; }
}
