using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.Infrastructure.Storage;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BlueDrive.Infrastructure.MultiTenancy;

/// <summary>
/// Removes a tenant BlueID deleted (docs/chuyen-sang-blueid.md 3.7 "Vòng đời tenant", step B8d): every row of the tenant in every business
/// table, its files (its storage prefix), then its data key — forgetting the key is a crypto-erase of whatever is left, old backups included.
/// A platform job (it crosses the tenant filter on purpose); only for a tenant marked deleted, never the default tenant. Idempotent: a
/// failed run is simply run again.
/// </summary>
public sealed class TenantPurger(AppDbContext db, NpgsqlDataSource data, ITenantStore tenants, IFileStorage storage, IMemoryCache cache,
    ILogger<TenantPurger> log)
{
    /// <summary>Tables written only by hand-written SQL (B7c), emptied first.</summary>
    private static readonly string[] RawTables =
        ["search.documents", "analytics.daily_site_stats", "analytics.daily_site_hours", "analytics.daily_page_stats", "analytics.daily_file_stats"];

    [AutomaticRetry(Attempts = 3)]
    [Queue(Jobs.HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(Guid tenantId, CancellationToken ct)
    {
        if (tenantId == Tenancy.DefaultTenantId) throw new InvalidOperationException("Không xoá tổ chức mặc định.");
        if (await tenants.FindAsync(tenantId, ct) is not { Status: TenantStatus.Deleted })
            throw new InvalidOperationException($"Tổ chức {tenantId} chưa bị BlueID xoá: không xoá dữ liệu.");
        var rows = 0;
        await using (var conn = await data.OpenConnectionAsync(ct))
        await using (var tx = await conn.BeginTransactionAsync(ct))
        {
            // The audit log only lets the rows of the tenant being purged go, and only inside this transaction (migration TenantPurge).
            await using (var set = new NpgsqlCommand("SELECT set_config('bluedrive.purge_tenant', @t, true)", conn, tx))
            {
                set.Parameters.AddWithValue("t", tenantId.ToString());
                await set.ExecuteNonQueryAsync(ct);
            }
            foreach (var table in RawTables.Concat(TablesChildrenFirst(db.Model)))
            {
                await using var delete = new NpgsqlCommand($"DELETE FROM {table} WHERE tenant_id = @t", conn, tx) { CommandTimeout = 0 };
                delete.Parameters.AddWithValue("t", tenantId);
                rows += await delete.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
        // Files: everything under the tenant's prefix (never empty for a tenant other than the default one).
        var prefix = (await tenants.PlacementAsync(tenantId, ct)).StoragePrefix;
        if (string.IsNullOrEmpty(prefix)) throw new InvalidOperationException("Tổ chức không có tiền tố kho riêng: không xoá tệp.");
        var files = 0;
        await foreach (var blob in storage.ListAsync(prefix, ct))
        {
            await storage.DeleteAsync(blob.Key, ct);
            files++;
        }
        // The key last: unreadable is what is left anywhere (other nodes forget their cached copy within its 10 minutes).
        await using (var forget = data.CreateCommand("UPDATE tenants SET wrapped_data_key = NULL WHERE id = @id"))
        {
            forget.Parameters.AddWithValue("id", tenantId);
            await forget.ExecuteNonQueryAsync(ct);
        }
        cache.Remove(("tenant-data-key", tenantId));
        log.LogWarning("Đã xoá tổ chức {Tid}: {Rows} dòng, {Files} tệp, khoá dữ liệu", tenantId, rows, files);
        return rows;
    }

    /// <summary>Every business table, a table before the tables it refers to (foreign keys), so no delete waits on a child row.</summary>
    public static IReadOnlyList<string> TablesChildrenFirst(IModel model)
    {
        var types = model.GetEntityTypes().Where(AppDbContext.IsTenantOwned).Where(t => t.GetTableName() is not null).ToList();
        static string Name(IEntityType t) => (t.GetSchema() is { } s ? s + "." : "") + t.GetTableName();
        var names = types.Select(Name).Distinct().ToList();
        // principal table → the tables referring to it
        var children = names.ToDictionary(n => n, _ => new HashSet<string>());
        foreach (var t in types)
            foreach (var fk in t.GetForeignKeys())
            {
                var (child, parent) = (Name(t), Name(fk.PrincipalEntityType));
                if (child != parent && children.ContainsKey(parent)) children[parent].Add(child);
            }
        var order = new List<string>();
        var state = new Dictionary<string, int>();
        void Visit(string n)
        {
            if (state.TryGetValue(n, out var s)) { if (s == 1) throw new InvalidOperationException($"Vòng khoá ngoại qua {n}."); return; }
            state[n] = 1;
            foreach (var c in children[n]) Visit(c);
            state[n] = 2;
            order.Add(n); // after its children
        }
        foreach (var n in names.OrderBy(n => n, StringComparer.Ordinal)) Visit(n);
        return order;
    }
}
