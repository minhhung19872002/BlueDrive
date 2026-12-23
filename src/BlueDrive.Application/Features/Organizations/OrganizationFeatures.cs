using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Localization;
using BlueDrive.Application.Reporting;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Organizations;

public sealed record OrganizationDto(Guid Id, Guid? ParentId, string? ParentName, string Code, string Name, OrganizationType Type, string? Address,
    string? Phone, string? Email, int SortOrder, bool IsActive, int UserCount, int ChildCount, DateTime CreatedAt);

public sealed record OrganizationTreeNode(Guid Id, Guid? ParentId, string Code, string Name, OrganizationType Type, bool IsActive, int SortOrder,
    int UserCount, List<OrganizationTreeNode> Children);

public static class OrgNames
{
    public static string Type(OrganizationType t) => t == OrganizationType.DonVi ? "Đơn vị" : "Phòng ban";
}

// ---------- Queries ----------
public sealed record ListOrganizationsQuery(Guid? ParentId, bool? IsActive, OrganizationType? Type) : PageQuery, IRequest<PagedResult<OrganizationDto>>;

public sealed class ListOrganizationsHandler(IAppDbContext db) : IRequestHandler<ListOrganizationsQuery, PagedResult<OrganizationDto>>
{
    public Task<PagedResult<OrganizationDto>> Handle(ListOrganizationsQuery q, CancellationToken ct)
        => OrganizationQueries.Filter(db, q).ToPagedAsync(q, ct);
}

public static class OrganizationQueries
{
    public static IQueryable<OrganizationDto> Filter(IAppDbContext db, ListOrganizationsQuery q)
    {
        var query = db.Organizations.AsNoTracking();
        if (q.ParentId.HasValue) query = query.Where(o => o.ParentId == q.ParentId);
        if (q.IsActive.HasValue) query = query.Where(o => o.IsActive == q.IsActive);
        if (q.Type.HasValue) query = query.Where(o => o.Type == q.Type);
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var term = TextUtil.Unaccent(q.Q.Trim());
            query = query.Where(o => DbFn.Unaccent(o.Name).Contains(term) || DbFn.Unaccent(o.Code).Contains(term));
        }
        query = q.Sort switch
        {
            "name" => query.OrderBy(o => o.Name),
            "-name" => query.OrderByDescending(o => o.Name),
            "code" => query.OrderBy(o => o.Code),
            "-code" => query.OrderByDescending(o => o.Code),
            "-createdAt" => query.OrderByDescending(o => o.CreatedAt),
            _ => query.OrderBy(o => o.Path.Length).ThenBy(o => o.SortOrder).ThenBy(o => o.Name),
        };
        return query.Select(o => new OrganizationDto(o.Id, o.ParentId, o.Parent != null ? o.Parent.Name : null, o.Code, o.Name, o.Type,
            o.Address, o.Phone, o.Email, o.SortOrder, o.IsActive,
            db.Users.Count(u => u.OrganizationId == o.Id), o.Children.Count, o.CreatedAt));
    }
}

public sealed record GetOrganizationTreeQuery(bool IncludeInactive = true) : IRequest<IReadOnlyList<OrganizationTreeNode>>;

public sealed class GetOrganizationTreeHandler(IAppDbContext db) : IRequestHandler<GetOrganizationTreeQuery, IReadOnlyList<OrganizationTreeNode>>
{
    public async Task<IReadOnlyList<OrganizationTreeNode>> Handle(GetOrganizationTreeQuery q, CancellationToken ct)
    {
        var rows = await db.Organizations.AsNoTracking().Where(o => q.IncludeInactive || o.IsActive)
            .Select(o => new { o.Id, o.ParentId, o.Code, o.Name, o.Type, o.IsActive, o.SortOrder, Users = db.Users.Count(u => u.OrganizationId == o.Id) })
            .ToListAsync(ct);
        var nodes = rows.ToDictionary(r => r.Id, r => new OrganizationTreeNode(r.Id, r.ParentId, r.Code, r.Name, r.Type, r.IsActive, r.SortOrder, r.Users, []));
        var roots = new List<OrganizationTreeNode>();
        foreach (var n in nodes.Values)
            if (n.ParentId is { } p && nodes.TryGetValue(p, out var parent)) parent.Children.Add(n); else roots.Add(n);
        void Sort(List<OrganizationTreeNode> list)
        {
            list.Sort((a, b) => a.SortOrder != b.SortOrder ? a.SortOrder.CompareTo(b.SortOrder) : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
            foreach (var c in list) Sort(c.Children);
        }
        Sort(roots);
        return roots;
    }
}

public sealed record GetOrganizationQuery(Guid Id) : IRequest<OrganizationDto>;

public sealed class GetOrganizationHandler(IAppDbContext db) : IRequestHandler<GetOrganizationQuery, OrganizationDto>
{
    public async Task<OrganizationDto> Handle(GetOrganizationQuery q, CancellationToken ct)
        => await OrganizationQueries.Filter(db, new ListOrganizationsQuery(null, null, null)).FirstOrDefaultAsync(o => o.Id == q.Id, ct)
           ?? throw new NotFoundException("Không tìm thấy đơn vị/phòng ban.");
}

// ---------- Export (#3) ----------
public sealed record ExportOrganizationsQuery(ListOrganizationsQuery Filter, string Format, string ExportedBy) : IRequest<ExportedFile>;

public sealed class ExportOrganizationsHandler(IAppDbContext db, ITableExporter exporter, IAuditLogger audit) : IRequestHandler<ExportOrganizationsQuery, ExportedFile>
{
    public async Task<ExportedFile> Handle(ExportOrganizationsQuery q, CancellationToken ct)
    {
        var rows = await OrganizationQueries.Filter(db, q.Filter).Take(50_000).ToListAsync(ct);
        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(q.Filter.Q)) filters.Add(LabelText.Localize($"Từ khóa \"{q.Filter.Q}\""));
        if (q.Filter.IsActive.HasValue) filters.Add(LabelText.Localize(q.Filter.IsActive.Value ? "Đang hoạt động" : "Ngừng hoạt động"));
        if (q.Filter.Type.HasValue) filters.Add(LabelText.Localize(OrgNames.Type(q.Filter.Type.Value)));
        if (q.Filter.ParentId.HasValue) filters.Add(LabelText.Localize($"Thuộc: {rows.FirstOrDefault()?.ParentName ?? q.Filter.ParentId.ToString()}"));
        var file = await exporter.ExportAsync(new TableExport("Danh sách đơn vị, phòng ban",
            [new("Mã", 1), new("Tên đơn vị/phòng ban", 3), new("Loại", 1, Labels: true), new("Trực thuộc", 2.5f), new("Điện thoại", 1.2f), new("Email", 2),
             new("Địa chỉ", 2.5f), new("Số người dùng", 1), new("Trạng thái", 1.2f, Labels: true)],
            rows.Select(r => (IReadOnlyList<string?>)[r.Code, r.Name, OrgNames.Type(r.Type), r.ParentName, r.Phone, r.Email, r.Address,
                r.UserCount.ToString(), r.IsActive ? "Hoạt động" : "Ngừng hoạt động"]).ToList(),
            filters.Count > 0 ? string.Join("; ", filters) : null, q.ExportedBy), q.Format, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Export, ResourceName: file.FileName, Detail: new { report = "organizations", rows = rows.Count }), ct);
        return file;
    }
}

// ---------- Commands (#1) ----------
