using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;

namespace BlueDrive.Infrastructure.MultiTenancy;

/// <summary>
/// <see cref="ITenantStore"/> on the platform table <c>tenants</c> (docs/chuyen-sang-blueid.md 3.8). Read on every request that names a
/// tenant, so rows are cached briefly (30 s; a status change on this node clears its entry). Creation is an idempotent insert, safe when two
/// API nodes meet a new tenant at the same moment.
/// </summary>
public sealed class TenantStore(NpgsqlDataSource data, IMemoryCache cache, TimeProvider clock) : ITenantStore
{
    private static readonly TimeSpan Keep = TimeSpan.FromSeconds(30);

    public async ValueTask<TenantInfo?> FindAsync(Guid tenantId, CancellationToken ct)
    {
        if (cache.TryGetValue(Key(tenantId), out TenantInfo? hit)) return hit;
        await using var cmd = data.CreateCommand("SELECT id, name, status, created_at, provisioned_at FROM tenants WHERE id = @id");
        cmd.Parameters.AddWithValue("id", tenantId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        TenantInfo? info = await r.ReadAsync(ct)
            ? new TenantInfo(r.GetGuid(0), r.GetString(1), ParseStatus(r.GetString(2)), DateTime.SpecifyKind(r.GetDateTime(3), DateTimeKind.Utc),
                r.IsDBNull(4) ? null : DateTime.SpecifyKind(r.GetDateTime(4), DateTimeKind.Utc))
            : null;
        if (info is not null) cache.Set(Key(tenantId), info, Keep);
        return info;
    }

    public async ValueTask<TenantInfo> EnsureAsync(Guid tenantId, string? name, CancellationToken ct)
    {
        if (await FindAsync(tenantId, ct) is { } known) return known;
        await using (var cmd = data.CreateCommand("""
            INSERT INTO tenants (id, name, status, connection_string, storage_prefix, wrapped_data_key, created_at)
            VALUES (@id, @name, 'active', NULL, @prefix, NULL, @now) ON CONFLICT (id) DO NOTHING
            """))
        {
            cmd.Parameters.AddWithValue("id", tenantId);
            cmd.Parameters.AddWithValue("name", name ?? "");
            cmd.Parameters.AddWithValue("prefix", PrefixOf(tenantId));
            cmd.Parameters.AddWithValue("now", clock.GetUtcNow().UtcDateTime);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        return await FindAsync(tenantId, ct) ?? throw new InvalidOperationException($"Không tạo được tenant {tenantId}.");
    }

    public async ValueTask<TenantPlacement> PlacementAsync(Guid tenantId, CancellationToken ct)
    {
        var key = ("tenant-placement", tenantId);
        if (cache.TryGetValue(key, out TenantPlacement? hit) && hit is not null) return hit;
        await using var cmd = data.CreateCommand("SELECT connection_string, storage_prefix, wrapped_data_key FROM tenants WHERE id = @id");
        cmd.Parameters.AddWithValue("id", tenantId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new MissingTenantException();
        var placement = new TenantPlacement(r.IsDBNull(0) ? null : r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : (byte[])r[2]);
        cache.Set(key, placement, TimeSpan.FromMinutes(5));
        return placement;
    }

    public async Task<IReadOnlyList<TenantInfo>> ListAsync(CancellationToken ct)
    {
        await using var cmd = data.CreateCommand("SELECT id, name, status, created_at, provisioned_at FROM tenants ORDER BY created_at");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TenantInfo>();
        while (await r.ReadAsync(ct))
            list.Add(new TenantInfo(r.GetGuid(0), r.GetString(1), ParseStatus(r.GetString(2)), DateTime.SpecifyKind(r.GetDateTime(3), DateTimeKind.Utc),
                r.IsDBNull(4) ? null : DateTime.SpecifyKind(r.GetDateTime(4), DateTimeKind.Utc)));
        return list;
    }

    public async Task<IReadOnlyList<Guid>> ProvisionedAsync(CancellationToken ct)
    {
        await using var cmd = data.CreateCommand("SELECT id FROM tenants WHERE provisioned_at IS NOT NULL AND status <> 'deleted' ORDER BY created_at");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var ids = new List<Guid>();
        while (await r.ReadAsync(ct)) ids.Add(r.GetGuid(0));
        return ids;
    }

    public async Task MarkProvisionedAsync(Guid tenantId, CancellationToken ct)
    {
        await using var cmd = data.CreateCommand("UPDATE tenants SET provisioned_at = @now WHERE id = @id AND provisioned_at IS NULL");
        cmd.Parameters.AddWithValue("id", tenantId);
        cmd.Parameters.AddWithValue("now", clock.GetUtcNow().UtcDateTime);
        await cmd.ExecuteNonQueryAsync(ct);
        cache.Remove(Key(tenantId));
    }

    public async Task SetStatusAsync(Guid tenantId, TenantStatus status, CancellationToken ct)
    {
        await EnsureAsync(tenantId, null, ct);
        await using var cmd = data.CreateCommand("UPDATE tenants SET status = @status WHERE id = @id AND status <> 'deleted'");
        cmd.Parameters.AddWithValue("id", tenantId);
        cmd.Parameters.AddWithValue("status", StatusText(status));
        await cmd.ExecuteNonQueryAsync(ct);
        cache.Remove(Key(tenantId));
    }

    /// <summary>The default tenant keeps the files stored before tenants existed; every other tenant has its own prefix.</summary>
    public static string PrefixOf(Guid tenantId) => tenantId == Tenancy.DefaultTenantId ? "" : $"t/{tenantId:N}/";

    private static (string, Guid) Key(Guid id) => ("tenant", id);

    private static string StatusText(TenantStatus s) => s switch
    {
        TenantStatus.Suspended => "suspended",
        TenantStatus.Deleted => "deleted",
        _ => "active",
    };

    private static TenantStatus ParseStatus(string s) => s switch
    {
        "suspended" => TenantStatus.Suspended,
        "deleted" => TenantStatus.Deleted,
        _ => TenantStatus.Active,
    };
}
