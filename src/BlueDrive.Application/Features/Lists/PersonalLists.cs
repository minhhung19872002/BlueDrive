using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// Personal lists (SP-231): SharePoint keeps them in the person's OneDrive. Here they live in a hidden site of the person, made with their first
// personal list, so permissions, sharing, views, rules, forms and search are those of every list.

public sealed record PersonalSiteDto(Guid Id, string Alias);

/// <summary>The caller's site of personal lists; made on the first call.</summary>
public sealed record EnsurePersonalSiteCommand(string? Language) : IRequest<PersonalSiteDto>;

public sealed record ListPersonalListsQuery : IRequest<IReadOnlyList<RecentListDto>>;

/// <summary>The caller's deleted personal lists, to restore them.</summary>
public sealed record ListDeletedPersonalListsQuery : IRequest<IReadOnlyList<ListSummaryDto>>;

public static class PersonalLists
{
    public const string NotDeletable = "Không xoá được nơi chứa danh sách cá nhân; hãy xoá từng danh sách.";

    /// <summary>The Space got another owner (someone left the organisation): what was a personal site becomes an ordinary one the new owner sees among their sites.</summary>
    public static Task ReleaseAsync(IAppDbContext db, Guid spaceId, CancellationToken ct) =>
        db.Sites.Where(s => s.SpaceId == spaceId && s.PersonalOwnerId != null).ExecuteUpdateAsync(u => u.SetProperty(s => s.PersonalOwnerId, (Guid?)null), ct);
}

public sealed class PersonalListHandlers(IAppDbContext db, ICurrentUser me, SiteProvisioner provisioner, ISettingsService settings, IAuditLogger audit, ISender mediator)
    : IRequestHandler<EnsurePersonalSiteCommand, PersonalSiteDto>, IRequestHandler<ListPersonalListsQuery, IReadOnlyList<RecentListDto>>,
      IRequestHandler<ListDeletedPersonalListsQuery, IReadOnlyList<ListSummaryDto>>
{
    private Task<PersonalSiteDto?> FindAsync(Guid uid, CancellationToken ct) =>
        db.Sites.AsNoTracking().Where(s => s.PersonalOwnerId == uid && s.DeletedAt == null).Select(s => new PersonalSiteDto(s.Id, s.UrlAlias)).FirstOrDefaultAsync(ct);

    public async Task<PersonalSiteDto> Handle(EnsurePersonalSiteCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (await FindAsync(uid, ct) is { } existing) return existing;
        var name = await db.Users.Where(u => u.Id == uid).Select(u => u.FullName).FirstAsync(ct);
        var zone = await settings.GetAsync(SettingKeys.SitesDefaultTimeZone, "UTC", ct);
        var language = cmd.Language?.StartsWith("vi", StringComparison.OrdinalIgnoreCase) == true ? "vi" : "en";
        Site site;
        try
        {
            site = await provisioner.CreateAsync(new SiteProvisioner.Input(SiteType.Team, name, $"personal-{Guid.NewGuid():N}", null, SitePrivacy.Private, null, language, zone,
                null, uid, [], [], null, Personal: true), ct);
        }
        catch (DbUpdateException)
        {
            // Two tabs at the same time: the unique index lets one through, both use it.
            return await FindAsync(uid, ct) ?? throw new ConflictException("Chưa tạo được nơi chứa danh sách cá nhân, hãy thử lại.");
        }
        await audit.LogAsync(new AuditEntry(AuditAction.Create, ResourceType.Site, site.Id, name, site.SpaceId, new { personal = true }), ct);
        return new PersonalSiteDto(site.Id, site.UrlAlias);
    }

    public async Task<IReadOnlyList<ListSummaryDto>> Handle(ListDeletedPersonalListsQuery q, CancellationToken ct) =>
        await FindAsync(me.RequireUserId(), ct) is { } place ? await mediator.Send(new ListDeletedListsQuery(place.Id), ct) : [];

    public async Task<IReadOnlyList<RecentListDto>> Handle(ListPersonalListsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        return await (from s in db.Sites.AsNoTracking()
                      join w in db.Workspaces.AsNoTracking() on s.SpaceId equals w.Id
                      join l in db.Lists.AsNoTracking() on s.Id equals l.SiteId
                      where s.PersonalOwnerId == uid && s.DeletedAt == null && l.DeletedAt == null
                      let v = db.ListVisits.FirstOrDefault(v => v.UserId == uid && v.ListId == l.Id)
                      orderby l.UpdatedAt ?? l.CreatedAt descending
                      select new RecentListDto(l.Id, l.Title, l.Description, l.Template, l.ItemCount, l.UpdatedAt ?? l.CreatedAt, s.Id, w.Name, s.UrlAlias,
                          v == null ? null : v.VisitedAt, v != null && v.FavoritedAt != null, true)).ToListAsync(ct);
    }
}
