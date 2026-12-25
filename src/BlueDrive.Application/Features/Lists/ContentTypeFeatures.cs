using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// Spec 6.6: content types at organisation, hub and site scope; a child inherits its parent's columns and adds its own; a type is used by
// lists and libraries (several per container); publishing a new version reaches every container that uses it (Worker sync).

public sealed record CtColumn(string Key, string Name, ColumnType Type, bool Required = false, IReadOnlyList<string>? Choices = null, Guid? TermSetId = null,
    bool Multi = false, string? Currency = null, string? Formula = null, ColumnType? ResultType = null);

public sealed record ContentTypeDto(Guid Id, ContentTypeScope Scope, Guid? ScopeId, Guid? ParentId, string Name, string? Description, IReadOnlyList<CtColumn> Columns,
    IReadOnlyList<CtColumn> InheritedColumns, Guid? DocumentTemplateFileId, int Version, int PublishedVersion, bool CanEdit);

public sealed record ContentTypeLinkDto(Guid ContentTypeId, string Name, int SyncedVersion, int PublishedVersion, bool IsDefault);

/// <summary>Content types a site can use: the organisation's, its hub's (and the hub's parents'), its own.</summary>
public sealed record ListContentTypesQuery(Guid? SiteId) : IRequest<IReadOnlyList<ContentTypeDto>>;

public sealed record SaveContentTypeCommand(Guid? Id, ContentTypeScope Scope, Guid? ScopeId, Guid? ParentId, string Name, string? Description, IReadOnlyList<CtColumn> Columns,
    Guid? DocumentTemplateFileId) : IRequest<Guid>;

public sealed record PublishContentTypeCommand(Guid Id) : IRequest<int>;

public sealed record DeleteContentTypeCommand(Guid Id) : IRequest<Unit>;

/// <param name="ContainerId">A list id, or a library id with <paramref name="WorkspaceId"/>.</param>
public sealed record AttachContentTypeCommand(Guid ContainerId, ColumnOwnerKind Kind, Guid? WorkspaceId, Guid ContentTypeId, bool IsDefault) : IRequest<string?>;

public sealed record DetachContentTypeCommand(Guid ContainerId, Guid ContentTypeId) : IRequest<Unit>;

public sealed record ContainerContentTypesQuery(Guid ContainerId, ColumnOwnerKind Kind, Guid? WorkspaceId) : IRequest<IReadOnlyList<ContentTypeLinkDto>>;

