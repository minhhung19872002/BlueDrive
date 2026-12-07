using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.M365;

/// <summary>What a run is doing: the migration, the Graph session, who runs it, dry or not.</summary>
public sealed record M365RunContext(M365Migration Migration, M365Session Session, bool Dry, Guid Actor, string ActorName);

/// <summary>
/// The lists of a SharePoint site into BlueSite lists (spec 4.3): columns by type, items with their values, people matched to BlueID, lookups
/// to items moved in the same run (a lookup whose item comes later is filled in at the end, so the order of lists and cycles do not matter).
/// Required and unique are applied after the items (SharePoint lets old items break rules added later). Attachments cannot be read through
/// Graph: items with attachments are counted and reported (decision Q1).
/// </summary>
public sealed class M365Lists(IAppDbContext db, IM365Graph graph, ISensitiveDataProtector protector, ListSchema schema, ListItemStore store, TimeProvider clock)
{
    private const int ProblemsShown = 200;
    internal static readonly HashSet<string> SkippedColumns = ["ContentType", "Attachments", "Edit", "LinkTitle", "LinkTitleNoMenu", "DocIcon", "ItemChildCount",
        "FolderChildCount", "_ComplianceTag", "_ComplianceTagWrittenTime", "_ComplianceTagUserId", "AppAuthor", "AppEditor", "_UIVersionString", "Created", "Modified",
        "Author", "Editor", "ID", "_ColorTag", "ComplianceAssetId"];

    private M365RunContext _run = null!;
    private readonly Dictionary<string, Dictionary<int, string>> _siteUsers = [];
    private readonly Dictionary<string, Guid?> _people = new(StringComparer.OrdinalIgnoreCase);

    private sealed record Mapped(string SourceName, LibraryColumn Column, string Kind, bool Multi);

    private sealed class ListWork
    {
        public required M365Source Source { get; init; }
        public required string Name { get; init; }
        public SiteList? Target { get; set; }
        public List<Mapped> Columns { get; } = [];
        public List<(LibraryColumn Column, bool Required, bool Unique, bool Indexed)> Rules { get; } = [];
        public List<JsonElement> LookupColumns { get; } = [];
        public M365RunStats Stats { get; } = new();
        public List<string> Problems { get; } = [];
        public void Problem(string text)
        {
            if (Problems.Count < ProblemsShown) Problems.Add(text);
        }
    }

    private sealed record Deferred(ListWork List, ListItem Item, string Key, string TargetListSourceId, List<string> SourceIds, bool Multi);

    /// <summary>The run the shared helpers (<see cref="ValueAsync"/>) work for.</summary>
    public void Begin(M365RunContext run) => _run = run;

    /// <summary>Moves the site's lists; one result per list.</summary>
    public async Task<List<M365RunSource>> MoveAsync(M365RunContext run, M365SiteRef source, Site? target, CancellationToken ct)
    {
        _run = run;
        var siteId = Uri.EscapeDataString(source.Id);
        var work = new List<ListWork>();
        await foreach (var page in graph.PagesAsync(run.Session, $"/sites/{siteId}/lists?$select=id,displayName,description,list,system", ct))
            foreach (var l in Values(page))
            {
                if (l.TryGetProperty("system", out _)) continue;
                var info = l.TryGetProperty("list", out var li) ? li : default;
                if (info.ValueKind == JsonValueKind.Object && (Str(info, "template") == "documentLibrary" || info.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True)) continue;
                var name = Str(l, "displayName");
                var row = await SourceAsync(source.Id, l.GetProperty("id").GetString()!, $"{source.Name} / {name}", ct);
                var w = new ListWork { Source = row, Name = name };
                if (target is not null) w.Target = await ListAsync(row, target, name, Str(l, "description"), ct);
                work.Add(w);
            }

        // Columns first, everywhere: a lookup needs the list it points to and its columns.
        foreach (var w in work) await ColumnsAsync(siteId, w, target, ct);
        foreach (var w in work) await LookupColumnsAsync(w, work, target, ct);

        var deferred = new List<Deferred>();
        foreach (var w in work) await ItemsAsync(siteId, w, target, deferred, ct);
        if (!run.Dry && target is not null)
        {
            await FillDeferredAsync(deferred, target, ct);
            foreach (var w in work)
            {
                await RulesAsync(w, ct);
                await store.RecountAsync(w.Target!.Id, ct);
                w.Source.TargetId = w.Target.Id;
                w.Source.Status = "done";
                w.Source.StatsJson = JsonSerializer.Serialize(w.Stats, M365Handlers.Json);
            }
            await db.SaveChangesAsync(ct);
        }
        return work.Select(w => new M365RunSource("list", w.Source.Name, target is null ? $"site mới / {w.Name}" : $"site /sites/{target.UrlAlias} / {w.Name}", w.Stats, w.Problems)).ToList();
    }

