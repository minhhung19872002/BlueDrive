using System.Security.Cryptography;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// Spec 6.4.1: lists of a site — blank, from a template, from another list (structure), from Excel/CSV (ListImportExport).

public sealed record ListSitesListsQuery(Guid SiteId) : IRequest<IReadOnlyList<ListSummaryDto>>;

public sealed record GetListQuery(Guid Id) : IRequest<ListDto>;

public sealed record ListTemplateDto(ListTemplate Template, string Name, string Description, IReadOnlyList<string> Columns);

public sealed record ListTemplatesQuery(string Language) : IRequest<IReadOnlyList<ListTemplateDto>>;

public sealed record CreateListCommand(Guid SiteId, string Title, string? Description, ListTemplate Template, Guid? CopyFromListId, bool ShowInNavigation) : IRequest<Guid>;

public sealed class CreateListValidator : AbstractValidator<CreateListCommand>
{
    public CreateListValidator()
    {
        RuleFor(x => x.Title).NotEmpty().WithMessage("Vui lòng nhập tên danh sách.").MaximumLength(255);
        RuleFor(x => x.Description).MaximumLength(2000);
    }
}

public sealed record UpdateListCommand(Guid Id, string Title, string? Description, ListSettings Settings) : IRequest<Unit>;

public sealed class UpdateListValidator : AbstractValidator<UpdateListCommand>
{
    public UpdateListValidator()
    {
        RuleFor(x => x.Title).NotEmpty().WithMessage("Vui lòng nhập tên danh sách.").MaximumLength(255);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.Settings.VersionLimit).InclusiveBetween(1, 50_000).WithMessage("Số phiên bản giữ lại từ 1 đến 50.000.");
        RuleFor(x => x.Settings.ItemRead).Must(v => v is "all" or "own").WithMessage("Quyền đọc mục không hợp lệ.");
        RuleFor(x => x.Settings.ItemEdit).Must(v => v is "all" or "own").WithMessage("Quyền sửa mục không hợp lệ.");
        RuleFor(x => x.Settings.ValidationMessage).MaximumLength(500);
    }
}

public sealed record DeleteListCommand(Guid Id) : IRequest<Unit>;

public sealed record RestoreListCommand(Guid Id) : IRequest<Unit>;

public sealed record ListDeletedListsQuery(Guid SiteId) : IRequest<IReadOnlyList<ListSummaryDto>>;

/// <summary>"Chia sẻ biểu mẫu" on/off: a new token every time it is turned on (the old link stops working).</summary>
public sealed record ShareListFormCommand(Guid Id, bool Enabled) : IRequest<string?>;

