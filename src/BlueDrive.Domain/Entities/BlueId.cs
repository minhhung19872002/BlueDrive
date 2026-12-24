namespace BlueDrive.Domain.Entities;

// Platform tables of the BlueID integration (docs/chuyen-sang-blueid.md 3.4): shared by every API node, never tenant data.

/// <summary>
/// A customer organisation (docs/chuyen-sang-blueid.md 3.7–3.8, platform table). The id is the BlueID tenant id (<c>tid</c>); the built-in
/// sign-in has one, <c>Tenancy.DefaultTenantId</c>. Where its data lives is here so that a large tenant can move without code changes.
/// </summary>
public class Tenant
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public Enums.TenantStatus Status { get; set; }
    /// <summary>Null: the shared database.</summary>
    public string? ConnectionString { get; set; }
    /// <summary>Prefix of the tenant's objects in the file store.</summary>
    public string StoragePrefix { get; set; } = "";
    /// <summary>The tenant's data key wrapped by the master key (step B7d).</summary>
    public byte[]? WrappedDataKey { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>When its reference data (system roles, labels) was made (step B8b); null: not yet.</summary>
    public DateTime? ProvisionedAt { get; set; }
}

/// <summary>A revocation from a BlueID event (contract 7.5): a person's tokens up to <see cref="Toe"/>, a session, or a whole tenant.</summary>
public class BlueIdRevocation
{
    /// <summary>"user" (key = sub), "session" (key = sid) or "tenant" (key = tid).</summary>
    public string Kind { get; set; } = "";
    public string Key { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime Toe { get; set; }
    /// <summary>When the row was written, by the database's clock: nodes read what is new since they last looked.</summary>
    public DateTime RecordedAt { get; set; }
}

/// <summary>A security event already handled (duplicate <c>jti</c> refused for 7 days, contract 7.1).</summary>
public class BlueIdSeenEvent
{
    public string Jti { get; set; } = "";
    public DateTime ReceivedAt { get; set; }
}

/// <summary>
/// Where the directory delta of a tenant stands (contract 8.5): the token of the last round, written in the same transaction as the data
/// that round brought (BlueID docs/11 7 "IBlueIdDirectoryClient").
/// </summary>
public class BlueIdDeltaToken
{
    public string TenantId { get; set; } = "";
    /// <summary>"orgUnits", "users" or "groups".</summary>
    public string Kind { get; set; } = "";
    public string Token { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
}

/// <summary>The last <c>bid_seq</c> handled for one subject (older events of it are skipped, contract 7.1).</summary>
public class BlueIdSubjectSeq
{
    public string SubjectType { get; set; } = "";
    public string SubjectId { get; set; } = "";
    public long Seq { get; set; }
}
