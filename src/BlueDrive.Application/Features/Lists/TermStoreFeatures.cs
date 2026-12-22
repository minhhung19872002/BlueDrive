using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// Spec 6.6: the term store on top of catalogs — groups → term sets (catalogs of a group) → nested terms (catalog items) with labels in
// other languages, synonyms, reuse across sets, deprecation and custom order.

/// <param name="CanManage">Edits the group's term sets and terms (contributors, managers, site administrators).</param>
/// <param name="CanEditGroup">Changes the group's name, description and contributors (managers, site administrators).</param>
/// <param name="CanEditManagers">Changes who manages the group (site administrators).</param>
/// <param name="SiteId">The site of a site term group (SP-239).</param>
public sealed record TermGroupDto(Guid Id, string Name, string? Description, IReadOnlyList<Guid> ManagerIds, IReadOnlyList<Guid> ContributorIds,
    IReadOnlyList<TermGroupPersonDto> People, bool CanManage, bool CanEditGroup, bool CanEditManagers, IReadOnlyList<TermSetSummaryDto> Sets, Guid? SiteId = null);

public sealed record TermGroupPersonDto(Guid Id, PrincipalKind Kind, string Name);

public sealed record TermSetSummaryDto(Guid Id, string Name, string? Description, JsonElement? Labels, bool CustomSort, int TermCount);

public sealed record TermDto(Guid Id, Guid SetId, Guid? ParentId, string Name, JsonElement? Labels, IReadOnlyList<string> Synonyms, bool IsDeprecated, Guid? SourceTermId,
    int SortOrder, bool IsActive, string? NavigationUrl = null);

public sealed record TermSetDto(TermSetSummaryDto Set, bool CanManage, IReadOnlyList<TermDto> Terms);

/// <summary>The organisation's term groups, with the site's own group when a site is given (site administrators see every site's group without one).</summary>
public sealed record TermStoreQuery(Guid? SiteId = null) : IRequest<IReadOnlyList<TermGroupDto>>;

/// <summary>SP-239: the site's own term group, made on first use by someone who manages the site.</summary>
public sealed record EnsureSiteTermGroupCommand(Guid SiteId) : IRequest<Guid>;

/// <summary>Null managers or contributors keep the current ones; only site administrators create groups or change managers.</summary>
public sealed record SaveTermGroupCommand(Guid? Id, string Name, string? Description, IReadOnlyList<Guid>? ManagerIds, IReadOnlyList<Guid>? ContributorIds = null) : IRequest<Guid>;

public sealed record DeleteTermGroupCommand(Guid Id) : IRequest<Unit>;

public sealed record SaveTermSetCommand(Guid? Id, Guid GroupId, string Name, string? Description, IReadOnlyDictionary<string, string>? Labels, bool CustomSort) : IRequest<Guid>;

public sealed record GetTermSetQuery(Guid Id) : IRequest<TermSetDto>;

public sealed record SaveTermCommand(Guid? Id, Guid SetId, Guid? ParentId, string Name, IReadOnlyDictionary<string, string>? Labels, IReadOnlyList<string>? Synonyms,
    int SortOrder, bool IsDeprecated, string? NavigationUrl = null) : IRequest<Guid>;

public sealed record ReuseTermCommand(Guid SourceTermId, Guid TargetSetId, Guid? ParentId) : IRequest<Guid>;

public sealed record DeleteTermCommand(Guid Id) : IRequest<Unit>;

/// <summary>
/// SharePoint's "Import term set" (SP-238): a CSV in SharePoint's sample layout — "Term Set Name", "Term Set Description" (first row),
/// "Level 1 Term" … "Level 7 Term" — becomes a new term set of the group. Other columns (LCID, tagging, term description) are ignored.
/// </summary>
public sealed record ImportTermSetCommand(Guid GroupId, string Csv) : IRequest<ImportTermSetResult>;

public sealed record ImportTermSetResult(Guid SetId, string Name, int Terms);

public sealed record TermMatchDto(Guid Id, string Label, string Path, bool IsDeprecated);

/// <summary>Terms for a picker: by name, label in the language or synonym; deprecated terms are not offered.</summary>
public sealed record SearchTermsQuery(Guid SetId, string? Query, string Language = "en", int Take = 30) : IRequest<IReadOnlyList<TermMatchDto>>;