public sealed class ListHandlers(IAppDbContext db, ListAccess access, SiteAccess sites, AclEditor acl, ListSchema schema, IAuditLogger audit)
    : IRequestHandler<ListSitesListsQuery, IReadOnlyList<ListSummaryDto>>, IRequestHandler<GetListQuery, ListDto>, IRequestHandler<ListTemplatesQuery, IReadOnlyList<ListTemplateDto>>,
      IRequestHandler<CreateListCommand, Guid>, IRequestHandler<UpdateListCommand, Unit>, IRequestHandler<DeleteListCommand, Unit>, IRequestHandler<RestoreListCommand, Unit>,
      IRequestHandler<ListDeletedListsQuery, IReadOnlyList<ListSummaryDto>>, IRequestHandler<ShareListFormCommand, string?>
{
    public async Task<IReadOnlyList<ListSummaryDto>> Handle(ListSitesListsQuery q, CancellationToken ct)
    {
        var (site, _) = await sites.LoadAsync(q.SiteId, ct);
        await sites.DemandReadAsync(site, ct);
        var lists = await db.Lists.AsNoTracking().Where(l => l.SiteId == site.Id && l.DeletedAt == null).OrderBy(l => l.Title).ToListAsync(ct);
        var result = new List<ListSummaryDto>();
        foreach (var l in lists)
        {
            // A list with its own permissions is shown only to who can open it.
            var (rights, _) = await access.RightsOrNoneAsync(l, ct);
            if (rights.Has(AccessRight.ViewItems))
                result.Add(new ListSummaryDto(l.Id, l.Title, l.Description, l.Template, l.ItemCount, l.UpdatedAt ?? l.CreatedAt, ListSettings.Parse(l.Settings).ShowInNavigation));
        }
        return result;
    }

    public async Task<ListDto> Handle(GetListQuery q, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(q.Id, ct);
        var (rights, locked) = await access.RightsAsync(list, ct);
        var settings = ListSettings.Parse(list.Settings);
        // The form link is a secret of who manages the list.
        if (!rights.Has(AccessRight.ManageLists)) settings = settings with { FormToken = null };
        return new ListDto(list.Id, site.Id, site.UrlAlias, list.Title, list.Description, list.Template, settings, list.ItemCount, list.CreatedAt, list.UpdatedAt,
            ListAccess.ToRights(rights, locked));
    }

    public Task<IReadOnlyList<ListTemplateDto>> Handle(ListTemplatesQuery q, CancellationToken ct)
    {
        var vi = q.Language.StartsWith("vi", StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<ListTemplateDto> r = ListTemplates.All.Select(t => new ListTemplateDto(t.Template, vi ? t.Vi : t.En, vi ? t.DescriptionVi : t.DescriptionEn,
            t.Columns.Select(c => vi ? c.Vi : c.En).ToList())).ToList();
        return Task.FromResult(r);
    }

    public async Task<Guid> Handle(CreateListCommand cmd, CancellationToken ct)
    {
        var (site, _) = await sites.LoadAsync(cmd.SiteId, ct);
        await sites.DemandWriteAsync(site, AccessRight.ManageLists, "Bạn không có quyền tạo danh sách trên site này.", ct);
        SiteList? source = null;
        if (cmd.CopyFromListId is { } from)
        {
            (source, _) = await access.LoadAsync(from, ct);
            await access.RightsAsync(source, ct);
        }
        var list = await schema.CreateAsync(site, cmd.Title.Trim(), cmd.Description?.Trim(), source is null ? cmd.Template : source.Template, ct);
        if (source is not null) await schema.CopyStructureAsync(source, list, ct);
        else await schema.ApplyTemplateAsync(site, list, ListTemplates.Find(cmd.Template), ct);
        if (cmd.ShowInNavigation) await schema.SetNavigationAsync(site, list, true, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.List, list.Id, list.Title, site.SpaceId, new { template = list.Template, copyOf = cmd.CopyFromListId }), ct);
        return list.Id;
    }

    public async Task<Unit> Handle(UpdateListCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandManageAsync(list, ct);
        var old = ListSettings.Parse(list.Settings);
        var settings = cmd.Settings with { FormToken = old.FormToken };
        if (!string.IsNullOrWhiteSpace(settings.Validation))
            ListValues.CheckFormula(settings.Validation, await access.ColumnsAsync(list.Id, ct), calculated: false);
        else settings = settings with { Validation = null, ValidationMessage = null };
        list.Title = cmd.Title.Trim();
        list.Description = string.IsNullOrWhiteSpace(cmd.Description) ? null : cmd.Description.Trim();
        list.Settings = settings.ToJson();
        await db.SaveChangesAsync(ct);
        await db.Securables.Where(s => s.Id == list.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Name, list.Title), ct);
        if (old.ShowInNavigation != settings.ShowInNavigation) await schema.SetNavigationAsync(site, list, settings.ShowInNavigation, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.List, list.Id, list.Title, site.SpaceId, new { settings }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(DeleteListCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandManageAsync(list, ct);
        // A lookup that refuses deletes protects the list it looks up too.
        var blocking = await db.LibraryColumns.AsNoTracking()
            .Where(c => c.Type == ColumnType.Lookup && c.LookupListId == list.Id && c.LibraryId != list.Id && c.LookupDelete == LookupDeleteBehavior.Restrict)
            .Join(db.Lists.Where(l => l.DeletedAt == null), c => c.LibraryId, l => l.Id, (c, l) => l.Title).Distinct().ToListAsync(ct);
        if (blocking.Count > 0)
            throw new ConflictException($"Không xoá được: danh sách {string.Join(", ", blocking.Select(t => $"\"{t}\""))} có cột tra cứu tới danh sách này.");
        list.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await db.Securables.Where(s => s.Id == list.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsDeleted, true), ct);
        await schema.SetNavigationAsync(site, list, false, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceType.List, list.Id, list.Title, site.SpaceId, null), ct);
        return Unit.Value;
    }

    public async Task<IReadOnlyList<ListSummaryDto>> Handle(ListDeletedListsQuery q, CancellationToken ct)
    {
        var (site, _) = await sites.LoadAsync(q.SiteId, ct);
        await sites.DemandWriteAsync(site, AccessRight.ManageLists, "Bạn không có quyền xem danh sách đã xoá.", ct);
        return await db.Lists.AsNoTracking().Where(l => l.SiteId == site.Id && l.DeletedAt != null).OrderByDescending(l => l.DeletedAt)
            .Select(l => new ListSummaryDto(l.Id, l.Title, l.Description, l.Template, l.ItemCount, l.DeletedAt, false)).ToListAsync(ct);
    }

    public async Task<Unit> Handle(RestoreListCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.Id, ct, includeDeleted: true);
        if (list.DeletedAt is null) return Unit.Value;
        await sites.DemandWriteAsync(site, AccessRight.ManageLists, "Bạn không có quyền khôi phục danh sách.", ct);
        list.DeletedAt = null;
        await db.SaveChangesAsync(ct);
        await db.Securables.Where(s => s.Id == list.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsDeleted, false), ct);
        if (ListSettings.Parse(list.Settings).ShowInNavigation) await schema.SetNavigationAsync(site, list, true, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Restore, ResourceType.List, list.Id, list.Title, site.SpaceId, null), ct);
        return Unit.Value;
    }

    public async Task<string?> Handle(ShareListFormCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandManageAsync(list, ct);
        var token = cmd.Enabled ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_') : null;
        list.Settings = (ListSettings.Parse(list.Settings) with { FormToken = token }).ToJson();
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(cmd.Enabled ? AuditAction.LinkCreated : AuditAction.LinkRevoked, ResourceType.List, list.Id, list.Title, site.SpaceId, new { form = true }), ct);
        return token;
    }
}

