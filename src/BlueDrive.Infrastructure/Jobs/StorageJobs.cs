using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Infrastructure.Media;
using Hangfire;
using Hangfire.Server;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Infrastructure.Jobs;

public sealed class HangfireBackgroundJobs(IBackgroundJobClient client) : IBackgroundJobs
{
    public void EnqueueFileProcessing(Guid fileId, Guid versionId)
        => client.Create<FileProcessingJob>(j => j.RunAsync(fileId, versionId, null, CancellationToken.None), new Hangfire.States.EnqueuedState(HangfireSetup.QueueScan));
}

/// <summary>
/// First stage after an upload: the malware scan, on its own queue and workers so that a backlog of thumbnails never keeps a
/// new file "đang quét" (other users cannot download it until then). Thumbnails/previews follow as <see cref="FileDerivativesJob"/>.
/// </summary>
public sealed class FileProcessingJob(IFileProcessor processor, IBackgroundJobClient client, ILogger<FileProcessingJob> logger)
{
    public const int MaxRetries = 3;

    /// <param name="context">Supplied by Hangfire: tells the last retry apart, so an unreachable scanner ends as "Không quét được" instead of a stuck file.</param>
    [AutomaticRetry(Attempts = MaxRetries, DelaysInSeconds = [30, 120, 600])]
    [Queue(HangfireSetup.QueueScan)]
    public async Task RunAsync(Guid fileId, Guid versionId, PerformContext? context, CancellationToken ct)
    {
        var retry = context?.GetJobParameter<int>("RetryCount") ?? 0;
        logger.LogInformation("Quét tệp {FileId} phiên bản {VersionId} (lần thử lại {Retry})", fileId, versionId, retry);
        if (await processor.ScanAsync(fileId, versionId, retry >= MaxRetries, ct))
            client.Create<FileDerivativesJob>(j => j.RunAsync(fileId, versionId, CancellationToken.None), new Hangfire.States.EnqueuedState(HangfireSetup.QueueMedia));
    }

    /// <summary>Signature of jobs enqueued before the retry-aware overload existed.</summary>
    [AutomaticRetry(Attempts = MaxRetries, DelaysInSeconds = [30, 120, 600])]
    [Queue(HangfireSetup.QueueScan)]
    public Task RunAsync(Guid fileId, Guid versionId, CancellationToken ct) => RunAsync(fileId, versionId, null, ct);
}

/// <summary>Second stage: metadata, thumbnails and previews (images, video, PDF, Office through ONLYOFFICE).</summary>
public sealed class FileDerivativesJob(IFileProcessor processor, ILogger<FileDerivativesJob> logger)
{
    [AutomaticRetry(Attempts = 2, DelaysInSeconds = [60, 600])]
    [Queue(HangfireSetup.QueueMedia)]
    public async Task RunAsync(Guid fileId, Guid versionId, CancellationToken ct)
    {
        logger.LogInformation("Tạo ảnh xem trước tệp {FileId} phiên bản {VersionId}", fileId, versionId);
        await processor.DeriveAsync(fileId, versionId, ct);
    }
}

public sealed class TrashRetentionJob(ISender mediator, ILogger<TrashRetentionJob> logger)
{
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task RunAsync(CancellationToken ct)
    {
        var n = await mediator.Send(new PurgeExpiredTrashCommand(), ct);
        if (n > 0) logger.LogInformation("Đã xóa vĩnh viễn {Count} mục hết hạn lưu trong thùng rác", n);
        var spaces = await mediator.Send(new Application.Features.Workspaces.PurgeExpiredSpacesCommand(), ct);
        if (spaces > 0) logger.LogInformation("Đã xóa vĩnh viễn {Count} Space quá 93 ngày trong thùng rác hệ thống", spaces);
        var expired = await mediator.Send(new Application.Features.Retention.ApplyRetentionExpiryCommand(), ct);
        if (expired > 0) logger.LogInformation("Đã xử lý {Count} mục hết thời gian lưu giữ", expired);
        var packages = await mediator.Send(new Application.Features.Operations.PurgeExportPackagesCommand(), ct);
        if (packages > 0) logger.LogInformation("Đã xóa {Count} gói dữ liệu xuất quá hạn", packages);
    }
}

