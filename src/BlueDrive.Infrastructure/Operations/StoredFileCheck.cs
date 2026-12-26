using System.Security.Cryptography;
using System.Xml.Linq;
using BlueDrive.Application.Abstractions;
using BlueDrive.Infrastructure.Media;
using BlueDrive.Infrastructure.Storage;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BlueDrive.Infrastructure.Operations;

/// <param name="Checked">Stored contents and keys that were opened.</param>
/// <param name="Bytes">Plaintext bytes read.</param>
/// <param name="Problems">What could not be opened or does not match: where it is, and why.</param>
public sealed record StoredFileCheckReport(int Checked, long Bytes, IReadOnlyList<string> Problems);

/// <summary>
/// Opens everything the database says is stored, with the master key in use: file versions, list attachments, thumbnails, previews, reports,
/// and the Data Protection keys. A full check reads every byte and compares size and SHA-256; a quick one reads the start of each content,
/// which is enough to know that its keys are right. Only reads (command <c>verify-files [quick]</c> of the worker).
/// </summary>
public sealed class StoredFileCheck(NpgsqlDataSource data, IFileContentService contents, IOptions<StorageOptions> options)
{
    private sealed record Row(string Key, bool Encrypted, string? Wrapped, long? Size, string? Sha256);

    public async Task<StoredFileCheckReport> RunAsync(bool quick, CancellationToken ct)
    {
        var (count, bytes, problems) = (0, 0L, new List<string>());
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (table, column, composed) in MasterKeyRotation.TextColumns)
        {
            // A finished data export is a plain archive outside the store ("export:…").
            var query = composed
                ? $"SELECT DISTINCT {column}, NULL::boolean, NULL::text, NULL::bigint, NULL::text FROM {table} WHERE {column} <> '' AND {column} NOT LIKE 'export:%'"
                : $"SELECT DISTINCT storage_key, is_encrypted, wrapped_key, size_bytes, {(table == "file_versions" ? "checksum" : "NULL::text")} FROM {table} WHERE storage_key <> ''";
            foreach (var row in await RowsAsync(query, composed, ct))
            {
                if (!seen.Add(row.Key)) continue;
                try
                {
                    bytes += await ReadAsync(row, quick, ct);
                    count++;
                }
                catch (Exception e) when (e is not OperationCanceledException && !ct.IsCancellationRequested)
                {
                    // Emptied from the trash while the check was running: no longer something that must open.
                    if (await StillUsedAsync(table, composed ? column : "storage_key", composed, row.Key, ct)) problems.Add($"{table}: {row.Key}: {e.Message}");
                }
            }
        }
        var master = FileContentService.LoadMasterKey(options.Value);
        await using var cmd = data.CreateCommand("SELECT id, xml FROM data_protection_keys WHERE xml IS NOT NULL");
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            foreach (var secret in XElement.Parse(reader.GetString(1)).DescendantsAndSelf()
                         .Where(e => e.Name.LocalName == MasterKeyXmlEncryptor.Element && (string?)e.Attribute("alg") == MasterKeyXmlEncryptor.Algorithm))
            {
                try
                {
                    MasterKeyXmlEncryptor.Open(master ?? throw new CryptographicException("Thiếu khóa chủ để giải mã khóa Data Protection."), secret.Value);
                    count++;
                }
                catch (Exception e) when (e is CryptographicException or FormatException)
                {
                    problems.Add($"data_protection_keys: {reader.GetInt32(0)}: {e.Message}");
                }
            }
        }
        return new StoredFileCheckReport(count, bytes, problems);
    }

    private async Task<long> ReadAsync(Row row, bool quick, CancellationToken ct)
    {
        await using var content = await contents.OpenReadAsync(row.Key, row.Encrypted, row.Wrapped, ct);
        var buffer = new byte[1 << 16];
        if (quick)
        {
            var first = await content.ReadAsync(buffer, ct);
            return first == 0 && row.Size > 0 ? throw new InvalidDataException("Nội dung đã lưu bị rỗng.") : first;
        }
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long length = 0;
        int n;
        while ((n = await content.ReadAsync(buffer, ct)) > 0)
        {
            sha.AppendData(buffer, 0, n);
            length += n;
        }
        if (row.Size is { } size && size != length) throw new InvalidDataException($"Nội dung đã lưu dài {length} byte, phải là {size}.");
        if (!string.IsNullOrEmpty(row.Sha256) && !string.Equals(row.Sha256, Convert.ToHexStringLower(sha.GetHashAndReset()), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Nội dung đã lưu sai mã băm SHA-256.");
        return length;
    }

    private async Task<List<Row>> RowsAsync(string sql, bool composed, CancellationToken ct)
    {
        await using var cmd = data.CreateCommand(sql);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<Row>();
        while (await reader.ReadAsync(ct))
        {
            if (composed)
            {
                var (key, encrypted, wrapped) = DerivedKeys.Parse(reader.GetString(0));
                rows.Add(new Row(key, encrypted, wrapped, null, null));
            }
            else rows.Add(new Row(reader.GetString(0), reader.GetBoolean(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetInt64(3), reader.IsDBNull(4) ? null : reader.GetString(4)));
        }
        return rows;
    }

    private async Task<bool> StillUsedAsync(string table, string column, bool composed, string key, CancellationToken ct)
    {
        await using var cmd = data.CreateCommand($"SELECT EXISTS (SELECT 1 FROM {table} WHERE {(composed ? $"split_part({column}, '#', 1)" : column)} = @k)");
        cmd.Parameters.AddWithValue("k", key);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }
}
