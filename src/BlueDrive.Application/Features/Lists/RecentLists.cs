using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// The Lists home of SharePoint (SP-230, "My lists"): the lists a person opened lately, from every site, newest first.

public sealed record RecentListDto(Guid Id, string Title, string? Description, ListTemplate Template, int ItemCount, DateTime? UpdatedAt, Guid SiteId, string SiteTitle,
    string SiteAlias, DateTime VisitedAt);

/// <summary>The list screen was opened (not every read of a list counts: web parts and settings read it too).</summary>
public sealed record VisitListCommand(Guid Id) : IRequest<Unit>;

public sealed record ListRecentListsQuery(int Take = 30) : IRequest<IReadOnlyList<RecentListDto>>;

public sealed class RecentListHandlers(IAppDbContext db, ListAccess access, TimeProvider clock)
    : IRequestHandler<VisitListCommand, Unit>, IRequestHandler<ListRecentListsQuery, IReadOnlyList<RecentListDto>>
{
    /// <summary>How many visits are kept per person (older ones go).</summary>
    private const int Kept = 100;

    public async Task<Unit> Handle(VisitListCommand cmd, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(cmd.Id, ct);
        await access.RightsAsync(list, ct);
        var uid = access.UserId;
        var now = clock.GetUtcNow().UtcDateTime;
        var visit = await db.ListVisits.FirstOrDefaultAsync(v => v.UserId == uid && v.ListId == list.Id, ct);
        if (visit is null)
        {
            db.ListVisits.Add(new ListVisit { UserId = uid, ListId = list.Id, VisitedAt = now });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Two tabs opened the list at once: the other request recorded the visit.
                return Unit.Value;
            }
            var old = await db.ListVisits.Where(v => v.UserId == uid).OrderByDescending(v => v.VisitedAt).Skip(Kept).Select(v => v.ListId).ToListAsync(ct);
            if (old.Count > 0) await db.ListVisits.Where(v => v.UserId == uid && old.Contains(v.ListId)).ExecuteDeleteAsync(ct);
        }
        else if (now - visit.VisitedAt > TimeSpan.FromMinutes(1))
        {
            visit.VisitedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return Unit.Value;
    }

    public async Task<IReadOnlyList<RecentListDto>> Handle(ListRecentListsQuery q, CancellationToken ct)
    {
        var uid = access.UserId;
        var take = Math.Clamp(q.Take, 1, 100);
        var rows = await (from v in db.ListVisits.AsNoTracking()
                          join l in db.Lists.AsNoTracking() on v.ListId equals l.Id
                          join s in db.Sites.AsNoTracking() on l.SiteId equals s.Id
                          join w in db.Workspaces.AsNoTracking() on s.SpaceId equals w.Id
                          where v.UserId == uid && l.DeletedAt == null && s.DeletedAt == null && s.LockState != SiteLockState.NoAccess
                          orderby v.VisitedAt descending
                          select new { List = l, Title = w.Name, s.UrlAlias, v.VisitedAt })
            .Take(Kept).ToListAsync(ct);
        var result = new List<RecentListDto>();
        foreach (var r in rows)
        {
            // Rights may have changed since the visit: what the person no longer sees is left out.
            (AccessRight rights, bool _) = await access.RightsOrNoneAsync(r.List, ct);
            if (!rights.Has(AccessRight.ViewItems)) continue;
            result.Add(new RecentListDto(r.List.Id, r.List.Title, r.List.Description, r.List.Template, r.List.ItemCount, r.List.UpdatedAt ?? r.List.CreatedAt,
                r.List.SiteId, r.Title, r.UrlAlias, r.VisitedAt));
            if (result.Count == take) break;
        }
        return result;
    }
}