/// <summary>
/// Reads the text of documents stored before searching inside documents existed, or whose reading failed: a batch every 10 minutes
/// until every current version has its row in file_texts (new uploads get theirs right after the scan).
/// </summary>
public sealed class TextIndexBackfillJob(IAppDbContext db, Media.TextIndexStep step, ILogger<TextIndexBackfillJob> logger)
{
    public const int BatchSize = 200;
    private static readonly string[] Extensions = [.. Media.DocumentText.Extensions, .. Media.Ocr.PictureExtensions];

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        Domain.Enums.ScanStatus[] ready = [Domain.Enums.ScanStatus.Clean, Domain.Enums.ScanStatus.Skipped, Domain.Enums.ScanStatus.TooLarge, Domain.Enums.ScanStatus.Failed];
        var todo = await db.Files.Where(f => !f.IsDeleted && f.CurrentVersionId != null && ready.Contains(f.ScanStatus) && Extensions.Contains(f.Extension)
                                             && !db.FileTexts.Any(t => t.FileId == f.Id && t.VersionId == f.CurrentVersionId))
            .OrderBy(f => f.CreatedAt).Take(BatchSize).ToListAsync(ct);
        foreach (var f in todo)
        {
            var v = await db.FileVersions.FirstOrDefaultAsync(x => x.Id == f.CurrentVersionId, ct);
            if (v is not null) await step.IndexAsync(f, v, ct);
        }
        if (todo.Count > 0) logger.LogInformation("Đã đọc nội dung {Count} tệp để tìm kiếm", todo.Count);
        return todo.Count;
    }
}

/// <summary>Perm-Phase 1: keeps the new permission model in step with the current one (the source of writes until Perm-Phase 2).</summary>
public sealed class PermissionProjectionJob(Application.Features.Access.PermissionProjection projection, ILogger<PermissionProjectionJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(1800)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task RunAsync(CancellationToken ct)
    {
        var r = await projection.RebuildAsync(ct);
        logger.LogInformation("Đã dựng lại mô hình phân quyền mới: {Securables} mục, {Scopes} phạm vi quyền, {Entries} quyền, {Grants} dòng lọc", r.Securables, r.Scopes, r.Entries, r.Grants);
    }
}

/// <summary>
/// Grants that ran out leave scope_grants (the SQL trimming of lists and search) with rights nobody holds any more: every 5 minutes the
/// scopes with an entry expired in the last 15 minutes get their grants rewritten (the engine itself checks expiry on every call).
/// </summary>
public sealed class AclExpiryJob(IAppDbContext db, Application.Features.Access.AclEditor editor, Application.Features.Access.ExpiryReminders reminders,
    TimeProvider clock, ILogger<AclExpiryJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(300)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var since = now.AddMinutes(-15);
        var scopes = await db.AclEntries.Where(e => e.ExpiresAt != null && e.ExpiresAt > since && e.ExpiresAt <= now).Select(e => e.ScopeId).Distinct().ToListAsync(ct);
        foreach (var scope in scopes) await editor.RefreshGrantsAsync(scope, ct);
        if (scopes.Count > 0) logger.LogInformation("Đã cập nhật quyền hết hạn của {Count} phạm vi", scopes.Count);
        // Access requests not answered within 30 days end (spec 5.2).
        await db.AccessRequests.Where(r => r.Status == Domain.Enums.AccessRequestStatus.Pending && r.ExpiresAt <= now)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, Domain.Enums.AccessRequestStatus.Expired), ct);
        // "Sắp hết hạn" 3 days ahead and "đã hết hạn" (spec 5.5).
        var notices = await reminders.RunAsync(ct);
        if (notices > 0) logger.LogInformation("Đã gửi {Count} thông báo hạn quyền / liên kết", notices);
        return scopes.Count;
    }
}

public sealed class SyncJournalRetentionJob(ISender mediator, ILogger<SyncJournalRetentionJob> logger)
{
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task RunAsync(CancellationToken ct)
    {
        var n = await mediator.Send(new Application.Features.Sync.PurgeSyncJournalCommand(), ct);
        if (n > 0) logger.LogInformation("Đã dọn {Count} dòng nhật ký thay đổi đồng bộ đã hết hạn lưu", n);
    }
}

