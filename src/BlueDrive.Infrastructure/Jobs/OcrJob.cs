using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Media;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Infrastructure.Jobs;

/// <summary>
/// OD-152: reads the text of pictures and scanned PDFs that <see cref="TextIndexStep"/> marked. It has a queue of its own with a single
/// worker: seconds of processor time per picture must hold up neither malware scans nor thumbnails, however many photos arrive.
/// </summary>
public sealed class OcrJob(IAppDbContext db, PlainCopy plain, Ocr ocr, Application.Features.Access.AutoLabeler labeler, TimeProvider clock, ILogger<OcrJob> logger)
{
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(4);
    /// <summary>Files in a row whose content could not be read: the storage is likely down, the rest waits for the next run.</summary>
    private const int MaxFailures = 5;

    [AutomaticRetry(Attempts = 0)]
    [Queue(HangfireSetup.QueueOcr)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        if (!await ocr.AvailableAsync(ct)) return 0;
        var start = clock.GetUtcNow().UtcDateTime;
        int done = 0, failures = 0;
        while (failures < MaxFailures && clock.GetUtcNow().UtcDateTime - start < Budget)
        {
            var next = await (from t in db.FileTexts.AsNoTracking()
                              join f in db.Files.AsNoTracking() on t.FileId equals f.Id
                              join v in db.FileVersions.AsNoTracking() on t.VersionId equals v.Id
                              where t.NeedsOcr && t.ExtractedAt <= start && !f.IsDeleted && f.ScanStatus != ScanStatus.Infected
                              orderby t.ExtractedAt
                              select new { Row = t, f.Extension, Version = v }).FirstOrDefaultAsync(ct);
            if (next is null) break;
            // Taken before it is read: a file that brings the Worker down is not read again at every start.
            var row = db.FileTexts.Where(t => t.FileId == next.Row.FileId && t.VersionId == next.Row.VersionId);
            if (await row.Where(t => t.NeedsOcr).ExecuteUpdateAsync(u => u.SetProperty(t => t.NeedsOcr, false), ct) == 0) continue;
            string? tmp = null;
            try
            {
                tmp = await plain.ExtractAsync(next.Version, next.Extension, ct);
                var text = DocumentText.Normalize($"{next.Row.Text} {await ocr.ReadAsync(tmp, next.Extension, ct)}");
                // Only while this is still the version in the index: one uploaded meanwhile has its own text.
                if (await row.ExecuteUpdateAsync(u => u.SetProperty(t => t.Text, text).SetProperty(t => t.ExtractedAt, clock.GetUtcNow().UtcDateTime), ct) > 0)
                    await labeler.ApplyAsync(next.Row.FileId, text, ct);
                done++;
                failures = 0;
            }
            catch (Exception ex)
            {
                // Back in the queue, at its end.
                await row.ExecuteUpdateAsync(u => u.SetProperty(t => t.NeedsOcr, true).SetProperty(t => t.ExtractedAt, clock.GetUtcNow().UtcDateTime), CancellationToken.None);
                if (ex is OperationCanceledException) throw;
                failures++;
                logger.LogWarning(ex, "Không nhận dạng được chữ trong tệp {FileId}", next.Row.FileId);
            }
            finally { if (tmp is not null) File.Delete(tmp); }
        }
        if (done > 0) logger.LogInformation("Đã nhận dạng chữ trong {Count} ảnh và PDF quét", done);
        return done;
    }
}
