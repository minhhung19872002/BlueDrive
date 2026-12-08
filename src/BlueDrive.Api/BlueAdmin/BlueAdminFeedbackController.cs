using System.Text;
using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>
/// Contract section 11.1: feedback people sent from inside BlueDrive, newest first, for BlueAdmin's Health › Product feedback. The sender
/// (<c>user</c>) is only there when they allowed administrators to contact them — BlueDrive does not even keep it otherwise.
/// </summary>
public sealed class BlueAdminFeedbackController(IAppDbContext db) : BlueAdminControllerBase
{
    private static readonly TimeSpan MaxRange = TimeSpan.FromDays(90);

    [HttpGet("feedback")]
    public async Task<IActionResult> List([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? kind, [FromQuery] int? top,
        [FromQuery] string? cursor, CancellationToken ct)
    {
        Caller.DemandDriveAdmin();
        var missing = new List<(string, string)>();
        if (from is null) missing.Add(("field_required", "from"));
        if (to is null) missing.Add(("field_required", "to"));
        if (missing.Count > 0) throw BlueAdminException.Validation(missing);
        var start = from!.Value.ToUniversalTime();
        var end = to!.Value.ToUniversalTime();
        if (end < start) throw BlueAdminException.Validation([("field_invalid", "to")]);
        if (end - start > MaxRange) throw BlueAdminException.BadRequest("range_too_large");
        if (top is < 1 or > 200) throw BlueAdminException.Validation([("field_invalid", "top")]);
        var take = top ?? 100;

        var rows = db.ProductFeedback.AsNoTracking().Where(f => f.SubmittedAt >= start && f.SubmittedAt < end);
        if (!string.IsNullOrEmpty(kind))
        {
            var k = kind.ToLowerInvariant();
            if (!ProductFeedbackAreas.Kinds.Contains(k)) throw BlueAdminException.Validation([("field_invalid", "kind")]);
            rows = rows.Where(f => f.Kind == k);
        }
        if (!string.IsNullOrEmpty(cursor))
        {
            var (at, id) = DecodeCursor(cursor);
            rows = rows.Where(f => f.SubmittedAt < at || (f.SubmittedAt == at && f.Id.CompareTo(id) < 0));
        }

        var page = await rows.OrderByDescending(f => f.SubmittedAt).ThenByDescending(f => f.Id).Take(take + 1)
            .Select(f => new
            {
                Row = f,
                User = f.ContactAllowed && f.UserId != null
                    ? db.Users.Where(u => u.Id == f.UserId).Select(u => new { u.Id, u.FullName, u.Username }).FirstOrDefault()
                    : null,
            })
            .ToListAsync(ct);
        var more = page.Count > take;
        if (more) page.RemoveAt(take);

        var items = page.Select(p =>
        {
            var f = p.Row;
            return new
            {
                id = "f_" + f.Id.ToString("N"),
                submittedAt = DateTime.SpecifyKind(f.SubmittedAt, DateTimeKind.Utc),
                kind = f.Kind.ToUpperInvariant(),
                rating = f.Rating,
                text = f.Text,
                area = f.Area,
                areaLabel = BlueAdminText.Get("drive.feedback.area." + f.Area, Lang),
                platform = f.Platform,
                appVersion = f.AppVersion,
                contactAllowed = f.ContactAllowed,
                user = p.User is { } u ? new { id = u.Id.ToString(), displayName = u.FullName, userPrincipalName = u.Username } : null,
            };
        }).ToList();
        var next = more ? EncodeCursor(page[^1].Row) : null;
        return Envelope(new { items, nextCursor = next });
    }

    private static string EncodeCursor(ProductFeedback f) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{f.SubmittedAt.Ticks}:{f.Id:N}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static (DateTime At, Guid Id) DecodeCursor(string cursor)
    {
        try
        {
            var b64 = cursor.Replace('-', '+').Replace('_', '/');
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=')));
            var parts = text.Split(':');
            if (parts.Length == 2 && long.TryParse(parts[0], out var ticks) && Guid.TryParseExact(parts[1], "N", out var id) && ticks > 0)
                return (new DateTime(ticks, DateTimeKind.Utc), id);
        }
        catch (FormatException)
        {
        }
        throw BlueAdminException.BadRequest("cursor_invalid");
    }
}
