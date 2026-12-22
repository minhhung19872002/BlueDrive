using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sites;

// Spec 7.3: organisation asset libraries — libraries of chosen sites whose approved images, document templates and fonts are offered in every
// site's pickers. Who may read them is still decided by the library's permissions (trimmed in SQL like every file list).

public sealed record OrgAssetLibraryDto(Guid Id, Guid SiteId, string SiteTitle, string SiteAlias, Guid LibraryId, string LibraryName, OrgAssetKind Kind, string Name);

public sealed record OrgAssetDto(Guid Id, string Name, string Extension, MediaType MediaType, Guid LibraryId, string? ThumbnailUrl, DateTime ModifiedAt);

public sealed record ListOrgAssetLibrariesQuery : IRequest<IReadOnlyList<OrgAssetLibraryDto>>;

public sealed record AddOrgAssetLibraryCommand(Guid SiteId, Guid LibraryId, OrgAssetKind Kind, string Name) : IRequest<Guid>;

public sealed record RemoveOrgAssetLibraryCommand(Guid Id) : IRequest<Unit>;

public sealed record ListOrgAssetsQuery(OrgAssetKind Kind, string? Q = null, int Take = 100) : IRequest<IReadOnlyList<OrgAssetDto>>;

public sealed class OrgAssetHandlers(IAppDbContext db, ICurrentUser me, SiteAccess sites, AccessFilter filter, IContentTicketService tickets, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<ListOrgAssetLibrariesQuery, IReadOnlyList<OrgAssetLibraryDto>>, IRequestHandler<AddOrgAssetLibraryCommand, Guid>,
      IRequestHandler<RemoveOrgAssetLibraryCommand, Unit>, IRequestHandler<ListOrgAssetsQuery, IReadOnlyList<OrgAssetDto>>
{
    public async Task<IReadOnlyList<OrgAssetLibraryDto>> Handle(ListOrgAssetLibrariesQuery q, CancellationToken ct)
    {
        me.RequireUserId();
        return await db.OrgAssetLibraries.AsNoTracking().Where(a => a.DeletedAt == null)
            .Join(db.Sites.Where(s => s.DeletedAt == null), a => a.SiteId, s => s.Id, (a, s) => new { a, s })
            .Join(db.Workspaces, x => x.s.SpaceId, w => w.Id, (x, w) => new { x.a, x.s, Title = w.Name })
            .Join(db.Securables, x => x.a.LibraryId, l => l.Id, (x, l) => new OrgAssetLibraryDto(x.a.Id, x.s.Id, x.Title, x.s.UrlAlias, l.Id, l.Name, x.a.Kind, x.a.Name))
            .OrderBy(x => x.Kind).ThenBy(x => x.Name).ToListAsync(ct);
    }

    public async Task<Guid> Handle(AddOrgAssetLibraryCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        var (site, space) = await sites.LoadAsync(cmd.SiteId, ct);
        // A library is a node of the permission tree (the default library has no settings row until it is customised).
        var library = await db.Securables.AsNoTracking().Where(s => s.Id == cmd.LibraryId && s.SpaceId == site.SpaceId && s.Kind == SecurableKind.Library && !s.IsDeleted)
                          .Select(s => new { s.Id, s.Name }).FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Không tìm thấy thư viện trong site.");
        if (await db.OrgAssetLibraries.AnyAsync(a => a.LibraryId == library.Id && a.DeletedAt == null, ct)) throw new ConflictException("Thư viện đã là thư viện tài sản của tổ chức.");
        if (await db.OrgAssetLibraries.CountAsync(a => a.DeletedAt == null, ct) >= 30) throw new AppException("Tối đa 30 thư viện tài sản của tổ chức.");
        var name = string.IsNullOrWhiteSpace(cmd.Name) ? library.Name : cmd.Name.Trim();
        if (name.Length > 255) throw new AppException("Tên tối đa 255 ký tự.");
        var row = new OrgAssetLibrary { SiteId = site.Id, LibraryId = library.Id, Kind = cmd.Kind, Name = name };
        db.OrgAssetLibraries.Add(row);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, space.Name, site.SpaceId, new { action = "org_asset_library_added", library = library.Id, cmd.Kind }), ct);
        return row.Id;
    }

    public async Task<Unit> Handle(RemoveOrgAssetLibraryCommand cmd, CancellationToken ct)
    {
        await sites.DemandAdminAsync(ct);
        var row = await db.OrgAssetLibraries.FirstOrDefaultAsync(a => a.Id == cmd.Id && a.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy thư viện tài sản.");
        row.DeletedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, row.SiteId, row.Name, null, new { action = "org_asset_library_removed", library = row.LibraryId }), ct);
        return Unit.Value;
    }

    public async Task<IReadOnlyList<OrgAssetDto>> Handle(ListOrgAssetsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var viewer = await filter.ForAsync(uid, ct);
        var libraries = db.OrgAssetLibraries.Where(a => a.DeletedAt == null && a.Kind == q.Kind).Select(a => a.LibraryId);
        var inLibraries = db.Securables.Where(s => s.LibraryId != null && libraries.Contains(s.LibraryId!.Value) && !s.IsDeleted).Select(s => new { s.Id, s.LibraryId });
        var files = filter.Files(db.Files.AsNoTracking().Where(f => !f.IsDeleted && inLibraries.Select(s => s.Id).Contains(f.Id)), viewer);
        if (q.Kind == OrgAssetKind.Images) files = files.Where(f => f.MediaType == MediaType.Image);
        if (q.Kind == OrgAssetKind.Fonts) files = files.Where(f => SiteFonts.Extensions.Contains(f.Extension));
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var term = TextUtil.Unaccent(q.Q.Trim()).ToLowerInvariant();
            files = files.Where(f => DbFn.Unaccent(f.Name.ToLower()).Contains(term));
        }
        var rows = await files.OrderBy(f => f.Name).ThenBy(f => f.Id).Take(Math.Clamp(q.Take, 1, 500))
            .Select(f => new { f.Id, f.Name, f.Extension, f.MediaType, f.ThumbnailKey, Modified = f.UpdatedAt ?? f.CreatedAt, Library = inLibraries.Where(s => s.Id == f.Id).Select(s => s.LibraryId).FirstOrDefault() })
            .ToListAsync(ct);
        return rows.Select(r => new OrgAssetDto(r.Id, r.Name, r.Extension, r.MediaType, r.Library ?? Guid.Empty, r.ThumbnailKey is null ? null : ThumbnailUrls.For(tickets, uid, r.Id), r.Modified)).ToList();
    }
}