public sealed partial class ContentTypeHandlers(IAppDbContext db, ICurrentUser me, SiteAccess sites, ListAccess lists, IItemPermissionService engine, ContentTypeSync sync, IAuditLogger audit)
    : IRequestHandler<ListContentTypesQuery, IReadOnlyList<ContentTypeDto>>, IRequestHandler<SaveContentTypeCommand, Guid>, IRequestHandler<PublishContentTypeCommand, int>,
      IRequestHandler<DeleteContentTypeCommand, Unit>, IRequestHandler<AttachContentTypeCommand, string?>, IRequestHandler<DetachContentTypeCommand, Unit>,
      IRequestHandler<ContainerContentTypesQuery, IReadOnlyList<ContentTypeLinkDto>>
{
    public static IReadOnlyList<CtColumn> Columns(ContentType t) => JsonSerializer.Deserialize<List<CtColumn>>(t.Columns, ListFormat.Web) ?? [];

    /// <summary>Scopes visible from a site: the organisation, its hub chain, the site.</summary>
    private async Task<(List<Guid> Hubs, Site? Site)> ScopesAsync(Guid? siteId, CancellationToken ct)
    {
        if (siteId is null) return ([], null);
        var (site, _) = await sites.LoadAsync(siteId.Value, ct);
        var hubs = new List<Guid>();
        for (Guid? h = site.IsHub ? site.Id : site.HubId; h is { } id && hubs.Count < 5 && !hubs.Contains(id);)
        {
            hubs.Add(id);
            h = await db.Sites.AsNoTracking().Where(s => s.Id == id).Select(s => s.HubId).FirstOrDefaultAsync(ct);
        }
        return (hubs, site);
    }

    private async Task<bool> CanEditAsync(ContentType t, CancellationToken ct)
    {
        if (await sites.IsSiteAdminAsync(ct)) return true;
        if (t.Scope == ContentTypeScope.Tenant || t.ScopeId is null) return false;
        var site = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == t.ScopeId, ct);
        if (site is null) return false;
        var (rights, locked) = await sites.RightsAsync(site, ct);
        return !locked && rights.Has(t.Scope == ContentTypeScope.Hub ? AccessRight.ManageHub : AccessRight.ManageLists);
    }

    /// <summary>Its own columns after its ancestors' (a child adds columns; it does not remove inherited ones).</summary>
    public static async Task<(List<CtColumn> Inherited, List<CtColumn> All)> EffectiveAsync(IAppDbContext db, ContentType t, CancellationToken ct)
    {
        var chain = new List<ContentType>();
        for (var p = t.ParentId; p is { } id && chain.Count < 10;)
        {
            var parent = await db.ContentTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);
            if (parent is null || chain.Any(c => c.Id == parent.Id)) break;
            chain.Insert(0, parent);
            p = parent.ParentId;
        }
        var inherited = new List<CtColumn>();
        foreach (var c in chain.SelectMany(Columns)) if (inherited.All(x => x.Key != c.Key)) inherited.Add(c);
        var all = inherited.ToList();
        foreach (var c in Columns(t)) if (all.All(x => x.Key != c.Key)) all.Add(c);
        return (inherited, all);
    }

    public async Task<IReadOnlyList<ContentTypeDto>> Handle(ListContentTypesQuery q, CancellationToken ct)
    {
        var (hubs, site) = await ScopesAsync(q.SiteId, ct);
        if (site is not null) await sites.DemandReadAsync(site, ct);
        var rows = await db.ContentTypes.AsNoTracking().Where(t => t.DeletedAt == null && (t.Scope == ContentTypeScope.Tenant
                                                                                       || (t.Scope == ContentTypeScope.Hub && t.ScopeId != null && hubs.Contains(t.ScopeId.Value))
                                                                                       || (site != null && t.Scope == ContentTypeScope.Site && t.ScopeId == site.Id)))
            .OrderBy(t => t.Scope).ThenBy(t => t.Name).ToListAsync(ct);
        var result = new List<ContentTypeDto>();
        foreach (var t in rows)
        {
            var (inherited, _) = await EffectiveAsync(db, t, ct);
            result.Add(new ContentTypeDto(t.Id, t.Scope, t.ScopeId, t.ParentId, t.Name, t.Description, Columns(t), inherited, t.DocumentTemplateFileId, t.Version, t.PublishedVersion,
                await CanEditAsync(t, ct)));
        }
        return result;
    }

    /// <summary>Formulas use the type's own and inherited columns (and the title and item fields), like a list's; no cycles.</summary>
    private static void CheckFormulas(IReadOnlyList<CtColumn> all)
    {
        var columns = all.Select(Stub).Prepend(new LibraryColumn { Key = ListTemplates.TitleKey, Name = "Title", Type = ColumnType.Text }).ToList();
        foreach (var c in columns.Where(c => c.Formula is not null)) ListValues.CheckFormula(c.Formula!, columns, calculated: true, ownKey: c.Key);
        ListValues.CalculationOrder(columns);
    }

    /// <summary>The list column a type's column becomes (what the sync writes).</summary>
    public static LibraryColumn Stub(CtColumn c) => new()
    {
        Key = c.Key, Name = c.Name, Type = c.Type, Formula = c.Formula, ResultType = c.ResultType, Multi = c.Multi, Currency = c.Currency,
    };

    private static List<CtColumn> CheckColumns(IReadOnlyList<CtColumn> columns)
    {
        if (columns.Count > 100) throw new AppException("Kiểu nội dung có tối đa 100 cột.");
        var result = new List<CtColumn>();
        foreach (var c in columns)
        {
            var key = ListValues.SafeKey().IsMatch(c.Key ?? "") ? c.Key! : ColumnValues.KeyOf(c.Name ?? "");
            if (ListValues.IsSystem(key) || key == ListTemplates.TitleKey) throw new AppException($"Mã cột \"{key}\" là mã dành riêng.");
            if (string.IsNullOrWhiteSpace(c.Name) || c.Name.Length > 255) throw new AppException("Tên cột từ 1 đến 255 ký tự.");
            // A lookup reads a list of one site: it is made on the list itself (a type serves many sites).
            if (c.Type == ColumnType.Lookup) throw new AppException("Kiểu nội dung không nhận cột tra cứu (tạo ở danh sách: tra cứu đọc một danh sách của cùng site).");
            if (c.Type == ColumnType.Calculated)
            {
                if (string.IsNullOrWhiteSpace(c.Formula)) throw new AppException($"Cột \"{c.Name}\" cần công thức.");
                if (c.ResultType is not (ColumnType.Text or ColumnType.Number or ColumnType.Currency or ColumnType.DateTime or ColumnType.Boolean))
                    throw new AppException($"Kiểu kết quả của cột \"{c.Name}\" không hợp lệ.");
            }
            if (c.Type is ColumnType.Choice or ColumnType.MultiChoice && (c.Choices?.Count ?? 0) == 0) throw new AppException($"Cột \"{c.Name}\" cần lựa chọn.");
            if (c.Type == ColumnType.Term && c.TermSetId is null) throw new AppException($"Cột \"{c.Name}\" cần tập thuật ngữ.");
            if (result.Any(x => x.Key == key)) throw new AppException($"Trùng mã cột \"{key}\".");
            result.Add(c with
            {
                Key = key, Name = c.Name.Trim(), Required = c.Required && c.Type != ColumnType.Calculated,
                Formula = c.Type == ColumnType.Calculated ? c.Formula!.Trim() : null, ResultType = c.Type == ColumnType.Calculated ? c.ResultType : null,
            });
        }
        return result;
    }

    public async Task<Guid> Handle(SaveContentTypeCommand cmd, CancellationToken ct)
    {
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is 0 or > 255) throw new AppException("Tên kiểu nội dung từ 1 đến 255 ký tự.");
        var type = cmd.Id is { } id ? await db.ContentTypes.FirstOrDefaultAsync(t => t.Id == id && t.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy kiểu nội dung.") : null;
        if (type is null)
        {
            type = new ContentType { Scope = cmd.Scope, ScopeId = cmd.Scope == ContentTypeScope.Tenant ? null : cmd.ScopeId, Version = 0 };
            if (type.Scope != ContentTypeScope.Tenant)
            {
                var scopeSite = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == type.ScopeId && s.DeletedAt == null, ct) ?? throw new AppException("Không tìm thấy site của kiểu nội dung.");
                if (type.Scope == ContentTypeScope.Hub && !scopeSite.IsHub) throw new AppException("Site này không phải hub.");
            }
            if (!await CanEditAsync(type, ct)) throw new ForbiddenException("Bạn không có quyền tạo kiểu nội dung ở phạm vi này.");
            db.ContentTypes.Add(type);
        }
        else if (!await CanEditAsync(type, ct)) throw new ForbiddenException("Bạn không có quyền sửa kiểu nội dung này.");
        if (cmd.ParentId is { } pid)
        {
            // A child may inherit from a type of its own scope or a wider one (organisation ← hub ← site), never from itself or below.
            var parent = await db.ContentTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == pid && t.DeletedAt == null, ct) ?? throw new AppException("Không tìm thấy kiểu nội dung cha.");
            if (parent.Scope > type.Scope) throw new AppException("Kiểu nội dung cha phải ở phạm vi rộng hơn hoặc bằng.");
            for (Guid? cur = pid; cur is { } c;)
            {
                if (c == type.Id) throw new AppException("Kế thừa kiểu nội dung tạo thành vòng.");
                cur = await db.ContentTypes.AsNoTracking().Where(t => t.Id == c).Select(t => t.ParentId).FirstOrDefaultAsync(ct);
            }
        }
        type.ParentId = cmd.ParentId;
        type.Name = name;
        type.Description = string.IsNullOrWhiteSpace(cmd.Description) ? null : cmd.Description.Trim();
        var own = CheckColumns(cmd.Columns);
        var (inheritedColumns, _) = await EffectiveAsync(db, type, ct);
        CheckFormulas([.. inheritedColumns, .. own.Where(c => inheritedColumns.All(i => i.Key != c.Key))]);
        type.Columns = JsonSerializer.Serialize(own, ListFormat.Web);
        if (cmd.DocumentTemplateFileId is { } file && !await engine.HasAsync(me.RequireUserId(), file, AccessRight.OpenItems, ct)) throw new AppException("Không mở được tệp mẫu tài liệu.");
        type.DocumentTemplateFileId = cmd.DocumentTemplateFileId;
        type.Version++;
        // A site's own type reaches its lists at once; organisation and hub types are published on purpose.
        if (type.Scope == ContentTypeScope.Site) type.PublishedVersion = type.Version;
        await db.SaveChangesAsync(ct);
        if (type.Scope == ContentTypeScope.Site) await sync.SyncTypeAsync(type.Id, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, type.ScopeId ?? type.Id, name, null, new { contentType = type.Id, type.Version }), ct);
        return type.Id;
    }

    public async Task<int> Handle(PublishContentTypeCommand cmd, CancellationToken ct)
    {
        var type = await db.ContentTypes.FirstOrDefaultAsync(t => t.Id == cmd.Id && t.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy kiểu nội dung.");
        if (!await CanEditAsync(type, ct)) throw new ForbiddenException("Bạn không có quyền xuất bản kiểu nội dung này.");
        type.PublishedVersion = type.Version;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, type.ScopeId ?? type.Id, type.Name, null, new { publishedContentType = type.Id, type.Version }), ct);
        // The Worker syncs every container (ContentTypeSyncJob); the publisher sees the count of containers waiting.
        return await db.ContentTypeLinks.CountAsync(l => l.ContentTypeId == type.Id && l.SyncedVersion < type.PublishedVersion, ct);
    }

    public async Task<Unit> Handle(DeleteContentTypeCommand cmd, CancellationToken ct)
    {
        var type = await db.ContentTypes.FirstOrDefaultAsync(t => t.Id == cmd.Id && t.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy kiểu nội dung.");
        if (!await CanEditAsync(type, ct)) throw new ForbiddenException("Bạn không có quyền xoá kiểu nội dung này.");
        if (await db.ContentTypeLinks.AnyAsync(l => l.ContentTypeId == type.Id, ct)) throw new ConflictException("Kiểu nội dung đang được danh sách hoặc thư viện dùng.");
        if (await db.ContentTypes.AnyAsync(t => t.ParentId == type.Id && t.DeletedAt == null, ct)) throw new ConflictException("Kiểu nội dung có kiểu con.");
        type.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    /// <summary>The site of a container, after checking the right to manage its columns.</summary>
    private async Task<(Guid WorkspaceId, Guid? SiteId)> ContainerAsync(Guid containerId, ColumnOwnerKind kind, Guid? workspaceId, bool manage, CancellationToken ct)
    {
        if (kind == ColumnOwnerKind.List)
        {
            var (list, site) = await lists.LoadAsync(containerId, ct);
            if (manage) await lists.DemandManageAsync(list, ct);
            else await lists.RightsAsync(list, ct);
            return (site.SpaceId, site.Id);
        }
        if (kind != ColumnOwnerKind.Library || workspaceId is not { } ws) throw new AppException("Vùng chứa không hợp lệ.");
        var node = ColumnHandlers.NodeOf(ws, containerId);
        var rights = await engine.DemandAsync(me.RequireUserId(), node, AccessRight.ViewItems, ct);
        if (manage && !rights.Has(AccessRight.ManageLibrarySettings)) throw new ForbiddenException("Bạn không có quyền thay đổi cài đặt thư viện.");
        var siteId = await db.Sites.AsNoTracking().Where(s => s.SpaceId == ws && s.DeletedAt == null).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        return (ws, siteId);
    }

    public async Task<string?> Handle(AttachContentTypeCommand cmd, CancellationToken ct)
    {
        var (ws, siteId) = await ContainerAsync(cmd.ContainerId, cmd.Kind, cmd.WorkspaceId, manage: true, ct);
        var available = await Handle(new ListContentTypesQuery(siteId), ct);
        if (available.All(t => t.Id != cmd.ContentTypeId)) throw new AppException("Kiểu nội dung không dùng được ở site này.");
        var type = await db.ContentTypes.AsNoTracking().FirstAsync(t => t.Id == cmd.ContentTypeId, ct);
        if (type.PublishedVersion == 0) throw new AppException("Kiểu nội dung chưa được xuất bản.");
        var link = await db.ContentTypeLinks.FirstOrDefaultAsync(l => l.ContainerId == cmd.ContainerId && l.ContentTypeId == type.Id, ct);
        if (link is null) db.ContentTypeLinks.Add(link = new ContentTypeLink { ContainerId = cmd.ContainerId, ContainerKind = cmd.Kind, WorkspaceId = ws, ContentTypeId = type.Id });
        if (cmd.IsDefault)
            await db.ContentTypeLinks.Where(l => l.ContainerId == cmd.ContainerId && l.ContentTypeId != type.Id).ExecuteUpdateAsync(u => u.SetProperty(l => l.IsDefault, false), ct);
        link.IsDefault = cmd.IsDefault || !await db.ContentTypeLinks.AnyAsync(l => l.ContainerId == cmd.ContainerId && l.ContentTypeId != type.Id, ct);
        await db.SaveChangesAsync(ct);
        var note = await sync.SyncLinkAsync(link, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, cmd.Kind == ColumnOwnerKind.List ? ResourceType.List : ResourceType.Folder, cmd.ContainerId, type.Name, ws,
            new { contentType = type.Id, attached = true }), ct);
        return note;
    }

    public async Task<Unit> Handle(DetachContentTypeCommand cmd, CancellationToken ct)
    {
        var link = await db.ContentTypeLinks.FirstOrDefaultAsync(l => l.ContainerId == cmd.ContainerId && l.ContentTypeId == cmd.ContentTypeId, ct) ?? throw new NotFoundException("Kiểu nội dung không gắn ở đây.");
        await ContainerAsync(link.ContainerId, link.ContainerKind, link.WorkspaceId, manage: true, ct);
        // Columns stay (like SharePoint): they may hold data.
        db.ContentTypeLinks.Remove(link);
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    public async Task<IReadOnlyList<ContentTypeLinkDto>> Handle(ContainerContentTypesQuery q, CancellationToken ct)
    {
        await ContainerAsync(q.ContainerId, q.Kind, q.WorkspaceId, manage: false, ct);
        return await db.ContentTypeLinks.AsNoTracking().Where(l => l.ContainerId == q.ContainerId)
            .Join(db.ContentTypes, l => l.ContentTypeId, t => t.Id, (l, t) => new ContentTypeLinkDto(t.Id, t.Name, l.SyncedVersion, t.PublishedVersion, l.IsDefault))
            .ToListAsync(ct);
    }
}

/// <summary>Brings a container's columns to the published version of its content types: adds missing columns, updates names, choices and required.</summary>
public sealed class ContentTypeSync(IAppDbContext db, ListAccess lists, ListItemStore store)
{
    public async Task SyncTypeAsync(Guid typeId, CancellationToken ct)
    {
        foreach (var link in await db.ContentTypeLinks.Where(l => l.ContentTypeId == typeId).ToListAsync(ct)) await SyncLinkAsync(link, ct);
    }

    /// <summary>The Worker's job: every link behind its type's published version.</summary>
    public async Task<int> SyncDueAsync(CancellationToken ct)
    {
        var due = await db.ContentTypeLinks.Join(db.ContentTypes.Where(t => t.DeletedAt == null), l => l.ContentTypeId, t => t.Id, (l, t) => new { l, t.PublishedVersion })
            .Where(x => x.l.SyncedVersion < x.PublishedVersion).Select(x => x.l).OrderBy(l => l.ContentTypeId).ThenBy(l => l.ContainerId).Take(500).ToListAsync(ct);
        foreach (var link in due) await SyncLinkAsync(link, ct);
        return due.Count;
    }

    /// <summary>Returns a note when the document template could not be offered (a file of another Space).</summary>
    public async Task<string?> SyncLinkAsync(ContentTypeLink link, CancellationToken ct)
    {
        var type = await db.ContentTypes.AsNoTracking().FirstAsync(t => t.Id == link.ContentTypeId, ct);
        var (_, all) = await ContentTypeHandlers.EffectiveAsync(db, type, ct);
        var existing = await db.LibraryColumns.Where(c => c.LibraryId == link.ContainerId && c.OwnerKind == link.ContainerKind).ToListAsync(ct);
        var order = existing.Count == 0 ? 0 : existing.Max(c => c.SortOrder);
        var recalculate = false;
        foreach (var c in all)
        {
            // Document libraries do not compute calculated columns: a type's calculated column reaches lists only.
            if (c.Type == ColumnType.Calculated && link.ContainerKind != ColumnOwnerKind.List) continue;
            var col = existing.FirstOrDefault(x => x.Key == c.Key);
            var added = col is null;
            if (col is null)
            {
                col = new LibraryColumn { LibraryId = link.ContainerId, WorkspaceId = link.WorkspaceId, OwnerKind = link.ContainerKind, Key = c.Key, Type = c.Type, SortOrder = ++order };
                db.LibraryColumns.Add(col);
            }
            else if (col.Type != c.Type) continue; // a container column of another type keeps its data; the type's column is skipped
            col.Name = c.Name;
            col.Required = c.Required;
            col.Choices = [.. c.Choices ?? []];
            col.TermSetId = c.Type == ColumnType.Term ? c.TermSetId : col.TermSetId;
            // A term set is a catalog: libraries read the set from CatalogId (pickers, metadata navigation).
            col.CatalogId = c.Type is ColumnType.Catalog or ColumnType.Term ? c.TermSetId : col.CatalogId;
            col.Multi = c.Multi;
            col.Currency = c.Currency;
            if (c.Type == ColumnType.Calculated && (col.Formula != c.Formula || col.ResultType != c.ResultType || added))
            {
                col.Formula = c.Formula;
                col.ResultType = c.ResultType;
                recalculate = true;
            }
        }
        link.SyncedVersion = type.PublishedVersion;
        string? note = null;
        if (link.ContainerKind == ColumnOwnerKind.Library && type.DocumentTemplateFileId is { } file)
        {
            var sameSpace = await db.Files.AnyAsync(f => f.Id == file && f.WorkspaceId == link.WorkspaceId && !f.IsDeleted, ct);
            if (sameSpace && !await db.LibraryTemplates.AnyAsync(t => t.LibraryId == link.ContainerId && t.FileId == file, ct))
                db.LibraryTemplates.Add(new LibraryTemplate { LibraryId = link.ContainerId, WorkspaceId = link.WorkspaceId, Name = type.Name, FileId = file, CreatedAt = DateTime.UtcNow });
            else if (!sameSpace) note = "Mẫu tài liệu của kiểu nội dung nằm ở Space khác: thêm mẫu vào thư viện này để dùng ở menu Mới.";
        }
        await db.SaveChangesAsync(ct);
        if (recalculate && await db.Lists.FirstOrDefaultAsync(l => l.Id == link.ContainerId && l.DeletedAt == null, ct) is { } list
            && await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == list.SiteId, ct) is { } site)
            await store.RecalculateAllAsync(list, await lists.ColumnsAsync(list.Id, ct), await lists.ClockAsync(site, ct), ct);
        return note;
    }
}
