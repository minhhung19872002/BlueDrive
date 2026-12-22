using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

// OD-010: albums. An album points at photos of its owner's drive. Sharing one gives each person "can view" on each photo through the
// ordinary item permissions (so every rule about sharing holds, and the photos open like any shared file); the album remembers what it gave.

/// <param name="Count">Photos the caller can see in it.</param>
public sealed record PhotoAlbumDto(Guid Id, string Name, int Count, string? CoverUrl, bool IsMine, string OwnerName, int SharedWith, DateTime CreatedAt);

public sealed record PhotoAlbumMemberDto(Guid Id, string Name);

/// <param name="Members">Only for the owner.</param>
public sealed record PhotoAlbumDetailDto(PhotoAlbumDto Album, IReadOnlyList<PhotoAlbumMemberDto> Members, IReadOnlyList<PhotoDto> Photos);

/// <param name="More">Access is still to be given or taken back: ask again.</param>
/// <param name="Refused">Photos that may not be shared (a label, the organisation's policy).</param>
public sealed record PhotoAlbumAccessDto(bool More, int Refused);

public sealed record ListPhotoAlbumsQuery : IRequest<IReadOnlyList<PhotoAlbumDto>>;

public sealed record GetPhotoAlbumQuery(Guid Id) : IRequest<PhotoAlbumDetailDto>;

public sealed record CreatePhotoAlbumCommand(string Name, IReadOnlyList<Guid> FileIds) : IRequest<Guid>;

public sealed record UpdatePhotoAlbumCommand(Guid Id, string? Name, Guid? CoverFileId) : IRequest<Unit>;

public sealed record DeletePhotoAlbumCommand(Guid Id) : IRequest<PhotoAlbumAccessDto>;

public sealed record ChangePhotoAlbumItemsCommand(Guid Id, IReadOnlyList<Guid> FileIds, bool Add) : IRequest<PhotoAlbumAccessDto>;

/// <summary>Exactly these people (and the owner) see the album.</summary>
public sealed record SharePhotoAlbumCommand(Guid Id, IReadOnlyList<Guid> UserIds) : IRequest<PhotoAlbumAccessDto>;

public sealed record ContinuePhotoAlbumAccessCommand(Guid Id) : IRequest<PhotoAlbumAccessDto>;

