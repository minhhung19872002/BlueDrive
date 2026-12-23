using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Application.Features.Lists;

/// <summary>Condition of a rule (jsonb): the column that changed / the date column, an optional value, days before or after a date.</summary>
public sealed record RuleCondition(string? Column = null, JsonElement? EqualsValue = null, int OffsetDays = 0)
{
    public static RuleCondition Parse(string json)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        var r = doc.RootElement;
        return new RuleCondition(
            r.TryGetProperty("column", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null,
            r.TryGetProperty("equals", out var e) && e.ValueKind != JsonValueKind.Null ? e.Clone() : null,
            r.TryGetProperty("offsetDays", out var o) && o.TryGetInt32(out var n) ? n : 0);
    }
}

/// <summary>Who a rule tells (Notify) or what it sets (SetValue).</summary>
public sealed record RuleTarget(IReadOnlyList<Guid> UserIds, string? PersonColumn, bool Email, string? Column, JsonElement? Value)
{
    public static RuleTarget Parse(string json)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        var r = doc.RootElement;
        var ids = r.TryGetProperty("userIds", out var u) && u.ValueKind == JsonValueKind.Array
            ? u.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String && Guid.TryParse(x.GetString(), out _)).Select(x => Guid.Parse(x.GetString()!)).ToList()
            : [];
        return new RuleTarget(ids,
            r.TryGetProperty("personColumn", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null,
            r.TryGetProperty("email", out var e) && e.ValueKind == JsonValueKind.True,
            r.TryGetProperty("column", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null,
            r.TryGetProperty("value", out var v) ? v.Clone() : null);
    }
}

