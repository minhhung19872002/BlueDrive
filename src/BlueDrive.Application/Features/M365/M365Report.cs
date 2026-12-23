using BlueDrive.Application.Localization;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Reporting;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.M365;

/// <summary>Moved objects of one kind and status (file done, list item failed…).</summary>
public sealed record M365ReportCount(string Kind, string Status, int Count, long Bytes);

/// <summary>An object that needs a look: failed, content hash different from the source, renamed, deleted at the source.</summary>
public sealed record M365ReportIssue(string Kind, string Path, string Status, [property: Localized] string? Note, string? SourceHash, string? TargetHash, Guid? TargetId);

/// <summary>
/// The reconciliation report (spec 3, step 6): what the scan counted at the source, what the dry run and the last run did, what BlueDrive holds
/// for the migration by kind and status, and the objects to look at.
/// </summary>
public sealed record M365ReportDto(M365MigrationDto Migration, M365RunResult? DryRun, M365RunResult? LastRun, IReadOnlyList<M365ReportCount> Counts,
    IReadOnlyList<M365ReportIssue> Issues, int IssueTotal);

public sealed record GetM365ReportQuery(Guid Id) : IRequest<M365ReportDto>;

/// <summary>Every object of the migration (xlsx or pdf).</summary>
public sealed record ExportM365ReportQuery(Guid Id, string Format) : IRequest<ExportedFile>;

public sealed class M365ReportHandlers(IAppDbContext db, ICurrentUser me, IPermissionService perms, ITableExporter exporter, IAuditLogger audit)
    : IRequestHandler<GetM365ReportQuery, M365ReportDto>, IRequestHandler<ExportM365ReportQuery, ExportedFile>
{
    private const int IssuesShown = 500, ExportMax = 100_000;
    private static readonly string[] IssueStatuses = ["failed", "hash_mismatch", "renamed", "deleted_at_source"];

    private async Task DemandAsync(CancellationToken ct)
    {
        if (!await perms.HasAsync(me.RequireUserId(), Perm.SiteAdmin, ct)) throw new ForbiddenException("Chỉ quản trị BlueSite được chuyển dữ liệu từ Microsoft 365.");
    }

    public async Task<M365ReportDto> Handle(GetM365ReportQuery q, CancellationToken ct)
    {
        await DemandAsync(ct);
        var m = await db.M365Migrations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển.");
        var counts = await db.M365Items.AsNoTracking().Where(i => i.MigrationId == m.Id && i.Kind != "root")
            .GroupBy(i => new { i.Kind, i.Status }).Select(g => new M365ReportCount(g.Key.Kind, g.Key.Status, g.Count(), g.Sum(i => i.Size)))
            .ToListAsync(ct);
        var issues = db.M365Items.AsNoTracking().Where(i => i.MigrationId == m.Id && IssueStatuses.Contains(i.Status));
        var total = await issues.CountAsync(ct);
        var shown = await issues.OrderBy(i => i.Status).ThenBy(i => i.Path).Take(IssuesShown)
            .Select(i => new M365ReportIssue(i.Kind, i.Path, i.Status, i.Note, i.SourceHash, i.TargetHash, i.TargetId)).ToListAsync(ct);
        using var stats = JsonDocument.Parse(m.StatsJson);
        M365RunResult? Run(string key) => stats.RootElement.TryGetProperty(key, out var r) ? r.Deserialize<M365RunResult>(M365Handlers.Json) : null;
        return new M365ReportDto(M365Handlers.ToDto(m), Run("dryRun"), Run("lastRun"),
            counts.OrderBy(c => c.Kind).ThenBy(c => c.Status).ToList(), shown, total);
    }

    public async Task<ExportedFile> Handle(ExportM365ReportQuery q, CancellationToken ct)
    {
        await DemandAsync(ct);
        var m = await db.M365Migrations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển.");
        var sources = await db.M365Sources.AsNoTracking().Where(s => s.MigrationId == m.Id).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var items = await db.M365Items.AsNoTracking().Where(i => i.MigrationId == m.Id && i.Kind != "root").OrderBy(i => i.SourceRowId).ThenBy(i => i.Path)
            .Take(ExportMax).ToListAsync(ct);
        var rows = items.Select(i => (IReadOnlyList<string?>)
        [
            sources.GetValueOrDefault(i.SourceRowId), KindName(i.Kind), i.Path, StatusName(i.Status), i.Size > 0 ? i.Size.ToString() : null, i.SourceHash, i.TargetHash, i.Note,
            i.UpdatedAt.ToString("yyyy-MM-dd HH:mm"),
        ]).ToList();
        var by = await db.Users.Where(u => u.Id == me.RequireUserId()).Select(u => u.FullName).FirstAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Export, ResourceId: m.Id, ResourceName: $"Báo cáo chuyển dữ liệu Microsoft 365 \"{m.Name}\"", Detail: new { rows = rows.Count }), ct);
        return await exporter.ExportAsync(new TableExport($"Đối chiếu chuyển dữ liệu Microsoft 365 — {m.Name}",
            [new("Nguồn", 2), new("Loại", Labels: true), new("Đường dẫn", 3), new("Kết quả", Labels: true), new("Byte"), new("QuickXorHash nguồn", 1.5f), new("QuickXorHash BlueDrive", 1.5f),
             new("Ghi chú", 2, Labels: true), new("Lúc")],
            rows, items.Count >= ExportMax ? $"Chỉ {ExportMax} dòng đầu" : null, by), ExportFormat.Normalize(q.Format), ct);
    }

    private static string KindName(string kind) => kind switch
    {
        "folder" => "Thư mục", "file" => "Tệp", "column" => "Cột", "list_item" => "Mục danh sách", "page" => "Trang", _ => kind,
    };

    private static string StatusName(string status) => status switch
    {
        "done" => "Đã chuyển", "renamed" => "Đã chuyển, đổi tên", "failed" => "Lỗi", "hash_mismatch" => "Mã băm khác nguồn",
        "deleted_at_source" => "Đã xoá ở nguồn (giữ lại)", _ => status,
    };
}
