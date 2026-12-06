using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using BlueDrive.Application.Abstractions;
using BlueDrive.Sync.Core;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BlueDrive.Infrastructure.Storage;

/// <summary>
/// Server-side deduplication of file contents (Sync-Phase 12, chosen by the product owner on 2026-12-06). A blob is cut into content-defined
/// chunks (FastCDC, the same cutter as the desktop's delta uploads); each chunk is stored once per tenant and shared by every blob holding the
/// same bytes — two versions of a large file that differ in one place share all the other chunks, the same file uploaded twice is stored once.
/// <list type="bullet">
/// <item>Chunk name = HMAC-SHA256 of the plaintext with a key derived from the tenant key: names say nothing about contents, and two tenants
/// never share (nor learn about) a chunk. Chunk key = HKDF(tenant key, name): each chunk is encrypted ("BDE1", AES-256-GCM) with its own key,
/// so forgetting the tenant key still erases every chunk of the tenant (crypto-erase, B8).</item>
/// <item>The blob's key holds a manifest (the chunk list); file versions keep their usual columns, <c>WrappedKey</c> = <see cref="Marker"/>
/// + tenant. Every reader goes through <see cref="FileContentService"/>, so scanning, previews, ONLYOFFICE, sync, backups see plain blobs.</item>
/// <item>References: <c>storage_chunks.refs</c> counts the blobs using a chunk (one row lock per chunk: the writer that creates or revives a
/// chunk writes its object before anyone else can count on it); <c>storage_blobs</c> lists the references of each blob so deleting a blob
/// twice releases them once. Chunks at 0 are removed by <see cref="CollectAsync"/> after a grace period, under the same row lock.</item>
/// </list>
/// </summary>
public sealed class DedupStore(IFileStorage storage, NpgsqlDataSource data, TenantKeyring keyring, TimeProvider clock, ILogger<DedupStore> logger)
{
    /// <summary>WrappedKey of a deduplicated blob: <c>c1:{tenant:N}</c>.</summary>
    public const string Marker = "c1:";
    private static ReadOnlySpan<byte> Magic => "BDC1"u8;
    private const int IdSize = 32;
    /// <summary>How long an unused chunk stays (a write that needs it again within the period revives it instead of storing it anew).</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromHours(24);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static byte[] IdKey(byte[] tenantKey) => HKDF.DeriveKey(HashAlgorithmName.SHA256, tenantKey, 32, info: "bluedrive-dedup-id"u8.ToArray());