/// <summary>Creates lists and their structure (columns, views) from a template, another list or an import; keeps the site navigation link.</summary>
public sealed class ListSchema(IAppDbContext db, AclEditor acl, ICurrentUser me)
{
    public async Task<SiteList> CreateAsync(Site site, string title, string? description, ListTemplate template, CancellationToken ct)
    {
        var list = new SiteList
        {
            SiteId = site.Id, Title = title, Description = string.IsNullOrWhiteSpace(description) ? null : description, Template = template,
            Settings = new ListSettings().ToJson(), TenantId = site.TenantId,
        };
        db.Lists.Add(list);
        await db.SaveChangesAsync(ct);
        await acl.AddNodeAsync(site.SpaceId, list.Id, SecurableKind.List, title, ct);
        return list;
    }

    private static bool Vietnamese(Site site) => SiteJson.Read<SiteRegional>(site.Regional).Locale.StartsWith("vi", StringComparison.OrdinalIgnoreCase);

    public LibraryColumn NewColumn(SiteList list, Site site, string key, string name, ColumnType type, int order) => new()
    {
        LibraryId = list.Id, WorkspaceId = site.SpaceId, OwnerKind = ColumnOwnerKind.List, Key = key, Name = name, Type = type, SortOrder = order,
    };

    public async Task ApplyTemplateAsync(Site site, SiteList list, ListTemplates.Definition t, CancellationToken ct)
    {
        var vi = Vietnamese(site);
        var title = NewColumn(list, site, ListTemplates.TitleKey, vi ? "Tiêu đề" : "Title", ColumnType.Text, 0);
        title.Required = true;
        db.LibraryColumns.Add(title);
        var order = 1;
        var created = new List<LibraryColumn>();
        foreach (var spec in t.Columns)
        {
            var c = NewColumn(list, site, spec.Key, vi ? spec.Vi : spec.En, spec.Type, order++);
            c.Required = spec.Required;
            c.Choices = [.. spec.Choices ?? []];
            c.Formula = spec.Formula;
            c.ResultType = spec.ResultType;
            c.Currency = spec.Currency;
            c.IsIndexed = spec.Indexed;
            c.Multi = spec.Multi;
            if (spec.Type == ColumnType.Lookup) c.LookupListId = list.Id;
            db.LibraryColumns.Add(c);
            created.Add(c);
        }
        var first = true;
        foreach (var v in t.Views)
        {
            db.LibraryViews.Add(new LibraryView
            {
                LibraryId = list.Id, WorkspaceId = site.SpaceId, Name = vi ? v.Vi : v.En, Kind = v.Kind, Columns = [.. v.Columns], SortBy = v.SortBy, SortDescending = v.Descending,
                GroupBy = v.GroupBy, BoardColumn = v.BoardColumn, CalendarStart = v.CalendarStart, CalendarEnd = v.CalendarEnd, IsDefault = v.IsDefault || (first && t.Views.All(x => !x.IsDefault)),
                CreatedAt = DateTime.UtcNow, SortOrder = t.Views.ToList().IndexOf(v),
            });
            first = false;
        }
        foreach (var r in t.Rules ?? [])
            db.ListRules.Add(new ListRule
            {
                ListId = list.Id, TenantId = list.TenantId, Name = vi ? r.Vi : r.En, Action = ListRuleAction.Notify,
                Trigger = r.Column is null ? ListRuleTrigger.ItemCreated : ListRuleTrigger.ColumnChanged,
                Condition = r.Column is null ? "{}" : JsonSerializer.Serialize(new { column = r.Column }),
                Recipients = JsonSerializer.Serialize(new { personColumn = r.PersonColumn, email = true }),
            });
        await db.SaveChangesAsync(ct);
        foreach (var c in created.Where(c => c.IsIndexed)) await CreateIndexAsync(list, c, ct);
    }

