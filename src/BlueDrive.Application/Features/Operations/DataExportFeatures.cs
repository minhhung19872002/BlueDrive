using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Monitoring;
using BlueDrive.Application.Localization;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Operations;

/// <summary>Builds the hand-over package (decrypted files + metadata.json/csv + README); see docs/data-export-format.md.</summary>
public interface IDataExporter
{
    Task<(string Key, string FileName, long Size)> ExportAsync(ReportJob job, Func<int, Task> progress, CancellationToken ct);
    Stream Open(string key);
    void Delete(string key);
}

/// <summary>"Xuất toàn bộ dữ liệu" (service-quality item 4.2) — runs in the Worker; the admin is notified when ready.</summary>
public sealed record StartDataExportCommand(bool IncludeVersions, bool IncludeAuditLogs) : IRequest<ReportJobDto>;

public sealed class StartDataExportHandler(IAppDbContext db, ICurrentUser me, IReportQueue queue, IAuditLogger audit, TimeProvider clock) : IRequestHandler<StartDataExportCommand, ReportJobDto>
{
    public async Task<ReportJobDto> Handle(StartDataExportCommand cmd, CancellationToken ct)
    {
        var job = new ReportJob
        {
            Language = RequestLanguage.Vietnamese ? "vi" : "en",
            RequestedBy = me.RequireUserId(), ReportType = DataExport.Type, Format = "zip", Status = JobStatus.Queued, CreatedAt = clock.GetUtcNow().UtcDateTime,
            ParametersJson = System.Text.Json.JsonSerializer.Serialize(new { cmd.IncludeVersions, cmd.IncludeAuditLogs }, System.Text.Json.JsonSerializerOptions.Web),
        };
        db.ReportJobs.Add(job);
        await db.SaveChangesAsync(ct);
        queue.Enqueue(job.Id);
        await audit.LogAsync(new AuditEntry(AuditAction.Export, ResourceName: "Xuất toàn bộ dữ liệu", Detail: new { job = job.Id, cmd.IncludeVersions, cmd.IncludeAuditLogs }), ct);
        return ReportMapping.ToDto(job);
    }
}

public static class DataExport
{
    public const string Type = "data_export";
    public const string KeyPrefix = "export:";
    /// <summary>Packages hold decrypted files: they do not stay on the server's disk longer than this.</summary>
    public const int KeepDays = 7;
}

/// <summary>Daily: deletes the packages (full export, eDiscovery) nobody can need any more; their jobs say "expired".</summary>
public sealed record PurgeExportPackagesCommand : IRequest<int>;

public sealed class PurgeExportPackagesHandler(IAppDbContext db, IDataExporter exporter, TimeProvider clock) : IRequestHandler<PurgeExportPackagesCommand, int>
{
    public async Task<int> Handle(PurgeExportPackagesCommand cmd, CancellationToken ct)
    {
        var before = clock.GetUtcNow().UtcDateTime.AddDays(-DataExport.KeepDays);
        var jobs = await db.ReportJobs.Where(j => j.Status == JobStatus.Succeeded && j.FinishedAt < before && j.ResultKey != null && j.ResultKey.StartsWith(DataExport.KeyPrefix)).ToListAsync(ct);
        foreach (var job in jobs)
        {
            exporter.Delete(job.ResultKey![DataExport.KeyPrefix.Length..]);
            job.ResultKey = null;
            job.Status = JobStatus.Expired;
        }
        await db.SaveChangesAsync(ct);
        return jobs.Count;
    }
}

public sealed record ServiceCheck([property: Localized] string Name, string Status, [property: Localized] string? Detail, double? DurationMs);

public sealed record SystemStatusDto(string Version, string GitSha, DateTime ServerTimeUtc, IReadOnlyList<ServiceCheck> Checks, long DiskFreeBytes, long DiskTotalBytes,
    BackupJobDto? LastBackup, int QueuedJobs, int FailedJobs, int WorkerServers);

public interface ISystemStatusService
{
    Task<SystemStatusDto> GetAsync(CancellationToken ct);
}

public sealed record GetSystemStatusQuery : IRequest<SystemStatusDto>;

public sealed class GetSystemStatusHandler(ISystemStatusService status) : IRequestHandler<GetSystemStatusQuery, SystemStatusDto>
{
    public Task<SystemStatusDto> Handle(GetSystemStatusQuery q, CancellationToken ct) => status.GetAsync(ct);
}
