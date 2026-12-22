using System.Globalization;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

// OD-009, OD-011: the photos and videos of "My files", whatever folder they are in, by the date they were taken.

/// <param name="TakenAt">The camera's own clock without a zone ("yyyy-MM-ddTHH:mm:ss"); null = unknown, the upload date is used.</param>
public sealed record PhotoDto(DriveItemDto Item, string? TakenAt, double? DurationSeconds);

public sealed record PhotoPageDto(IReadOnlyList<PhotoDto> Items, string? NextCursor);

public sealed record PhotoMonthDto(int Year, int Month, int Count);

/// <param name="Month">"yyyy-MM": that month and everything before it.</param>
public sealed record ListPhotosQuery(string? Month = null, string? Cursor = null, int Take = 100) : IRequest<PhotoPageDto>;

public sealed record ListPhotoMonthsQuery : IRequest<IReadOnlyList<PhotoMonthDto>>;

/// <summary>Photos taken on this day of earlier years; the day is the viewer's own ("yyyy-MM-dd").</summary>
public sealed record PhotosOnThisDayQuery(DateOnly Date) : IRequest<IReadOnlyList<PhotoDto>>
{
    public const int Limit = 60;
}

public sealed class PhotoHandlers(IAppDbContext db, ICurrentUser me, IContentTicketService tickets)
    : IRequestHandler<ListPhotosQuery, PhotoPageDto>, IRequestHandler<ListPhotoMonthsQuery, IReadOnlyList<PhotoMonthDto>>, IRequestHandler<PhotosOnThisDayQuery, IReadOnlyList<PhotoDto>>
{
    /// <summary>The caller's own drive only: nothing in it is hidden from its owner.</summary>
    private IQueryable<StoredFile> Mine(Guid uid) => PhotoQueries.Mine(db, uid);

    public async Task<PhotoPageDto> Handle(ListPhotosQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var take = Math.Clamp(q.Take, 1, 200);
        var photos = Mine(uid);
        if (!string.IsNullOrEmpty(q.Month))
        {
            if (!DateTime.TryParseExact(q.Month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var month) || month.Year >= 9999)
                throw new AppException("Tháng không hợp lệ.");
            var end = month.AddMonths(1);
            photos = photos.Where(f => (f.TakenAt ?? f.CreatedAt) < end);
        }
        if (!string.IsNullOrEmpty(q.Cursor))
        {
            var parts = q.Cursor.Split('_');
            if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) || ticks > DateTime.MaxValue.Ticks || !Guid.TryParse(parts[1], out var id))
                throw new AppException("Con trỏ trang không hợp lệ.");
            var at = new DateTime(ticks, DateTimeKind.Utc);
            photos = photos.Where(f => (f.TakenAt ?? f.CreatedAt) < at || ((f.TakenAt ?? f.CreatedAt) == at && f.Id.CompareTo(id) < 0));
        }
        var rows = await photos.OrderByDescending(f => f.TakenAt ?? f.CreatedAt).ThenByDescending(f => f.Id).Take(take + 1)
            .Select(f => new PhotoQueries.Row(f.Id, f.TakenAt, f.CreatedAt, f.DurationSeconds)).ToListAsync(ct);
        var more = rows.Count > take;
        if (more) rows.RemoveAt(take);
        var last = rows.LastOrDefault();
        return new PhotoPageDto(await PhotoQueries.DtosAsync(db, tickets, rows, uid, ct), more ? $"{(last!.TakenAt ?? last.CreatedAt).Ticks}_{last.Id:N}" : null);
    }

    public async Task<IReadOnlyList<PhotoMonthDto>> Handle(ListPhotoMonthsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var rows = await Mine(uid).Select(f => f.TakenAt ?? f.CreatedAt).GroupBy(d => new { d.Year, d.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Count = g.Count() }).ToListAsync(ct);
        return rows.OrderByDescending(r => r.Year).ThenByDescending(r => r.Month).Select(r => new PhotoMonthDto(r.Year, r.Month, r.Count)).ToList();
    }

    public async Task<IReadOnlyList<PhotoDto>> Handle(PhotosOnThisDayQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var (year, month, day) = (q.Date.Year, q.Date.Month, q.Date.Day);
        // Only a date taken counts: the day of an upload is no memory.
        var rows = await Mine(uid).Where(f => f.TakenAt != null && f.TakenAt.Value.Month == month && f.TakenAt.Value.Day == day && f.TakenAt.Value.Year < year)
            .OrderByDescending(f => f.TakenAt).ThenByDescending(f => f.Id).Take(PhotosOnThisDayQuery.Limit)
            .Select(f => new PhotoQueries.Row(f.Id, f.TakenAt, f.CreatedAt, f.DurationSeconds)).ToListAsync(ct);
        return await PhotoQueries.DtosAsync(db, tickets, rows, uid, ct);
    }
}

public static class PhotoQueries
{
    /// <summary>Photos and videos of the person's own drive.</summary>
    public static IQueryable<StoredFile> Mine(IAppDbContext db, Guid uid) => db.Files.AsNoTracking()
        .Where(f => !f.IsDeleted && (f.MediaType == MediaType.Image || f.MediaType == MediaType.Video)
                    && db.Workspaces.Any(w => w.Id == f.WorkspaceId && w.OwnerId == uid && w.Type == WorkspaceType.Personal));

    public sealed record Row(Guid Id, DateTime? TakenAt, DateTime CreatedAt, double? DurationSeconds);

    public static async Task<IReadOnlyList<PhotoDto>> DtosAsync(IAppDbContext db, IContentTicketService tickets, List<Row> rows, Guid uid, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var items = ThumbnailUrls.Apply(await DriveProjection.Files(db, db.Files.AsNoTracking().Where(f => ids.Contains(f.Id)), uid).ToListAsync(ct), tickets, uid).ToDictionary(i => i.Id);
        return rows.Where(r => items.ContainsKey(r.Id))
            .Select(r => new PhotoDto(items[r.Id], r.TakenAt?.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), r.DurationSeconds)).ToList();
    }
}