    private static byte[] ChunkKey(byte[] tenantKey, string id) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, tenantKey, 32, info: Encoding.ASCII.GetBytes("bluedrive-chunk:" + id));

    private static string ObjectKey(string placement, string id) => $"{placement}chunks/{id[..2]}/{id}";

    public static bool IsDeduplicated(string? wrappedKey) => wrappedKey is not null && wrappedKey.StartsWith(Marker, StringComparison.Ordinal);

    private sealed record Entry(string Id, int Length);

    // ------------------------------------------------------------------------------------------------ write

    public async Task<StoredContent> SaveAsync(Stream plaintext, Guid tenantId, string placement, string keyPrefix, CancellationToken ct)
    {
        var tenantKey = await keyring.TenantKeyAsync(tenantId, create: true, ct);
        var idKey = IdKey(tenantKey);
        var key = $"{placement}{keyPrefix.TrimEnd('/')}/{Guid.CreateVersion7():N}";
        var entries = new List<Entry>();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[FastCdc.MaxSize * 2];
        var filled = 0;
        var eof = false;
        long length = 0;
        try
        {
            while (true)
            {
                while (!eof && filled < buffer.Length)
                {
                    var n = await plaintext.ReadAsync(buffer.AsMemory(filled), ct);
                    if (n == 0) eof = true;
                    filled += n;
                }
                if (filled == 0) break;
                // Cut only with a full window ahead (or at the end): the boundaries then depend on the content alone, like the desktop's.
                var cut = FastCdc.Cut(buffer.AsSpan(0, filled));
                var chunk = buffer.AsMemory(0, cut);
                sha.AppendData(chunk.Span);
                var id = Convert.ToHexStringLower(HMACSHA256.HashData(idKey, chunk.Span));
                await ReferenceAsync(tenantId, id, ObjectKey(placement, id), chunk, tenantKey, ct);
                entries.Add(new Entry(id, cut));
                length += cut;
                Buffer.BlockCopy(buffer, cut, buffer, 0, filled - cut);
                filled -= cut;
            }
            await storage.WriteAsync(key, new MemoryStream(Manifest(length, $"{placement}chunks/", entries)), ct);
            await using (var cmd = data.CreateCommand("INSERT INTO storage_blobs (key, tenant_id, chunk_ids, created_at) VALUES (@k, @t, @c, @now)"))
            {
                cmd.Parameters.AddWithValue("k", key);
                cmd.Parameters.AddWithValue("t", tenantId);
                cmd.Parameters.AddWithValue("c", string.Join(',', entries.Select(e => e.Id)));
                cmd.Parameters.AddWithValue("now", Now);
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }
        catch
        {
            // Give back what this blob took: its chunks do not stay referenced forever by a blob that does not exist.
            await ReleaseAsync(tenantId, entries.Select(e => e.Id), CancellationToken.None);
            try { await storage.DeleteAsync(key, CancellationToken.None); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(idKey);
        }
        return new StoredContent(key, length, Convert.ToHexStringLower(sha.GetHashAndReset()), true, $"{Marker}{tenantId:N}");
    }

    /// <summary>
    /// One more reference on a chunk. The row lock of the INSERT … ON CONFLICT is held while the object is written: a second writer of the
    /// same chunk waits and finds it stored; a chunk revived from 0 (the collector may have removed its object) is written again.
    /// </summary>
    private async Task ReferenceAsync(Guid tenantId, string id, string objectKey, ReadOnlyMemory<byte> chunk, byte[] tenantKey, CancellationToken ct)
    {
        await using var conn = await data.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        bool inserted;
        int refs;
        await using (var cmd = new NpgsqlCommand(
            """
            INSERT INTO storage_chunks (id, tenant_id, object_key, size, refs, zero_since, created_at) VALUES (@id, @t, @k, @s, 1, NULL, @now)
            ON CONFLICT (id) DO UPDATE SET refs = GREATEST(storage_chunks.refs, 0) + 1, zero_since = NULL
            WHERE storage_chunks.tenant_id = @t
            RETURNING (xmax = 0) AS inserted, refs
            """, conn, tx))
        {
            cmd.Parameters.AddWithValue("id", id);
            cmd.Parameters.AddWithValue("t", tenantId);
            cmd.Parameters.AddWithValue("k", objectKey);
            cmd.Parameters.AddWithValue("s", (long)chunk.Length);
            cmd.Parameters.AddWithValue("now", Now);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new InvalidOperationException("Khối dữ liệu thuộc tổ chức khác."); // a name of another tenant: never shared
            inserted = r.GetBoolean(0);
            refs = r.GetInt32(1);
        }
        if (inserted || refs == 1)
        {
            var chunkKey = ChunkKey(tenantKey, id);
            try
            {
                using var cipher = new MemoryStream(chunk.Length + 64);
                await ChunkedAesGcm.EncryptAsync(new MemoryStream(chunk.ToArray(), writable: false), cipher, chunkKey, ct);
                cipher.Position = 0;
                await storage.WriteAsync(objectKey, cipher, ct);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(chunkKey);
            }
        }
        await tx.CommitAsync(ct);
    }

    private static byte[] Manifest(long length, string chunkPrefix, List<Entry> entries)
    {
        // "BDC1" | version(1) | reserved(3) | plaintextLength(int64) | prefixLength(int32) | prefix(UTF-8) | count(int32) | count × (id(32) | length(int32))
        var prefix = Encoding.UTF8.GetBytes(chunkPrefix);
        var buf = new byte[4 + 4 + 8 + 4 + prefix.Length + 4 + entries.Count * (IdSize + 4)];
        Magic.CopyTo(buf);
        buf[4] = 1;
        var at = 8;
        BinaryPrimitives.WriteInt64BigEndian(buf.AsSpan(at), length); at += 8;
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(at), prefix.Length); at += 4;
        prefix.CopyTo(buf, at); at += prefix.Length;
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(at), entries.Count); at += 4;
        foreach (var e in entries)
        {
            Convert.FromHexString(e.Id).CopyTo(buf, at); at += IdSize;
            BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(at), e.Length); at += 4;
        }
        return buf;
    }

    private static (long Length, string Prefix, List<Entry> Entries) ReadManifest(byte[] buf)
    {
        if (buf.Length < 20 || !buf.AsSpan(0, 4).SequenceEqual(Magic) || buf[4] != 1) throw new CryptographicException("Bảng khối của tệp không hợp lệ.");
        var at = 8;
        var length = BinaryPrimitives.ReadInt64BigEndian(buf.AsSpan(at)); at += 8;
        var pl = BinaryPrimitives.ReadInt32BigEndian(buf.AsSpan(at)); at += 4;
        var prefix = Encoding.UTF8.GetString(buf, at, pl); at += pl;
        var count = BinaryPrimitives.ReadInt32BigEndian(buf.AsSpan(at)); at += 4;
        var entries = new List<Entry>(count);
        for (var i = 0; i < count; i++)
        {
            var id = Convert.ToHexStringLower(buf.AsSpan(at, IdSize)); at += IdSize;
            entries.Add(new Entry(id, BinaryPrimitives.ReadInt32BigEndian(buf.AsSpan(at)))); at += 4;
        }
        if (entries.Sum(e => (long)e.Length) != length) throw new CryptographicException("Bảng khối của tệp không khớp độ dài.");
        return (length, prefix, entries);
    }

    // ------------------------------------------------------------------------------------------------ read

    /// <summary>A seekable plaintext stream over the blob's chunks (only the chunks a range needs are read and decrypted).</summary>
    public async Task<Stream> OpenReadAsync(string key, string wrappedKey, CancellationToken ct)
    {
        if (!Guid.TryParseExact(wrappedKey.AsSpan(Marker.Length), "N", out var tenantId)) throw new CryptographicException("Khóa của tệp không đúng định dạng.");
        var tenantKey = await keyring.TenantKeyAsync(tenantId, create: false, ct);
        byte[] manifest;
        await using (var s = await storage.OpenReadAsync(key, ct))
        using (var ms = new MemoryStream())
        {
            await s.CopyToAsync(ms, ct);
            manifest = ms.ToArray();
        }
        var (length, prefix, entries) = ReadManifest(manifest);
        return new ChunkedBlobStream(length, entries.Select(e => (e.Id, e.Length)).ToList(),
            async (id, c) =>
            {
                var chunkKey = ChunkKey(tenantKey, id);
                try { return await DecryptingStream.OpenAsync((offset, c2) => storage.OpenReadAtAsync($"{prefix}{id[..2]}/{id}", offset, c2), chunkKey, c); }
                finally { CryptographicOperations.ZeroMemory(chunkKey); }
            });
    }

    // ------------------------------------------------------------------------------------------------ delete, collect

    /// <summary>Deletes a deduplicated blob and releases its chunks; false when <paramref name="key"/> is not one (a blob stored whole).</summary>
    public async Task<bool> DeleteAsync(string key, CancellationToken ct)
    {
        Guid tenantId;
        string ids;
        await using (var cmd = data.CreateCommand("DELETE FROM storage_blobs WHERE key = @k RETURNING tenant_id, chunk_ids"))
        {
            cmd.Parameters.AddWithValue("k", key);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return false;
            tenantId = r.GetGuid(0);
            ids = r.GetString(1);
        }
        await ReleaseAsync(tenantId, ids.Split(',', StringSplitOptions.RemoveEmptyEntries), ct);
        try { await storage.DeleteAsync(key, ct); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "Không xóa được bảng khối {Key}", key); }
        return true;
    }

    private async Task ReleaseAsync(Guid tenantId, IEnumerable<string> ids, CancellationToken ct)
    {
        var counts = ids.GroupBy(i => i).Select(g => (Id: g.Key, Count: g.Count())).ToList();
        if (counts.Count == 0) return;
        await using var cmd = data.CreateCommand(
            """
            UPDATE storage_chunks c SET refs = c.refs - x.n, zero_since = CASE WHEN c.refs - x.n <= 0 THEN @now ELSE NULL END
            FROM unnest(@ids, @ns) AS x(id, n) WHERE c.id = x.id AND c.tenant_id = @t
            """);
        cmd.Parameters.AddWithValue("ids", counts.Select(c => c.Id).ToArray());
        cmd.Parameters.AddWithValue("ns", counts.Select(c => c.Count).ToArray());
        cmd.Parameters.AddWithValue("t", tenantId);
        cmd.Parameters.AddWithValue("now", Now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Removes the tenant's chunks unused for longer than <see cref="Grace"/>: each under its row lock, the object first, then the row — a
    /// writer reviving the chunk at the same moment waits for the lock and stores the object again.
    /// </summary>
    public async Task<int> CollectAsync(Guid tenantId, CancellationToken ct, TimeSpan? grace = null)
    {
        var cutoff = Now - (grace ?? Grace);
        var candidates = new List<string>();
        await using (var cmd = data.CreateCommand("SELECT id FROM storage_chunks WHERE tenant_id = @t AND refs <= 0 AND zero_since < @cutoff LIMIT 5000"))
        {
            cmd.Parameters.AddWithValue("t", tenantId);
            cmd.Parameters.AddWithValue("cutoff", cutoff);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) candidates.Add(r.GetString(0));
        }
        var removed = 0;
        foreach (var id in candidates)
        {
            await using var conn = await data.OpenConnectionAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            string? objectKey = null;
            await using (var cmd = new NpgsqlCommand("SELECT object_key FROM storage_chunks WHERE id = @id AND tenant_id = @t AND refs <= 0 AND zero_since < @cutoff FOR UPDATE", conn, tx))
            {
                cmd.Parameters.AddWithValue("id", id);
                cmd.Parameters.AddWithValue("t", tenantId);
                cmd.Parameters.AddWithValue("cutoff", cutoff);
                objectKey = await cmd.ExecuteScalarAsync(ct) as string;
            }
            if (objectKey is null) continue; // used again meanwhile
            await storage.DeleteAsync(objectKey, ct);
            await using (var cmd = new NpgsqlCommand("DELETE FROM storage_chunks WHERE id = @id AND tenant_id = @t", conn, tx))
            {
                cmd.Parameters.AddWithValue("id", id);
                cmd.Parameters.AddWithValue("t", tenantId);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);
            removed++;
        }
        return removed;
    }

    /// <summary>Bytes the tenant's files would take stored whole, and the bytes their chunks take (shown in storage statistics).</summary>
    public async Task<(long Logical, long Stored)> SavingsAsync(Guid tenantId, CancellationToken ct)
    {
        await using var cmd = data.CreateCommand(
            "SELECT COALESCE(SUM(size * GREATEST(refs, 0)), 0)::bigint, COALESCE(SUM(size) FILTER (WHERE refs > 0), 0)::bigint FROM storage_chunks WHERE tenant_id = @t");
        cmd.Parameters.AddWithValue("t", tenantId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetInt64(0), r.GetInt64(1));
    }
}

