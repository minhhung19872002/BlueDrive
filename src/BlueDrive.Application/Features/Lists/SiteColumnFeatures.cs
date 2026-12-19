using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// SP-246: site columns — column definitions at organisation, hub or site scope (the scopes of content types), added to lists and
// libraries from "Add a column › From site columns". Each list gets its own column, linked back, so a change of the site column can be
// pushed to every list and library that uses it (name, required, choices, term set; never the type of a column in use).

/// <param name="Used">Lists and libraries with a column added from it.</param>
public sealed record SiteColumnDto(Guid Id, ContentTypeScope Scope, Guid? ScopeId, string Group, CtColumn Column, int Used, bool CanEdit);

/// <summary>Site columns a site can use: the organisation's, its hub's (and the hub's parents'), its own.</summary>
public sealed record ListSiteColumnsQuery(Guid? SiteId) : IRequest<IReadOnlyList<SiteColumnDto>>;

/// <param name="PushToLists">Also update the lists and libraries using it (SharePoint's "Update all list columns based on this site column").</param>
public sealed record SaveSiteColumnCommand(Guid? Id, ContentTypeScope Scope, Guid? ScopeId, string? Group, CtColumn Column, bool PushToLists = true) : IRequest<Guid>;

/// <summary>The columns added from it stay in their lists (they hold data); they are no longer linked.</summary>
public sealed record DeleteSiteColumnCommand(Guid Id) : IRequest<Unit>;

/// <summary>Site columns a list or library can still add (visible from its site, not added yet).</summary>
public sealed record ContainerSiteColumnsQuery(Guid ContainerId, ColumnOwnerKind Kind, Guid? WorkspaceId) : IRequest<IReadOnlyList<SiteColumnDto>>;

/// <param name="ContainerId">A list id, or a library id with <paramref name="WorkspaceId"/>.</param>
public sealed record AddSiteColumnCommand(Guid ContainerId, ColumnOwnerKind Kind, Guid? WorkspaceId, Guid SiteColumnId) : IRequest<Guid>;