public sealed class TermStoreHandlers(IAppDbContext db, ICurrentUser me, SiteAccess sites, AccessFilter filter, IAuditLogger audit)
    : IRequestHandler<TermStoreQuery, IReadOnlyList<TermGroupDto>>, IRequestHandler<SaveTermGroupCommand, Guid>, IRequestHandler<DeleteTermGroupCommand, Unit>,
      IRequestHandler<SaveTermSetCommand, Guid>, IRequestHandler<GetTermSetQuery, TermSetDto>, IRequestHandler<SaveTermCommand, Guid>,
      IRequestHandler<ReuseTermCommand, Guid>, IRequestHandler<DeleteTermCommand, Unit>, IRequestHandler<SearchTermsQuery, IReadOnlyList<TermMatchDto>>,
      IRequestHandler<ImportTermSetCommand, ImportTermSetResult>, IRequestHandler<EnsureSiteTermGroupCommand, Guid>
{
    public const int MaxTerms = 30_000, MaxLevels = 7, MaxImportChars = 4 * 1024 * 1024;

    private static JsonElement? Json(string? s) => string.IsNullOrWhiteSpace(s) ? null : JsonDocument.Parse(s).RootElement.Clone();

    private static string? Labels(IReadOnlyDictionary<string, string>? labels)
    {
        if (labels is null) return null;
        var clean = labels.Where(kv => SiteLanguages.Supported.Contains(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Trim().Length > 255 ? kv.Value.Trim()[..255] : kv.Value.Trim());
        return clean.Count == 0 ? null : JsonSerializer.Serialize(clean);
    }

    private enum Role { None, Contributor, Manager, Admin }

    private async Task<Role> RoleAsync(TermGroup group, CancellationToken ct)
    {
        if (await sites.IsSiteAdminAsync(ct)) return Role.Admin;
        if (group.SiteId is { } siteId)
        {
            // The owners of the site manage its group; nobody outside the site sees it.
            var site = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == siteId && s.DeletedAt == null, ct);
            if (site is null) return Role.None;
            var (rights, locked) = await sites.RightsAsync(site, ct);
            if (!rights.Has(Domain.Permissions.AccessRight.ViewItems)) return Role.None;
            if (!locked && rights.Has(Domain.Permissions.AccessRight.ManageSpace)) return Role.Manager;
        }
        if (group.ManagerIds.Count == 0 && group.ContributorIds.Count == 0) return Role.None;
        var viewer = await filter.ForAsync(me.RequireUserId(), ct);
        return group.ManagerIds.Any(viewer.Principals.Contains) ? Role.Manager : group.ContributorIds.Any(viewer.Principals.Contains) ? Role.Contributor : Role.None;
    }

    /// <summary>Edits term sets and terms of the group.</summary>
    private async Task<bool> ManagesAsync(TermGroup group, CancellationToken ct) => await RoleAsync(group, ct) >= Role.Contributor;

    private async Task<List<Guid>> PrincipalsAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().Take(100).ToList();
        if (await db.Principals.CountAsync(p => list.Contains(p.Id), ct) != list.Count) throw new AppException("Có người quản lý không tồn tại.");
        return list;
    }

    /// <summary>A site's group only for people who see the site (and site administrators).</summary>
    private async Task<bool> SeesAsync(TermGroup group, CancellationToken ct)
    {
        if (group.SiteId is not { } siteId || await sites.IsSiteAdminAsync(ct)) return true;
        var site = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == siteId && s.DeletedAt == null, ct);
        return site is not null && (await sites.RightsAsync(site, ct)).Rights.Has(Domain.Permissions.AccessRight.ViewItems);
    }

    private async Task<(Catalog Set, TermGroup Group)> SetAsync(Guid id, CancellationToken ct)
    {
        var set = await db.Catalogs.FirstOrDefaultAsync(c => c.Id == id && c.TermGroupId != null, ct) ?? throw new NotFoundException("Không tìm thấy tập thuật ngữ.");
        var group = await db.TermGroups.FirstAsync(g => g.Id == set.TermGroupId, ct);
        if (!await SeesAsync(group, ct)) throw new NotFoundException("Không tìm thấy tập thuật ngữ.");
        return (set, group);
    }

    private async Task DemandManageAsync(TermGroup group, CancellationToken ct)
    {
        if (!await ManagesAsync(group, ct)) throw new ForbiddenException("Bạn không quản lý nhóm thuật ngữ này.");
    }

    public async Task<IReadOnlyList<TermGroupDto>> Handle(TermStoreQuery q, CancellationToken ct)
    {
        if (q.SiteId is { } siteId) await sites.DemandReadAsync((await sites.LoadAsync(siteId, ct)).Site, ct);
        var everySite = q.SiteId is null && await sites.IsSiteAdminAsync(ct);
        var groups = await db.TermGroups.AsNoTracking().Where(g => g.DeletedAt == null && (g.SiteId == null || g.SiteId == q.SiteId || everySite))
            .OrderBy(g => g.SiteId != null).ThenBy(g => g.Name).ToListAsync(ct);
        var gids = groups.Select(g => g.Id).ToList();
        var sets = await db.Catalogs.AsNoTracking().Where(c => c.TermGroupId != null && gids.Contains(c.TermGroupId.Value)).OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.TermGroupId, c.Name, c.Description, c.Labels, c.CustomSort, Count = c.Items.Count }).ToListAsync(ct);
        var pids = groups.SelectMany(g => g.ManagerIds.Concat(g.ContributorIds)).Distinct().ToList();
        var people = await db.Principals.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => new TermGroupPersonDto(p.Id, p.Kind, p.DisplayName), ct);
        var result = new List<TermGroupDto>();
        foreach (var g in groups)
        {
            var role = await RoleAsync(g, ct);
            result.Add(new TermGroupDto(g.Id, g.Name, g.Description, g.ManagerIds, g.ContributorIds,
                g.ManagerIds.Concat(g.ContributorIds).Distinct().Where(people.ContainsKey).Select(id => people[id]).ToList(),
                role >= Role.Contributor, role >= Role.Manager, role == Role.Admin,
                sets.Where(s => s.TermGroupId == g.Id).Select(s => new TermSetSummaryDto(s.Id, s.Name, s.Description, Json(s.Labels), s.CustomSort, s.Count)).ToList(), g.SiteId));
        }
        return result;
    }

    public async Task<Guid> Handle(EnsureSiteTermGroupCommand cmd, CancellationToken ct)
    {
        var (site, space) = await sites.LoadAsync(cmd.SiteId, ct);
        await sites.DemandWriteAsync(site, Domain.Permissions.AccessRight.ManageSpace, "Chỉ chủ site tạo được nhóm thuật ngữ của site.", ct);
        if (await db.TermGroups.Where(g => g.SiteId == site.Id && g.DeletedAt == null).Select(g => (Guid?)g.Id).FirstOrDefaultAsync(ct) is { } existing) return existing;
        var group = new TermGroup { SiteId = site.Id, Name = space.Name.Length > 255 ? space.Name[..255] : space.Name };
        db.TermGroups.Add(group);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, space.Name, site.SpaceId, new { siteTermGroup = group.Id }), ct);
        return group.Id;
    }

    public async Task<Guid> Handle(SaveTermGroupCommand cmd, CancellationToken ct)
    {
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is 0 or > 255) throw new AppException("Tên nhóm thuật ngữ từ 1 đến 255 ký tự.");
        var group = cmd.Id is { } id ? await db.TermGroups.FirstOrDefaultAsync(g => g.Id == id && g.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy nhóm thuật ngữ.") : null;
        // Site administrators create groups and choose managers; managers change the rest of their group (SP-240).
        var role = group is null ? (await sites.IsSiteAdminAsync(ct) ? Role.Admin : Role.None) : await RoleAsync(group, ct);
        if (role < Role.Manager) throw new ForbiddenException(group is null ? "Chỉ quản trị site tạo được nhóm thuật ngữ." : "Bạn không quản lý nhóm thuật ngữ này.");
        if (group is null) db.TermGroups.Add(group = new TermGroup());
        if (cmd.ManagerIds is { } m)
        {
            var managers = await PrincipalsAsync(m, ct);
            if (role != Role.Admin && !managers.ToHashSet().SetEquals(group.ManagerIds))
                throw new ForbiddenException("Chỉ quản trị site đổi được người quản lý nhóm thuật ngữ.");
            group.ManagerIds = managers;
        }
        if (cmd.ContributorIds is { } c) group.ContributorIds = await PrincipalsAsync(c, ct);
        group.Name = name;
        group.Description = string.IsNullOrWhiteSpace(cmd.Description) ? null : cmd.Description.Trim();
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, group.Id, name, null,
            new { termGroup = true, managers = group.ManagerIds.Count, contributors = group.ContributorIds.Count }), ct);
        return group.Id;
    }

    public async Task<Unit> Handle(DeleteTermGroupCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        var group = await db.TermGroups.FirstOrDefaultAsync(g => g.Id == cmd.Id && g.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy nhóm thuật ngữ.");
        if (await db.Catalogs.AnyAsync(c => c.TermGroupId == group.Id, ct)) throw new ConflictException("Nhóm còn tập thuật ngữ: xoá hoặc chuyển các tập trước.");
        group.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    public async Task<Guid> Handle(SaveTermSetCommand cmd, CancellationToken ct)
    {
        var group = await db.TermGroups.FirstOrDefaultAsync(g => g.Id == cmd.GroupId && g.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy nhóm thuật ngữ.");
        await DemandManageAsync(group, ct);
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is 0 or > 255) throw new AppException("Tên tập thuật ngữ từ 1 đến 255 ký tự.");
        Catalog set;
        if (cmd.Id is { } id)
        {
            (set, var oldGroup) = await SetAsync(id, ct);
            await DemandManageAsync(oldGroup, ct);
        }
        else
        {
            // Term sets are catalogs (the shared reference data engine); the code only has to be unique.
            set = new Catalog { Code = $"ts-{Guid.NewGuid():N}"[..20] };
            db.Catalogs.Add(set);
        }
        set.TermGroupId = group.Id;
        set.Name = name;
        set.Description = string.IsNullOrWhiteSpace(cmd.Description) ? null : cmd.Description.Trim();
        set.Labels = Labels(cmd.Labels);
        set.CustomSort = cmd.CustomSort;
        await db.SaveChangesAsync(ct);
        return set.Id;
    }

    private static TermDto ToDto(CatalogItem i) => new(i.Id, i.CatalogId, i.ParentId, i.Name, Json(i.Labels), i.Synonyms, i.IsDeprecated, i.SourceTermId, i.SortOrder, i.IsActive, i.NavigationUrl);

    public async Task<TermSetDto> Handle(GetTermSetQuery q, CancellationToken ct)
    {
        var (set, group) = await SetAsync(q.Id, ct);
        var terms = await db.CatalogItems.AsNoTracking().Where(i => i.CatalogId == set.Id).ToListAsync(ct);
        var ordered = set.CustomSort ? terms.OrderBy(t => t.SortOrder).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase) : terms.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase);
        return new TermSetDto(new TermSetSummaryDto(set.Id, set.Name, set.Description, Json(set.Labels), set.CustomSort, terms.Count), await ManagesAsync(group, ct),
            ordered.Select(ToDto).ToList());
    }

    public async Task<Guid> Handle(SaveTermCommand cmd, CancellationToken ct)
    {
        var (set, group) = await SetAsync(cmd.SetId, ct);
        await DemandManageAsync(group, ct);
        var name = cmd.Name?.Trim() ?? "";
        if (name.Length is 0 or > 255) throw new AppException("Tên thuật ngữ từ 1 đến 255 ký tự.");
        if (cmd.ParentId is { } pid && !await db.CatalogItems.AnyAsync(i => i.Id == pid && i.CatalogId == set.Id, ct)) throw new AppException("Thuật ngữ cha không thuộc tập này.");
        var term = cmd.Id is { } id ? await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == id && i.CatalogId == set.Id, ct) ?? throw new NotFoundException("Không tìm thấy thuật ngữ.") : null;
        if (term is not null && cmd.ParentId is { } p2)
        {
            // No cycle: the new parent is not the term or below it.
            for (Guid? cur = p2; cur is { } c;)
            {
                if (c == term.Id) throw new AppException("Không chuyển thuật ngữ vào dưới chính nó.");
                cur = await db.CatalogItems.Where(i => i.Id == c).Select(i => i.ParentId).FirstOrDefaultAsync(ct);
            }
        }
        if (term is null)
        {
            if (await db.CatalogItems.CountAsync(i => i.CatalogId == set.Id, ct) >= 30_000) throw new AppException("Tập thuật ngữ có tối đa 30.000 thuật ngữ.");
            db.CatalogItems.Add(term = new CatalogItem { CatalogId = set.Id, Code = $"t-{Guid.NewGuid():N}"[..20] });
        }
        if (term.SourceTermId is null)
        {
            term.Name = name;
            term.Labels = Labels(cmd.Labels);
        }
        term.ParentId = cmd.ParentId;
        term.Synonyms = (cmd.Synonyms ?? []).Select(x => x.Trim()).Where(x => x.Length is > 0 and <= 255).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();
        term.SortOrder = cmd.SortOrder;
        term.IsDeprecated = cmd.IsDeprecated;
        term.NavigationUrl = string.IsNullOrWhiteSpace(cmd.NavigationUrl) ? null : SiteNavigation.CheckUrl(cmd.NavigationUrl);
        await db.SaveChangesAsync(ct);
        if (term.SourceTermId is null)
            // Reused copies follow their source's name and labels.
            await db.CatalogItems.Where(i => i.SourceTermId == term.Id).ExecuteUpdateAsync(u => u.SetProperty(i => i.Name, term.Name).SetProperty(i => i.Labels, term.Labels), ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, set.Id, set.Name, null, new { term = term.Id, name, deprecated = term.IsDeprecated }), ct);
        return term.Id;
    }

    public async Task<Guid> Handle(ReuseTermCommand cmd, CancellationToken ct)
    {
        var source = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == cmd.SourceTermId, ct) ?? throw new NotFoundException("Không tìm thấy thuật ngữ.");
        var root = source.SourceTermId ?? source.Id;
        var (target, group) = await SetAsync(cmd.TargetSetId, ct);
        await DemandManageAsync(group, ct);
        if (source.CatalogId == target.Id) throw new AppException("Thuật ngữ đã ở trong tập này.");
        if (await db.CatalogItems.AnyAsync(i => i.CatalogId == target.Id && (i.SourceTermId == root || i.Id == root), ct)) throw new ConflictException("Tập đã dùng lại thuật ngữ này.");
        var original = await db.CatalogItems.AsNoTracking().FirstAsync(i => i.Id == root, ct);
        var copy = new CatalogItem
        {
            CatalogId = target.Id, ParentId = cmd.ParentId, Code = $"t-{Guid.NewGuid():N}"[..20], Name = original.Name, Labels = original.Labels, SourceTermId = root,
        };
        db.CatalogItems.Add(copy);
        await db.SaveChangesAsync(ct);
        return copy.Id;
    }

    public async Task<Unit> Handle(DeleteTermCommand cmd, CancellationToken ct)
    {
        var term = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == cmd.Id, ct) ?? throw new NotFoundException("Không tìm thấy thuật ngữ.");
        var (_, group) = await SetAsync(term.CatalogId, ct);
        await DemandManageAsync(group, ct);
        if (await db.CatalogItems.AnyAsync(i => i.ParentId == term.Id, ct)) throw new ConflictException("Thuật ngữ còn thuật ngữ con.");
        if (await db.CatalogItems.AnyAsync(i => i.SourceTermId == term.Id, ct)) throw new ConflictException("Thuật ngữ đang được dùng lại ở tập khác: đánh dấu không dùng nữa thay vì xoá.");
        db.CatalogItems.Remove(term);
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    public async Task<IReadOnlyList<TermMatchDto>> Handle(SearchTermsQuery q, CancellationToken ct)
    {
        await SetAsync(q.SetId, ct);
        var terms = await db.CatalogItems.AsNoTracking().Where(i => i.CatalogId == q.SetId && i.IsActive).ToListAsync(ct);
        var byId = terms.ToDictionary(t => t.Id);
        string Label(CatalogItem t) => t.Labels is { } l && JsonSerializer.Deserialize<Dictionary<string, string>>(l) is { } map && map.TryGetValue(q.Language, out var v) ? v : t.Name;
        string Path(CatalogItem t)
        {
            var parts = new List<string> { Label(t) };
            for (var p = t.ParentId; p is { } id && byId.TryGetValue(id, out var parent) && parts.Count < 10; p = parent.ParentId) parts.Insert(0, Label(parent));
            return string.Join(" › ", parts);
        }
        var term = TextUtil.Unaccent(q.Query?.Trim() ?? "");
        return terms.Where(t => !t.IsDeprecated)
            .Where(t => term.Length == 0 || TextUtil.Unaccent(Label(t)).Contains(term, StringComparison.OrdinalIgnoreCase)
                        || TextUtil.Unaccent(t.Name).Contains(term, StringComparison.OrdinalIgnoreCase)
                        || t.Synonyms.Any(s => TextUtil.Unaccent(s).Contains(term, StringComparison.OrdinalIgnoreCase)))
            .Select(t => new TermMatchDto(t.Id, Label(t), Path(t), t.IsDeprecated)).OrderBy(t => t.Path, StringComparer.CurrentCultureIgnoreCase)
            .Take(Math.Clamp(q.Take, 1, 200)).ToList();
    }

    public async Task<ImportTermSetResult> Handle(ImportTermSetCommand cmd, CancellationToken ct)
    {
        var group = await db.TermGroups.FirstOrDefaultAsync(g => g.Id == cmd.GroupId && g.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy nhóm thuật ngữ.");
        await DemandManageAsync(group, ct);
        if (string.IsNullOrWhiteSpace(cmd.Csv)) throw new AppException("Tệp nhập trống.");
        if (cmd.Csv.Length > MaxImportChars) throw new AppException("Tệp nhập bộ thuật ngữ tối đa 4 MB.");
        var table = Csv.Read(cmd.Csv);
        string? Column(string name) => table.Headers.FirstOrDefault(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase));
        var levels = Enumerable.Range(1, MaxLevels).Select(n => Column($"Level {n} Term")).TakeWhile(h => h is not null).Select(h => h!).ToList();
        if (levels.Count == 0) throw new AppException("Tệp không theo mẫu nhập bộ thuật ngữ: thiếu cột \"Level 1 Term\".");
        var first = table.Rows.FirstOrDefault();
        var name = Column("Term Set Name") is { } nameCol && first is not null ? first[nameCol].Trim() : "";
        if (name.Length is 0 or > 255) throw new AppException("Dòng đầu của tệp phải có \"Term Set Name\" từ 1 đến 255 ký tự.");
        var description = Column("Term Set Description") is { } descCol && first is not null && first[descCol].Trim().Length > 0 ? first[descCol].Trim() : null;

        var set = new Catalog { Code = $"ts-{Guid.NewGuid():N}"[..20], TermGroupId = group.Id, Name = name, Description = description };
        db.Catalogs.Add(set);
        // One term per path: rows repeat the upper levels of each term (SharePoint's layout).
        var byPath = new Dictionary<string, CatalogItem>(StringComparer.OrdinalIgnoreCase);
        var order = 0;
        for (var r = 0; r < table.Rows.Count; r++)
        {
            CatalogItem? parent = null;
            var path = "";
            foreach (var col in levels)
            {
                var term = table.Rows[r][col].Trim();
                if (term.Length == 0) break;
                if (term.Length > 255) throw new AppException($"Dòng {r + 2}: tên thuật ngữ tối đa 255 ký tự.");
                path += "\u001f" + term;
                if (!byPath.TryGetValue(path, out var item))
                {
                    if (byPath.Count >= MaxTerms) throw new AppException("Tập thuật ngữ có tối đa 30.000 thuật ngữ.");
                    item = new CatalogItem { CatalogId = set.Id, Code = $"t-{Guid.NewGuid():N}"[..20], Name = term, ParentId = parent?.Id, SortOrder = order++ };
                    db.CatalogItems.Add(item);
                    byPath[path] = item;
                }
                parent = item;
            }
        }
        if (byPath.Count == 0) throw new AppException("Tệp không có thuật ngữ nào.");
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Import, ResourceType.Site, set.Id, set.Name, null, new { termGroup = group.Id, terms = byPath.Count }), ct);
        return new ImportTermSetResult(set.Id, set.Name, byPath.Count);
    }
}