/// <summary>Seekable read-only plaintext over a list of chunks (each opened and decrypted on demand; the current one is kept).</summary>
internal sealed class ChunkedBlobStream : Stream
{
    private readonly long _length;
    private readonly List<(string Id, int Length)> _chunks;
    private readonly long[] _starts;
    private readonly Func<string, CancellationToken, Task<Stream>> _open;
    private long _position;
    private int _current = -1;
    private Stream? _chunk;

    public ChunkedBlobStream(long length, List<(string Id, int Length)> chunks, Func<string, CancellationToken, Task<Stream>> open)
    {
        _length = length;
        _chunks = chunks;
        _open = open;
        _starts = new long[chunks.Count];
        long at = 0;
        for (var i = 0; i < chunks.Count; i++)
        {
            _starts[i] = at;
            at += chunks[i].Length;
        }
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;
    public override long Position { get => _position; set => Seek(value, SeekOrigin.Begin); }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _position + offset, _ => _length + offset };
        if (target < 0) throw new IOException("Vị trí đọc không hợp lệ.");
        _position = target;
        return _position;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_position >= _length || buffer.Length == 0) return 0;
        var index = Array.BinarySearch(_starts, _position);
        if (index < 0) index = ~index - 1;
        if (index != _current || _chunk is null)
        {
            if (_chunk is not null) await _chunk.DisposeAsync();
            _chunk = await _open(_chunks[index].Id, ct);
            _current = index;
        }
        var inChunk = _position - _starts[index];
        if (_chunk.Position != inChunk) _chunk.Seek(inChunk, SeekOrigin.Begin);
        var want = (int)Math.Min(buffer.Length, _chunks[index].Length - inChunk);
        var n = await _chunk.ReadAsync(buffer[..want], ct);
        if (n == 0) throw new IOException("Khối dữ liệu ngắn hơn bảng khối.");
        _position += n;
        return n;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _chunk?.Dispose();
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (_chunk is not null) await _chunk.DisposeAsync();
        await base.DisposeAsync();
    }
}
