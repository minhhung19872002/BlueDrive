using BlueDrive.Application.Abstractions;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Infrastructure.MultiTenancy;

/// <summary>
/// Makes a tenant's reference data the first time BlueDrive meets it (docs/chuyen-sang-blueid.md 3.7 "Vòng đời tenant", step B8b): system
/// roles with their functions and the default sensitivity labels. Permission levels and "Everyone" come with the permission model's first
/// projection, settings from the platform's values, units and people from BlueID's directory. Data of the old tender (catalogues, the
/// "TTTT" unit, a local admin) stay with the default tenant only. Idempotent and serialised per tenant, so API nodes meeting a new
/// tenant together make it once.
/// </summary>
public sealed class TenantProvisioner(AppDbContext db, ITenantStore tenants, IPermissionService permissions)
{
    /// <summary>The tenant of the context (the request's), made ready once.</summary>
    /// <returns>true when it was made ready now (its directory has not been read yet).</returns>
    public async Task<bool> EnsureAsync(CancellationToken ct)
    {
        var tenantId = db.CurrentTenantId;
        if (await tenants.FindAsync(tenantId, ct) is { ProvisionedAt: not null }) return false;
        await tenants.EnsureAsync(tenantId, null, ct);
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"bluedrive:tenant-provision:" + tenantId}))", ct);
            await TenantReferenceData.SeedAsync(db, new HashSet<string>(), ct);
            await tx.CommitAsync(ct);
        }
        await tenants.MarkProvisionedAsync(tenantId, ct);
        permissions.Invalidate();
        return true;
    }
}
