using BlueDrive.Domain.Common;

namespace BlueDrive.Domain.Entities;

// Moving content from Microsoft 365 (SharePoint Online, OneDrive) through Microsoft Graph (docs/chuyen-tu-microsoft365.md).

/// <summary>The customer's read-only Entra application: what BlueDrive signs in to Graph with.</summary>
public class M365Connection : Entity
{
    public string Name { get; set; } = "";
    /// <summary>Directory (tenant) id of the customer's Entra.</summary>
    public string DirectoryId { get; set; } = "";
    /// <summary>Application (client) id.</summary>
    public string ClientId { get; set; } = "";
    /// <summary>Client secret, protected (<c>ISensitiveDataProtector</c>); null once removed.</summary>
    public string? ProtectedSecret { get; set; }
    /// <summary>When the secret expires in Entra, as the administrator entered it (a reminder, not checked by Graph).</summary>
    public DateTime? SecretExpiresAt { get; set; }
    /// <summary>
    /// The certificate BlueDrive made for this connection (PKCS#12 with its private key, protected like the secret); the administrator puts its
    /// public part (.cer) on the Entra application. Preferred to a secret: the private key never leaves BlueDrive. Null once removed.
    /// </summary>
    public string? ProtectedCertificate { get; set; }
    public string? CertificateThumbprint { get; set; }
    public DateTime? CertificateExpiresAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CheckedAt { get; set; }
    /// <summary>Result of the last check: what the application can read (JSON).</summary>
    public string? CheckJson { get; set; }
}

/// <summary>One migration: its sources, where they go, options, state and figures.</summary>
public class M365Migration : Entity
{
    public Guid ConnectionId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>created, scanning, scanned, dry_running, dry_run_done, running, completed, failed.</summary>
    public string Status { get; set; } = "created";
    /// <summary>Sites and OneDrives chosen, each with its target (JSON).</summary>
    public string ScopeJson { get; set; } = "{}";
    /// <summary>Versions to keep, permissions on or off (JSON).</summary>
    public string OptionsJson { get; set; } = "{}";
    /// <summary>The inventory (scan) and the transfer's figures (JSON).</summary>
    public string StatsJson { get; set; } = "{}";
    public int Progress { get; set; }
    public string? Error { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
}

/// <summary>A library, OneDrive, list or page set of a migration: where it goes and where the transfer got to.</summary>
public class M365Source : Entity
{
    public Guid MigrationId { get; set; }
    /// <summary>drive, list, pages.</summary>
    public string Kind { get; set; } = "";
    public string? SiteId { get; set; }
    /// <summary>Graph id of the drive or list (the site id for pages).</summary>
    public string SourceId { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? TargetId { get; set; }
    /// <summary>Where the current pass got to (Graph <c>@odata.nextLink</c>).</summary>
    public string? NextLink { get; set; }
    /// <summary>Delta link of the last complete pass: the next pass asks for changes only.</summary>
    public string? DeltaLink { get; set; }
    public string Status { get; set; } = "pending";
    public string StatsJson { get; set; } = "{}";
}

/// <summary>One object moved (folder, file, list item, page): makes a second run skip what is already there and the report possible.</summary>
public class M365Item : Entity
{
    public Guid MigrationId { get; set; }
    public Guid SourceRowId { get; set; }
    /// <summary>Graph id of the object, unique in a migration with <see cref="SourceRowId"/>.</summary>
    public string SourceKey { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Path { get; set; } = "";
    public Guid? TargetId { get; set; }
    /// <summary>Graph cTag (content) or eTag of what was moved: unchanged means nothing to do.</summary>
    public string? Tag { get; set; }
    public long Size { get; set; }
    public string? SourceHash { get; set; }
    public string? TargetHash { get; set; }
    /// <summary>done, failed, skipped, renamed.</summary>
    public string Status { get; set; } = "done";
    public string? Note { get; set; }
    public DateTime UpdatedAt { get; set; }
}
