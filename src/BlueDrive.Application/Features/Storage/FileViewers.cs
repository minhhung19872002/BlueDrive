using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

/// <summary>Someone who opened the file: the last time (their "Gần đây" entry — removing it there removes them here too).</summary>
public sealed record FileViewerDto(Guid UserId, string Name, DateTime LastOpenedAt);

/// <summary><paramref name="Shown"/> false: the organisation hides viewer names (the list is then empty).</summary>
public sealed record FileViewersDto(bool Shown, int Total, IReadOnlyList<FileViewerDto> Viewers);

public sealed record GetFileViewersQuery(Guid FileId) : IRequest<FileViewersDto>;

/// <summary>
/// OneDrive's "file viewers": people who may edit the file see who opened it and when. Off with <c>share.show_file_viewers</c>; a file in a
/// site's library also follows BlueSite's <c>bluesite.track_viewers</c> (a site that keeps no viewer names shows none here either).
/// </summary>
public sealed class FileViewersHandler(IAppDbContext db, ICurrentUser me, IItemPermissionService engine, ISettingsService settings)
    : IRequestHandler<GetFileViewersQuery, FileViewersDto>
{
    public const int MaxListed = 100;

    public async Task<FileViewersDto> Handle(GetFileViewersQuery q, CancellationToken ct)
    {
        await engine.DemandAsync(me.RequireUserId(), q.FileId, AccessRight.EditItems, ct);
        var shown = await settings.GetAsync(SettingKeys.ShareShowFileViewers, true, ct);
        if (shown)
        {
            var workspace = await db.Files.AsNoTracking().Where(f => f.Id == q.FileId).Select(f => f.WorkspaceId).FirstAsync(ct);
            if (await db.Sites.AsNoTracking().AnyAsync(s => s.SpaceId == workspace && s.DeletedAt == null, ct))
                shown = await settings.GetAsync(SettingKeys.SitesTrackViewers, true, ct);
        }
        if (!shown) return new FileViewersDto(false, 0, []);
        var opened = db.RecentItems.AsNoTracking().Where(r => r.ItemId == q.FileId)
            .Join(db.Users.AsNoTracking(), r => r.UserId, u => u.Id, (r, u) => new { r.UserId, u.FullName, r.AccessedAt });
        var total = await opened.CountAsync(ct);
        var list = await opened.OrderByDescending(x => x.AccessedAt).Take(MaxListed)
            .Select(x => new FileViewerDto(x.UserId, x.FullName, x.AccessedAt)).ToListAsync(ct);
        return new FileViewersDto(true, total, list);
    }
}