    /// <summary>"Từ danh sách khác": columns, views (public), settings and form — no items (spec 6.4.1, like SharePoint "From existing list").</summary>
    public async Task CopyStructureAsync(SiteList source, SiteList target, CancellationToken ct)
    {
        var columns = await db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == source.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
        var site = await db.Sites.AsNoTracking().FirstAsync(s => s.Id == target.SiteId, ct);
        var copies = new List<LibraryColumn>();
        foreach (var c in columns)
        {
            var copy = NewColumn(target, site, c.Key, c.Name, c.Type, c.SortOrder);
            copy.Required = c.Required; copy.Unique = c.Unique; copy.DefaultValue = c.DefaultValue; copy.Validation = c.Validation; copy.ValidationMessage = c.ValidationMessage;
            copy.Choices = [.. c.Choices]; copy.CatalogId = c.CatalogId; copy.Description = c.Description; copy.Format = c.Format; copy.IsIndexed = c.IsIndexed;
            copy.TitleTranslations = c.TitleTranslations; copy.Formula = c.Formula; copy.ResultType = c.ResultType; copy.LookupListId = c.LookupListId == source.Id ? target.Id : c.LookupListId;
            copy.LookupColumn = c.LookupColumn; copy.LookupExtra = c.LookupExtra; copy.LookupDelete = c.LookupDelete; copy.TermSetId = c.TermSetId; copy.Multi = c.Multi;
            copy.Currency = c.Currency; copy.Hidden = c.Hidden;
            db.LibraryColumns.Add(copy);
            copies.Add(copy);
        }
        foreach (var v in await db.LibraryViews.AsNoTracking().Where(v => v.LibraryId == source.Id && v.OwnerUserId == null).ToListAsync(ct))
            db.LibraryViews.Add(new LibraryView
            {
                LibraryId = target.Id, WorkspaceId = site.SpaceId, Name = v.Name, Kind = v.Kind, Columns = [.. v.Columns], SortBy = v.SortBy, SortDescending = v.SortDescending,
                SortBy2 = v.SortBy2, SortDescending2 = v.SortDescending2, Filters = v.Filters, GroupBy = v.GroupBy, GroupBy2 = v.GroupBy2, GroupDescending = v.GroupDescending, BoardColumn = v.BoardColumn, CalendarStart = v.CalendarStart,
                CalendarEnd = v.CalendarEnd, Card = v.Card, Totals = v.Totals, Format = v.Format, IsDefault = v.IsDefault, SortOrder = v.SortOrder, CreatedAt = DateTime.UtcNow,
            });
        if (await db.ListForms.AsNoTracking().FirstOrDefaultAsync(f => f.ListId == source.Id && f.ContentTypeId == null && f.DeletedAt == null, ct) is { } form)
            db.ListForms.Add(new ListForm { ListId = target.Id, Layout = form.Layout, TenantId = target.TenantId });
        target.Settings = (ListSettings.Parse(source.Settings) with { FormToken = null }).ToJson();
        await db.SaveChangesAsync(ct);
        foreach (var c in copies.Where(c => c.IsIndexed)) await CreateIndexAsync(target, c, ct);
    }

