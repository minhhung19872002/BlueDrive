using BlueDrive.Application.Abstractions;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.Infrastructure.Storage;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlueDrive.Infrastructure.Jobs;

/// <summary>Nightly, per tenant: removes the chunks no blob has used for a day (DedupStore.CollectAsync).</summary>
public sealed class ChunkCollectJob(DedupStore dedup, ITenantContext tenant, ILogger<ChunkCollectJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(3600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await dedup.CollectAsync(tenant.TenantId, ct);
        if (n > 0) logger.LogInformation("Đã xóa {Count} khối dữ liệu không còn tệp nào dùng", n);
        return n;
    }
}

/// <summary>
/// Per tenant, every night until done: file versions stored whole (before deduplication) are stored again as chunks, so older files share
/// chunks too. A version is moved only when the new copy has the same SHA-256 as the recorded checksum (or as the old copy when none was
/// recorded); every version on the old blob (copies share it) moves together, then the old blob is deleted. At most <see cref="BatchBytes"/>
/// per run so the night's other work keeps its time.
/// </summary>
public sealed class DedupConvertJob(AppDbContext db, IFileContentService content, IOptions<StorageOptions> options, ILogger<DedupConvertJob> logger)
{
    public const long BatchBytes = 20L * 1024 * 1024 * 1024;

    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(6 * 3600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        if (!options.Value.Dedup || !options.Value.EncryptAtRest) return 0;
        long done = 0;
        var moved = 0;
        while (done < BatchBytes && !ct.IsCancellationRequested)
        {
            var batch = await db.FileVersions.AsNoTracking()
                .Where(v => v.IsEncrypted && (v.WrappedKey == null || !v.WrappedKey.StartsWith(DedupStore.Marker)))
                .GroupBy(v => new { v.StorageKey, v.WrappedKey })
                .Select(g => new { g.Key.StorageKey, g.Key.WrappedKey, Size = g.Max(v => v.SizeBytes), Checksum = g.Max(v => v.Checksum) })
                .OrderBy(g => g.StorageKey).Take(50).ToListAsync(ct);
            if (batch.Count == 0) break;
            var progress = 0;
            foreach (var blob in batch)
            {
                StoredContent stored;
                try
                {
                    await using var old = await content.OpenReadAsync(blob.StorageKey, true, blob.WrappedKey, ct);
                    stored = await content.SaveAsync(old, FileContentService.DedupPrefix, ct);
                }
                catch (Exception ex) when (ex is IOException or System.Security.Cryptography.CryptographicException or FileNotFoundException)
                {
                    logger.LogWarning(ex, "Không chuyển được {Key} sang lưu theo khối", blob.StorageKey);
                    continue;
                }
                if (!DedupStore.IsDeduplicated(stored.WrappedKey) || (blob.Checksum is { } sum && !string.Equals(sum, stored.Sha256, StringComparison.OrdinalIgnoreCase)))
                {
                    await content.DeleteAsync(stored.StorageKey, ct);
                    logger.LogWarning("Bỏ qua {Key}: bản chép theo khối không khớp tổng kiểm", blob.StorageKey);
                    continue;
                }
                var n = await db.FileVersions.Where(v => v.StorageKey == blob.StorageKey && v.WrappedKey == blob.WrappedKey)
                    .ExecuteUpdateAsync(u => u.SetProperty(v => v.StorageKey, stored.StorageKey).SetProperty(v => v.WrappedKey, stored.WrappedKey)
                        .SetProperty(v => v.IsEncrypted, true), ct);
                if (n == 0)
                {
                    await content.DeleteAsync(stored.StorageKey, ct); // deleted meanwhile
                    continue;
                }
                if (!await db.FileVersions.AnyAsync(v => v.StorageKey == blob.StorageKey, ct)) await content.DeleteAsync(blob.StorageKey, ct);
                done += blob.Size;
                moved += n;
                progress++;
            }
            if (progress == 0) break; // only blobs that cannot be moved left: try again tomorrow
        }
        if (moved > 0) logger.LogInformation("Đã chuyển {Count} phiên bản tệp sang lưu theo khối ({Bytes} byte)", moved, done);
        return moved;
    }
}
