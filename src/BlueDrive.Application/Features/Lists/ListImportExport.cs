using System.Globalization;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Reporting;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// Spec 6.4.1 "từ Excel/CSV (đoán kiểu cột, xem trước, chọn cột)" and 6.4.8 export by view / import into an existing list.

public sealed record ImportColumnGuess(string Header, ColumnType Type, IReadOnlyList<string> Samples, IReadOnlyList<string> Choices);

public sealed record ImportPreview(IReadOnlyList<ImportColumnGuess> Columns, int RowCount, IReadOnlyList<string> Notes);

public sealed record PreviewListImportCommand(string FileName, Stream Content) : IRequest<ImportPreview>;

/// <summary>A column of the file kept in the new list (renamed, retyped), one of them the title.</summary>
public sealed record ImportColumnChoice(string Header, string Name, ColumnType Type, bool IsTitle);

public sealed record CreateListFromFileCommand(Guid SiteId, string Title, string? Description, string FileName, Stream Content, IReadOnlyList<ImportColumnChoice> Columns)
    : IRequest<ImportResult>;

/// <summary>Adds items to an existing list: file header → column key.</summary>
public sealed record ImportListItemsCommand(Guid ListId, string FileName, Stream Content, IReadOnlyDictionary<string, string> Mapping) : IRequest<ImportResult>;

public sealed record ImportError(int Row, string Message);

public sealed record ImportResult(Guid ListId, int Imported, IReadOnlyList<ImportError> Errors);

public sealed record ExportListCommand(Guid ListId, Guid? ViewId, IReadOnlyList<ListFilter>? Filters, string? Search, string Format) : IRequest<ExportedFile>;