/// <summary>SP-263: searches are kept 90 days for the search report.</summary>
public sealed class SearchLogRetentionJob(ISender mediator, ILogger<SearchLogRetentionJob> logger)
{
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task RunAsync(CancellationToken ct)
    {
        var n = await mediator.Send(new Application.Features.Search.PurgeSearchLogCommand(), ct);
        if (n > 0) logger.LogInformation("Đã dọn {Count} lượt tìm kiếm quá hạn lưu", n);
    }
}

/// <summary>SP-149: sends the automatic news digests that are due (08:00 Vietnam time, daily or weekly).</summary>
public sealed class NewsDigestJob(ISender mediator, ILogger<NewsDigestJob> logger)
{
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task RunAsync(CancellationToken ct)
    {
        var n = await mediator.Send(new Application.Features.Pages.RunNewsDigestSchedulesCommand(), ct);
        if (n > 0) logger.LogInformation("Đã gửi {Count} thư tóm tắt tin tự động", n);
    }
}

/// <summary>Recurring jobs of every tenant: each schedule runs <see cref="EveryTenantJob"/>, which enqueues the job once per active tenant (step B8c-2).</summary>
public sealed class StorageRecurringJobs(IRecurringJobManager jobs) : IRecurringJobRegistration
{
    private static readonly RecurringJobOptions Vietnam = new() { TimeZone = Reporting.VietnamTime.Zone };

    private void Each<TJob>(string id, string cron, RecurringJobOptions? options = null) =>
        jobs.AddOrUpdate<EveryTenantJob>(id, j => j.RunAsync(typeof(TJob).FullName!, CancellationToken.None), cron, options ?? new RecurringJobOptions());

    public Task RegisterAsync(CancellationToken ct)
    {
        Each<TrashRetentionJob>("trash-retention", "15 1 * * *", Vietnam);
        Each<SyncJournalRetentionJob>("sync-journal-retention", "45 1 * * *", Vietnam);
        Each<SearchLogRetentionJob>("search-log-retention", "50 1 * * *", Vietnam);
        Each<NewsDigestJob>("news-digests", "5 * * * *");
        Each<TextIndexBackfillJob>("text-index-backfill", "*/10 * * * *");
        Each<OcrJob>("text-ocr", "*/5 * * * *");
        Each<PictureLabelJob>("picture-labels", "2-59/5 * * * *");
        Each<PermissionProjectionJob>("permission-projection", "30 2 * * *", Vietnam); // safety net: the model follows every change (AccessModelInterceptor)
        Each<AclExpiryJob>("acl-expiry", "*/5 * * * *");
        Each<PublishScheduledPagesJob>("bluesite-scheduled-pages", "* * * * *");
        // Hourly: a site's "today" starts at its own midnight; rule_firings keeps one notification per item, rule and day.
        Each<ListDateRulesJob>("bluesite-list-date-rules", "5 * * * *");
        Each<FolderAlertsJob>("folder-alerts", "*/5 * * * *");
        Each<MassDeleteNoticesJob>("mass-delete-notices", "*/15 * * * *");
        Each<MassEncryptionJob>("mass-encryption", "*/5 * * * *");
        Each<SharedEditNoticesJob>("shared-edit-notices", "20 * * * *");
        Each<NotificationDigestJob>("notification-digest", "0 7 * * *", Vietnam);
        Each<LibraryRulesJob>("library-rules", "*/5 * * * *");
        Each<ContentTypeSyncJob>("bluesite-content-type-sync", "*/5 * * * *");
        // Nightly: daily analytics of the last 3 days rebuilt from the raw views; monthly partitions created ahead.
        Each<SiteAnalyticsJob>("bluesite-analytics-daily", "15 1 * * *", Vietnam);
        // Daily: last activity of every site, then the lifecycle policies (ownerless, inactive, overdue access reviews).
        Each<SiteLifecycleJob>("bluesite-site-lifecycle", "45 1 * * *", Vietnam);
        // Nightly: the search index is rebuilt from the pages and items (repairs anything a failed write left behind).
        Each<SearchReindexJob>("bluesite-search-reindex", "30 2 * * *", Vietnam);
        // Server-side deduplication: unused chunks go after a day; older versions move to chunks a batch a night.
        Each<ChunkCollectJob>("storage-chunk-collect", "0 3 * * *", Vietnam);
        Each<DedupConvertJob>("storage-dedup-convert", "30 3 * * *", Vietnam);
        return Task.CompletedTask;
    }
}

