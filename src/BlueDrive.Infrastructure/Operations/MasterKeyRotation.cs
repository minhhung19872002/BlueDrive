using System.Security.Cryptography;
using System.Xml.Linq;
using BlueDrive.Infrastructure.Media;
using BlueDrive.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BlueDrive.Infrastructure.Operations;

/// <param name="Rewrapped">Values now under the new key.</param>
/// <param name="Already">Values that were under the new key before (a second run).</param>
public sealed record MasterKeyRotationReport(int Rewrapped, int Already);

/// <summary>
/// Replaces the storage master key (STORAGE_MASTER_KEY). It only wraps other keys, so files stay as they are: the wrapped keys in the
/// database are opened with the current key and wrapped with the new one, all in one transaction. A value neither key opens stops the
/// whole run and nothing changes. API and worker must be stopped: they hold the old key in memory (scripts/rotate-master-key.*).
/// </summary>
public sealed class MasterKeyRotation(NpgsqlDataSource data, IOptions<StorageOptions> options, ILogger<MasterKeyRotation> logger)
{
    /// <summary>Columns that hold a data key wrapped by the master key: on its own, or after the blob's name (<see cref="DerivedKeys"/>).</summary>
    public static readonly (string Table, string Column, bool Composed)[] TextColumns =
    [
        ("file_versions", "wrapped_key", false),
        ("lists.attachments", "wrapped_key", false),
        ("files", "thumbnail_key", true),
        ("files", "preview_key", true),
        ("report_jobs", "result_key", true),
    ];

    public async Task<MasterKeyRotationReport> RotateAsync(string newKeyBase64, CancellationToken ct)
    {
        var current = FileContentService.LoadMasterKey(options.Value) ?? throw new InvalidOperationException("Thiếu khóa chủ hiện tại (STORAGE_MASTER_KEY).");
        var next = FileContentService.LoadMasterKey(new StorageOptions { MasterKey = newKeyBase64 }) ?? throw new InvalidOperationException("Thiếu khóa chủ mới.");
        if (CryptographicOperations.FixedTimeEquals(current, next)) throw new InvalidOperationException("Khóa chủ mới trùng khóa hiện tại.");

        await using var connection = await data.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await ExecuteAsync(connection, "LOCK TABLE tenants, data_protection_keys, " + string.Join(", ", TextColumns.Select(c => c.Table).Distinct()) + " IN SHARE ROW EXCLUSIVE MODE", ct);
        var (rewrapped, already) = (0, 0);

        // Every tenant's key; the blob keys under it (t1:, c1:) need no change.
        foreach (var (id, wrapped) in await ReadAsync<Guid, byte[]>(connection, "SELECT id, wrapped_data_key FROM tenants WHERE wrapped_data_key IS NOT NULL", ct))
        {
            if (Rewrap(current, next, Convert.ToBase64String(wrapped), $"tenants {id}") is not { } fresh) { already++; continue; }
            await ExecuteAsync(connection, "UPDATE tenants SET wrapped_data_key = @v WHERE id = @k", ct, ("v", Convert.FromBase64String(fresh)), ("k", id));
            rewrapped++;
        }

        // Blobs stored before tenant keys, or without a tenant. Copies of a file share a value and are recognised by it (emptying the trash
        // keeps a blob another row names): one old value becomes one new value, in every row and column that has it.
        var fresher = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (table, column, composed) in TextColumns)
        {
            var plain = composed ? $"split_part({column}, '#', 2)" : column;
            var values = await ReadAsync<string, string>(connection,
                $"SELECT DISTINCT {column}, {plain} FROM {table} WHERE {plain} <> '' AND {plain} NOT LIKE '{TenantKeyring.Marker}%' AND {plain} NOT LIKE '{DedupStore.Marker}%'", ct);
            foreach (var (whole, wrapped) in values)
            {
                if (!fresher.TryGetValue(wrapped, out var fresh)) fresher[wrapped] = fresh = Rewrap(current, next, wrapped, $"{table}.{column}");
                if (fresh is null) { already++; continue; }
                var value = composed ? $"{DerivedKeys.Parse(whole).Key}#{fresh}" : fresh;
                rewrapped += await ExecuteAsync(connection, $"UPDATE {table} SET {column} = @v WHERE {column} = @k", ct, ("v", value), ("k", whole));
            }
        }

        // The Data Protection keys: they protect personal data and sessions.
        foreach (var (id, xml) in await ReadAsync<int, string>(connection, "SELECT id, xml FROM data_protection_keys WHERE xml IS NOT NULL", ct))
        {
            var key = XElement.Parse(xml);
            var secrets = key.DescendantsAndSelf().Where(e => e.Name.LocalName == MasterKeyXmlEncryptor.Element && (string?)e.Attribute("alg") == MasterKeyXmlEncryptor.Algorithm).ToList();
            var changed = false;
            foreach (var secret in secrets)
            {
                if (Opens(() => MasterKeyXmlEncryptor.Open(next, secret.Value)) is not null) { already++; continue; }
                var opened = Opens(() => MasterKeyXmlEncryptor.Open(current, secret.Value)) ?? throw Unreadable($"data_protection_keys {id}");
                secret.Value = MasterKeyXmlEncryptor.Seal(next, opened);
                changed = true;
                rewrapped++;
            }
            if (changed) await ExecuteAsync(connection, "UPDATE data_protection_keys SET xml = @v WHERE id = @k", ct, ("v", key.ToString(SaveOptions.DisableFormatting)), ("k", id));
        }

        await tx.CommitAsync(ct);
        logger.LogWarning("Đã đổi khóa chủ: {Rewrapped} khóa bọc lại, {Already} khóa đã theo khóa mới từ trước", rewrapped, already);
        return new MasterKeyRotationReport(rewrapped, already);
    }

    /// <summary>The value under the new key; null when it already is.</summary>
    private static string? Rewrap(byte[] current, byte[] next, string wrapped, string where)
    {
        if (Opens(() => ChunkedAesGcm.UnwrapKey(next, wrapped)) is not null) return null;
        return ChunkedAesGcm.WrapKey(next, Opens(() => ChunkedAesGcm.UnwrapKey(current, wrapped)) ?? throw Unreadable(where));
    }

    private static byte[]? Opens(Func<byte[]> open)
    {
        try { return open(); }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException) { return null; }
    }

    private static CryptographicException Unreadable(string where) =>
        new($"Không mở được khóa ở {where} bằng khóa chủ hiện tại lẫn khóa mới. Không có gì thay đổi.");

    private static async Task<List<(TKey, TValue)>> ReadAsync<TKey, TValue>(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, connection);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<(TKey, TValue)>();
        while (await reader.ReadAsync(ct)) rows.Add((reader.GetFieldValue<TKey>(0), reader.GetFieldValue<TValue>(1)));
        return rows;
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var cmd = new NpgsqlCommand(sql, connection) { CommandTimeout = 0 };
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
