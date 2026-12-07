using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>
/// Contract section 11: BlueDrive's audit trail (<c>audit_logs</c>, append-only, the tenant's own) for BlueAdmin's combined audit search.
/// Actions are <c>drive.&lt;action&gt;</c> (e.g. <c>drive.link_created</c>, <c>drive.permission_change</c>); newest first, keyset paging.
/// </summary>
public sealed partial class BlueAdminAuditController(IAppDbContext db) : BlueAdminControllerBase
{
    private const string ActionPrefix = "drive.";
    private static readonly TimeSpan MaxRange = TimeSpan.FromDays(90);

    /// <summary>Every BlueDrive action under its contract name.</summary>
    internal static readonly IReadOnlyDictionary<string, AuditAction> Actions =
        Enum.GetValues<AuditAction>().ToDictionary(a => ActionPrefix + Snake(a.ToString()), a => a, StringComparer.Ordinal);

    [HttpGet("audit")]
    public async Task<IActionResult> Search([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? actor, [FromQuery] string? action,
        [FromQuery] string? target, [FromQuery] string? q, [FromQuery] int? top, [FromQuery] string? cursor, CancellationToken ct)
    {
        // The audit trail covers files, sharing and settings: BlueDrive administrators (a BlueSite-only administrator has no reader role here).
        Caller.DemandDriveAdmin();
        var missing = new List<(string, string)>();
        if (from is null) missing.Add(("field_required", "from"));
        if (to is null) missing.Add(("field_required", "to"));
        if (missing.Count > 0) throw BlueAdminException.Validation(missing);
        var start = from!.Value.ToUniversalTime();
        var end = to!.Value.ToUniversalTime();
        if (end < start) throw BlueAdminException.Validation([("field_invalid", "to")]);
        if (end - start > MaxRange) throw BlueAdminException.BadRequest("range_too_large");
        var take = Math.Clamp(top ?? 100, 1, 500);

        var rows = db.AuditLogs.AsNoTracking().Where(a => a.OccurredAt >= start && a.OccurredAt < end);
        if (!string.IsNullOrEmpty(actor))
        {
            // A code BlueDrive cannot have (not a BlueID sub) matches nothing rather than everything.
            if (!BlueIdIds.TryParse(actor, out var actorId)) return Envelope(new { items = Array.Empty<object>(), nextCursor = (string?)null });
            rows = rows.Where(a => a.UserId == actorId);
        }
        if (!string.IsNullOrEmpty(action))
        {
            if (!Actions.TryGetValue(action, out var a)) return Envelope(new { items = Array.Empty<object>(), nextCursor = (string?)null });
            rows = rows.Where(r => r.Action == a);
        }
        if (!string.IsNullOrEmpty(target))
        {
            if (!Guid.TryParse(target, out var targetId)) return Envelope(new { items = Array.Empty<object>(), nextCursor = (string?)null });
            rows = rows.Where(r => r.ResourceId == targetId);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            var matching = Actions.Where(p => p.Key.Contains(term, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).ToList();
            rows = rows.Where(r => (r.Username != null && EF.Functions.ILike(r.Username, $"%{term}%"))
                || (r.ResourceName != null && EF.Functions.ILike(r.ResourceName, $"%{term}%"))
                || db.Users.Any(u => u.Id == r.UserId && EF.Functions.ILike(u.FullName, $"%{term}%"))
                || matching.Contains(r.Action));
        }
        if (!string.IsNullOrEmpty(cursor))
        {
            var (at, id) = DecodeCursor(cursor);
            rows = rows.Where(r => r.OccurredAt < at || (r.OccurredAt == at && r.Id < id));
        }

        var page = await rows.OrderByDescending(r => r.OccurredAt).ThenByDescending(r => r.Id).Take(take + 1)
            .Select(r => new { Row = r, ActorName = db.Users.Where(u => u.Id == r.UserId).Select(u => u.FullName).FirstOrDefault() })
            .ToListAsync(ct);
        var more = page.Count > take;
        if (more) page.RemoveAt(take);

        var items = page.Select(p =>
        {
            var r = p.Row;
            var name = ActionPrefix + Snake(r.Action.ToString());
            return new
            {
                id = "a_" + r.Id.ToString(CultureInfo.InvariantCulture),
                occurredAt = DateTime.SpecifyKind(r.OccurredAt, DateTimeKind.Utc),
                actor = r.UserId is { } u
                    ? new { type = "user", id = u.ToString(), displayName = p.ActorName ?? r.Username }
                    : new { type = "system", id = (string)"", displayName = r.Username },
                action = name,
                actionLabel = BlueAdminText.Get("drive.audit." + Snake(r.Action.ToString()), Lang),
                target = r.ResourceId is { } t
                    ? new { type = r.ResourceType is { } k ? Snake(k.ToString()) : "item", id = t.ToString(), displayName = r.ResourceName }
                    : null,
                result = r.Action == AuditAction.LoginFailed ? "FAILURE" : "SUCCESS",
                ip = r.Ip,
                details = Flatten(r.Detail),
            };
        }).ToList();
        var next = more ? EncodeCursor(page[^1].Row) : null;
        return Envelope(new { items, nextCursor = next });
    }

    /// <summary>Contract 11: <c>details</c> is flat string → string; nested values are written as JSON, long values cut.</summary>
    private static Dictionary<string, string>? Flatten(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return null;
        try
        {
            using var doc = JsonDocument.Parse(detail);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            return doc.RootElement.EnumerateObject().Take(30).ToDictionary(p => p.Name, p =>
            {
                var s = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.GetRawText();
                return s.Length > 500 ? s[..500] + "…" : s;
            });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string EncodeCursor(AuditLog r) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{r.OccurredAt.Ticks}:{r.Id}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static (DateTime At, long Id) DecodeCursor(string cursor)
    {
        try
        {
            var b64 = cursor.Replace('-', '+').Replace('_', '/');
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=')));
            var parts = text.Split(':');
            if (parts.Length == 2 && long.TryParse(parts[0], out var ticks) && long.TryParse(parts[1], out var id) && ticks > 0)
                return (new DateTime(ticks, DateTimeKind.Utc), id);
        }
        catch (FormatException)
        {
        }
        throw BlueAdminException.BadRequest("cursor_invalid");
    }

    internal static string Snake(string name) => SnakeRegex().Replace(name, "$1_$2").ToLowerInvariant();

    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex SnakeRegex();
}