    public async Task CreateIndexAsync(SiteList list, LibraryColumn c, CancellationToken ct)
    {
        if (!ListValues.SafeKey().IsMatch(c.Key)) return;
        await db.Database.ExecuteSqlRawAsync(ListQuery.IndexSql(list, c, out _), ct);
    }

    public async Task DropIndexAsync(SiteList list, LibraryColumn c, CancellationToken ct) =>
        await db.Database.ExecuteSqlRawAsync($"DROP INDEX IF EXISTS lists.{ListQuery.IndexName(list.Id, c.Id)}", ct);

    /// <summary>"Hiển thị trên điều hướng của site": one link to the list at the end of the site menu.</summary>
    public async Task SetNavigationAsync(Site site, SiteList list, bool show, CancellationToken ct)
    {
        var existing = await db.NavigationNodes.Where(n => n.SiteId == site.Id && n.Area == NavigationArea.Site && n.TargetKind == NavigationTargetKind.List && n.TargetId == list.Id)
            .ToListAsync(ct);
        if (!show)
        {
            db.NavigationNodes.RemoveRange(existing);
            await db.SaveChangesAsync(ct);
            return;
        }
        // The list's own setting follows (its settings page reads it; saving that page with it unset took the list off the navigation).
        // Taking a list off leaves the setting alone: a deleted list keeps it, to come back to the navigation when restored.
        var settings = ListSettings.Parse(list.Settings);
        if (!settings.ShowInNavigation)
        {
            list.Settings = (settings with { ShowInNavigation = true }).ToJson();
            await db.SaveChangesAsync(ct);
        }
        if (existing.Count > 0) return;
        var last = await db.NavigationNodes.Where(n => n.SiteId == site.Id && n.Area == NavigationArea.Site && n.ParentId == null).MaxAsync(n => (int?)n.SortOrder, ct) ?? 0;
        db.NavigationNodes.Add(new NavigationNode
        {
            Area = NavigationArea.Site, SiteId = site.Id, Title = list.Title, TargetKind = NavigationTargetKind.List, TargetId = list.Id, SortOrder = last + 1, TenantId = site.TenantId,
        });
        await db.SaveChangesAsync(ct);
    }

    public Guid UserId => me.RequireUserId();
}