    private async Task<M365Source> SourceAsync(string siteId, string listId, string name, CancellationToken ct)
    {
        var m = _run.Migration;
        var s = await db.M365Sources.FirstOrDefaultAsync(x => x.MigrationId == m.Id && x.Kind == "list" && x.SourceId == listId, ct);
        if (s is not null || _run.Dry) return s ?? new M365Source { MigrationId = m.Id, Kind = "list", SiteId = siteId, SourceId = listId, Name = name };
        s = new M365Source { MigrationId = m.Id, Kind = "list", SiteId = siteId, SourceId = listId, Name = name };
        db.M365Sources.Add(s);
        await db.SaveChangesAsync(ct);
        return s;
    }

    private async Task<SiteList> ListAsync(M365Source row, Site site, string name, string description, CancellationToken ct)
    {
        if (row.TargetId is { } id && await db.Lists.FirstOrDefaultAsync(l => l.Id == id && l.DeletedAt == null, ct) is { } existing) return existing;
        var list = await schema.CreateAsync(site, name.Length > 0 ? name : "Danh sách", description.Length > 0 ? description : null, ListTemplate.Custom, ct);
        await schema.ApplyTemplateAsync(site, list, ListTemplates.Find(ListTemplate.Custom), ct);
        row.TargetId = list.Id;
        await db.SaveChangesAsync(ct);
        return list;
    }

    /// <summary>SharePoint column → BlueSite column type; null with a reason when it does not move.</summary>
    internal static (ColumnType Type, string Kind, bool Multi, string? Note)? TypeOf(JsonElement c, out string? skipped)
    {
        skipped = null;
        if (c.TryGetProperty("text", out var text)) return (text.TryGetProperty("allowMultipleLines", out var ml) && ml.ValueKind == JsonValueKind.True ? ColumnType.MultilineText : ColumnType.Text, "text", false, null);
        if (c.TryGetProperty("number", out _)) return (ColumnType.Number, "number", false, null);
        if (c.TryGetProperty("currency", out _)) return (ColumnType.Currency, "number", false, null);
        if (c.TryGetProperty("dateTime", out _)) return (ColumnType.DateTime, "date", false, null);
        if (c.TryGetProperty("boolean", out _)) return (ColumnType.Boolean, "bool", false, null);
        if (c.TryGetProperty("choice", out var ch))
            // "Allow multiple selections" is shown as check boxes; Graph has no other sign of it.
            return Str(ch, "displayAs") == "checkBoxes" ? (ColumnType.MultiChoice, "choices", true, null) : (ColumnType.Choice, "choice", false, null);
        if (c.TryGetProperty("personOrGroup", out var p))
            return (ColumnType.Person, "person", p.TryGetProperty("allowMultipleSelection", out var pm) && pm.ValueKind == JsonValueKind.True, null);
        if (c.TryGetProperty("lookup", out var lk))
            return (ColumnType.Lookup, "lookup", lk.TryGetProperty("allowMultipleValues", out var lm) && lm.ValueKind == JsonValueKind.True, null);
        if (c.TryGetProperty("hyperlinkOrPicture", out var hp))
            return (ColumnType.Link, "link", false, hp.TryGetProperty("isPicture", out var pic) && pic.ValueKind == JsonValueKind.True ? "cột ảnh chuyển thành cột liên kết tới ảnh" : null);
        if (c.TryGetProperty("calculated", out var calc))
        {
            var type = Str(calc, "outputType") switch
            {
                "number" => ColumnType.Number, "currency" => ColumnType.Currency, "dateTime" => ColumnType.DateTime, "boolean" => ColumnType.Boolean, _ => ColumnType.Text,
            };
            var kind = type switch { ColumnType.Number or ColumnType.Currency => "number", ColumnType.DateTime => "date", ColumnType.Boolean => "bool", _ => "text" };
            return (type, kind, false, $"cột tính toán chuyển thành giá trị tĩnh (công thức SharePoint: {Str(calc, "formula")})");
        }
        if (c.TryGetProperty("term", out var term))
            return (ColumnType.Text, "term", false, "cột siêu dữ liệu được quản lý chuyển thành chữ (nhãn của thuật ngữ)");
        skipped = c.TryGetProperty("geolocation", out _) ? "vị trí địa lý" : c.TryGetProperty("thumbnail", out _) ? "hình thu nhỏ" : c.TryGetProperty("contentApprovalStatus", out _) ? "trạng thái phê duyệt" : "kiểu không hỗ trợ";
        return null;
    }

