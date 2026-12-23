using BlueDrive.Application.Localization;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Monitoring;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Retention;

/// <summary>
/// What an eDiscovery case looks for (OD-182). Each line of <see cref="Keywords"/> is one alternative; the words of a line must all be there,
/// in the name, the details or the text of the file. People: the files they made or that are in their drive (like a legal hold on them).
/// </summary>
public sealed record CaseQuery
{
    public const int MaxLines = 50;

    public string? Keywords { get; init; }
    public IReadOnlyList<Guid> UserIds { get; init; } = [];
    public IReadOnlyList<Guid> WorkspaceIds { get; init; } = [];
    /// <summary>Last change of the file, as days in Vietnam time.</summary>
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public IReadOnlyList<string> Extensions { get; init; } = [];
    /// <summary>Also what is in the trash or in the preservation store.</summary>
    public bool IncludeDeleted { get; init; } = true;

    public bool IsEmpty => TsQuery(Keywords) is null && UserIds.Count == 0 && WorkspaceIds.Count == 0 && From is null && To is null && Extensions.Count == 0;

    /// <summary>"Hợp đồng ACME" + "thanh lý*" → "(hop &amp; dong &amp; acme) | (thanh &amp; ly:*)": whole words, a star at the end for "begins with".</summary>
    public static string? TsQuery(string? keywords)
    {
        var lines = (keywords ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(MaxLines).Select(line =>
        {
            var words = new List<string>();
            foreach (var token in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = new string(TextUtil.Unaccent(token).ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0) words.AddRange(token.EndsWith('*') ? [.. parts[..^1], parts[^1] + ":*"] : parts);
            }
            return string.Join(" & ", words);
        }).Where(l => l.Length > 0).ToList();
        return lines.Count == 0 ? null : string.Join(" | ", lines.Select(l => $"({l})"));
    }
}

public static class CaseExport
{
    public const string Type = "ediscovery_export";
    /// <summary>Files in one package: past this the case must be narrowed (or exported in parts).</summary>
    public const int MaxFiles = 100_000;
}

/// <param name="Location">live, trash or preserved.</param>
public sealed record CaseHitDto(Guid FileId, string Name, string Path, string WorkspaceName, string? OwnerName, string? ModifiedByName, long SizeBytes, DateTime CreatedAt, DateTime ModifiedAt,
    string Location);

public sealed record CaseResultsDto(IReadOnlyList<CaseHitDto> Items, int Total, long TotalBytes, int Page, int PageSize);

/// <summary>Search over every file of the organisation, whoever may see it: only for eDiscovery cases.</summary>
public interface ICaseSearch
{
    Task<CaseResultsDto> SearchAsync(CaseQuery query, int page, int pageSize, CancellationToken ct);
    Task<int> CountAsync(CaseQuery query, CancellationToken ct);
}

/// <summary>The package of a case: the files, a manifest with their checksums, and a report of what was searched.</summary>
public interface ICaseExporter
{
    Task<(string Key, string FileName, long Size)> ExportAsync(ReportJob job, Func<int, Task> progress, CancellationToken ct);
}

public sealed record CaseExportParameters(Guid CaseId, string CaseName, CaseQuery Query, bool IncludeVersions);

public sealed record CaseRef(Guid Id, string Name);

public sealed record CasePerson(Guid Id, string Username, string FullName, string? OrganizationName);

public sealed record CaseHoldDto(Guid Id, HoldScope ScopeKind, string ScopeName, DateTime CreatedAt, DateTime? ReleasedAt);

public sealed record CaseExportDto(Guid Id, JobStatus Status, int Progress, string? FileName, string? Error, bool IncludeVersions, DateTime CreatedAt, DateTime? FinishedAt, string? RequestedByName, bool Mine);

public sealed record CaseListItemDto(Guid Id, string Name, string Description, DateTime CreatedAt, string? CreatedByName, DateTime? ClosedAt, int ActiveHolds);

public sealed record CaseDto(Guid Id, string Name, string Description, CaseQuery Query, IReadOnlyList<CasePerson> Users, IReadOnlyList<CaseRef> Workspaces, DateTime CreatedAt, string? CreatedByName,
    DateTime? ClosedAt, string? ClosedByName, IReadOnlyList<CaseHoldDto> Holds, IReadOnlyList<CaseExportDto> Exports);

public sealed record ListCasesQuery : IRequest<IReadOnlyList<CaseListItemDto>>;
public sealed record GetCaseQuery(Guid Id) : IRequest<CaseDto>;
public sealed record SaveCaseCommand(Guid? Id, string Name, string? Description, CaseQuery? Query) : IRequest<Guid>;
public sealed record SearchCaseQuery(Guid Id, int Page = 1, int PageSize = 50) : IRequest<CaseResultsDto>;
/// <summary>Holds the people and spaces of the case's conditions (the ones not held for it yet).</summary>
public sealed record HoldCaseCommand(Guid Id) : IRequest<int>;
public sealed record ExportCaseCommand(Guid Id, bool IncludeVersions) : IRequest<ReportJobDto>;
/// <summary>Closing releases the holds placed for the case; reopening does not place them again.</summary>
public sealed record SetCaseClosedCommand(Guid Id, bool Closed) : IRequest<Unit>;

public sealed class EdiscoveryHandlers(IAppDbContext db, ICurrentUser me, IPermissionService perms, ICaseSearch search, IReportQueue queue, IAuditLogger audit, ISender mediator, TimeProvider clock)
    : IRequestHandler<ListCasesQuery, IReadOnlyList<CaseListItemDto>>, IRequestHandler<GetCaseQuery, CaseDto>, IRequestHandler<SaveCaseCommand, Guid>,
      IRequestHandler<SearchCaseQuery, CaseResultsDto>, IRequestHandler<HoldCaseCommand, int>, IRequestHandler<ExportCaseCommand, ReportJobDto>, IRequestHandler<SetCaseClosedCommand, Unit>
{
    public static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    private async Task<Guid> RequireAsync(CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (!await perms.HasAsync(uid, Perm.EdiscoveryAdmin, ct)) throw new ForbiddenException("Bạn không có quyền quản lý vụ việc eDiscovery.");
        return uid;
    }

    private async Task<EdiscoveryCase> LoadAsync(Guid id, bool open, CancellationToken ct)
    {
        var c = await db.EdiscoveryCases.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy vụ việc.");
        if (open && c.ClosedAt is not null) throw new ConflictException("Vụ việc đã đóng. Hãy mở lại để tiếp tục.");
        return c;
    }

    private static CaseQuery QueryOf(EdiscoveryCase c) => JsonSerializer.Deserialize<CaseQuery>(c.QueryJson, Json) ?? new CaseQuery();

    private static CaseQuery SearchableQueryOf(EdiscoveryCase c)
    {
        var q = QueryOf(c);
        return q.IsEmpty ? throw new AppException("Hãy nhập ít nhất một điều kiện tìm kiếm.") : q;
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var known = ids.OfType<Guid>().Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => known.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    private static string? Name(Dictionary<Guid, string> names, Guid? id) => id is { } i ? names.GetValueOrDefault(i) : null;

    public async Task<IReadOnlyList<CaseListItemDto>> Handle(ListCasesQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        var rows = await db.EdiscoveryCases.AsNoTracking().OrderBy(c => c.ClosedAt != null).ThenByDescending(c => c.CreatedAt)
            .Select(c => new { Case = c, Holds = db.LegalHolds.Count(h => h.CaseId == c.Id && h.ReleasedAt == null) }).ToListAsync(ct);
        var names = await NamesAsync(rows.Select(r => r.Case.CreatedBy), ct);
        return rows.Select(r => new CaseListItemDto(r.Case.Id, r.Case.Name, r.Case.Description, r.Case.CreatedAt, Name(names, r.Case.CreatedBy), r.Case.ClosedAt, r.Holds)).ToList();
    }

    public async Task<CaseDto> Handle(GetCaseQuery q, CancellationToken ct)
    {
        var uid = await RequireAsync(ct);
        var c = await LoadAsync(q.Id, false, ct);
        var query = QueryOf(c);
        var holds = (await mediator.Send(new ListLegalHoldsQuery(true) { CaseId = c.Id }, ct)).Select(h => new CaseHoldDto(h.Id, h.ScopeKind, h.ScopeName, h.CreatedAt, h.ReleasedAt)).ToList();
        var jobs = await db.ReportJobs.AsNoTracking().Where(j => j.ReportType == CaseExport.Type && j.SubjectId == c.Id).OrderByDescending(j => j.CreatedAt).Take(100).ToListAsync(ct);
        var names = await NamesAsync([c.CreatedBy, c.ClosedBy, .. jobs.Select(j => (Guid?)j.RequestedBy)], ct);
        var users = await db.Users.AsNoTracking().Where(u => query.UserIds.Contains(u.Id)).OrderBy(u => u.FullName).Select(u => new CasePerson(u.Id, u.Username, u.FullName, u.Organization!.Name)).ToListAsync(ct);
        var spaces = await db.Workspaces.AsNoTracking().Where(w => query.WorkspaceIds.Contains(w.Id)).OrderBy(w => w.Name).Select(w => new CaseRef(w.Id, w.Name)).ToListAsync(ct);
        return new CaseDto(c.Id, c.Name, c.Description, query, users, spaces, c.CreatedAt, Name(names, c.CreatedBy), c.ClosedAt, Name(names, c.ClosedBy), holds,
            jobs.Select(j => new CaseExportDto(j.Id, j.Status, j.Progress, j.ResultFileName, j.Error, JsonSerializer.Deserialize<CaseExportParameters>(j.ParametersJson, Json)?.IncludeVersions == true,
                j.CreatedAt, j.FinishedAt, Name(names, j.RequestedBy), j.RequestedBy == uid)).ToList());
    }

    public async Task<Guid> Handle(SaveCaseCommand cmd, CancellationToken ct)
    {
        var uid = await RequireAsync(ct);
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is 0 or > 200) throw new AppException("Tên vụ việc từ 1 đến 200 ký tự.");
        if (cmd.Description is { Length: > 2000 }) throw new AppException("Mô tả vụ việc tối đa 2000 ký tự.");
        var q = cmd.Query ?? new CaseQuery();
        if (q.Keywords is { Length: > 5000 } || (q.Keywords ?? "").Split('\n').Count(l => !string.IsNullOrWhiteSpace(l)) > CaseQuery.MaxLines) throw new AppException("Từ khóa tối đa 50 dòng, 5000 ký tự.");
        if (q.UserIds.Count > 500 || q.WorkspaceIds.Count > 500 || q.Extensions.Count > 50) throw new AppException("Quá nhiều điều kiện tìm kiếm.");
        if (q.From > q.To) throw new AppException("Ngày bắt đầu phải trước ngày kết thúc.");
        q = q with { Extensions = q.Extensions.Select(e => e.Trim().TrimStart('.').ToLowerInvariant()).Where(e => e.Length > 0).Distinct().ToList() };
        EdiscoveryCase c;
        if (cmd.Id is { } id) c = await LoadAsync(id, true, ct);
        else db.EdiscoveryCases.Add(c = new EdiscoveryCase { CreatedAt = clock.GetUtcNow().UtcDateTime, CreatedBy = uid });
        c.Name = name;
        c.Description = cmd.Description?.Trim() ?? "";
        c.QueryJson = JsonSerializer.Serialize(q, Json);
        await db.SaveChangesAsync(ct);
        await LogAsync(AuditAction.ConfigChange, c, new { created = cmd.Id is null, query = q }, ct);
        return c.Id;
    }

    public async Task<CaseResultsDto> Handle(SearchCaseQuery q, CancellationToken ct)
    {
        await RequireAsync(ct);
        var c = await LoadAsync(q.Id, true, ct);
        var query = SearchableQueryOf(c);
        var page = Math.Max(1, q.Page);
        var result = await search.SearchAsync(query, page, Math.Clamp(q.PageSize, 1, 100), ct);
        // Who looked at the names of other people's files, and with which conditions.
        await LogAsync(AuditAction.View, c, new { query, page, found = result.Total }, ct);
        return result;
    }

    public async Task<int> Handle(HoldCaseCommand cmd, CancellationToken ct)
    {
        var uid = await RequireAsync(ct);
        var c = await LoadAsync(cmd.Id, true, ct);
        var q = QueryOf(c);
        if (q.UserIds.Count + q.WorkspaceIds.Count == 0) throw new AppException("Chọn người hoặc Space trong điều kiện tìm kiếm trước khi giữ pháp lý.");
        var held = await db.LegalHolds.Where(h => h.CaseId == c.Id && h.ReleasedAt == null).Select(h => new { h.ScopeKind, h.ScopeId }).ToListAsync(ct);
        var users = await db.Users.Where(u => q.UserIds.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        var spaces = await db.Workspaces.Where(w => q.WorkspaceIds.Contains(w.Id)).Select(w => w.Id).ToListAsync(ct);
        var missing = users.Select(id => (Kind: HoldScope.User, Id: id)).Concat(spaces.Select(id => (Kind: HoldScope.Workspace, Id: id)))
            .Where(s => !held.Any(h => h.ScopeKind == s.Kind && h.ScopeId == s.Id)).ToList();
        foreach (var (kind, id) in missing)
            db.LegalHolds.Add(new LegalHold { Name = c.Name, Reason = "eDiscovery", ScopeKind = kind, ScopeId = id, CaseId = c.Id, CreatedAt = clock.GetUtcNow().UtcDateTime, CreatedBy = uid });
        await db.SaveChangesAsync(ct);
        if (missing.Count > 0) await LogAsync(AuditAction.HoldApplied, c, new { scopes = missing.Select(m => new { m.Kind, m.Id }) }, ct);
        return missing.Count;
    }

    public async Task<ReportJobDto> Handle(ExportCaseCommand cmd, CancellationToken ct)
    {
        var uid = await RequireAsync(ct);
        var c = await LoadAsync(cmd.Id, true, ct);
        var q = SearchableQueryOf(c);
        var count = await search.CountAsync(q, ct);
        if (count == 0) throw new AppException("Không có tệp nào khớp điều kiện để xuất.");
        if (count > CaseExport.MaxFiles) throw new AppException("Quá 100.000 tệp khớp điều kiện. Hãy thu hẹp và xuất từng phần.");
        var job = new ReportJob
        {
            Language = RequestLanguage.Vietnamese ? "vi" : "en",
            RequestedBy = uid, ReportType = CaseExport.Type, Format = "zip", Status = JobStatus.Queued, SubjectId = c.Id, CreatedAt = clock.GetUtcNow().UtcDateTime,
            ParametersJson = JsonSerializer.Serialize(new CaseExportParameters(c.Id, c.Name, q, cmd.IncludeVersions), Json),
        };
        db.ReportJobs.Add(job);
        await db.SaveChangesAsync(ct);
        queue.Enqueue(job.Id);
        await LogAsync(AuditAction.Export, c, new { job = job.Id, query = q, files = count, cmd.IncludeVersions }, ct);
        return ReportMapping.ToDto(job);
    }

    public async Task<Unit> Handle(SetCaseClosedCommand cmd, CancellationToken ct)
    {
        var uid = await RequireAsync(ct);
        var c = await LoadAsync(cmd.Id, false, ct);
        if (c.ClosedAt is not null == cmd.Closed) return Unit.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        c.ClosedAt = cmd.Closed ? now : null;
        c.ClosedBy = cmd.Closed ? uid : null;
        var holds = cmd.Closed ? await db.LegalHolds.Where(h => h.CaseId == c.Id && h.ReleasedAt == null).ToListAsync(ct) : [];
        foreach (var h in holds) (h.ReleasedAt, h.ReleasedBy, h.ReleaseReason) = (now, uid, "eDiscovery");
        await db.SaveChangesAsync(ct);
        await LogAsync(AuditAction.ConfigChange, c, new { closed = cmd.Closed }, ct);
        if (holds.Count > 0) await LogAsync(AuditAction.HoldRemoved, c, new { scopes = holds.Select(h => new { h.ScopeKind, h.ScopeId }) }, ct);
        return Unit.Value;
    }

    private Task LogAsync(AuditAction action, EdiscoveryCase c, object detail, CancellationToken ct) =>
        audit.LogAsync(new AuditEntry(action, null, c.Id, $"Vụ việc eDiscovery \"{c.Name}\"", null, detail), ct);
}