public sealed class HangfireReportQueue(IBackgroundJobClient client) : Application.Features.Monitoring.IReportQueue
{
    public void Enqueue(Guid reportJobId)
        => client.Create<ReportJobRunner>(j => j.RunAsync(reportJobId, CancellationToken.None), new Hangfire.States.EnqueuedState(HangfireSetup.QueueReports));
}

public sealed class HangfireAdminOperationQueue(IBackgroundJobClient client) : Application.Features.Users.IAdminOperationQueue
{
    public void Enqueue(Guid operationId)
        => client.Create<AdminOperationRunner>(j => j.RunAsync(operationId, CancellationToken.None), new Hangfire.States.EnqueuedState(HangfireSetup.QueueReports));
}

/// <summary>BlueAdmin: a long offboarding step (moving a whole drive) runs here; BlueAdmin polls the operation.</summary>
public sealed class AdminOperationRunner(ISender mediator)
{
    [AutomaticRetry(Attempts = 2)]
    [Queue(HangfireSetup.QueueReports)]
    public Task RunAsync(Guid id, CancellationToken ct) => mediator.Send(new Application.Features.Users.RunAdminOperationCommand(id), ct);
}

public sealed class HangfireAutoLabelQueue(IBackgroundJobClient client) : Application.Features.Access.IAutoLabelQueue
{
    public void EnqueueRescan() => client.Create<AutoLabelRescanJob>(j => j.RunAsync(CancellationToken.None), new Hangfire.States.EnqueuedState(HangfireSetup.QueueMaintenance));
}

/// <summary>OD-187: the content rules of a label changed: every document already read is compared with them.</summary>
public sealed class AutoLabelRescanJob(IAppDbContext db, Application.Features.Access.AutoLabeler labeler, ILogger<AutoLabelRescanJob> logger)
{
    private const int BatchSize = 50;

    [AutomaticRetry(Attempts = 3)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        int labelled = 0;
        for (var last = Guid.Empty; ;)
        {
            var batch = await db.FileTexts.AsNoTracking().Where(t => t.FileId > last && t.Text != "").OrderBy(t => t.FileId).Take(BatchSize)
                .Select(t => new { t.FileId, t.Text }).ToListAsync(ct);
            foreach (var t in batch)
                if (await labeler.ApplyAsync(t.FileId, t.Text, ct)) labelled++;
            if (batch.Count < BatchSize) break;
            last = batch[^1].FileId;
        }
        logger.LogInformation("Đã tự gắn nhãn {Count} tệp theo nội dung", labelled);
        return labelled;
    }
}

public sealed class HangfireM365Queue(IBackgroundJobClient client) : Application.Features.M365.IM365Queue
{
    public void EnqueueScan(Guid migrationId)
        => client.Create<M365JobRunner>(j => j.ScanAsync(migrationId, CancellationToken.None), new Hangfire.States.EnqueuedState(HangfireSetup.QueueMigration));

    public void EnqueueTransfer(Guid migrationId, bool dryRun)
        => client.Create<M365JobRunner>(j => j.TransferAsync(migrationId, dryRun, CancellationToken.None), new Hangfire.States.EnqueuedState(HangfireSetup.QueueMigration));
}

/// <summary>Microsoft 365 migration: scan and transfer run in their own queue, so a long transfer does not hold up reports.</summary>
public sealed class M365JobRunner(ISender mediator)
{
    [AutomaticRetry(Attempts = 1)]
    [Queue(HangfireSetup.QueueMigration)]
    public Task ScanAsync(Guid id, CancellationToken ct) => mediator.Send(new Application.Features.M365.RunM365ScanCommand(id), ct);

    /// <summary>A run that stops (Worker restarted) is not retried here: started again, it resumes from the saved position.</summary>
    [AutomaticRetry(Attempts = 0)]
    [Queue(HangfireSetup.QueueMigration)]
    [DisableConcurrentExecution(60 * 60 * 24)]
    public Task TransferAsync(Guid id, bool dryRun, CancellationToken ct) => mediator.Send(new Application.Features.M365.RunM365TransferCommand(id, dryRun), ct);
}

public sealed class HangfireCloudMigrationQueue(IBackgroundJobClient client) : Application.Features.CloudImport.ICloudMigrationQueue
{
    public void Enqueue(Guid migrationId, bool dryRun)
        => client.Create<CloudMigrationJobRunner>(j => j.RunAsync(migrationId, dryRun, CancellationToken.None), new Hangfire.States.EnqueuedState(HangfireSetup.QueueMigration));
}