    private async Task ColumnsAsync(string siteId, ListWork w, Site? site, CancellationToken ct)
    {
        var known = _run.Dry ? [] : await db.M365Items.Where(i => i.MigrationId == _run.Migration.Id && i.SourceRowId == w.Source.Id && i.Kind == "column").ToDictionaryAsync(i => i.SourceKey, ct);
        var existing = w.Target is null ? [] : await db.LibraryColumns.Where(c => c.LibraryId == w.Target.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
        await foreach (var page in graph.PagesAsync(_run.Session, $"/sites/{siteId}/lists/{Uri.EscapeDataString(w.Source.SourceId)}/columns", ct))
            foreach (var c in Values(page))
            {
                var name = Str(c, "name");
                var display = Str(c, "displayName") is { Length: > 0 } d ? d : name;
                var hidden = c.TryGetProperty("hidden", out var hd) && hd.ValueKind == JsonValueKind.True;
                var readOnly = c.TryGetProperty("readOnly", out var ro) && ro.ValueKind == JsonValueKind.True;
                if (name == "Title")
                {
                    if (w.Target is not null)
                    {
                        var title = existing.First(x => x.Key == ListTemplates.TitleKey);
                        title.Name = display;
                        w.Columns.Add(new Mapped(name, title, "text", false));
                    }
                    else w.Columns.Add(new Mapped(name, new LibraryColumn { Key = ListTemplates.TitleKey, Name = display, Type = ColumnType.Text }, "text", false));
                    continue;
                }
                if (hidden || SkippedColumns.Contains(name) || Str(c, "columnGroup") == "_Hidden" || readOnly && !c.TryGetProperty("calculated", out _)) continue;
                var typed = TypeOf(c, out var skipped);
                if (typed is null)
                {
                    w.Problem($"Cột \"{display}\" không chuyển ({skipped}).");
                    continue;
                }
                var (type, kind, multi, note) = typed.Value;
                if (type == ColumnType.Lookup)
                {
                    w.LookupColumns.Add(c.Clone());
                    continue;
                }
                if (note is not null) w.Problem($"Cột \"{display}\": {note}.");
                w.Stats.Columns++;
                var column = await ColumnAsync(w, existing, known, c, display, type, multi, ct);
                if (type is ColumnType.Choice or ColumnType.MultiChoice && c.TryGetProperty("choice", out var ch) && ch.TryGetProperty("choices", out var choices))
                    column.Choices = [.. choices.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).Distinct()];
                if (kind == "term" || c.TryGetProperty("calculated", out _)) column.Description = note;
                w.Columns.Add(new Mapped(name, column, kind, multi));
            }
        if (w.Target is not null) await db.SaveChangesAsync(ct);
    }

