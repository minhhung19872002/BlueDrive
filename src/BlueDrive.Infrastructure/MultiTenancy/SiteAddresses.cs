using BlueDrive.Application.Abstractions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace BlueDrive.Infrastructure.MultiTenancy;

/// <summary>
/// <see cref="ISiteAddresses"/> on the platform table <c>tenant_site_names</c>. Asked on every request, so answers are cached for 30 s; a
/// change on this node clears its own entries. Unknown names are cached under a size limit of their own (they come from anyone's DNS label).
/// </summary>
public sealed class SiteAddresses : ISiteAddresses, IDisposable
{
    private static readonly TimeSpan Keep = TimeSpan.FromSeconds(30);
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 20_000 });
    private readonly NpgsqlDataSource _data;
    private readonly TimeProvider _clock;

    public SiteAddresses(NpgsqlDataSource data, IConfiguration config, TimeProvider clock)
    {
        (_data, _clock) = (data, clock);
        // docker-compose passes a variable nobody set as "".
        if (config["Sites:BaseUrl"] is not { } url || string.IsNullOrWhiteSpace(url)) return;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeHttps || root.AbsolutePath != "/" || root.Query.Length > 0)
            throw new InvalidOperationException($"Sites:BaseUrl must be an https address without a path (it is '{url}').");
        Root = root;
    }

    public Uri? Root { get; }

    public async ValueTask<SiteHost> ResolveAsync(string host, CancellationToken ct)
    {
        if (Root is null) return SiteHost.Drive;
        host = host.TrimEnd('.').ToLowerInvariant();
        if (host == Root.Host) return new SiteHost(SiteHostKind.Root, Url: Address(null));
        if (!host.EndsWith("." + Root.Host, StringComparison.Ordinal)) return SiteHost.Drive;
        var name = host[..^(Root.Host.Length + 1)];
        if (!SiteNames.IsValid(name)) return SiteHost.Unknown;
        if (_cache.TryGetValue(("host", name), out SiteHost? hit) && hit is not null) return hit;
        await using var cmd = _data.CreateCommand("""
            SELECT n.tenant_id, c.name FROM tenant_site_names n
            JOIN tenant_site_names c ON c.tenant_id = n.tenant_id AND c.is_current
            WHERE n.name = @name AND NOT EXISTS (SELECT 1 FROM tenants t WHERE t.id = n.tenant_id AND t.status = 'deleted')
            """);
        cmd.Parameters.AddWithValue("name", name);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var found = SiteHost.Unknown;
        if (await r.ReadAsync(ct))
            found = new SiteHost(r.GetString(1) == name ? SiteHostKind.Site : SiteHostKind.Moved, r.GetGuid(0), Address(r.GetString(1)));
        return Remember(("host", name), found);
    }

    public async ValueTask<string?> UrlAsync(Guid tenantId, CancellationToken ct) =>
        Root is not null && await NameAsync(tenantId, ct) is { } name ? Address(name) : null;

    public async ValueTask<string?> NameAsync(Guid tenantId, CancellationToken ct)
    {
        if (_cache.TryGetValue(("tenant", tenantId), out string? hit)) return hit;
        await using var cmd = _data.CreateCommand("SELECT name FROM tenant_site_names WHERE tenant_id = @id AND is_current");
        cmd.Parameters.AddWithValue("id", tenantId);
        return Remember(("tenant", tenantId), (string?)await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<bool> FollowAsync(Guid tenantId, string? name, IEnumerable<string> former, CancellationToken ct)
    {
        if (name is not null && !SiteNames.IsValid(name)) name = null;
        var old = former.Where(n => n != name && SiteNames.IsValid(n)).Distinct().ToList();
        await using var conn = await _data.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var known = new Dictionary<string, bool>();
        await using (var read = new NpgsqlCommand("SELECT name, is_current FROM tenant_site_names WHERE tenant_id = @id FOR UPDATE", conn, tx))
        {
            read.Parameters.AddWithValue("id", tenantId);
            await using var r = await read.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) known[r.GetString(0)] = r.GetBoolean(1);
        }
        if (known.FirstOrDefault(k => k.Value).Key == name && old.All(known.ContainsKey)) return true;
        await using (var clear = new NpgsqlCommand("UPDATE tenant_site_names SET is_current = false WHERE tenant_id = @id AND is_current", conn, tx))
        {
            clear.Parameters.AddWithValue("id", tenantId);
            await clear.ExecuteNonQueryAsync(ct);
        }
        foreach (var (each, current) in old.Select(n => (n, false)).Concat(name is null ? [] : [(name, true)]))
        {
            // A name of another tenant is left alone: no row comes back.
            await using var set = new NpgsqlCommand("""
                INSERT INTO tenant_site_names (name, tenant_id, is_current, created_at) VALUES (@name, @id, @current, @now)
                ON CONFLICT (name) DO UPDATE SET is_current = @current WHERE tenant_site_names.tenant_id = @id
                RETURNING 1
                """, conn, tx);
            set.Parameters.AddWithValue("name", each);
            set.Parameters.AddWithValue("id", tenantId);
            set.Parameters.AddWithValue("current", current);
            set.Parameters.AddWithValue("now", _clock.GetUtcNow().UtcDateTime);
            if (await set.ExecuteScalarAsync(ct) is null && current) return false;
        }
        await tx.CommitAsync(ct);
        _cache.Clear();
        return true;
    }

    public void Dispose() => _cache.Dispose();

    private string Address(string? name) =>
        $"https://{(name is null ? "" : name + ".")}{Root!.Host}{(Root.IsDefaultPort ? "" : ":" + Root.Port)}";

    private T Remember<T>(object key, T value) => _cache.Set(key, value, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Keep, Size = 1 });
}
