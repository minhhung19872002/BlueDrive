using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Settings;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

// S-102 … S-116: reading a site, its look, navigation, contents, follows; owners' and administrators' operations.

/// <summary>Site visits are kept in <c>recent_items</c> (action "site_visit") for "Site hay vào" (S-116).</summary>
public static class SiteVisits
{
    public const string Action = "site_visit";

    /// <summary>Restricted discovery (SP-310): sites left out of this person's organisation-wide search — not visited by them in the last 30 days.</summary>
    public static async Task<List<(Guid SiteId, Guid SpaceId)>> UndiscoverableAsync(IAppDbContext db, Guid userId, DateTime now, CancellationToken ct)
    {
        var since = now.AddDays(-30);
        return (await db.Sites.AsNoTracking().Where(s => s.RestrictDiscovery && s.DeletedAt == null
                                                         && !db.RecentItems.Any(r => r.UserId == userId && r.ItemId == s.Id && r.Action == Action && r.AccessedAt > since))
            .Select(s => new { s.Id, s.SpaceId }).ToListAsync(ct)).Select(s => (s.Id, s.SpaceId)).ToList();
    }
}

public sealed record SiteLookupDto(SiteDto? Site, string? RedirectTo);

public sealed record GetSiteQuery(Guid Id) : IRequest<SiteDto>;

public sealed record GetSiteByAliasQuery(string Alias) : IRequest<SiteLookupDto>;

/// <param name="Kind">all (every site I can open), followed, frequent (visited lately), member (I am in its groups), suggested (SP-006: sites I can open but
/// never visited nor follow, the ones others visit and follow most first).</param>
public sealed record ListMySitesQuery(string Kind = "all", string? Query = null, int Take = 100, Guid? HubId = null, SiteType? Type = null) : IRequest<IReadOnlyList<SiteCardDto>>;

public sealed record UpdateSiteInfoCommand(Guid Id, string Title, string? Description, SitePrivacy Privacy, Guid? ClassificationLabelId) : IRequest<Unit>;

public sealed record UpdateSiteLookCommand(Guid Id, Guid ThemeId, Guid? LogoFileId, SiteHeader Header, SiteFooter Footer, SiteFonts? Fonts = null) : IRequest<Unit>;

public sealed record UpdateSiteRegionalCommand(Guid Id, SiteRegional Regional, SiteLanguages Languages) : IRequest<Unit>;

/// <summary>Where the site's links come from (SP-284): a term set of the organisation or of the site, or null for the links edited in the site.</summary>
public sealed record SetSiteNavigationSourceCommand(Guid Id, Guid? TermSetId) : IRequest<Unit>;

public sealed record SaveSiteNavigationCommand(Guid Id, NavigationArea Area, IReadOnlyList<NavigationNodeInput> Nodes) : IRequest<int>;

/// <summary>The editor's view: every link with its audiences (only for who designs the site).</summary>
public sealed record GetSiteNavigationQuery(Guid Id, NavigationArea Area) : IRequest<IReadOnlyList<NavigationNodeDto>>;

public sealed record FollowSiteCommand(Guid Id, bool Follow) : IRequest<Unit>;

public sealed record ApplySiteTemplateCommand(Guid Id, Guid TemplateId) : IRequest<TemplateRunDto>;

public sealed record TemplateRunDto(Guid Id, Guid TemplateId, string TemplateName, int Version, TemplateApplicationStatus Status, JsonElement Log, DateTime CreatedAt);

public sealed record ListTemplateRunsQuery(Guid Id) : IRequest<IReadOnlyList<TemplateRunDto>>;

public sealed record ChangeSiteAddressCommand(Guid Id, string Alias) : IRequest<string>;

public sealed record SetSiteLockCommand(Guid Id, SiteLockState State) : IRequest<Unit>;

public sealed record DeleteSiteCommand(Guid Id) : IRequest<Unit>;

public sealed record RestoreSiteCommand(Guid Id) : IRequest<Unit>;

/// <summary>SharePoint's "Permanently delete" of a deleted site: gone now instead of after 93 days in the trash; its address is free again.</summary>
public sealed record PurgeSiteCommand(Guid Id) : IRequest<Unit>;

public sealed record SiteLibraryDto(Guid Id, string Name, bool IsDefault, Guid? FolderId, int ItemCount, long SizeBytes, DateTime? ModifiedAt);

