using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Media;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Infrastructure.Jobs;

/// <summary>
/// OD-142, OD-152: labels what pictures show, so that "beach" finds the photos of one. It reads the thumbnail (made for every picture,
/// upright, whatever its format), new pictures and those stored before alike. In the queue of the text recogniser: one picture at a time.
/// </summary>
public sealed class PictureLabelJob(IAppDbContext db, IFileContentService content, IPictureVectors vectors, PictureLabels labels, TimeProvider clock, ILogger<PictureLabelJob> logger)
{
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(4);
    private const int BatchSize = 50;
    /// <summary>Pictures in a row whose thumbnail could not be read: the storage is likely down, the rest waits for the next run.</summary>
    private const int MaxFailures = 5;

    [AutomaticRetry(Attempts = 0)]
    [Queue(HangfireSetup.QueueOcr)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        if (!vectors.Available) return 0;
        var start = clock.GetUtcNow().UtcDateTime;
        int done = 0, failures = 0;
        var skip = new HashSet<Guid>();
        while (true)
        {
            var batch = await db.Files.AsNoTracking()
                .Where(f => !f.IsDeleted && f.MediaType == MediaType.Image && f.ThumbnailKey != null && f.CurrentVersionId != null && f.ScanStatus != ScanStatus.Infected
                            && !skip.Contains(f.Id) && !db.PictureLabels.Any(l => l.FileId == f.Id && l.VersionId == f.CurrentVersionId))
                .OrderByDescending(f => f.CreatedAt).Take(BatchSize).Select(f => new { f.Id, VersionId = f.CurrentVersionId!.Value, f.ThumbnailKey }).ToListAsync(ct);
            if (batch.Count == 0) break;
            foreach (var file in batch)
            {
                if (failures >= MaxFailures || clock.GetUtcNow().UtcDateTime - start >= Budget) return Finished(done);
                try
                {
                    var (key, encrypted, wrapped) = DerivedKeys.Parse(file.ThumbnailKey!);
                    float[]? vector;
                    await using (var picture = await content.OpenReadAsync(key, encrypted, wrapped, ct)) vector = vectors.Read(picture);
                    var row = await db.PictureLabels.FirstOrDefaultAsync(l => l.FileId == file.Id, ct);
                    if (row is null) db.PictureLabels.Add(row = new PictureLabelSet { FileId = file.Id });
                    row.VersionId = file.VersionId;
                    row.Labels = vector is null ? [] : [.. labels.For(vector).Except(row.Removed)];
                    row.Words = labels.Words(row.Labels);
                    await db.SaveChangesAsync(ct);
                    done++;
                    failures = 0;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Tried again at the next run (also when the file was deleted meanwhile, and its row cannot be saved).
                    skip.Add(file.Id);
                    failures++;
                    foreach (var e in db.ChangeTracker.Entries<PictureLabelSet>().ToList()) e.State = EntityState.Detached;
                    logger.LogWarning(ex, "Không nhận dạng được nội dung ảnh {FileId}", file.Id);
                }
            }
        }
        return Finished(done);
    }

    private int Finished(int done)
    {
        if (done > 0) logger.LogInformation("Đã nhận dạng nội dung {Count} ảnh", done);
        return done;
    }
}