/// <summary>
/// Rules of lists (spec 6.4.7): "khi mục được tạo / cột đổi thành giá trị / mục bị xoá / tới ngày → thông báo (trong ứng dụng, email) hoặc đặt
/// giá trị cột", and each person's "báo cho tôi khi có thay đổi". A recipient is told only about items they can open (never a leak through
/// a notification). Values set by a rule do not fire rules again.
/// </summary>
public sealed class ListRuleEngine(IAppDbContext db, IItemPermissionService engine, IUserNotifier notifier, IEmailSender email, ISensitiveDataProtector pii,
    Microsoft.Extensions.Configuration.IConfiguration config, ILogger<ListRuleEngine> log)
{
    public sealed record Change(SiteList List, Site Site, ListItem Item, JsonObject? Before, JsonObject After, IReadOnlyList<LibraryColumn> Columns, Guid ActorId, string ActorName);

    private Task<List<ListRule>> RulesAsync(Guid listId, CancellationToken ct) => db.ListRules.AsNoTracking().Where(r => r.ListId == listId && r.Enabled && r.DeletedAt == null).ToListAsync(ct);

    private static bool SameValue(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);

    private static bool Matches(JsonNode? value, JsonElement? expected)
    {
        if (expected is null) return true;
        var e = JsonNode.Parse(expected.Value.GetRawText());
        if (value is JsonArray arr && e is JsonValue) return arr.Any(x => JsonNode.DeepEquals(x, e));
        if (value is JsonValue v && e is JsonValue ev && v.GetValueKind() == JsonValueKind.String && ev.GetValueKind() == JsonValueKind.String)
            return string.Equals(v.GetValue<string>(), ev.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
        return JsonNode.DeepEquals(value, e);
    }

    /// <summary>Which rules a save fires: created (no "before"), or a column changed (to a value).</summary>
    private static bool Fires(ListRule r, Change c)
    {
        var cond = RuleCondition.Parse(r.Condition);
        return r.Trigger switch
        {
            ListRuleTrigger.ItemCreated => c.Before is null && (cond.Column is null || Matches(c.After[cond.Column], cond.EqualsValue)),
            ListRuleTrigger.ColumnChanged when c.Before is not null => cond.Column is null
                ? c.Columns.Any(col => !SameValue(c.Before[col.Key], c.After[col.Key]))
                : !SameValue(c.Before[cond.Column], c.After[cond.Column]) && Matches(c.After[cond.Column], cond.EqualsValue),
            _ => false,
        };
    }

    /// <summary>Applies "đặt giá trị cột" rules to the values about to be saved (before the save, in the same version).</summary>
    public async Task ApplySetValuesAsync(Change c, CancellationToken ct)
    {
        foreach (var r in (await RulesAsync(c.List.Id, ct)).Where(r => r.Action == ListRuleAction.SetValue && r.OwnerUserId is null && Fires(r, c)))
        {
            var t = RuleTarget.Parse(r.Recipients);
            var column = c.Columns.FirstOrDefault(x => x.Key == t.Column);
            if (column is null || column.Type == ColumnType.Calculated) continue;
            try
            {
                var (json, _, _, _) = ColumnValues.Normalize(column, t.Value ?? default);
                if (json == "null") c.After.Remove(column.Key);
                else c.After[column.Key] = JsonNode.Parse(json);
            }
            catch (Common.AppException e)
            {
                log.LogWarning("List rule {RuleId} could not set {Column}: {Message}", r.Id, column.Key, e.Message);
            }
        }
    }

    /// <summary>After a save: notifications of the rules it fired and of personal alerts.</summary>
    public async Task AfterSaveAsync(Change c, CancellationToken ct)
    {
        var fired = (await RulesAsync(c.List.Id, ct)).Where(r => r.Action == ListRuleAction.Notify && Fires(r, c)).ToList();
        if (fired.Count == 0) return;
        var title = Title(c.After, c.Item);
        var verb = c.Before is null ? "đã thêm" : "đã sửa";
        await NotifyAsync(c, fired, $"{c.ActorName} {verb} \"{title}\" trong {c.List.Title}", c.Item.Id, ct);
    }

    public async Task AfterDeleteAsync(Change c, CancellationToken ct)
    {
        var fired = (await RulesAsync(c.List.Id, ct)).Where(r => r.Action == ListRuleAction.Notify && r.Trigger == ListRuleTrigger.ItemDeleted).ToList();
        if (fired.Count == 0) return;
        await NotifyAsync(c, fired, $"{c.ActorName} đã xoá \"{Title(c.After, c.Item)}\" khỏi {c.List.Title}", c.List.Id, ct);
    }

    public static string Title(JsonObject values, ListItem item) =>
        values[ListTemplates.TitleKey] is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is { Length: > 0 } s ? s : $"#{item.Number}";

    private async Task NotifyAsync(Change c, IReadOnlyList<ListRule> rules, string message, Guid visibleNode, CancellationToken ct)
    {
        var link = $"/sites/{c.Site.UrlAlias}/lists/{c.List.Id}?item={c.Item.Id}";
        var emailTo = new HashSet<Guid>();
        var told = new HashSet<Guid>();
        foreach (var r in rules)
        {
            var t = RuleTarget.Parse(r.Recipients);
            var people = new HashSet<Guid>(t.UserIds);
            if (r.OwnerUserId is { } owner) people.Add(owner);
            if (t.PersonColumn is { } pc && c.After[pc] is { } pv)
                foreach (var s in pv is JsonArray a ? a.Select(x => x?.ToString()) : [pv.ToString()])
                    if (Guid.TryParse(s, out var g)) people.Add(g);
            foreach (var p in people)
            {
                // Someone reached by a personal alert or as the item's person is not told about their own change (SharePoint "changes made by others" default).
                if (p == c.ActorId && (r.OwnerUserId == p || !t.UserIds.Contains(p))) continue;
                if (!told.Contains(p) && await engine.HasAsync(p, visibleNode, AccessRight.ViewItems, ct))
                {
                    told.Add(p);
                    await notifier.NotifyUserAsync(p, "list_rule", message, r.Name, link, ct);
                }
                if (t.Email && told.Contains(p)) emailTo.Add(p);
            }
        }
        if (emailTo.Count == 0) return;
        var url = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/') + link;
        var addresses = await db.Users.AsNoTracking().Where(u => emailTo.Contains(u.Id) && u.IsActive && u.Email != null).Select(u => u.Email!).ToListAsync(ct);
        var text = Localization.NotificationText.ToEnglish("list_rule", message, null).Title;
        foreach (var protectedEmail in addresses)
        {
            var to = pii.Unprotect(protectedEmail);
            if (string.IsNullOrWhiteSpace(to)) continue;
            try
            {
                await email.SendAsync(to, $"[BlueSite] {text}",
                    $"<p>{WebUtility.HtmlEncode(text)}</p><p><a href=\"{WebUtility.HtmlEncode(url)}\">{WebUtility.HtmlEncode(c.List.Title)}</a></p>", ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // The in-app notification was delivered; a mail server outage must not fail the user's save.
                log.LogWarning(e, "List rule e-mail could not be sent");
            }
        }
    }

    /// <summary>Daily job: "tới ngày" rules — items whose date column (+ offset days) is today in the site's time zone, once per item and day.</summary>
    public async Task<int> RunDateRulesAsync(DateTime utcNow, CancellationToken ct)
    {
        var rules = await db.ListRules.AsNoTracking().Where(r => r.Enabled && r.DeletedAt == null && r.Trigger == ListRuleTrigger.DateReached && r.Action == ListRuleAction.Notify)
            .ToListAsync(ct);
        var sent = 0;
        foreach (var group in rules.GroupBy(r => r.ListId))
        {
            var list = await db.Lists.AsNoTracking().FirstOrDefaultAsync(l => l.Id == group.Key && l.DeletedAt == null, ct);
            if (list is null) continue;
            var site = await db.Sites.AsNoTracking().FirstAsync(s => s.Id == list.SiteId, ct);
            if (site.DeletedAt is not null || site.LockState == SiteLockState.NoAccess) continue;
            var zone = ListValues.Clock.ZoneOf(Sites.SiteJson.Read<Sites.SiteRegional>(site.Regional).TimeZone);
            var clock = new ListValues.Clock(utcNow, zone);
            var today = clock.LocalNow.Date;
            var columns = await db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == list.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
            foreach (var rule in group)
            {
                var cond = RuleCondition.Parse(rule.Condition);
                if (cond.Column is null || !ListValues.SafeKey().IsMatch(cond.Column) || columns.FirstOrDefault(c => c.Key == cond.Column) is not { Type: ColumnType.DateTime }) continue;
                // date + offset = today  ⇔  date ∈ [today − offset, today − offset + 1) local.
                var from = clock.Utc(today.AddDays(-cond.OffsetDays)).ToString("O", CultureInfo.InvariantCulture);
                var to = clock.Utc(today.AddDays(-cond.OffsetDays + 1)).ToString("O", CultureInfo.InvariantCulture);
                var day = DateOnly.FromDateTime(today);
                var due = await db.ListItems.FromSqlRaw(
                        $"SELECT * FROM lists.list_items WHERE list_id = {{0}} AND deleted_at IS NULL AND values->>'{cond.Column}' >= {{1}} AND values->>'{cond.Column}' < {{2}} LIMIT 5000",
                        list.Id, from, to)
                    .AsNoTracking().ToListAsync(ct);
                foreach (var item in due)
                {
                    if (await db.ListRuleFirings.AnyAsync(f => f.RuleId == rule.Id && f.ItemId == item.Id && f.Day == day, ct)) continue;
                    db.ListRuleFirings.Add(new ListRuleFiring { RuleId = rule.Id, ItemId = item.Id, Day = day });
                    await db.SaveChangesAsync(ct);
                    var values = JsonNode.Parse(item.Values) as JsonObject ?? [];
                    var change = new Change(list, site, item, values, values, columns, Guid.Empty, "BlueSite");
                    var when = cond.OffsetDays == 0 ? "hôm nay" : cond.OffsetDays > 0 ? $"{cond.OffsetDays} ngày trước" : $"{-cond.OffsetDays} ngày nữa";
                    var colName = columns.First(c => c.Key == cond.Column).Name;
                    await NotifyAsync(change, [rule], $"\"{Title(values, item)}\" ({list.Title}): {colName} là {when}", item.Id, ct);
                    sent++;
                }
            }
        }
        return sent;
    }
}