public sealed partial class ContentTypeHandlers
    : IRequestHandler<ListSiteColumnsQuery, IReadOnlyList<SiteColumnDto>>, IRequestHandler<SaveSiteColumnCommand, Guid>,
      IRequestHandler<DeleteSiteColumnCommand, Unit>, IRequestHandler<AddSiteColumnCommand, Guid>, IRequestHandler<ContainerSiteColumnsQuery, IReadOnlyList<SiteColumnDto>>
{
    public const string DefaultColumnGroup = "Custom columns";

    private static CtColumn Definition(SiteColumn c) => JsonSerializer.Deserialize<CtColumn>(c.Definition, ListFormat.Web)!;

    private Task<bool> CanEditColumnAsync(SiteColumn c, CancellationToken ct) => CanEditAsync(new ContentType { Scope = c.Scope, ScopeId = c.ScopeId }, ct);

    private async Task<List<SiteColumn>> VisibleColumnsAsync(Guid? siteId, CancellationToken ct)
    {
        var (hubs, site) = await ScopesAsync(siteId, ct);
        if (site is not null) await sites.DemandReadAsync(site, ct);
        return await db.SiteColumns.AsNoTracking().Where(c => c.DeletedAt == null && (c.Scope == ContentTypeScope.Tenant
                                                                                     || (c.Scope == ContentTypeScope.Hub && c.ScopeId != null && hubs.Contains(c.ScopeId.Value))
                                                                                     || (site != null && c.Scope == ContentTypeScope.Site && c.ScopeId == site.Id)))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SiteColumnDto>> Handle(ListSiteColumnsQuery q, CancellationToken ct)
    {
        var rows = await VisibleColumnsAsync(q.SiteId, ct);
        var ids = rows.Select(r => r.Id).ToList();
        var used = await db.LibraryColumns.AsNoTracking().Where(c => c.SiteColumnId != null && ids.Contains(c.SiteColumnId.Value))
            .GroupBy(c => c.SiteColumnId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var result = new List<SiteColumnDto>();
        foreach (var r in rows)
            result.Add(new SiteColumnDto(r.Id, r.Scope, r.ScopeId, r.Group ?? DefaultColumnGroup, Definition(r), used.GetValueOrDefault(r.Id), await CanEditColumnAsync(r, ct)));
        return [.. result.OrderBy(r => r.Group).ThenBy(r => r.Column.Name)];
    }

    public async Task<Guid> Handle(SaveSiteColumnCommand cmd, CancellationToken ct)
    {
        if (cmd.Column.Type == ColumnType.Calculated) throw new AppException("Cột site không nhận cột tính toán (tạo ở danh sách hoặc trong kiểu nội dung).");
        var column = cmd.Id is { } id ? await db.SiteColumns.FirstOrDefaultAsync(c => c.Id == id && c.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy cột site.") : null;
        if (column is null)
        {
            column = new SiteColumn { Scope = cmd.Scope, ScopeId = cmd.Scope == ContentTypeScope.Tenant ? null : cmd.ScopeId };
            if (column.Scope != ContentTypeScope.Tenant)
            {
                var scopeSite = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == column.ScopeId && s.DeletedAt == null, ct) ?? throw new AppException("Không tìm thấy site của cột site.");
                if (column.Scope == ContentTypeScope.Hub && !scopeSite.IsHub) throw new AppException("Site này không phải hub.");
            }
            if (!await CanEditColumnAsync(column, ct)) throw new ForbiddenException("Bạn không có quyền tạo cột site ở phạm vi này.");
            db.SiteColumns.Add(column);
        }
        else if (!await CanEditColumnAsync(column, ct)) throw new ForbiddenException("Bạn không có quyền sửa cột site này.");

        var def = CheckColumns([cmd.Column with { Key = cmd.Id is null ? cmd.Column.Key : Definition(column).Key }])[0];
        if (cmd.Id is null)
        {
            // A new column's code is unique among the columns of its scope (as SharePoint's internal name in a site).
            var taken = (await db.SiteColumns.AsNoTracking().Where(c => c.DeletedAt == null && c.Scope == column.Scope && c.ScopeId == column.ScopeId).ToListAsync(ct))
                .Select(c => Definition(c).Key).ToHashSet();
            var key = def.Key;
            for (var i = 2; taken.Contains(key); i++) key = $"{def.Key}_{i}";
            def = def with { Key = key };
        }
        var linked = await db.LibraryColumns.Where(c => c.SiteColumnId == column.Id).ToListAsync(ct);
        if (cmd.Id is not null && linked.Count > 0 && Definition(column).Type != def.Type)
            throw new ConflictException("Cột site đang được danh sách hoặc thư viện dùng, không đổi kiểu được.");
        column.Group = string.IsNullOrWhiteSpace(cmd.Group) ? null : cmd.Group.Trim()[..Math.Min(cmd.Group.Trim().Length, 255)];
        column.Definition = JsonSerializer.Serialize(def, ListFormat.Web);
        if (cmd.PushToLists)
            foreach (var col in linked.Where(c => c.Type == def.Type)) Apply(def, col);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, column.ScopeId ?? column.Id, def.Name, null,
            new { siteColumn = column.Id, pushed = cmd.PushToLists ? linked.Count : 0 }), ct);
        return column.Id;
    }

    /// <summary>What a site column decides in a list column made from it (as the content type sync does).</summary>
    private static void Apply(CtColumn c, LibraryColumn col)
    {
        col.Name = c.Name;
        col.Required = c.Required;
        col.Choices = [.. c.Choices ?? []];
        col.TermSetId = c.Type == ColumnType.Term ? c.TermSetId : col.TermSetId;
        col.CatalogId = c.Type is ColumnType.Catalog or ColumnType.Term ? c.TermSetId : col.CatalogId;
        col.Multi = c.Multi;
        col.Currency = c.Currency;
    }

    public async Task<Unit> Handle(DeleteSiteColumnCommand cmd, CancellationToken ct)
    {
        var column = await db.SiteColumns.FirstOrDefaultAsync(c => c.Id == cmd.Id && c.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy cột site.");
        if (!await CanEditColumnAsync(column, ct)) throw new ForbiddenException("Bạn không có quyền xoá cột site này.");
        column.DeletedAt = DateTime.UtcNow;
        await db.LibraryColumns.Where(c => c.SiteColumnId == column.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.SiteColumnId, (Guid?)null), ct);
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    public async Task<IReadOnlyList<SiteColumnDto>> Handle(ContainerSiteColumnsQuery q, CancellationToken ct)
    {
        var (_, siteId) = await ContainerAsync(q.ContainerId, q.Kind, q.WorkspaceId, manage: true, ct);
        var present = await db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == q.ContainerId && c.OwnerKind == q.Kind)
            .Select(c => new { c.Key, c.SiteColumnId }).ToListAsync(ct);
        return [.. (await VisibleColumnsAsync(siteId, ct)).Select(c => (Row: c, Def: Definition(c)))
            .Where(x => present.All(p => p.SiteColumnId != x.Row.Id && p.Key != x.Def.Key))
            .Select(x => new SiteColumnDto(x.Row.Id, x.Row.Scope, x.Row.ScopeId, x.Row.Group ?? DefaultColumnGroup, x.Def, 0, false))
            .OrderBy(x => x.Group).ThenBy(x => x.Column.Name)];
    }

    public async Task<Guid> Handle(AddSiteColumnCommand cmd, CancellationToken ct)
    {
        var (ws, siteId) = await ContainerAsync(cmd.ContainerId, cmd.Kind, cmd.WorkspaceId, manage: true, ct);
        var source = (await VisibleColumnsAsync(siteId, ct)).FirstOrDefault(c => c.Id == cmd.SiteColumnId) ?? throw new AppException("Cột site không dùng được ở đây.");
        var def = Definition(source);
        var existing = await db.LibraryColumns.Where(c => c.LibraryId == cmd.ContainerId && c.OwnerKind == cmd.Kind).ToListAsync(ct);
        if (existing.Any(c => c.SiteColumnId == source.Id)) throw new ConflictException("Cột site này đã có ở đây.");
        if (existing.Any(c => c.Key == def.Key)) throw new ConflictException("Ở đây đã có một cột cùng mã.");
        if (cmd.Kind == ColumnOwnerKind.List && existing.Count >= ListSchemaHandlers.MaxColumns) throw new AppException($"Danh sách có tối đa {ListSchemaHandlers.MaxColumns} cột.");
        var col = new LibraryColumn
        {
            LibraryId = cmd.ContainerId, WorkspaceId = ws, OwnerKind = cmd.Kind, Key = def.Key, Type = def.Type, SiteColumnId = source.Id,
            SortOrder = (existing.Count == 0 ? 0 : existing.Max(c => c.SortOrder)) + 1,
        };
        Apply(def, col);
        db.LibraryColumns.Add(col);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, cmd.Kind == ColumnOwnerKind.List ? ResourceType.List : ResourceType.Folder, cmd.ContainerId, def.Name, ws,
            new { siteColumn = source.Id, added = true }), ct);
        return col.Id;
    }
}
