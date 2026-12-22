using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// The Lists home of SharePoint (SP-230, "My lists"): the lists a person opened lately and the ones they marked as favourites, from every site.

public sealed record RecentListDto(Guid Id, string Title, string? Description, ListTemplate Template, int ItemCount, DateTime? UpdatedAt, Guid SiteId, string SiteTitle,
    string SiteAlias, DateTime? VisitedAt, bool IsFavorite, bool IsPersonal);

/// <summary>The list screen was opened (not every read of a list counts: web parts and settings read it too).</summary>
public sealed record VisitListCommand(Guid Id) : IRequest<Unit>;

/// <summary>Favourites: <paramref name="Favorites"/> true lists the marked lists (newest mark first), false the visited ones (newest visit first).</summary>
public sealed record ListRecentListsQuery(int Take = 30, bool Favorites = false) : IRequest<IReadOnlyList<RecentListDto>>;

public sealed record SetListFavoriteCommand(Guid Id, bool Favorite) : IRequest<Unit>;

public sealed class RecentListHandlers(IAppDbContext db, ListAccess access, TimeProvider clock)
    : IRequestHandler<VisitListCommand, Unit>, IRequestHandler<ListRecentListsQuery, IReadOnlyList<RecentListDto>>, IRequestHandler<SetListFavoriteCommand, Unit>
{
    /// <summary>How many visits (not favourites) are kept per person; older ones go.</summary>
    private const int Kept = 100;

    private async Task<(SiteList List, Guid User, ListVisit? Row)> LoadAsync(Guid listId, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(listId, ct);
        await access.RightsAsync(list, ct);
        var uid = access.UserId;
        return (list, uid, await db.ListVisits.FirstOrDefaultAsync(v => v.UserId == uid && v.ListId == list.Id, ct));
    }

    /// <summary>A new row; false when another request of the same person added it at the same time.</summary>
    private async Task<bool> TryAddAsync(ListVisit row, CancellationToken ct)
    {
        db.ListVisits.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ListVisits.Entry(row).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<Unit> Handle(VisitListCommand cmd, CancellationToken ct)
    {
        var (list, uid, visit) = await LoadAsync(cmd.Id, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        if (visit is null)
        {
            if (!await TryAddAsync(new ListVisit { UserId = uid, ListId = list.Id, VisitedAt = now }, ct)) return Unit.Value;
            var old = await db.ListVisits.Where(v => v.UserId == uid && v.FavoritedAt == null).OrderByDescending(v => v.VisitedAt).Skip(Kept).Select(v => v.ListId).ToListAsync(ct);
            if (old.Count > 0) await db.ListVisits.Where(v => v.UserId == uid && v.FavoritedAt == null && old.Contains(v.ListId)).ExecuteDeleteAsync(ct);
        }
        else if (visit.VisitedAt is not { } last || now - last > TimeSpan.FromMinutes(1))
        {
            visit.VisitedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return Unit.Value;
    }

    public async Task<Unit> Handle(SetListFavoriteCommand cmd, CancellationToken ct)
    {
        var (list, uid, row) = await LoadAsync(cmd.Id, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        if (row is null)
        {
            if (cmd.Favorite) await TryAddAsync(new ListVisit { UserId = uid, ListId = list.Id, FavoritedAt = now }, ct);
            return Unit.Value;
        }
        if (cmd.Favorite) row.FavoritedAt ??= now;
        else if (row.VisitedAt is null) db.ListVisits.Remove(row);
        else row.FavoritedAt = null;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    public async Task<IReadOnlyList<RecentListDto>> Handle(ListRecentListsQuery q, CancellationToken ct)
    {
        var uid = access.UserId;
        var take = Math.Clamp(q.Take, 1, 100);
        var visits = db.ListVisits.AsNoTracking().Where(v => v.UserId == uid);
        visits = q.Favorites ? visits.Where(v => v.FavoritedAt != null).OrderByDescending(v => v.FavoritedAt) : visits.Where(v => v.VisitedAt != null).OrderByDescending(v => v.VisitedAt);
        var rows = await (from v in visits
                          join l in db.Lists.AsNoTracking() on v.ListId equals l.Id
                          join s in db.Sites.AsNoTracking() on l.SiteId equals s.Id
                          join w in db.Workspaces.AsNoTracking() on s.SpaceId equals w.Id
                          where l.DeletedAt == null && s.DeletedAt == null && s.LockState != SiteLockState.NoAccess
                          select new { List = l, Title = w.Name, s.UrlAlias, Personal = s.PersonalOwnerId != null, v.VisitedAt, v.FavoritedAt })
            .Take(Kept + 100).ToListAsync(ct);
        var result = new List<RecentListDto>();
        foreach (var r in rows)
        {
            // Rights may have changed since the visit: what the person no longer sees is left out.
            (AccessRight rights, bool _) = await access.RightsOrNoneAsync(r.List, ct);
            if (!rights.Has(AccessRight.ViewItems)) continue;
            result.Add(new RecentListDto(r.List.Id, r.List.Title, r.List.Description, r.List.Template, r.List.ItemCount, r.List.UpdatedAt ?? r.List.CreatedAt,
                r.List.SiteId, r.Title, r.UrlAlias, r.VisitedAt, r.FavoritedAt != null, r.Personal));
            if (result.Count == take) break;
        }
        return result;
    }
}
