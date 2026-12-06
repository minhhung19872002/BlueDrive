using System.Security.Cryptography;
using BlueDrive.Application.Abstractions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BlueDrive.Infrastructure.Storage;

/// <summary>
/// Per-tenant data keys (docs/chuyen-sang-blueid.md 3.7 "Kho tệp", step B7d). The key hierarchy is master key (KEK, STORAGE_MASTER_KEY) →
/// tenant key (kept wrapped in <c>tenants.wrapped_data_key</c>) → the random key of each blob. Forgetting a tenant key makes every blob of
/// the tenant unreadable, old backups included (crypto-erase on tenant.deleted, step B8). A tenant key is made the first time the tenant
/// stores an encrypted blob; two API nodes doing it at once keep the first one written.
/// </summary>
public sealed class TenantKeyring(NpgsqlDataSource data, ITenantStore tenants, IMemoryCache cache, IOptions<StorageOptions> options)
{
    /// <summary>Marks a blob key wrapped by a tenant key: <c>t1:{tenant:N}:{base64}</c>. Without it, the blob key is wrapped by the master key (before B7d).</summary>
    public const string Marker = "t1:";

    private readonly byte[]? _master = FileContentService.LoadMasterKey(options.Value);

    /// <summary>Wraps a blob key with the tenant's key.</summary>
    public async Task<string> WrapAsync(Guid tenantId, byte[] blobKey, CancellationToken ct)
    {
        var key = await KeyAsync(tenantId, create: true, ct);
        return $"{Marker}{tenantId:N}:{ChunkedAesGcm.WrapKey(key, blobKey)}";
    }

    /// <summary>Unwraps a blob key: with the key of the tenant named in it, or with the master key for blobs stored before tenant keys.</summary>
    public async Task<byte[]> UnwrapAsync(string wrapped, CancellationToken ct)
    {
        if (!wrapped.StartsWith(Marker, StringComparison.Ordinal))
            return ChunkedAesGcm.UnwrapKey(Master(), wrapped);
        var colon = wrapped.IndexOf(':', Marker.Length);
        if (colon < 0 || !Guid.TryParseExact(wrapped.AsSpan(Marker.Length, colon - Marker.Length), "N", out var tenantId))
            throw new CryptographicException("Khóa dữ liệu của tệp không đúng định dạng.");
        var key = await KeyAsync(tenantId, create: false, ct);
        return ChunkedAesGcm.UnwrapKey(key, wrapped[(colon + 1)..]);
    }

    /// <summary>The tenant's own key (made the first time it is needed): server-side deduplication derives the chunk names and keys from it.</summary>
    public Task<byte[]> TenantKeyAsync(Guid tenantId, bool create, CancellationToken ct) => KeyAsync(tenantId, create, ct);

    private byte[] Master() => _master ?? throw new InvalidOperationException("Thiếu khóa chủ để giải mã dữ liệu (STORAGE_MASTER_KEY).");

    private async Task<byte[]> KeyAsync(Guid tenantId, bool create, CancellationToken ct)
    {
        var cacheKey = ("tenant-data-key", tenantId);
        if (cache.TryGetValue(cacheKey, out byte[]? hit) && hit is not null) return hit;
        var wrapped = await ReadAsync(tenantId, ct);
        if (wrapped is null)
        {
            if (!create) throw new CryptographicException("Tổ chức không còn khóa dữ liệu: tệp không giải mã được.");
            await tenants.EnsureAsync(tenantId, null, ct);
            var fresh = RandomNumberGenerator.GetBytes(32);
            await using (var cmd = data.CreateCommand("UPDATE tenants SET wrapped_data_key = @k WHERE id = @id AND wrapped_data_key IS NULL"))
            {
                cmd.Parameters.AddWithValue("id", tenantId);
                cmd.Parameters.AddWithValue("k", Convert.FromBase64String(ChunkedAesGcm.WrapKey(Master(), fresh)));
                await cmd.ExecuteNonQueryAsync(ct);
            }
            CryptographicOperations.ZeroMemory(fresh);
            wrapped = await ReadAsync(tenantId, ct) ?? throw new InvalidOperationException($"Không tạo được khóa dữ liệu cho tổ chức {tenantId}.");
        }
        var key = ChunkedAesGcm.UnwrapKey(Master(), Convert.ToBase64String(wrapped));
        cache.Set(cacheKey, key, TimeSpan.FromMinutes(10));
        return key;
    }

    private async Task<byte[]?> ReadAsync(Guid tenantId, CancellationToken ct)
    {
        await using var cmd = data.CreateCommand("SELECT wrapped_data_key FROM tenants WHERE id = @id");
        cmd.Parameters.AddWithValue("id", tenantId);
        return await cmd.ExecuteScalarAsync(ct) as byte[];
    }
}