/// <summary>Files from Google, Dropbox and Box. Not retried here: started again, a run skips what has moved.</summary>
public sealed class CloudMigrationJobRunner(ISender mediator)
{
    [AutomaticRetry(Attempts = 0)]
    [Queue(HangfireSetup.QueueMigration)]
    [DisableConcurrentExecution(60 * 60 * 24)]
    public Task RunAsync(Guid id, bool dryRun, CancellationToken ct) => mediator.Send(new Application.Features.CloudImport.RunCloudMigrationCommand(id, dryRun), ct);
}

public sealed class ReportJobRunner(ISender mediator)
{
    [AutomaticRetry(Attempts = 1)]
    [Queue(HangfireSetup.QueueReports)]
    public Task RunAsync(Guid id, CancellationToken ct) => mediator.Send(new Application.Features.Monitoring.RunReportJobCommand(id), ct);
}
/// <summary>BlueSite: publishes the pages whose scheduled time has come (spec 6.2.5).</summary>
public sealed class PublishScheduledPagesJob(Application.Features.Pages.IPageStore pages, ILogger<PublishScheduledPagesJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(120)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await pages.PublishDueAsync(ct);
        if (n > 0) logger.LogInformation("Đã xuất bản {Count} trang theo lịch", n);
        return n;
    }
}

/// <summary>BlueSite: list rules "tới ngày" (spec 6.4.7).</summary>
/// <summary>Library rules (SP-181): notify the people chosen of files added, changed, deleted or of a column's value.</summary>
public sealed class LibraryRulesJob(Application.Features.Libraries.LibraryRuleRunner runner, ILogger<LibraryRulesJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await runner.RunAsync(ct);
        if (n > 0) logger.LogInformation("Đã gửi {Count} thông báo theo quy tắc thư viện", n);
        return n;
    }
}

/// <summary>"Báo cho tôi" of folders and libraries (SP-182): what others changed since the last run.</summary>
public sealed class FolderAlertsJob(Application.Features.Storage.FolderAlertRunner runner, TimeProvider clock, ILogger<FolderAlertsJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await runner.RunAsync(clock.GetUtcNow().UtcDateTime, ct);
        if (n > 0) logger.LogInformation("Đã gửi {Count} thông báo thay đổi thư mục", n);
        return n;
    }
}

/// <summary>OD-178: tells people when many items left their own files within the last hour.</summary>
public sealed class MassDeleteNoticesJob(Application.Features.Storage.MassDeleteNoticeRunner runner, TimeProvider clock, ILogger<MassDeleteNoticesJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await runner.RunAsync(clock.GetUtcNow().UtcDateTime, ct);
        if (n > 0) logger.LogInformation("Đã báo {Count} người về việc xoá nhiều tệp", n);
        return n;
    }
}

/// <summary>OD-184: signs of ransomware in a drive or a Space within the last hour.</summary>
public sealed class MassEncryptionJob(Application.Features.Storage.MassEncryptionRunner runner, TimeProvider clock, ILogger<MassEncryptionJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await runner.RunAsync(clock.GetUtcNow().UtcDateTime, ct);
        if (n > 0) logger.LogWarning("Dấu hiệu mã độc tống tiền ở {Count} không gian", n);
        return n;
    }
}

/// <summary>OD-170: tells people when others edited files of theirs (once a day per file).</summary>
public sealed class SharedEditNoticesJob(Application.Features.Storage.SharedEditNoticeRunner runner, TimeProvider clock, ILogger<SharedEditNoticesJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await runner.RunAsync(clock.GetUtcNow().UtcDateTime, ct);
        if (n > 0) logger.LogInformation("Đã báo {Count} người về tệp được người khác sửa", n);
        return n;
    }
}

/// <summary>OD-171: the morning summary of unread notifications, for the people who asked for it.</summary>
public sealed class NotificationDigestJob(Application.Features.Settings.NotificationDigestRunner runner, TimeProvider clock, ILogger<NotificationDigestJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await runner.RunAsync(clock.GetUtcNow().UtcDateTime, ct);
        if (n > 0) logger.LogInformation("Đã gửi {Count} thư tóm tắt thông báo hằng ngày", n);
        return n;
    }
}