public sealed record SiteContentsDto(IReadOnlyList<SiteLibraryDto> Libraries, int PageCount, long UsedBytes, long QuotaBytes, Guid PagesLibraryId, Guid? AssetsLibraryId);

public sealed record GetSiteContentsQuery(Guid Id) : IRequest<SiteContentsDto>;

public sealed class SiteHandlers(IAppDbContext db, SiteAccess access, AccessFilter filter, AclEditor acl, SiteProvisioner provisioner, SiteTemplateRunner runner,
    Retention.RetentionService retention, IAuditLogger audit, ISender sender, TimeProvider clock, IItemPermissionService engine, IContentTicketService tickets,
    ISettingsService settings)
    : IRequestHandler<GetSiteQuery, SiteDto>, IRequestHandler<GetSiteByAliasQuery, SiteLookupDto>, IRequestHandler<ListMySitesQuery, IReadOnlyList<SiteCardDto>>,
      IRequestHandler<UpdateSiteInfoCommand, Unit>, IRequestHandler<UpdateSiteLookCommand, Unit>, IRequestHandler<UpdateSiteRegionalCommand, Unit>,
      IRequestHandler<SaveSiteNavigationCommand, int>, IRequestHandler<SetSiteNavigationSourceCommand, Unit>, IRequestHandler<GetSiteNavigationQuery, IReadOnlyList<NavigationNodeDto>>, IRequestHandler<FollowSiteCommand, Unit>,
      IRequestHandler<ApplySiteTemplateCommand, TemplateRunDto>, IRequestHandler<ListTemplateRunsQuery, IReadOnlyList<TemplateRunDto>>,
      IRequestHandler<ChangeSiteAddressCommand, string>, IRequestHandler<SetSiteLockCommand, Unit>, IRequestHandler<DeleteSiteCommand, Unit>,
      IRequestHandler<RestoreSiteCommand, Unit>, IRequestHandler<GetSiteContentsQuery, SiteContentsDto>
{
    // ------------------------------------------------------------------------------------------------ reading

    public async Task<SiteDto> Handle(GetSiteQuery q, CancellationToken ct)
    {
        var (site, ws) = await access.LoadAsync(q.Id, ct);
        await access.DemandReadAsync(site, ct);
        return await DtoAsync(site, ws, ct);
    }

    public async Task<SiteLookupDto> Handle(GetSiteByAliasQuery q, CancellationToken ct)
    {
        var alias = SiteAliases.Normalize(q.Alias);
        var site = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.UrlAlias == alias, ct);
        if (site is null)
        {
            // An earlier address redirects to the current one (S-112) — only for who may see the site.
            var moved = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.PreviousAliases.Contains(alias), ct) ?? throw new NotFoundException("Không tìm thấy site.");
            await access.DemandReadAsync(moved, ct);
            return new SiteLookupDto(null, moved.UrlAlias);
        }
        var (s, ws) = await access.LoadAsync(site.Id, ct);
        // "No access" (S-113, SharePoint answers 403): the address is known, the content is not shown to anyone.
        if (s.LockState == SiteLockState.NoAccess)
        {
            // The organisation may send such visits to an address of its own (SharePoint's NoAccessRedirectUrl).
            var to = await settings.GetAsync(SettingKeys.SitesNoAccessRedirectUrl, "", ct);
            throw new AppException("Site đang bị khoá: không ai truy cập được.", 403)
            {
                Code = ErrorCodes.SiteLocked, Extensions = string.IsNullOrEmpty(to) ? null : new Dictionary<string, object?> { ["redirectUrl"] = to },
            };
        }
        if (s.PersonalOwnerId is null || s.PersonalOwnerId == access.UserId) await access.DemandReadAsync(s, ct);
        else await DemandSharedListAsync(s, ct);
        await RecentTracker.TouchAsync(db, access.UserId, s.Id, SiteVisits.Action, clock.GetUtcNow().UtcDateTime, ct);
        return new SiteLookupDto(await DtoAsync(s, ws, ct), null);
    }

    /// <summary>Someone else's personal lists (SP-231): the frame of the screen opens for who may read one of the lists, the place itself is never shared.</summary>
    private async Task DemandSharedListAsync(Site site, CancellationToken ct)
    {
        foreach (var list in await db.Lists.AsNoTracking().Where(l => l.SiteId == site.Id && l.DeletedAt == null).Select(l => l.Id).ToListAsync(ct))
            if (await engine.HasAsync(access.UserId, list, AccessRight.ViewItems, ct)) return;
        throw new NotFoundException("Không tìm thấy site.");
    }

    private async Task<SiteDto> DtoAsync(Site site, Workspace ws, CancellationToken ct)
    {
        var uid = access.UserId;
        var rights = await access.SiteRightsAsync(site, ct);
        var viewer = await filter.ForAsync(uid, ct);
        var hub = await HubHandlers.HubOfAsync(db, site, viewer.Principals, ct);
        // Sites of a hub take the hub's theme and fonts (spec 6.7.1, like SharePoint).
        var hubLook = hub is not null && hub.Id != site.Id ? await db.Sites.AsNoTracking().Where(s => s.Id == hub.Id).Select(s => new { s.ThemeId, s.Fonts }).FirstOrDefaultAsync(ct) : null;
        var theme = await ThemeAsync(hubLook?.ThemeId ?? site.ThemeId, ct);
        var fonts = SiteJson.Read<SiteFonts>(hubLook?.Fonts ?? site.Fonts);
        var following = await db.SiteFollows.AnyAsync(f => f.UserId == uid && f.TargetKind == FollowTargetKind.Site && f.TargetId == site.Id && f.DeletedAt == null, ct);
        var header = SiteJson.Read<SiteHeader>(site.Header);
        var footer = SiteJson.Read<SiteFooter>(site.Footer);
        var template = site.TemplateId is { } tid ? await db.SiteTemplates.AsNoTracking().Where(t => t.Id == tid).Select(t => t.Code).FirstOrDefaultAsync(ct) : null;
        return new SiteDto(site.Id, site.SpaceId, site.UrlAlias, ws.Name, ws.Description, site.Type, site.Privacy, ws.Status, site.LockState, site.IsHub, site.HubId,
            site.IsHomeSite, site.IsOrgNewsSite, site.HomePageId, site.LogoFileId, theme,
            JsonSerializer.SerializeToElement(header, SiteJson.Options),
            JsonSerializer.SerializeToElement(footer, SiteJson.Options),
            JsonSerializer.SerializeToElement(SiteJson.Read<SiteRegional>(site.Regional), SiteJson.Options),
            JsonSerializer.SerializeToElement(SiteJson.Read<SiteLanguages>(site.Languages), SiteJson.Options),
            site.ClassificationLabelId, template, ws.UsedBytes, ws.QuotaBytes, site.CreatedAt, rights, following,
            site.NavigationTermSetId is { } termSet ? await SiteNavigation.FromTermsAsync(db, termSet, ct) : await SiteNavigation.ReadAsync(db, site.Id, NavigationArea.Site, viewer.Principals, ct),
            site.Type == SiteType.Communication ? await SiteNavigation.ReadAsync(db, site.Id, NavigationArea.Footer, viewer.Principals, ct) : [],
            site.PagesLibraryId, site.AssetsLibraryId, await ImageUrlAsync(site.LogoFileId, ct), await ImageUrlAsync(header.Background.ImageFileId, ct),
            await ImageUrlAsync(footer.LogoFileId, ct), hub,
            new SiteFontsDto(fonts.Package, fonts.HeadingFileId, fonts.BodyFileId, await FontUrlAsync(fonts.HeadingFileId, ct), await FontUrlAsync(fonts.BodyFileId, ct)),
            site.NavigationTermSetId, site.PersonalOwnerId is not null);
    }

    /// <summary>A short-lived address of a site image, for who may open it.</summary>
    private async Task<string?> ImageUrlAsync(Guid? fileId, CancellationToken ct) =>
        fileId is { } id && await engine.HasAsync(access.UserId, id, AccessRight.OpenItems, ct) ? ThumbnailUrls.For(tickets, access.UserId, id, large: true) : null;

    /// <summary>A short-lived address of a font file, for who may open it.</summary>
    private async Task<string?> FontUrlAsync(Guid? fileId, CancellationToken ct)
    {
        if (fileId is not { } id) return null;
        var rights = await engine.GetEffectiveAsync(access.UserId, id, ct);
        if (!rights.Has(AccessRight.OpenItems)) return null;
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && !f.IsDeleted && SiteFonts.Extensions.Contains(f.Extension), ct);
        var version = file is null ? null : Libraries.Libraries.VersionFor(file, rights);
        return version is { } v
            ? $"/api/v1/content/{Uri.EscapeDataString(tickets.Issue(new ContentTicket(access.UserId, "file", id, v, true, null, null), TimeSpan.FromHours(6)))}"
            : null;
    }

    /// <summary>A font comes from the organisation's font libraries, never from any file.</summary>
    private async Task EnsureOrgFontAsync(Guid fileId, CancellationToken ct)
    {
        var libraries = db.OrgAssetLibraries.Where(a => a.DeletedAt == null && a.Kind == OrgAssetKind.Fonts).Select(a => a.LibraryId);
        if (!await db.Files.AnyAsync(f => f.Id == fileId && !f.IsDeleted && SiteFonts.Extensions.Contains(f.Extension)
                && db.Securables.Any(s => s.Id == f.Id && !s.IsDeleted && s.LibraryId != null && libraries.Contains(s.LibraryId.Value)), ct)
            || !await engine.HasAsync(access.UserId, fileId, AccessRight.OpenItems, ct))
            throw new AppException("Phông chữ phải là một tệp phông trong thư viện phông của tổ chức.");
    }

    private async Task<ThemeDto> ThemeAsync(Guid? id, CancellationToken ct)
    {
        var row = id is { } tid ? await db.SiteThemes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tid && t.DeletedAt == null, ct) : null;
        if (row is null)
        {
            var d = BuiltInThemes.All[0];
            return new ThemeDto(d.Id, d.Name, d.Palette.ToJson(), d.IsDark, false, true);
        }
        return SiteThemeHandlers.ToDto(row);
    }

    public async Task<IReadOnlyList<SiteCardDto>> Handle(ListMySitesQuery q, CancellationToken ct)
    {
        var uid = access.UserId;
        var viewer = await filter.ForAsync(uid, ct);
        var roots = filter.Roots(viewer);
        var sites = db.Sites.AsNoTracking().Where(s => s.DeletedAt == null && s.PersonalOwnerId == null && s.LockState != SiteLockState.NoAccess && roots.Contains(s.SpaceId));
        if (q.Kind == "followed")
        {
            var followed = db.SiteFollows.Where(f => f.UserId == uid && f.TargetKind == FollowTargetKind.Site && f.DeletedAt == null).Select(f => f.TargetId);
            sites = sites.Where(s => followed.Contains(s.Id));
        }
        else if (q.Kind == "frequent")
        {
            var visited = db.RecentItems.Where(r => r.UserId == uid && r.Action == SiteVisits.Action).Select(r => r.ItemId);
            sites = sites.Where(s => visited.Contains(s.Id));
        }
        else if (q.Kind == "suggested")
        {
            var mine = db.RecentItems.Where(r => r.UserId == uid && r.Action == SiteVisits.Action).Select(r => r.ItemId);
            var followed = db.SiteFollows.Where(f => f.UserId == uid && f.TargetKind == FollowTargetKind.Site && f.DeletedAt == null).Select(f => f.TargetId);
            sites = sites.Where(s => !mine.Contains(s.Id) && !followed.Contains(s.Id) && !s.RestrictDiscovery);
        }
        else if (q.Kind == "member")
        {
            var groups = db.SpaceGroups.Where(g => viewer.Principals.Contains(g.Id)).Select(g => g.RootId);
            sites = sites.Where(s => groups.Contains(s.SpaceId));
        }
        // Site directory filters (spec 6.7.5): a hub (its sites and the hub) and the site type.
        if (q.HubId is { } hubFilter) sites = sites.Where(s => s.HubId == hubFilter || s.Id == hubFilter);
        if (q.Type is { } typeFilter) sites = sites.Where(s => s.Type == typeFilter);
        var suggested = q.Kind == "suggested";
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-30);
        var rows = await sites.Join(db.Workspaces, s => s.SpaceId, w => w.Id, (s, w) => new { s, w.Name, w.Description, w.Status })
            .Where(x => x.Status != SpaceStatus.Deleted)
            .Where(x => q.Query == null || DbFn.Unaccent(x.Name.ToLower()).Contains(DbFn.Unaccent(q.Query.ToLower())) || x.s.UrlAlias.Contains(q.Query.ToLower()))
            .Select(x => new
            {
                x.s.Id, x.s.UrlAlias, x.Name, x.Description, x.s.Type, x.s.LogoFileId, x.s.ThemeId, x.s.IsHub, x.s.HubId, x.s.CreatedAt,
                Visited = db.RecentItems.Where(r => r.UserId == uid && r.ItemId == x.s.Id && r.Action == SiteVisits.Action).Select(r => (DateTime?)r.AccessedAt).FirstOrDefault(),
                Following = db.SiteFollows.Any(f => f.UserId == uid && f.TargetKind == FollowTargetKind.Site && f.TargetId == x.s.Id && f.DeletedAt == null),
                // How much others use it: people who visited it in the last 30 days and people who follow it.
                Popularity = suggested
                    ? db.RecentItems.Count(r => r.ItemId == x.s.Id && r.Action == SiteVisits.Action && r.AccessedAt > since)
                      + db.SiteFollows.Count(f => f.TargetKind == FollowTargetKind.Site && f.TargetId == x.s.Id && f.DeletedAt == null)
                    : 0,
            })
            .ToListAsync(ct);
        var themes = await db.SiteThemes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Palette, ct);
        var ordered = q.Kind == "frequent" ? rows.OrderByDescending(r => r.Visited)
            : suggested ? rows.OrderByDescending(r => r.Popularity).ThenByDescending(r => r.CreatedAt)
            : rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
        var cards = new List<SiteCardDto>();
        foreach (var r in ordered.Take(Math.Clamp(q.Take, 1, 500)))
            cards.Add(new SiteCardDto(r.Id, r.UrlAlias, r.Name, r.Description, r.Type, r.LogoFileId,
                JsonDocument.Parse(r.ThemeId is { } t && themes.TryGetValue(t, out var p) ? p : SiteJson.Write(BuiltInThemes.All[0].Palette)).RootElement.Clone(),
                r.IsHub, r.HubId, r.CreatedAt, r.Visited, r.Following, await ImageUrlAsync(r.LogoFileId, ct)));
        return cards;
    }

    public async Task<IReadOnlyList<NavigationNodeDto>> Handle(GetSiteNavigationQuery q, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(q.Id, ct);
        await access.DemandWriteAsync(site, AccessRight.ManageSiteDesign, "Bạn không có quyền sửa điều hướng của site.", ct);
        return await SiteNavigation.ReadAsync(db, site.Id, q.Area, null, ct);
    }

    public async Task<SiteContentsDto> Handle(GetSiteContentsQuery q, CancellationToken ct)
    {
        var (site, ws) = await access.LoadAsync(q.Id, ct);
        await access.DemandReadAsync(site, ct);
        var libraries = await sender.Send(new ListLibrariesQuery(site.SpaceId), ct);
        var viewer = await filter.ForAsync(access.UserId, ct);
        var visible = filter.Files(db.Files.AsNoTracking().Where(f => f.WorkspaceId == site.SpaceId && !f.IsDeleted), viewer);
        var stats = await visible.Select(f => new { Top = f.FolderId == null ? null : db.Folders.Where(x => x.Id == f.FolderId).Select(x => x.Path).FirstOrDefault(), f.SizeBytes, f.UpdatedAt, f.CreatedAt })
            .ToListAsync(ct);
        Guid? TopOf(string? path) => path is null ? null : Security.LegacyResourceAuthorizationService.PathIds(path).FirstOrDefault();
        var byLibrary = stats.GroupBy(x => TopOf(x.Top) is { } t && libraries.Any(l => l.FolderId == t) ? t : (Guid?)null)
            .ToDictionary(g => g.Key ?? Guid.Empty, g => (Count: g.Count(), Size: g.Sum(x => x.SizeBytes), Modified: g.Max(x => (DateTime?)(x.UpdatedAt ?? x.CreatedAt))));
        var list = libraries.Select(l =>
        {
            var key = l.FolderId ?? Guid.Empty;
            var s = byLibrary.GetValueOrDefault(key);
            return new SiteLibraryDto(l.Id, l.Name, l.IsDefault, l.FolderId, s.Count, s.Size, s.Modified);
        }).ToList();
        var pageCount = await sender.Send(new Pages.ListPagesQuery(site.Id), ct);
        return new SiteContentsDto(list, pageCount.Count, ws.UsedBytes, ws.QuotaBytes, site.PagesLibraryId, site.AssetsLibraryId);
    }

    // ------------------------------------------------------------------------------------------------ owners

    public async Task<Unit> Handle(UpdateSiteInfoCommand cmd, CancellationToken ct)
    {
        var (site, ws) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandWriteAsync(site, AccessRight.ManageSpace, "Chỉ chủ sở hữu site đổi được thông tin site.", ct);
        var title = cmd.Title.Trim();
        if (title.Length is 0 or > 255) throw new AppException("Tên site từ 1 đến 255 ký tự.");
        if (cmd.Description is { Length: > 2000 }) throw new AppException("Mô tả tối đa 2000 ký tự.");
        if (cmd.ClassificationLabelId is { } label && !await db.SensitivityLabels.AnyAsync(l => l.Id == label, ct)) throw new AppException("Nhãn phân loại không tồn tại.");
        var before = new { ws.Name, ws.Description, site.Privacy, site.ClassificationLabelId };
        ws.Name = title;
        ws.Description = cmd.Description?.Trim();
        site.ClassificationLabelId = cmd.ClassificationLabelId;
        ws.DefaultLabelId = cmd.ClassificationLabelId;
        var privacyChanged = site.Privacy != cmd.Privacy;
        site.Privacy = cmd.Privacy;
        await db.SaveChangesAsync(ct);
        if (privacyChanged) await SitePrivacyRules.ApplyAsync(db, acl, site, access.UserId, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceType.Site, site.Id, title, site.SpaceId, new { before, after = new { title, cmd.Description, cmd.Privacy, cmd.ClassificationLabelId } }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(UpdateSiteLookCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandWriteAsync(site, AccessRight.ManageSiteDesign, "Bạn không có quyền đổi giao diện của site.", ct);
        cmd.Header.Validate();
        cmd.Footer.Validate();
        if (!await db.SiteThemes.AnyAsync(t => t.Id == cmd.ThemeId && t.DeletedAt == null && !t.Hidden && (t.TenantId == null || t.TenantId == site.TenantId), ct))
            throw new AppException("Chủ đề không tồn tại hoặc đã bị ẩn.");
        foreach (var image in new[] { cmd.LogoFileId, cmd.Header.Background.ImageFileId, cmd.Footer.LogoFileId })
            if (image is { } fid) await EnsureSiteImageAsync(site, fid, ct);
        if (cmd.Fonts is { } fonts)
        {
            fonts.Validate();
            // A font chosen before stays valid when its library stops being offered.
            var before = SiteJson.Read<SiteFonts>(site.Fonts);
            foreach (var font in new[] { fonts.HeadingFileId, fonts.BodyFileId }.Distinct())
                if (font is { } f && f != before.HeadingFileId && f != before.BodyFileId) await EnsureOrgFontAsync(f, ct);
            site.Fonts = SiteJson.Write(fonts);
        }
        site.ThemeId = cmd.ThemeId;
        site.LogoFileId = cmd.LogoFileId;
        site.Header = SiteJson.Write(cmd.Header);
        site.Footer = SiteJson.Write(site.Type == SiteType.Communication ? cmd.Footer : new SiteFooter());
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { look = cmd }), ct);
        return Unit.Value;
    }

    /// <summary>Logos and header images are images of the site itself, which its readers can open.</summary>
    private async Task EnsureSiteImageAsync(Site site, Guid fileId, CancellationToken ct)
    {
        if (!await db.Files.AnyAsync(f => f.Id == fileId && f.WorkspaceId == site.SpaceId && !f.IsDeleted && f.MediaType == MediaType.Image, ct))
            throw new AppException("Ảnh phải là một tệp ảnh trong site (thư viện Tài sản site).");
    }

    public async Task<Unit> Handle(UpdateSiteRegionalCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandWriteAsync(site, AccessRight.ManageSpace, "Chỉ chủ sở hữu site đổi được cài đặt vùng và ngôn ngữ.", ct);
        cmd.Regional.Validate();
        cmd.Languages.Validate();
        site.Regional = SiteJson.Write(cmd.Regional);
        site.Languages = SiteJson.Write(cmd.Languages);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { cmd.Regional, cmd.Languages }), ct);
        return Unit.Value;
    }

    public async Task<int> Handle(SaveSiteNavigationCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandWriteAsync(site, AccessRight.ManageSiteDesign, "Bạn không có quyền sửa điều hướng của site.", ct);
        if (cmd.Area == NavigationArea.Hub && !site.IsHub) throw new AppException("Chỉ hub có điều hướng hub.");
        if (cmd.Area is not (NavigationArea.Site or NavigationArea.Footer or NavigationArea.Hub)) throw new AppException("Chỉ sửa được điều hướng, chân trang và điều hướng hub của site ở đây.");
        if (cmd.Area == NavigationArea.Footer && site.Type != SiteType.Communication) throw new AppException("Chỉ site truyền thông có chân trang.");
        var count = await SiteNavigation.SaveAsync(db, site, cmd.Area, cmd.Nodes, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { navigation = cmd.Area, links = count }), ct);
        return count;
    }

    public async Task<Unit> Handle(SetSiteNavigationSourceCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandWriteAsync(site, AccessRight.ManageSiteDesign, "Bạn không có quyền sửa điều hướng của site.", ct);
        if (cmd.TermSetId is { } setId && !await db.Catalogs.AnyAsync(c => c.Id == setId
                && db.TermGroups.Any(g => g.Id == c.TermGroupId && g.DeletedAt == null && (g.SiteId == null || g.SiteId == site.Id)), ct))
            throw new NotFoundException("Không tìm thấy tập thuật ngữ.");
        site.NavigationTermSetId = cmd.TermSetId;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { navigationTermSet = cmd.TermSetId }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(FollowSiteCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandReadAsync(site, ct);
        var uid = access.UserId;
        if (cmd.Follow)
        {
            if (!await db.SiteFollows.AnyAsync(f => f.UserId == uid && f.TargetKind == FollowTargetKind.Site && f.TargetId == site.Id, ct))
            {
                db.SiteFollows.Add(new SiteFollow { UserId = uid, TargetKind = FollowTargetKind.Site, TargetId = site.Id, TenantId = site.TenantId });
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateException) { /* the same follow at the same time: one row (unique) */ }
            }
            else await db.SiteFollows.Where(f => f.UserId == uid && f.TargetKind == FollowTargetKind.Site && f.TargetId == site.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(f => f.DeletedAt, (DateTime?)null), ct);
        }
        else await db.SiteFollows.Where(f => f.UserId == uid && f.TargetKind == FollowTargetKind.Site && f.TargetId == site.Id).ExecuteDeleteAsync(ct);
        return Unit.Value;
    }

    public async Task<TemplateRunDto> Handle(ApplySiteTemplateCommand cmd, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(cmd.Id, ct);
        await access.DemandWriteAsync(site, AccessRight.ManageSpace, "Chỉ chủ sở hữu site áp được mẫu site.", ct);
        var template = await db.SiteTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == cmd.TemplateId && t.DeletedAt == null && (t.TenantId == null || t.TenantId == site.TenantId), ct)
                       ?? throw new NotFoundException("Không tìm thấy mẫu site.");
        if (template.Type is { } type && type != site.Type) throw new AppException("Mẫu site không dùng được cho loại site này.");
        var run = await runner.ApplyAsync(site, template, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { template = template.Code, run.Status }), ct);
        return Run(run, template.Name);
    }

    private static TemplateRunDto Run(SiteTemplateApplication r, string name) =>
        new(r.Id, r.TemplateId, name, r.Version, r.Status, JsonDocument.Parse(r.Log).RootElement.Clone(), r.CreatedAt);

    public async Task<IReadOnlyList<TemplateRunDto>> Handle(ListTemplateRunsQuery q, CancellationToken ct)
    {
        var (site, _) = await access.LoadAsync(q.Id, ct);
        if (!(await access.RightsAsync(site, ct)).Rights.Has(AccessRight.ManageSpace) && !await access.IsSiteAdminAsync(ct))
            throw new ForbiddenException("Chỉ chủ sở hữu site xem được nhật ký áp mẫu.");
        var rows = await db.SiteTemplateApplications.AsNoTracking().Where(r => r.SiteId == site.Id).OrderByDescending(r => r.CreatedAt)
            .Join(db.SiteTemplates, r => r.TemplateId, t => t.Id, (r, t) => new { r, t.Name }).ToListAsync(ct);
        return rows.Select(x => Run(x.r, x.Name)).ToList();
    }

    // ------------------------------------------------------------------------------------------------ administrators

    public async Task<string> Handle(ChangeSiteAddressCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var (site, _) = await access.LoadAsync(cmd.Id, ct);
        // SharePoint [A]: not for hub sites nor locked sites; a redirect is kept at the old address.
        if (site.IsHub) throw new AppException("Không đổi được địa chỉ của site hub.");
        if (site.LockState != SiteLockState.None) throw new AppException("Không đổi được địa chỉ của site đang bị khoá.");
        var alias = SiteAliases.Normalize(cmd.Alias);
        if (alias == site.UrlAlias) return alias;
        // Moving back to one of its own earlier addresses is allowed.
        if (site.PreviousAliases.Contains(alias)) site.PreviousAliases.Remove(alias);
        else alias = await provisioner.CheckAliasAsync(alias, site.Id, ct);
        var old = site.UrlAlias;
        site.PreviousAliases = [.. site.PreviousAliases, old];
        site.UrlAlias = alias;
        // Links of the site's navigation that pointed at the old address follow it.
        var prefix = $"/sites/{old}";
        foreach (var n in await db.NavigationNodes.Where(n => n.Url != null && n.Url.StartsWith(prefix)).ToListAsync(ct))
            if (n.Url == prefix || n.Url!.StartsWith(prefix + "/", StringComparison.Ordinal) || n.Url.StartsWith(prefix + "?", StringComparison.Ordinal))
                n.Url = $"/sites/{alias}" + n.Url[prefix.Length..];
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw new ConflictException($"Địa chỉ \"{alias}\" đã được dùng."); }
        await audit.LogAsync(new AuditEntry(AuditAction.Rename, ResourceType.Site, site.Id, alias, site.SpaceId, new { from = old, to = alias }), ct);
        return alias;
    }

    public async Task<Unit> Handle(SetSiteLockCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var (site, _) = await access.LoadAsync(cmd.Id, ct);
        if (site.IsHomeSite && cmd.State != SiteLockState.None) throw new AppException("Không khoá được site trang chủ của tổ chức.");
        site.LockState = cmd.State;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId, new { lockState = cmd.State }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(DeleteSiteCommand cmd, CancellationToken ct)
    {
        var (site, ws) = await access.LoadAsync(cmd.Id, ct);
        var admin = await access.IsSiteAdminAsync(ct);
        if (!admin) await access.DemandWriteAsync(site, AccessRight.ManageSpace, "Chỉ chủ sở hữu site xoá được site.", ct);
        if (site.PersonalOwnerId is not null) throw new AppException(Lists.PersonalLists.NotDeletable);
        await GroupSites.DemandNotManagedAsync(db, ws.Id, ct);
        if (site.IsHomeSite) throw new AppException("Không xoá được site trang chủ của tổ chức.");
        if (site.IsHub) throw new AppException("Hãy huỷ đăng ký hub trước khi xoá site hub.");
        if (await retention.WorkspaceBlockAsync(ws.Id, ct) is { } block) throw new ConflictException($"Không xoá được site: đang có {block}.");
        var now = clock.GetUtcNow().UtcDateTime;
        // Into the Space trash: kept 93 days like SharePoint [R], then purged with the Space; its address stays reserved meanwhile.
        ws.Status = SpaceStatus.Deleted;
        ws.StatusChangedAt = now;
        site.DeletedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Delete, ResourceType.Site, site.Id, ws.Name, ws.Id, new { site.UrlAlias, trashDays = 93 }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(RestoreSiteCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var (site, ws) = await access.LoadAsync(cmd.Id, ct, includeDeleted: true);
        if (site.DeletedAt is null && ws.Status != SpaceStatus.Deleted) throw new AppException("Site không ở trong thùng rác.");
        await GroupSites.DemandGroupLivesAsync(db, ws.Id, ct);
        ws.Status = SpaceStatus.Active;
        ws.StatusChangedAt = clock.GetUtcNow().UtcDateTime;
        site.DeletedAt = null;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Restore, ResourceType.Site, site.Id, ws.Name, ws.Id), ct);
        return Unit.Value;
    }
}

public sealed class PurgeSiteHandler(SiteAccess access, Retention.RetentionService retention, Workspaces.SpacePurger purger, IAuditLogger audit)
    : IRequestHandler<PurgeSiteCommand, Unit>
{
    public async Task<Unit> Handle(PurgeSiteCommand cmd, CancellationToken ct)
    {
        await access.DemandAdminAsync(ct);
        var (site, ws) = await access.LoadAsync(cmd.Id, ct, includeDeleted: true);
        if (site.DeletedAt is null || ws.Status != SpaceStatus.Deleted) throw new AppException("Chỉ xoá vĩnh viễn được site đã xoá (đang ở thùng rác).");
        if (await retention.WorkspaceBlockAsync(ws.Id, ct) is { } block) throw new ConflictException($"Không xoá vĩnh viễn được site: đang có {block}.");
        // Logged first: the site row goes with its Space (cascade), the Space's own purge entry follows.
        await audit.LogAsync(new AuditEntry(AuditAction.Purge, ResourceType.Site, site.Id, ws.Name, ws.Id, new { site.UrlAlias, reason = "manual" }), ct);
        await purger.PurgeAsync(ws, "manual_site", ct);
        return Unit.Value;
    }
}