public sealed class PhotoAlbumHandlers(IAppDbContext db, ICurrentUser me, IContentTicketService tickets, AccessFilter filter, IItemPermissionService engine, ISender sender,
    IUserNotifier notifier, TimeProvider clock)
    : IRequestHandler<ListPhotoAlbumsQuery, IReadOnlyList<PhotoAlbumDto>>, IRequestHandler<GetPhotoAlbumQuery, PhotoAlbumDetailDto>, IRequestHandler<CreatePhotoAlbumCommand, Guid>,
      IRequestHandler<UpdatePhotoAlbumCommand, Unit>, IRequestHandler<DeletePhotoAlbumCommand, PhotoAlbumAccessDto>, IRequestHandler<ChangePhotoAlbumItemsCommand, PhotoAlbumAccessDto>,
      IRequestHandler<SharePhotoAlbumCommand, PhotoAlbumAccessDto>, IRequestHandler<ContinuePhotoAlbumAccessCommand, PhotoAlbumAccessDto>
{
    public const int MaxPhotos = 1000;
    public const int MaxMembers = 20;
    /// <summary>How long one call gives and takes back access; the client asks again for the rest.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(8);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private async Task<PhotoAlbum> OwnAsync(Guid id, CancellationToken ct, bool deleted = false)
    {
        var uid = me.RequireUserId();
        return await db.PhotoAlbums.FirstOrDefaultAsync(a => a.Id == id && a.OwnerId == uid && (deleted || a.DeletedAt == null), ct) ?? throw new NotFoundException("Không tìm thấy album.");
    }

    private static string NameOf(string? name)
    {
        var n = name?.Trim() ?? "";
        return n.Length is > 0 and <= 100 ? n : throw new AppException("Tên album từ 1 đến 100 ký tự.");
    }

    /// <summary>Photos of albums the viewer can see now (an owner's own; for others what they were given).</summary>
    private async Task<IQueryable<StoredFile>> SeenAsync(Guid uid, CancellationToken ct) =>
        filter.Files(db.Files.AsNoTracking().Where(f => !f.IsDeleted), await filter.ForAsync(uid, ct));

    private async Task<List<PhotoAlbumDto>> DtosAsync(IQueryable<PhotoAlbum> albums, Guid uid, CancellationToken ct)
    {
        var seen = await SeenAsync(uid, ct);
        var rows = await albums.OrderByDescending(a => a.CreatedAt).Select(a => new
        {
            a.Id, a.Name, a.OwnerId, a.CreatedAt, Owner = db.Users.Where(u => u.Id == a.OwnerId).Select(u => u.FullName).FirstOrDefault(),
            Members = db.PhotoAlbumMembers.Count(m => m.AlbumId == a.Id),
            Count = seen.Count(f => db.PhotoAlbumItems.Any(i => i.AlbumId == a.Id && i.FileId == f.Id)),
            // The chosen cover while it is there, else the newest photo.
            Cover = seen.Where(f => db.PhotoAlbumItems.Any(i => i.AlbumId == a.Id && i.FileId == f.Id))
                .OrderByDescending(f => f.Id == a.CoverFileId).ThenByDescending(f => f.TakenAt ?? f.CreatedAt).ThenByDescending(f => f.Id).Select(f => (Guid?)f.Id).FirstOrDefault(),
        }).ToListAsync(ct);
        var ids = rows.Where(r => r.Cover != null).Select(r => r.Cover!.Value).ToList();
        var covers = ThumbnailUrls.Apply(await DriveProjection.Files(db, db.Files.AsNoTracking().Where(f => ids.Contains(f.Id)), uid).ToListAsync(ct), tickets, uid)
            .ToDictionary(i => i.Id, i => i.ThumbnailUrl);
        return rows.Select(r => new PhotoAlbumDto(r.Id, r.Name, r.Count, r.Cover is { } c ? covers.GetValueOrDefault(c) : null, r.OwnerId == uid, r.Owner ?? "",
            r.OwnerId == uid ? r.Members : 0, r.CreatedAt)).ToList();
    }

    private IQueryable<PhotoAlbum> Visible(Guid uid) => db.PhotoAlbums.AsNoTracking()
        .Where(a => a.DeletedAt == null && (a.OwnerId == uid || db.PhotoAlbumMembers.Any(m => m.AlbumId == a.Id && m.UserId == uid)));

    public async Task<IReadOnlyList<PhotoAlbumDto>> Handle(ListPhotoAlbumsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        return await DtosAsync(Visible(uid), uid, ct);
    }

    public async Task<PhotoAlbumDetailDto> Handle(GetPhotoAlbumQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var album = (await DtosAsync(Visible(uid).Where(a => a.Id == q.Id), uid, ct)).FirstOrDefault() ?? throw new NotFoundException("Không tìm thấy album.");
        var rows = await (await SeenAsync(uid, ct)).Where(f => db.PhotoAlbumItems.Any(i => i.AlbumId == q.Id && i.FileId == f.Id))
            .OrderByDescending(f => f.TakenAt ?? f.CreatedAt).ThenByDescending(f => f.Id)
            .Select(f => new PhotoQueries.Row(f.Id, f.TakenAt, f.CreatedAt, f.DurationSeconds)).ToListAsync(ct);
        var members = album.IsMine
            ? await db.PhotoAlbumMembers.AsNoTracking().Where(m => m.AlbumId == q.Id).Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { u.Id, u.FullName })
                .OrderBy(u => u.FullName).Select(u => new PhotoAlbumMemberDto(u.Id, u.FullName)).ToListAsync(ct)
            : [];
        return new PhotoAlbumDetailDto(album, members, await PhotoQueries.DtosAsync(db, tickets, rows, uid, ct));
    }

    public async Task<Guid> Handle(CreatePhotoAlbumCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var album = new PhotoAlbum { OwnerId = uid, Name = NameOf(cmd.Name) };
        db.PhotoAlbums.Add(album);
        await AddAsync(album.Id, cmd.FileIds, uid, ct);
        await db.SaveChangesAsync(ct);
        return album.Id;
    }

    public async Task<Unit> Handle(UpdatePhotoAlbumCommand cmd, CancellationToken ct)
    {
        var album = await OwnAsync(cmd.Id, ct);
        if (cmd.Name is not null) album.Name = NameOf(cmd.Name);
        if (cmd.CoverFileId is { } cover)
        {
            if (!await db.PhotoAlbumItems.AnyAsync(i => i.AlbumId == album.Id && i.FileId == cover, ct)) throw new AppException("Ảnh bìa phải là ảnh trong album.");
            album.CoverFileId = cover;
        }
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    public async Task<PhotoAlbumAccessDto> Handle(DeletePhotoAlbumCommand cmd, CancellationToken ct)
    {
        var album = await OwnAsync(cmd.Id, ct);
        album.DeletedAt = Now;
        await db.SaveChangesAsync(ct);
        return await ApplyAccessAsync(album, ct);
    }

    private async Task AddAsync(Guid albumId, IReadOnlyList<Guid> fileIds, Guid uid, CancellationToken ct)
    {
        var ids = fileIds.Distinct().ToList();
        if (ids.Count > MaxPhotos) throw new AppException("Album có tối đa 1000 ảnh.");
        // Photos and videos of one's own drive only: those can be shared later without asking anyone.
        var found = await PhotoQueries.Mine(db, uid).Where(f => ids.Contains(f.Id)).Select(f => f.Id).ToListAsync(ct);
        if (found.Count != ids.Count) throw new AppException("Chỉ thêm được ảnh và video trong Tài liệu của tôi.");
        var present = await db.PhotoAlbumItems.Where(i => i.AlbumId == albumId).Select(i => i.FileId).ToListAsync(ct);
        var added = ids.Except(present).ToList();
        if (present.Count + added.Count > MaxPhotos) throw new AppException("Album có tối đa 1000 ảnh.");
        db.PhotoAlbumItems.AddRange(added.Select(f => new PhotoAlbumItem { AlbumId = albumId, FileId = f, AddedAt = Now }));
    }

    public async Task<PhotoAlbumAccessDto> Handle(ChangePhotoAlbumItemsCommand cmd, CancellationToken ct)
    {
        var album = await OwnAsync(cmd.Id, ct);
        if (cmd.Add)
        {
            await AddAsync(album.Id, cmd.FileIds, album.OwnerId, ct);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            await db.PhotoAlbumItems.Where(i => i.AlbumId == album.Id && cmd.FileIds.Contains(i.FileId)).ExecuteDeleteAsync(ct);
            if (album.CoverFileId is { } cover && cmd.FileIds.Contains(cover))
            {
                album.CoverFileId = null;
                await db.SaveChangesAsync(ct);
            }
        }
        return await ApplyAccessAsync(album, ct);
    }

    public async Task<PhotoAlbumAccessDto> Handle(SharePhotoAlbumCommand cmd, CancellationToken ct)
    {
        var album = await OwnAsync(cmd.Id, ct);
        var ids = cmd.UserIds.Where(u => u != album.OwnerId).Distinct().ToList();
        if (ids.Count > MaxMembers) throw new AppException("Chia sẻ album cho tối đa 20 người.");
        if (await db.Users.CountAsync(u => ids.Contains(u.Id) && u.IsActive, ct) != ids.Count) throw new NotFoundException("Không tìm thấy người, nhóm hoặc đơn vị được chọn.");
        var before = await db.PhotoAlbumMembers.Where(m => m.AlbumId == album.Id).ToListAsync(ct);
        db.PhotoAlbumMembers.RemoveRange(before.Where(m => !ids.Contains(m.UserId)));
        var added = ids.Except(before.Select(m => m.UserId)).ToList();
        db.PhotoAlbumMembers.AddRange(added.Select(u => new PhotoAlbumMember { AlbumId = album.Id, UserId = u, AddedAt = Now }));
        await db.SaveChangesAsync(ct);
        var result = await ApplyAccessAsync(album, ct);
        if (added.Count > 0)
        {
            var sharer = await db.Users.Where(u => u.Id == album.OwnerId).Select(u => u.FullName).FirstAsync(ct);
            foreach (var u in added) await notifier.NotifyUserAsync(u, "share", $"{sharer} đã chia sẻ album \"{album.Name}\" với bạn", null, $"/photos/albums/{album.Id}", ct);
        }
        return result;
    }

    public async Task<PhotoAlbumAccessDto> Handle(ContinuePhotoAlbumAccessCommand cmd, CancellationToken ct) => await ApplyAccessAsync(await OwnAsync(cmd.Id, ct, deleted: true), ct);

    /// <summary>
    /// Brings the permissions on the photos in line with the album: takes back what it gave where the photo or the person left, gives
    /// "can view" where someone cannot see a photo yet. Safe to run again; a deleted album goes when nothing is left to take back.
    /// </summary>
    private async Task<PhotoAlbumAccessDto> ApplyAccessAsync(PhotoAlbum album, CancellationToken ct)
    {
        var started = clock.GetTimestamp();
        bool TimeUp() => clock.GetElapsedTime(started) > Budget;
        var photos = album.DeletedAt is null
            ? await PhotoQueries.Mine(db, album.OwnerId).Where(f => db.PhotoAlbumItems.Any(i => i.AlbumId == album.Id && i.FileId == f.Id)).Select(f => f.Id).ToListAsync(ct)
            : [];
        var people = album.DeletedAt is null ? await db.PhotoAlbumMembers.Where(m => m.AlbumId == album.Id).Select(m => m.UserId).ToListAsync(ct) : [];
        var given = await db.PhotoAlbumGrants.Where(g => g.AlbumId == album.Id).ToListAsync(ct);

        foreach (var g in given.Where(g => !photos.Contains(g.FileId) || !people.Contains(g.UserId)).ToList())
        {
            if (TimeUp()) return new PhotoAlbumAccessDto(true, 0);
            // A photo in the trash comes back with its sharing: what the album gave stays as it is until then.
            if (people.Contains(g.UserId) && await db.PhotoAlbumItems.AnyAsync(i => i.AlbumId == album.Id && i.FileId == g.FileId, ct)) continue;
            // Another album of the same owner still shows this photo to this person: the permission is its now.
            var other = await db.PhotoAlbumItems.Where(i => i.FileId == g.FileId && i.AlbumId != album.Id
                                                            && db.PhotoAlbums.Any(a => a.Id == i.AlbumId && a.OwnerId == album.OwnerId && a.DeletedAt == null)
                                                            && db.PhotoAlbumMembers.Any(m => m.AlbumId == i.AlbumId && m.UserId == g.UserId)
                                                            && !db.PhotoAlbumGrants.Any(x => x.AlbumId == i.AlbumId && x.FileId == g.FileId && x.UserId == g.UserId))
                .Select(i => (Guid?)i.AlbumId).FirstOrDefaultAsync(ct);
            if (other is { } to) g.AlbumId = to;
            else
            {
                // Raised by hand since (say, to edit): that is no longer the album's to take back.
                var entry = await db.AclEntries.AsNoTracking().Where(e => e.ScopeId == g.FileId && e.PrincipalId == g.UserId && e.Source == AclSource.Direct && e.PermissionLevelId == SystemLevels.Viewer)
                    .Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
                if (entry is { } id) await sender.Send(new RevokeItemPermissionCommand(g.FileId, id), ct);
                db.PhotoAlbumGrants.Remove(g);
            }
            await db.SaveChangesAsync(ct);
        }

        var guests = (await db.Users.Where(u => people.Contains(u.Id) && u.IsGuest).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        var has = given.Where(g => g.AlbumId == album.Id).Select(g => (g.FileId, g.UserId)).ToHashSet();
        var refused = 0;
        foreach (var photo in photos)
        {
            var missing = new List<Guid>();
            foreach (var u in people)
                if (!has.Contains((photo, u)) && !await engine.HasAsync(u, photo, AccessRight.ViewItems, ct)) missing.Add(u);
            if (missing.Count == 0) continue;
            if (TimeUp()) return new PhotoAlbumAccessDto(true, refused);
            try
            {
                await sender.Send(new GrantItemPermissionCommand(photo, missing.Select(u => new PrincipalTarget(guests.Contains(u) ? PrincipalKind.Guest : PrincipalKind.User, u)).ToList(),
                    SystemLevels.Viewer, null, Notify: false), ct);
            }
            catch (AppException)
            {
                refused++;
                continue;
            }
            db.PhotoAlbumGrants.AddRange(missing.Select(u => new PhotoAlbumGrant { AlbumId = album.Id, FileId = photo, UserId = u }));
            await db.SaveChangesAsync(ct);
        }
        if (album.DeletedAt is not null) await db.PhotoAlbums.Where(a => a.Id == album.Id).ExecuteDeleteAsync(ct);
        return new PhotoAlbumAccessDto(false, refused);
    }
}