    /// <summary>The BlueSite column of a SharePoint column: the one made by an earlier run, or a new one (key from the name).</summary>
    private async Task<LibraryColumn> ColumnAsync(ListWork w, List<LibraryColumn> existing, Dictionary<string, M365Item> known, JsonElement c, string display, ColumnType type, bool multi,
        CancellationToken ct)
    {
        var key = $"column:{Str(c, "id")}";
        if (w.Target is null) return new LibraryColumn { Key = ColumnValues.KeyOf(display), Name = display, Type = type, Multi = multi };
        if (known.TryGetValue(key, out var row) && existing.FirstOrDefault(x => x.Id == row.TargetId) is { } done) return done;
        var site = await db.Sites.AsNoTracking().FirstAsync(s => s.Id == w.Target.SiteId, ct);
        var baseKey = ColumnValues.KeyOf(display);
        if (baseKey.Length == 0) baseKey = "cot";
        if (ListValues.IsSystem(baseKey) || baseKey == ListTemplates.TitleKey) baseKey = "cot_" + baseKey;
        var k = baseKey;
        for (var i = 2; existing.Any(x => x.Key == k); i++) k = $"{baseKey}_{i}";
        if (existing.Count >= ListSchemaHandlers.MaxColumns) throw new AppException($"Danh sách \"{w.Name}\" vượt quá {ListSchemaHandlers.MaxColumns} cột.");
        var column = schema.NewColumn(w.Target, site, k, display, type, existing.Count == 0 ? 1 : existing.Max(x => x.SortOrder) + 1);
        column.Multi = multi;
        column.Description = Str(c, "description") is { Length: > 0 } desc ? desc : null;
        db.LibraryColumns.Add(column);
        existing.Add(column);
        // Required, unique and indexed are applied after the items.
        w.Rules.Add((column, Bool(c, "required"), Bool(c, "enforceUniqueValues"), Bool(c, "indexed")));
        await db.SaveChangesAsync(ct);
        await Record(w.Source, key, "column", $"{w.Name} / {display}", column.Id, null, "done", ct);
        // Shown in the default view, like a column added in SharePoint.
        var view = await db.LibraryViews.FirstOrDefaultAsync(v => v.LibraryId == w.Target.Id && v.IsDefault && v.OwnerUserId == null, ct);
        if (view is not null && !view.Columns.Contains(column.Key)) view.Columns = [.. view.Columns, column.Key];
        return column;
    }