public sealed class ListImportExportHandlers(IAppDbContext db, ListAccess access, SiteAccess sites, ListSchema schema, ListItemStore store, IExcelReader excel,
    ITableExporter exporter, ISender mediator, IAuditLogger audit)
    : IRequestHandler<PreviewListImportCommand, ImportPreview>, IRequestHandler<CreateListFromFileCommand, ImportResult>, IRequestHandler<ImportListItemsCommand, ImportResult>,
      IRequestHandler<ExportListCommand, ExportedFile>
{
    public const int MaxRows = 50_000, MaxExportRows = 100_000, MaxErrors = 100;
    public const long MaxFileBytes = 20L * 1024 * 1024;

    // ------------------------------------------------------------------ reading files

    public sealed record Table(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyDictionary<string, string>> Rows);

    public async Task<Table> ReadAsync(string fileName, Stream content, CancellationToken ct)
    {
        var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length > MaxFileBytes) throw new AppException("Tệp nhập tối đa 20 MB.", 413);
        buffer.Position = 0;
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        Table table;
        if (ext == ".xlsx")
        {
            IReadOnlyList<ExcelRow> rows;
            try { rows = excel.Read(buffer); }
            catch (Exception e) when (e is not AppException and not OperationCanceledException) { throw new AppException("Không đọc được tệp Excel."); }
            var headers = rows.SelectMany(r => r.Cells.Keys).Where(h => h.Length > 0).Distinct().ToList();
            table = new Table(headers, rows.Select(r => (IReadOnlyDictionary<string, string>)r.Cells.ToDictionary(c => c.Key, c => c.Value.Trim())).ToList());
        }
        else if (ext is ".csv" or ".txt") table = Csv.Read(Encoding.UTF8.GetString(buffer.ToArray()));
        else throw new AppException("Chỉ nhập được tệp .xlsx hoặc .csv.", 415);
        if (table.Headers.Count == 0) throw new AppException("Tệp không có dòng tiêu đề cột.");
        if (table.Headers.Count > ListSchemaHandlers.MaxColumns) throw new AppException($"Tệp có quá {ListSchemaHandlers.MaxColumns} cột.");
        if (table.Rows.Count > MaxRows) throw new AppException($"Tệp có quá {MaxRows:N0} dòng.");
        return table;
    }

    public async Task<ImportPreview> Handle(PreviewListImportCommand cmd, CancellationToken ct)
    {
        var table = await ReadAsync(cmd.FileName, cmd.Content, ct);
        var guesses = table.Headers.Select(h => Guess(h, table.Rows.Select(r => r.GetValueOrDefault(h) ?? "").ToList())).ToList();
        var notes = new List<string>();
        if (!guesses.Any(g => g.Type == ColumnType.Text)) notes.Add("Không có cột văn bản nào: cột đầu tiên sẽ làm Tiêu đề.");
        return new ImportPreview(guesses, table.Rows.Count, notes);
    }

    /// <summary>Guesses a column type from its values: yes/no, numbers, dates, links, a few repeated values (choice), long text, text.</summary>
    public static ImportColumnGuess Guess(string header, IReadOnlyList<string> values)
    {
        var filled = values.Where(v => !string.IsNullOrWhiteSpace(v)).Take(2000).ToList();
        var samples = filled.Take(5).ToList();
        if (filled.Count == 0) return new ImportColumnGuess(header, ColumnType.Text, samples, []);
        ColumnType type;
        if (filled.All(v => ParseBool(v) is not null)) type = ColumnType.Boolean;
        else if (filled.All(v => ParseNumber(v) is not null)) type = ColumnType.Number;
        else if (filled.All(v => ParseDate(v) is not null)) type = ColumnType.DateTime;
        else if (filled.All(v => Uri.TryCreate(v.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https")) type = ColumnType.Link;
        else if (filled.Any(v => v.Contains('\n') || v.Length > 255)) type = ColumnType.MultilineText;
        else
        {
            var distinct = filled.Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            type = filled.Count >= 10 && distinct <= Math.Min(12, filled.Count / 3) ? ColumnType.Choice : ColumnType.Text;
        }
        var choices = type == ColumnType.Choice ? filled.Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCulture).ToList() : [];
        return new ImportColumnGuess(header, type, samples, choices);
    }

    public static bool? ParseBool(string v) => v.Trim().ToLowerInvariant() switch
    {
        "true" or "yes" or "có" or "co" or "đúng" or "x" or "1" => true,
        "false" or "no" or "không" or "khong" or "sai" or "0" => false,
        _ => null,
    };

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static decimal? ParseNumber(string v)
    {
        var s = v.Trim().Replace(" ", "").TrimEnd('%');
        if (s.Length == 0 || s.Length > 40) return null;
        if (decimal.TryParse(s, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var n)) return n;
        return decimal.TryParse(s, NumberStyles.Number, Vi, out n) ? n : null;
    }

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss",
        "dd/MM/yyyy", "d/M/yyyy", "dd/MM/yyyy HH:mm", "d/M/yyyy H:mm", "dd-MM-yyyy", "dd.MM.yyyy", "M/d/yyyy h:mm:ss tt", "M/d/yyyy",
    ];

    public static DateTime? ParseDate(string v)
    {
        var s = v.Trim();
        if (s.Length < 6 || s.Length > 30) return null;
        if (DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d)) return d;
        // Excel serials come as numbers only when the cell is formatted as a date; plain numbers stay numbers.
        return null;
    }

    // ------------------------------------------------------------------ create from a file, import into a list

    public async Task<ImportResult> Handle(CreateListFromFileCommand cmd, CancellationToken ct)
    {
        var (site, _) = await sites.LoadAsync(cmd.SiteId, ct);
        await sites.DemandWriteAsync(site, AccessRight.ManageLists, "Bạn không có quyền tạo danh sách trên site này.", ct);
        if (string.IsNullOrWhiteSpace(cmd.Title) || cmd.Title.Length > 255) throw new AppException("Vui lòng nhập tên danh sách (tối đa 255 ký tự).");
        var table = await ReadAsync(cmd.FileName, cmd.Content, ct);
        var chosen = cmd.Columns.Where(c => table.Headers.Contains(c.Header)).ToList();
        if (chosen.Count == 0) throw new AppException("Chọn ít nhất một cột của tệp.");
        var titleColumn = chosen.FirstOrDefault(c => c.IsTitle) ?? chosen[0];
        var list = await schema.CreateAsync(site, cmd.Title.Trim(), cmd.Description, ListTemplate.Custom, ct);
        var mapping = new Dictionary<string, string> { [titleColumn.Header] = ListTemplates.TitleKey };
        var title = schema.NewColumn(list, site, ListTemplates.TitleKey, string.IsNullOrWhiteSpace(titleColumn.Name) ? titleColumn.Header : titleColumn.Name.Trim(), ColumnType.Text, 0);
        title.Required = true;
        db.LibraryColumns.Add(title);
        var keys = new HashSet<string> { ListTemplates.TitleKey };
        var order = 1;
        foreach (var c in chosen.Where(c => c != titleColumn))
        {
            var name = string.IsNullOrWhiteSpace(c.Name) ? c.Header : c.Name.Trim();
            if (name.Length > 255) name = name[..255];
            var baseKey = ColumnValues.KeyOf(name);
            if (ListValues.IsSystem(baseKey) || baseKey == ListTemplates.TitleKey) baseKey = "cot_" + baseKey;
            var key = baseKey;
            for (var i = 2; keys.Contains(key); i++) key = $"{baseKey}_{i}";
            keys.Add(key);
            var type = c.Type is ColumnType.Text or ColumnType.MultilineText or ColumnType.Number or ColumnType.Currency or ColumnType.DateTime or ColumnType.Boolean
                or ColumnType.Choice or ColumnType.Link or ColumnType.Location ? c.Type : ColumnType.Text;
            var column = schema.NewColumn(list, site, key, name, type, order++);
            if (type == ColumnType.Choice)
            {
                column.Choices = table.Rows.Select(r => r.GetValueOrDefault(c.Header)?.Trim()).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(500).ToList();
                if (column.Choices.Count == 0) column.Type = ColumnType.Text;
            }
            if (type == ColumnType.Currency) column.Currency = "VND";
            db.LibraryColumns.Add(column);
            mapping[c.Header] = key;
        }
        db.LibraryViews.Add(new LibraryView
        {
            LibraryId = list.Id, WorkspaceId = site.SpaceId, Name = SiteJson.Read<SiteRegional>(site.Regional).Locale.StartsWith("vi") ? "Tất cả mục" : "All items",
            Columns = [.. mapping.Values.Take(12)], IsDefault = true, CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        var result = await ImportRowsAsync(list, site, table, mapping, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Import, ResourceType.List, list.Id, list.Title, site.SpaceId, new { file = cmd.FileName, result.Imported, errors = result.Errors.Count }), ct);
        return result;
    }

    public async Task<ImportResult> Handle(ImportListItemsCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        await access.DemandListAsync(list, AccessRight.AddItems, "Bạn không có quyền thêm mục vào danh sách này.", ct);
        var table = await ReadAsync(cmd.FileName, cmd.Content, ct);
        var columns = (await access.ColumnsAsync(list.Id, ct)).ToDictionary(c => c.Key);
        var mapping = cmd.Mapping.Where(m => table.Headers.Contains(m.Key) && columns.TryGetValue(m.Value, out var c) && c.Type != ColumnType.Calculated)
            .ToDictionary(m => m.Key, m => m.Value);
        if (mapping.Count == 0) throw new AppException("Ghép ít nhất một cột của tệp với một cột của danh sách.");
        var result = await ImportRowsAsync(list, site, table, mapping, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Import, ResourceType.List, list.Id, list.Title, site.SpaceId, new { file = cmd.FileName, result.Imported, errors = result.Errors.Count }), ct);
        return result;
    }

    /// <summary>Each row is an item through the item store (same rules as typing it); bad rows are skipped and reported (first 100).</summary>
    private async Task<ImportResult> ImportRowsAsync(SiteList list, Site site, Table table, IReadOnlyDictionary<string, string> mapping, CancellationToken ct)
    {
        var (rights, _) = await access.RightsAsync(list, ct);
        var uid = access.UserId;
        var name = await db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.FullName).FirstAsync(ct);
        var columns = await access.ColumnsAsync(list.Id, ct);
        var byKey = columns.ToDictionary(c => c.Key);
        var clock = await access.ClockAsync(site, ct);
        var context = new ListItemStore.Context(list, site, columns, clock, uid, name, rights.Has(AccessRight.ApproveItems));
        var people = await PeopleAsync(table, mapping, byKey, ct);
        var lookups = await LookupTitlesAsync(columns, ct);
        store.Batch = true;
        var errors = new List<ImportError>();
        var imported = 0;
        var rowNumber = 1;
        foreach (var row in table.Rows)
        {
            rowNumber++;
            var values = new Dictionary<string, JsonElement>();
            try
            {
                foreach (var (header, key) in mapping)
                {
                    var text = row.GetValueOrDefault(header)?.Trim() ?? "";
                    if (text.Length == 0) continue;
                    values[key] = Convert(byKey[key], text, clock, people, lookups);
                }
                await store.CreateAsync(context, values, ct);
                imported++;
            }
            catch (AppException e)
            {
                db.ChangeTracker.Clear();
                if (errors.Count < MaxErrors) errors.Add(new ImportError(rowNumber, e.Message));
            }
        }
        await store.RecountAsync(list.Id, ct);
        return new ImportResult(list.Id, imported, errors);
    }

    /// <summary>A cell as the JSON value of its column (dates are the site's local time).</summary>
    public static JsonElement Convert(LibraryColumn c, string text, ListValues.Clock clock, IReadOnlyDictionary<string, Guid> people, IReadOnlyDictionary<Guid, Dictionary<string, Guid>> lookups)
    {
        string Fail(string why) => throw new AppException($"Cột \"{c.Name}\": {why} (\"{(text.Length > 50 ? text[..50] + "…" : text)}\").");
        switch (c.Type)
        {
            case ColumnType.Number or ColumnType.Currency or ColumnType.Rating:
                return JsonSerializer.SerializeToElement(ParseNumber(text) ?? decimal.Parse(Fail("không phải số")));
            case ColumnType.Boolean:
                return JsonSerializer.SerializeToElement(ParseBool(text) ?? bool.Parse(Fail("không phải Có/Không")));
            case ColumnType.DateTime:
                if (ParseDate(text) is not { } d) return JsonSerializer.SerializeToElement(Fail("không phải ngày"));
                var utc = text.EndsWith('Z') ? DateTime.SpecifyKind(d.ToUniversalTime(), DateTimeKind.Utc) : clock.Utc(d);
                return JsonSerializer.SerializeToElement(utc.ToString("O", CultureInfo.InvariantCulture));
            case ColumnType.Choice:
                return JsonSerializer.SerializeToElement(c.Choices.FirstOrDefault(x => x.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? text);
            case ColumnType.MultiChoice or ColumnType.Tags:
                return JsonSerializer.SerializeToElement(text.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(v => c.Choices.FirstOrDefault(x => x.Equals(v, StringComparison.OrdinalIgnoreCase)) ?? v).ToList());
            case ColumnType.Person:
            {
                var ids = text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(p => people.TryGetValue(p.ToLowerInvariant(), out var g) ? g.ToString() : Fail("không tìm thấy người dùng")).ToList();
                return c.Multi ? JsonSerializer.SerializeToElement(ids) : JsonSerializer.SerializeToElement(ids[0]);
            }
            case ColumnType.Lookup:
            {
                var titles = lookups.GetValueOrDefault(c.Id) ?? [];
                var ids = text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(t => titles.TryGetValue(t.ToLowerInvariant(), out var g) ? g.ToString() : Fail("không tìm thấy mục tra cứu")).ToList();
                return c.Multi ? JsonSerializer.SerializeToElement(ids) : JsonSerializer.SerializeToElement(ids[0]);
            }
            default:
                return JsonSerializer.SerializeToElement(text);
        }
    }

    /// <summary>People named in person columns, by user name or full name (lower case).</summary>
    private async Task<Dictionary<string, Guid>> PeopleAsync(Table table, IReadOnlyDictionary<string, string> mapping, IReadOnlyDictionary<string, LibraryColumn> columns, CancellationToken ct)
    {
        var names = mapping.Where(m => columns[m.Value].Type == ColumnType.Person)
            .SelectMany(m => table.Rows.Select(r => r.GetValueOrDefault(m.Key) ?? ""))
            .SelectMany(v => v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Select(v => v.ToLowerInvariant()).Distinct().Take(5000).ToList();
        if (names.Count == 0) return [];
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && (names.Contains(u.Username.ToLower()) || names.Contains(u.FullName.ToLower())))
            .Select(u => new { u.Id, u.Username, u.FullName }).ToListAsync(ct);
        var map = new Dictionary<string, Guid>();
        foreach (var u in users)
        {
            map.TryAdd(u.Username.ToLowerInvariant(), u.Id);
            map.TryAdd(u.FullName.ToLowerInvariant(), u.Id);
        }
        return map;
    }

    /// <summary>Titles of the items each lookup column can point to (lists the importer can open).</summary>
    private async Task<Dictionary<Guid, Dictionary<string, Guid>>> LookupTitlesAsync(IReadOnlyList<LibraryColumn> columns, CancellationToken ct)
    {
        var result = new Dictionary<Guid, Dictionary<string, Guid>>();
        foreach (var c in columns.Where(c => c.Type == ColumnType.Lookup && c.LookupListId is not null))
        {
            var target = await db.Lists.AsNoTracking().FirstOrDefaultAsync(l => l.Id == c.LookupListId && l.DeletedAt == null, ct);
            if (target is null || !(await access.RightsOrNoneAsync(target, ct)).Rights.Has(AccessRight.ViewItems)) continue;
            var shown = c.LookupColumn ?? ListTemplates.TitleKey;
            var rows = await db.ListItems.AsNoTracking().Where(i => i.ListId == target.Id && i.DeletedAt == null).Select(i => new { i.Id, i.Number, i.Values }).Take(MaxRows).ToListAsync(ct);
            var map = new Dictionary<string, Guid>();
            foreach (var r in rows)
            {
                using var doc = JsonDocument.Parse(r.Values);
                var title = shown == "id" ? r.Number.ToString() : doc.RootElement.TryGetProperty(shown, out var v) ? v.ToString() : null;
                if (title is not null) map.TryAdd(title.ToLowerInvariant(), r.Id);
            }
            result[c.Id] = map;
        }
        return result;
    }

    // ------------------------------------------------------------------ export

    public async Task<ExportedFile> Handle(ExportListCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        await access.RightsAsync(list, ct);
        var columns = (await access.ColumnsAsync(list.Id, ct)).ToDictionary(c => c.Key);
        var view = cmd.ViewId is { } vid
            ? await db.LibraryViews.AsNoTracking().FirstOrDefaultAsync(v => v.Id == vid && v.LibraryId == list.Id && (v.OwnerUserId == null || v.OwnerUserId == access.UserId), ct)
            : await db.LibraryViews.AsNoTracking().Where(v => v.LibraryId == list.Id && v.OwnerUserId == null).OrderByDescending(v => v.IsDefault).FirstOrDefaultAsync(ct);
        var keys = (view?.Columns ?? [ListTemplates.TitleKey]).Where(k => columns.ContainsKey(k) || ListValues.IsSystem(k)).ToList();
        var clock = await access.ClockAsync(site, ct);
        var rows = new List<IReadOnlyList<string?>>();
        string? cursor = null;
        var capped = false;
        var page = 1;
        while (true)
        {
            // The same query as the screen (filters, search, trimming): the file holds what the person sees.
            var result = await mediator.Send(new ListItemsQuery(list.Id, view?.Id, cmd.Filters, null, null, cmd.Search, cursor, page, ListQuery.MaxPageSize,
                IncludeTotal: false, NoGroups: true), ct);
            foreach (var item in result.Items)
            {
                if (rows.Count >= MaxExportRows) { capped = true; break; }
                rows.Add(keys.Select(k => Display(k, item, columns, result, clock)).ToList());
            }
            if (capped || result.NextCursor is null) break;
            cursor = result.NextCursor;
            page++;
        }
        var headers = keys.Select(k => columns.TryGetValue(k, out var c) ? c.Name : ListValues.SystemFields[k]).ToList();
        var who = await db.Users.AsNoTracking().Where(u => u.Id == access.UserId).Select(u => u.FullName).FirstAsync(ct);
        var filter = capped ? $"Đã cắt ở {MaxExportRows:N0} dòng đầu (danh sách có nhiều mục hơn) — thêm bộ lọc để xuất phần còn lại." : view?.Name;
        await audit.LogAsync(new AuditEntry(AuditAction.Export, ResourceType.List, list.Id, list.Title, site.SpaceId, new { rows = rows.Count, capped, format = cmd.Format }), ct);
        var safeName = string.Concat(list.Title.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        if (cmd.Format.Equals("csv", StringComparison.OrdinalIgnoreCase))
        {
            var csv = Csv.Write(headers, rows, capped ? filter : null);
            return new ExportedFile(csv, "text/csv; charset=utf-8", $"{safeName}.csv");
        }
        var file = await exporter.ExportAsync(new TableExport(list.Title, headers.Select(h => new ExportColumn(h)).ToList(), rows, filter, who), "xlsx", ct);
        return file with { FileName = $"{safeName}.xlsx" };
    }

    /// <summary>The text of a value as the list shows it: names of people, titles of lookups, dates in the site's time zone.</summary>
    public static string? Display(string key, ListItemDto item, IReadOnlyDictionary<string, LibraryColumn> columns, ListItemsPage page, ListValues.Clock clock)
    {
        switch (key)
        {
            case "id": return null;
            case "createdAt": return clock.Local(item.CreatedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            case "updatedAt": return item.ModifiedAt is { } m ? clock.Local(m).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;
            case "createdBy": return item.CreatedBy?.Name;
            case "updatedBy": return item.ModifiedBy?.Name;
            case "approval": return item.ApprovalStatus.ToString();
        }
        if (!item.Values.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        var c = columns[key];
        string One(JsonElement x) => c.Type switch
        {
            ColumnType.Person when Guid.TryParse(x.GetString(), out var g) => page.People.GetValueOrDefault(g, ""),
            ColumnType.Lookup when x.GetString() is { } id => page.Lookups.TryGetValue(id, out var l) && l.TryGetProperty(c.LookupColumn ?? ListTemplates.TitleKey, out var t) ? t.ToString() : "",
            ColumnType.DateTime when DateTime.TryParse(x.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
                => clock.Local(d) is var local && local.TimeOfDay == TimeSpan.Zero ? local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            ColumnType.Boolean => x.ValueKind == JsonValueKind.True ? "Có" : "Không",
            _ => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.ToString(),
        };
        if (c.Type == ColumnType.Calculated && c.ResultType == ColumnType.DateTime && v.ValueKind == JsonValueKind.String
            && DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var cd))
            return clock.Local(cd).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return v.ValueKind == JsonValueKind.Array ? string.Join("; ", v.EnumerateArray().Select(One)) : One(v);
    }
}

/// <summary>RFC 4180 CSV: quotes, doubled quotes, line breaks in quotes; the delimiter (comma, semicolon or tab) is found from the header line.</summary>
public static class Csv
{
    public static ListImportExportHandlers.Table Read(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var firstLine = text.Split('\n', 2)[0];
        var delimiter = new[] { ',', ';', '\t' }.OrderByDescending(d => firstLine.Count(ch => ch == d)).First();
        var records = new List<List<string>>();
        var field = new StringBuilder();
        var record = new List<string>();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else field.Append(ch);
                continue;
            }
            if (ch == '"' && field.Length == 0) quoted = true;
            else if (ch == delimiter) { record.Add(field.ToString()); field.Clear(); }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                record.Add(field.ToString());
                field.Clear();
                if (record.Count > 1 || record[0].Length > 0) records.Add(record);
                record = [];
                if (records.Count > ListImportExportHandlers.MaxRows + 1) throw new AppException($"Tệp có quá {ListImportExportHandlers.MaxRows:N0} dòng.");
            }
            else field.Append(ch);
        }
        if (field.Length > 0 || record.Count > 0)
        {
            record.Add(field.ToString());
            records.Add(record);
        }
        if (records.Count == 0) return new ListImportExportHandlers.Table([], []);
        var headers = new List<string>();
        foreach (var h in records[0].Select(h => h.Trim()))
        {
            var name = h.Length == 0 ? $"Cột {headers.Count + 1}" : h;
            for (var n = 2; headers.Contains(name); n++) name = $"{h} ({n})";
            headers.Add(name);
        }
        var rows = records.Skip(1).Select(r => (IReadOnlyDictionary<string, string>)headers.Select((h, i) => (h, v: i < r.Count ? r[i].Trim() : ""))
            .ToDictionary(x => x.h, x => x.v)).ToList();
        return new ListImportExportHandlers.Table(headers, rows);
    }

    public static byte[] Write(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string?>> rows, string? note)
    {
        static string Q(string? v)
        {
            v ??= "";
            // A leading = + - @ would run as a formula in Excel (CSV injection): prefix with an apostrophe.
            if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' && !decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) v = "'" + v;
            return v.IndexOfAny([',', '"', '\n', '\r', ';']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
        }
        var sb = new StringBuilder();
        sb.Append('﻿');
        sb.AppendLine(string.Join(",", headers.Select(Q)));
        foreach (var r in rows) sb.AppendLine(string.Join(",", r.Select(Q)));
        if (note is not null) sb.AppendLine(Q(note));
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}