public sealed class ListDateRulesJob(Application.Features.Lists.ListRuleEngine rules, TimeProvider clock, ILogger<ListDateRulesJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await rules.RunDateRulesAsync(clock.GetUtcNow().UtcDateTime, ct);
        if (n > 0) logger.LogInformation("Đã gửi {Count} thông báo tới ngày của danh sách", n);
        return n;
    }
}

/// <summary>BlueSite: published content types reach the lists and libraries that use them (spec 6.6).</summary>
public sealed class ContentTypeSyncJob(Application.Features.Lists.ContentTypeSync sync, ILogger<ContentTypeSyncJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await sync.SyncDueAsync(ct);
        if (n > 0) logger.LogInformation("Đã đồng bộ {Count} nơi dùng kiểu nội dung", n);
        return n;
    }
}

/// <summary>BlueSite: nightly rebuild of search.documents (spec 6.8).</summary>
public sealed class SearchReindexJob(Application.Features.Search.ISearchIndexer indexer, ILogger<SearchReindexJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(3600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await indexer.ReindexAllAsync(ct);
        logger.LogInformation("Đã lập lại chỉ mục tìm kiếm BlueSite: {Count} mục", n);
        return n;
    }
}

/// <summary>BlueSite: nightly recomputation of the daily analytics (spec 6.9 — from the raw views, never added up).</summary>
public sealed class SiteAnalyticsJob(Application.Features.Analytics.AnalyticsRecompute recompute, ILogger<SiteAnalyticsJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(3600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var n = await recompute.RunAsync(3, true, ct);
        logger.LogInformation("Đã tính lại số liệu phân tích BlueSite: {Count} dòng", n);
        return n;
    }
}

/// <summary>BlueSite: refreshes sites.last_activity_at (content and administration in the audit log, page views) and runs the lifecycle policies.</summary>
public sealed class SiteLifecycleJob(Persistence.AppDbContext db, Application.Features.Sites.SiteLifecycle lifecycle, ILogger<SiteLifecycleJob> logger)
{
    [AutomaticRetry(Attempts = 1)]
    [DisableConcurrentExecution(3600)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<Application.Features.Sites.SiteLifecycle.Result> RunAsync(CancellationToken ct)
    {
        // Only the last two days are read: the date only moves forward.
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE site.sites s SET last_activity_at = x.at
            FROM (
              SELECT st.id, GREATEST(
                (SELECT max(a.occurred_at) FROM audit_logs a WHERE a.tenant_id = {0} AND a.workspace_id = st.space_id AND a.occurred_at > now() - interval '2 days'),
                (SELECT max(v.viewed_at) FROM analytics.page_views v WHERE v.tenant_id = {0} AND v.site_id = st.id AND v.viewed_at > now() - interval '2 days')) AS at
              FROM site.sites st WHERE st.tenant_id = {0} AND st.deleted_at IS NULL) x
            WHERE s.tenant_id = {0} AND s.id = x.id AND x.at IS NOT NULL AND (s.last_activity_at IS NULL OR x.at > s.last_activity_at)
            """, [db.CurrentTenantId], ct);
        var result = await lifecycle.RunAsync(ct);
        logger.LogInformation("Vòng đời site: {Ownerless} site không chủ, {Notified} site được nhắc, {ReadOnly} site chuyển chỉ đọc, {Expired} đợt rà soát quá hạn",
            result.Ownerless, result.InactiveNotified, result.MadeReadOnly, result.ReviewsExpired);
        return result;
    }
}

/// <summary>BlueSite list webhooks: each notification is a Hangfire job (retried 3 times with back-off).</summary>
public sealed class HangfireWebhookQueue(IBackgroundJobClient client) : Application.Features.Extensibility.IWebhookQueue
{
    public void Enqueue(Guid subscriptionId, string payload) => client.Enqueue<WebhookDeliveryJob>(j => j.RunAsync(subscriptionId, payload, CancellationToken.None));
}

public sealed class WebhookDeliveryJob(Application.Features.Extensibility.ListWebhookDelivery delivery)
{
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [30, 300, 1800])]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task RunAsync(Guid subscriptionId, string payload, CancellationToken ct)
    {
        if (!await delivery.DeliverAsync(subscriptionId, payload, ct)) throw new HttpRequestException("Webhook không nhận thông báo; sẽ gửi lại.");
    }
}