    private async Task LookupColumnsAsync(ListWork w, List<ListWork> all, Site? site, CancellationToken ct)
    {
        var known = _run.Dry ? [] : await db.M365Items.Where(i => i.MigrationId == _run.Migration.Id && i.SourceRowId == w.Source.Id && i.Kind == "column").ToDictionaryAsync(i => i.SourceKey, ct);
        var existing = w.Target is null ? [] : await db.LibraryColumns.Where(c => c.LibraryId == w.Target.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
        foreach (var c in w.LookupColumns)
        {
            var display = Str(c, "displayName") is { Length: > 0 } d ? d : Str(c, "name");
            var lookup = c.GetProperty("lookup");
            var targetListId = Str(lookup, "listId").Trim('{', '}');
            var target = all.FirstOrDefault(x => x.Source.SourceId.Trim('{', '}').Equals(targetListId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                w.Problem($"Cột tra cứu \"{display}\" trỏ tới danh sách không được chuyển (ẩn, thư viện hoặc site khác) — không chuyển.");
                continue;
            }
            var multi = lookup.TryGetProperty("allowMultipleValues", out var lm) && lm.ValueKind == JsonValueKind.True;
            w.Stats.Columns++;
            var column = await ColumnAsync(w, existing, known, c, display, ColumnType.Lookup, multi, ct);
            column.LookupListId = target.Target?.Id;
            var shown = Str(lookup, "columnName");
            column.LookupColumn = shown is "" or "Title" ? ListTemplates.TitleKey : target.Columns.FirstOrDefault(x => x.SourceName == shown && x.Column.Type is not (ColumnType.MultilineText or ColumnType.MultiChoice) && !x.Multi)?.Column.Key ?? ListTemplates.TitleKey;
            column.LookupExtra ??= "[]";
            w.Columns.Add(new Mapped(Str(c, "name"), column, $"lookup:{target.Source.SourceId}", multi));
        }
        if (w.Target is not null) await db.SaveChangesAsync(ct);
    }

    private async Task ItemsAsync(string siteId, ListWork w, Site? site, List<Deferred> deferred, CancellationToken ct)
    {
        var known = _run.Dry ? [] : await db.M365Items.Where(i => i.MigrationId == _run.Migration.Id && i.SourceRowId == w.Source.Id && i.Kind == "list_item").ToDictionaryAsync(i => i.SourceKey, ct);
        var seen = new HashSet<string>();
        ListItemStore.Context? context = null;
        if (w.Target is not null && site is not null)
        {
            var columns = await db.LibraryColumns.Where(c => c.LibraryId == w.Target.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
            var zone = ListValues.Clock.ZoneOf(SiteJson.Read<SiteRegional>(site.Regional).TimeZone);
            context = new ListItemStore.Context(w.Target, site, columns, new ListValues.Clock(clock.GetUtcNow().UtcDateTime, zone), _run.Actor, _run.ActorName, CanApprove: true);
        }
        store.Batch = true;
        try
        {
            await foreach (var page in graph.PagesAsync(_run.Session, $"/sites/{siteId}/lists/{Uri.EscapeDataString(w.Source.SourceId)}/items?expand=fields", ct))
                foreach (var item in Values(page))
                {
                    var id = Str(item, "id");
                    seen.Add(id);
                    var fields = item.TryGetProperty("fields", out var f) ? f : default;
                    if (fields.ValueKind == JsonValueKind.Object && fields.TryGetProperty("Attachments", out var att) && att.ValueKind == JsonValueKind.True)
                    {
                        w.Stats.Attachments++;
                        w.Problem($"Mục #{id} có tệp đính kèm — Graph không đọc được tệp đính kèm của danh sách, không chuyển.");
                    }
                    var tag = Str(item, "eTag");
                    known.TryGetValue(id, out var before);
                    if (before is { Status: "done" } && before.Tag == tag && tag.Length > 0)
                    {
                        w.Stats.Unchanged++;
                        continue;
                    }
                    if (context is null)
                    {
                        w.Stats.Items++;
                        continue;
                    }
                    try
                    {
                        var later = new List<(string Key, string List, List<string> Ids, bool Multi)>();
                        var input = await InputAsync(w, fields, siteId, later, ct);
                        var existing = before?.TargetId is { } t ? await db.ListItems.FirstOrDefaultAsync(x => x.Id == t && x.DeletedAt == null, ct) : null;
                        ListItem saved;
                        if (existing is null)
                        {
                            saved = await store.CreateAsync(context, input, ct);
                            w.Stats.Items++;
                        }
                        else
                        {
                            saved = await store.UpdateAsync(context, existing, input, ct);
                            w.Stats.Updated++;
                        }
                        if (DateOf(item, "createdDateTime") is { } created) saved.CreatedAt = created;
                        if (DateOf(item, "lastModifiedDateTime") is { } modified) saved.UpdatedAt = modified;
                        if (item.TryGetProperty("createdBy", out var cb) && cb.TryGetProperty("user", out var cu) && Str(cu, "email") is { Length: > 0 } email
                            && await PersonAsync(email, ct) is { } author) saved.CreatedBy = author;
                        await db.SaveChangesAsync(ct);
                        foreach (var (key, list, ids, multi) in later) deferred.Add(new Deferred(w, saved, key, list, ids, multi));
                        await Record(w.Source, id, "list_item", $"{w.Name} #{id}", saved.Id, tag, "done", ct, before);
                    }
                    catch (AppException e)
                    {
                        w.Stats.Failed++;
                        w.Problem($"Lỗi: mục #{id} — {e.Message}");
                        Discard();
                        await Record(w.Source, id, "list_item", $"{w.Name} #{id}", before?.TargetId, null, "failed", ct, before, e.Message);
                    }
                }
        }
        finally { store.Batch = false; }
        if (_run.Dry) return;
        foreach (var gone in known.Values.Where(i => !seen.Contains(i.SourceKey) && i.Status != "deleted_at_source"))
        {
            w.Stats.DeletedAtSource++;
            w.Problem($"Đã xoá ở nguồn (giữ trong BlueSite): {gone.Path}");
            gone.Status = "deleted_at_source";
            gone.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        }
        await db.SaveChangesAsync(ct);
    }

    private static readonly JsonElement None = JsonSerializer.SerializeToElement<object?>(null);

    /// <summary>An item's values for the BlueSite columns; lookups whose item is not moved yet are left for the end.</summary>
    private async Task<Dictionary<string, JsonElement>> InputAsync(ListWork w, JsonElement fields, string siteId, List<(string, string, List<string>, bool)> later, CancellationToken ct)
    {
        var input = new Dictionary<string, JsonElement>();
        foreach (var m in w.Columns)
        {
            var key = m.Column.Key;
            if (m.Kind.StartsWith("lookup:", StringComparison.Ordinal))
            {
                if (fields.ValueKind != JsonValueKind.Object) continue;
                var has = fields.TryGetProperty(m.SourceName, out var v) && v.ValueKind == JsonValueKind.Array;
                var lookupId = fields.TryGetProperty(m.SourceName + "LookupId", out var lid) && lid.ValueKind is JsonValueKind.String or JsonValueKind.Number ? lid.ToString() : null;
                var ids = has
                    ? v.EnumerateArray().Select(x => x.TryGetProperty("LookupId", out var l) ? l.ToString() : "").Where(x => x.Length > 0).ToList()
                    : lookupId is not null && lookupId != "0" ? [lookupId] : [];
                if (ids.Count > 0) later.Add((key, m.Kind["lookup:".Length..], ids, m.Multi)); // filled in at the end
                continue;
            }
            input[key] = await ValueAsync(m.Kind, m.Multi, m.SourceName, m.Column.Name, fields, siteId, w.Problem, ct);
        }
        return input;
    }

    /// <summary>
    /// A SharePoint field's value for a BlueSite column of the given kind (see <see cref="TypeOf"/>); JSON null when empty. Shared by
    /// lists and libraries.
    /// </summary>
    public async Task<JsonElement> ValueAsync(string kind, bool multi, string sourceName, string columnName, JsonElement fields, string siteId, Action<string> problem,
        CancellationToken ct)
    {
        if (fields.ValueKind != JsonValueKind.Object) return None;
        var has = fields.TryGetProperty(sourceName, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
        var lookupId = fields.TryGetProperty(sourceName + "LookupId", out var lid) && lid.ValueKind is JsonValueKind.String or JsonValueKind.Number ? lid.ToString() : null;
        switch (kind)
        {
            case "person":
            {
                var emails = new List<string>();
                var unknown = 0;
                if (has && v.ValueKind == JsonValueKind.Array)
                    foreach (var p in v.EnumerateArray())
                    {
                        var email = Str(p, "Email");
                        if (email.Length == 0 && p.TryGetProperty("LookupId", out var pl) && pl.TryGetInt32(out var n)) email = (await SiteUsersAsync(siteId, ct)).GetValueOrDefault(n, "");
                        if (email.Length > 0) emails.Add(email);
                        else unknown++;
                    }
                else if (lookupId is not null && int.TryParse(lookupId, out var single))
                {
                    var email = (await SiteUsersAsync(siteId, ct)).GetValueOrDefault(single, "");
                    if (email.Length > 0) emails.Add(email);
                    else unknown++;
                }
                var ids = new List<string>();
                foreach (var e in emails)
                    if (await PersonAsync(e, ct) is { } g) ids.Add(g.ToString());
                    else unknown++;
                if (unknown > 0) problem($"Cột \"{columnName}\": {unknown} người không ghép được với người dùng BlueID — để trống.");
                return ids.Count == 0 ? None : multi ? JsonSerializer.SerializeToElement(ids) : JsonSerializer.SerializeToElement(ids[0]);
            }
            case "term":
                return !has ? None : JsonSerializer.SerializeToElement(v.ValueKind == JsonValueKind.Array
                    ? string.Join("; ", v.EnumerateArray().Select(t => Str(t, "Label")).Where(t => t.Length > 0))
                    : v.ValueKind == JsonValueKind.Object ? Str(v, "Label") : v.ToString());
            case "link":
                return !has ? None : JsonSerializer.SerializeToElement(v.ValueKind == JsonValueKind.Object ? Str(v, "Url") : v.ToString());
            case "number":
                return !has ? None : v.ValueKind == JsonValueKind.Number ? v.Clone() : ListImportExportHandlers.ParseNumber(v.ToString()) is { } number ? JsonSerializer.SerializeToElement(number) : None;
            case "bool":
                return !has ? None : v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.Clone() : ListImportExportHandlers.ParseBool(v.ToString()) is { } b ? JsonSerializer.SerializeToElement(b) : None;
            case "date":
                return has && v.ValueKind == JsonValueKind.String && v.TryGetDateTime(out var d)
                    ? JsonSerializer.SerializeToElement(d.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture)) : None;
            case "choices":
                return !has ? None : JsonSerializer.SerializeToElement(v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.ToString()).ToList() : [v.ToString()]);
            default:
                return !has ? None : JsonSerializer.SerializeToElement(v.ValueKind == JsonValueKind.Array ? string.Join("; ", v.EnumerateArray().Select(x => x.ToString())) : v.ToString());
        }
    }

    /// <summary>Lookups, once every list's items are in: source item ids → the BlueSite items made for them.</summary>
    private async Task FillDeferredAsync(List<Deferred> deferred, Site site, CancellationToken ct)
    {
        var zone = ListValues.Clock.ZoneOf(SiteJson.Read<SiteRegional>(site.Regional).TimeZone);
        foreach (var group in deferred.GroupBy(d => d.Item.Id))
        {
            var first = group.First();
            var w = first.List;
            var input = new Dictionary<string, JsonElement>();
            foreach (var d in group)
            {
                var targetSource = await db.M365Sources.AsNoTracking().FirstOrDefaultAsync(s => s.MigrationId == _run.Migration.Id && s.Kind == "list" && s.SourceId == d.TargetListSourceId, ct);
                var map = targetSource is null ? [] : await db.M365Items.AsNoTracking()
                    .Where(i => i.MigrationId == _run.Migration.Id && i.SourceRowId == targetSource.Id && i.Kind == "list_item" && d.SourceIds.Contains(i.SourceKey) && i.TargetId != null)
                    .ToDictionaryAsync(i => i.SourceKey, i => i.TargetId!.Value, ct);
                var ids = d.SourceIds.Where(map.ContainsKey).Select(s => map[s].ToString()).ToList();
                if (ids.Count < d.SourceIds.Count) w.Problem($"Mục \"{first.Item.Number}\" của \"{w.Name}\": {d.SourceIds.Count - ids.Count} giá trị tra cứu trỏ tới mục không chuyển được — bỏ.");
                if (ids.Count > 0) input[d.Key] = d.Multi ? JsonSerializer.SerializeToElement(ids) : JsonSerializer.SerializeToElement(ids[0]);
            }
            if (input.Count == 0) continue;
            var item = await db.ListItems.FirstAsync(i => i.Id == first.Item.Id, ct);
            var columns = await db.LibraryColumns.Where(c => c.LibraryId == w.Target!.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
            var context = new ListItemStore.Context(w.Target!, site, columns, new ListValues.Clock(clock.GetUtcNow().UtcDateTime, zone), _run.Actor, _run.ActorName, CanApprove: true);
            var updatedAt = item.UpdatedAt;
            store.Batch = true;
            try
            {
                await store.UpdateAsync(context, item, input, ct);
                item.UpdatedAt = updatedAt;
                await db.SaveChangesAsync(ct);
            }
            catch (AppException e)
            {
                w.Stats.Failed++;
                w.Problem($"Lỗi tra cứu: mục {first.Item.Number} của \"{w.Name}\" — {e.Message}");
                Discard();
            }
            finally { store.Batch = false; }
        }
    }

    /// <summary>Required, unique and indexed, now that the items are in (unique only when the values allow it).</summary>
    private async Task RulesAsync(ListWork w, CancellationToken ct)
    {
        var indexed = await db.LibraryColumns.CountAsync(c => c.LibraryId == w.Target!.Id && c.IsIndexed, ct);
        foreach (var (column, required, unique, index) in w.Rules)
        {
            column.Required = required && column.Type != ColumnType.Calculated;
            if (unique && column.Type is not (ColumnType.MultilineText or ColumnType.MultiChoice or ColumnType.Tags) && !column.Multi)
            {
                var duplicates = await db.Database.SqlQueryRaw<bool>(
                    $"SELECT EXISTS (SELECT 1 FROM lists.list_items WHERE tenant_id = {{1}} AND list_id = {{0}} AND deleted_at IS NULL AND values->>'{column.Key}' IS NOT NULL GROUP BY lower(values->>'{column.Key}') HAVING count(*) > 1) AS \"Value\"",
                    w.Target!.Id, db.TenantId).FirstAsync(ct);
                if (duplicates) w.Problem($"Cột \"{column.Name}\": có giá trị trùng — không bật \"không cho trùng\".");
                else column.Unique = true;
            }
            if ((index || column.Unique) && !column.IsIndexed)
            {
                if (indexed >= ListSchemaHandlers.MaxIndexes)
                {
                    w.Problem($"Cột \"{column.Name}\": đã đủ {ListSchemaHandlers.MaxIndexes} chỉ mục — không đánh chỉ mục.");
                    column.Unique = false;
                    continue;
                }
                column.IsIndexed = true;
                indexed++;
                await db.SaveChangesAsync(ct);
                await schema.CreateIndexAsync(w.Target!, column, ct);
            }
        }
        w.Rules.Clear();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Id in the site's hidden user list → email (person columns give the id only).</summary>
    private async Task<Dictionary<int, string>> SiteUsersAsync(string siteId, CancellationToken ct)
    {
        if (_siteUsers.TryGetValue(siteId, out var known)) return known;
        var users = _siteUsers[siteId] = [];
        try
        {
            await foreach (var page in graph.PagesAsync(_run.Session, $"/sites/{siteId}/lists/{Uri.EscapeDataString("User Information List")}/items?expand=fields", ct))
                foreach (var u in Values(page))
                    if (int.TryParse(Str(u, "id"), out var n) && u.TryGetProperty("fields", out var f) && Str(f, "EMail") is { Length: > 0 } email)
                        users[n] = email;
        }
        catch (M365GraphException e) when (e.IsForbidden || e.IsNotFound) { }
        return users;
    }

    private async Task<Guid?> PersonAsync(string email, CancellationToken ct)
    {
        var lower = email.Trim().ToLowerInvariant();
        if (_people.TryGetValue(lower, out var known)) return known;
        var hash = protector.Hash(lower);
        var id = await db.Users.AsNoTracking().Where(u => (u.Username.ToLower() == lower || u.EmailHash == hash) && !u.IsApp).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        _people[lower] = id;
        return id;
    }

    private async Task Record(M365Source source, string key, string kind, string path, Guid? target, string? tag, string status, CancellationToken ct, M365Item? row = null, string? note = null)
    {
        if (_run.Dry) return;
        row ??= await db.M365Items.FirstOrDefaultAsync(i => i.MigrationId == _run.Migration.Id && i.SourceRowId == source.Id && i.SourceKey == key, ct);
        if (row is null)
        {
            row = new M365Item { MigrationId = _run.Migration.Id, SourceRowId = source.Id, SourceKey = key };
            db.M365Items.Add(row);
        }
        row.Kind = kind;
        row.Path = path.Length > 2000 ? path[..2000] : path;
        row.TargetId = target;
        row.Tag = tag;
        row.Status = status;
        row.Note = note is { Length: > 1000 } ? note[..1000] : note;
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Drops what a failed save left tracked, so the next save does not carry it.</summary>
    private void Discard()
    {
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified).ToList())
            if (entry.Entity is not M365Source and not M365Migration and not M365Item)
                entry.State = entry.State == EntityState.Added ? EntityState.Detached : EntityState.Unchanged;
    }

    private static DateTime? DateOf(JsonElement e, string property) =>
        e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String && v.TryGetDateTime(out var d) ? d.ToUniversalTime() : null;

    private static bool Bool(JsonElement e, string property) => e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.True;

    private static IEnumerable<JsonElement> Values(JsonElement page) =>
        page.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static string Str(JsonElement e, string property) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
