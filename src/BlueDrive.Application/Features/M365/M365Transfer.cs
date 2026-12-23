using BlueDrive.Application.Localization;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Features.Workspaces;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Application.Features.M365;

/// <summary>Figures of a run (dry or real), per source and in total.</summary>
public sealed class M365RunStats
{
    public int Folders { get; set; }
    public int Files { get; set; }
    public long Bytes { get; set; }
    public int Versions { get; set; }
    /// <summary>Already moved and unchanged at the source.</summary>
    public int Unchanged { get; set; }
    /// <summary>Changed at the source since the last run: a new version.</summary>
    public int Updated { get; set; }
    public int Renamed { get; set; }
    public int Failed { get; set; }
    /// <summary>Deleted at the source after a run: kept in BlueDrive, reported.</summary>
    public int DeletedAtSource { get; set; }
    public int HashMismatches { get; set; }
    public int RangeRetries { get; set; }
    public int Columns { get; set; }
    public int Items { get; set; }
    /// <summary>List items with attachments (not readable through Graph, reported).</summary>
    public int Attachments { get; set; }
    public int Pages { get; set; }
    public int News { get; set; }

    public void Add(M365RunStats o)
    {
        Folders += o.Folders; Files += o.Files; Bytes += o.Bytes; Versions += o.Versions; Unchanged += o.Unchanged; Updated += o.Updated;
        Renamed += o.Renamed; Failed += o.Failed; DeletedAtSource += o.DeletedAtSource; HashMismatches += o.HashMismatches; RangeRetries += o.RangeRetries;
        Columns += o.Columns; Items += o.Items; Attachments += o.Attachments; Pages += o.Pages; News += o.News;
    }
}

/// <summary>Where a run left things: the totals, the sites created, the problems (renames, failures) — the start of the report.</summary>
public sealed record M365RunResult(bool DryRun, DateTime StartedAt, DateTime FinishedAt, M365RunStats Totals, List<M365RunSource> Sources, [property: Localized] List<string> Notes, int Throttled);

public sealed record M365RunSource(string Kind, [property: Localized] string Name, [property: Localized] string Target, M365RunStats Stats, [property: Localized] List<string> Problems);

/// <summary>Queues a dry run or a run (spec 3, steps 3 and 4).</summary>
public sealed record StartM365RunCommand(Guid Id, bool DryRun) : IRequest<M365MigrationDto>;

/// <summary>The run itself, in the Worker.</summary>
public sealed record RunM365TransferCommand(Guid MigrationId, bool DryRun) : IRequest<Unit>;

public sealed class StartM365RunHandler(IAppDbContext db, ICurrentUser me, IPermissionService perms, IM365Queue queue, TimeProvider clock)
    : IRequestHandler<StartM365RunCommand, M365MigrationDto>
{
    public async Task<M365MigrationDto> Handle(StartM365RunCommand cmd, CancellationToken ct)
    {
        if (!await perms.HasAsync(me.RequireUserId(), Security.Perm.SiteAdmin, ct)) throw new ForbiddenException("Chỉ quản trị BlueSite được chuyển dữ liệu từ Microsoft 365.");
        var m = await db.M365Migrations.FirstOrDefaultAsync(x => x.Id == cmd.Id, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển.");
        if (m.Status is "scanning" or "dry_running" or "running") throw new ConflictException("Lượt chuyển đang chạy.");
        m.Status = cmd.DryRun ? "dry_running" : "running";
        m.Progress = 0;
        m.Error = null;
        m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        queue.EnqueueTransfer(m.Id, cmd.DryRun);
        return M365Handlers.ToDto(m);
    }
}

/// <summary>
/// Moves the libraries of the chosen sites and the chosen OneDrives (spec 3, step 4; 4.2). Each drive is read by a delta pass, its position
/// saved after every page; each object moved has an <see cref="M365Item"/> row, so a second run skips what is unchanged and a failed one
/// resumes. A dry run walks the same pages and writes nothing to BlueDrive.
/// </summary>
public sealed class RunM365TransferHandler(IAppDbContext db, IM365Graph graph, ISensitiveDataProtector protector, ISettingsService settings, SiteProvisioner sites,
    IFileContentService content, IFileTypeInspector types, QuotaService quota, Libraries.Libraries libraries, IBackgroundJobs jobs, IMalwareScanPolicy scan,
    IAuditLogger audit, M365Lists lists, M365Pages sitePages, M365Permissions permissions, Lists.ListSchema listSchema, TimeProvider clock, ILogger<RunM365TransferHandler> logger)
    : IRequestHandler<RunM365TransferCommand, Unit>
{
    private const int ProblemsShown = 200;
    private const string Select = "$select=id,name,folder,file,size,deleted,root,parentReference,cTag,lastModifiedDateTime,lastModifiedBy";

    private M365Migration _m = null!;
    private M365Session _session = null!;
    private M365RunContext _run = null!;
    private M365MigrationOptions _options = new();
    private bool _dry;
    private Guid _actor;
    private string _actorName = "";

    public async Task<Unit> Handle(RunM365TransferCommand cmd, CancellationToken ct)
    {
        _m = await db.M365Migrations.FirstOrDefaultAsync(x => x.Id == cmd.MigrationId, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển.");
        _dry = cmd.DryRun;
        _actor = _m.CreatedBy;
        _actorName = await db.Users.AsNoTracking().Where(u => u.Id == _actor).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? "";
        _options = JsonSerializer.Deserialize<M365MigrationOptions>(_m.OptionsJson, M365Handlers.Json) ?? new M365MigrationOptions();
        var scope = JsonSerializer.Deserialize<M365Scope>(_m.ScopeJson, M365Handlers.Json) ?? new M365Scope([], []);
        var started = clock.GetUtcNow().UtcDateTime;
        var notes = new List<string>();
        var results = new List<M365RunSource>();
        try
        {
            var connection = await db.M365Connections.AsNoTracking().FirstAsync(c => c.Id == _m.ConnectionId, ct);
            _session = M365Credentials.Session(connection, protector);
            _run = new M365RunContext(_m, _session, _dry, _actor, _actorName);
            lists.Begin(_run);

            var work = new List<(M365Source Source, Guid Workspace, Guid? Root, string Target)>();
            var siteTargets = new List<(M365SiteRef Source, Site? Target)>();
            for (var i = 0; i < scope.Sites.Count; i++)
            {
                var site = scope.Sites[i];
                var target = await TargetSiteAsync(site, notes, ct);
                if (!_dry && target is not null && site.TargetSiteId != target.Id)
                {
                    scope.Sites[i] = site with { TargetSiteId = target.Id };
                    _m.ScopeJson = JsonSerializer.Serialize(scope, M365Handlers.Json);
                    await db.SaveChangesAsync(ct);
                }
                siteTargets.Add((scope.Sites[i], target));
                // The site's default library ("Documents") goes to the BlueSite site's default library; the others to libraries of the same name.
                var defaultDrive = await DefaultDriveAsync(site.Id, ct);
                await foreach (var page in graph.PagesAsync(_session, $"/sites/{Uri.EscapeDataString(site.Id)}/drives?$select=id,name", ct))
                    foreach (var d in Values(page))
                    {
                        var name = Str(d, "name");
                        var driveId = d.GetProperty("id").GetString()!;
                        var isDefault = driveId == defaultDrive;
                        var source = await SourceAsync("drive", site.Id, driveId, $"{site.Name} / {name}", ct);
                        if (target is null) work.Add((source, Guid.Empty, null, $"site mới \"{site.Name}\" / {(isDefault ? "thư viện mặc định" : name)}"));
                        else if (isDefault) work.Add((source, target.SpaceId, null, $"site /sites/{target.UrlAlias} / thư viện mặc định"));
                        else
                        {
                            var library = await LibraryAsync(target.SpaceId, name, ct);
                            work.Add((source, target.SpaceId, library, $"site /sites/{target.UrlAlias} / {name}"));
                        }
                    }
            }
            foreach (var upn in scope.OneDrives)
            {
                var person = await PersonAsync(upn, ct);
                if (person is null)
                {
                    notes.Add($"OneDrive {upn}: không ghép được với người dùng BlueID nào — không chuyển.");
                    continue;
                }
                string driveId;
                try
                {
                    driveId = (await graph.GetAsync(_session, $"/users/{Uri.EscapeDataString(upn)}/drive?$select=id", ct)).GetProperty("id").GetString()!;
                }
                catch (M365GraphException e) when (e.IsNotFound || e.IsForbidden)
                {
                    notes.Add($"OneDrive {upn}: {(e.IsNotFound ? "không có OneDrive." : "ứng dụng không có quyền đọc OneDrive (Files.Read.All).")}");
                    continue;
                }
                var source = await SourceAsync("drive", null, driveId, $"OneDrive {upn}", ct);
                var drive = _dry ? null : await WorkspaceProvisioning.EnsurePersonalWorkspaceAsync(db, settings, person, ct);
                if (drive is not null) await db.SaveChangesAsync(ct);
                work.Add((source, drive?.Id ?? Guid.Empty, null, $"Drive của tôi — {person.FullName}"));
            }

            for (var i = 0; i < work.Count; i++)
            {
                var (source, workspace, root, target) = work[i];
                var columnNotes = source.SiteId is not null ? await LibraryColumnsAsync(source, workspace, root, ct) : [];
                var (driveStats, problems) = await DriveAsync(source, workspace, root, ct);
                problems.InsertRange(0, columnNotes);
                results.Add(new M365RunSource("drive", source.Name, target, driveStats, problems));
                _m.Progress = Math.Min(99, (i + 1) * 100 / (work.Count + siteTargets.Count));
                _m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(ct);
            }
            var run = _run;
            for (var i = 0; i < siteTargets.Count; i++)
            {
                var (siteSource, siteTarget) = siteTargets[i];
                var listResults = await lists.MoveAsync(run, siteSource, siteTarget, ct);
                results.AddRange(listResults);
                results.Add(await sitePages.MoveAsync(run, siteSource, siteTarget, ct));
                if (siteTarget is not null && !_dry) await NavigationAsync(siteTarget, work.Where(w => w.Workspace == siteTarget.SpaceId).Select(w => w.Root), ct);
                _m.Progress = Math.Min(99, (work.Count + i + 1) * 100 / (work.Count + siteTargets.Count));
                _m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(ct);
            }
            _m.Status = _dry ? "dry_run_done" : "completed";
            _m.Error = null;
        }
        catch (Exception e) when (e is AppException or M365GraphException)
        {
            logger.LogWarning("Chuyển Microsoft 365 {Migration} dừng: {Message}", _m.Id, e.Message);
            _m.Status = "failed";
            _m.Error = e.Message;
        }
        var totals = new M365RunStats();
        foreach (var r in results) totals.Add(r.Stats);
        var result = new M365RunResult(_dry, started, clock.GetUtcNow().UtcDateTime, totals, results, notes, _session?.Throttled ?? 0);
        var stats = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(_m.StatsJson, M365Handlers.Json) ?? [];
        stats[_dry ? "dryRun" : "lastRun"] = JsonSerializer.SerializeToElement(result, M365Handlers.Json);
        _m.StatsJson = JsonSerializer.Serialize(stats, M365Handlers.Json);
        _m.Progress = 100;
        _m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        if (!_dry && _m.Status == "completed") _m.FinishedAt = _m.UpdatedAt;
        await db.SaveChangesAsync(ct);
        if (!_dry)
            await audit.LogAsync(new AuditEntry(AuditAction.Upload, ResourceId: _m.Id, ResourceName: $"Chuyển dữ liệu Microsoft 365 \"{_m.Name}\"",
                Detail: new { entity = "m365_migration", totals.Files, totals.Folders, totals.Bytes, totals.Failed, status = _m.Status }, UserId: _actor), ct);
        return Unit.Value;
    }

    /// <summary>The BlueSite site a SharePoint site goes to: the one made by an earlier run, or a new one (alias from the address).</summary>
    private async Task<Site?> TargetSiteAsync(M365SiteRef source, List<string> notes, CancellationToken ct)
    {
        if (source.TargetSiteId is { } existing && await db.Sites.FirstOrDefaultAsync(s => s.Id == existing, ct) is { } site) return site;
        var segments = new Uri(source.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var wanted = Alias(segments.LastOrDefault() ?? source.Name);
        var alias = wanted;
        for (var n = 2; await sites.TakenAsync(alias, null, ct); n++) alias = $"{wanted}-{n}";
        if (alias != wanted) notes.Add($"Site \"{source.Name}\": địa chỉ \"{wanted}\" đã có, dùng \"{alias}\".");
        if (_dry)
        {
            notes.Add($"Sẽ tạo site \"{source.Name}\" ở /sites/{alias}.");
            return null;
        }
        var language = (await settings.GetAsync("bluesite.default_language", "vi")) is { Length: > 0 } l ? l : "vi";
        var created = await sites.CreateAsync(new SiteProvisioner.Input(SiteType.Team, source.Name.Length > 0 ? source.Name : alias, alias,
            $"Chuyển từ SharePoint: {source.Url}", SitePrivacy.Private, null, language, "SE Asia Standard Time", null, _actor, [], [], null), ct);
        notes.Add($"Đã tạo site \"{source.Name}\" ở /sites/{created.UrlAlias}; chủ sở hữu: {_actorName} (thành viên nhóm SharePoint không đọc được qua Graph).");
        return created;
    }

    private static string Alias(string text)
    {
        var plain = new string(text.Normalize(System.Text.NormalizationForm.FormD).Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray())
            .Replace('đ', 'd').Replace('Đ', 'D').ToLowerInvariant();
        var alias = new string(plain.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (alias.Contains("--")) alias = alias.Replace("--", "-");
        return alias.Length < 3 ? $"site-{alias}".TrimEnd('-') : alias.Length > 50 ? alias[..50].TrimEnd('-') : alias;
    }

    private sealed record LibraryField(string SourceName, LibraryColumn? Column, string Kind, bool Multi);

    /// <summary>SharePoint library columns that do not move as columns: system ones, and Title / description that are the file's own.</summary>
    private static readonly HashSet<string> LibrarySystemColumns = ["FileLeafRef", "LinkFilename", "LinkFilenameNoMenu", "FileSizeDisplay", "CheckoutUser", "_CheckinComment",
        "SelectTitle", "ParentVersionString", "ParentLeafName", "_CopySource", "_ModerationStatus", "_ModerationComments", "MediaServiceImageTags"];

    private readonly Dictionary<string, List<LibraryField>> _libraryColumns = [];

    /// <summary>
    /// The library's own columns (spec 4.2): each becomes a column of the BlueSite library (the same type mapping as lists); Title and the
    /// description fill the file's title and description. Lookups in libraries are reported, not moved. Content types are not moved (their
    /// columns are).
    /// </summary>
    private async Task<List<string>> LibraryColumnsAsync(M365Source source, Guid workspace, Guid? root, CancellationToken ct)
    {
        var notes = new List<string>();
        var fields = new List<LibraryField>();
        _libraryColumns[source.SourceId] = fields;
        List<JsonElement> listed = [];
        try
        {
            await foreach (var page in graph.PagesAsync(_session, $"/drives/{Uri.EscapeDataString(source.SourceId)}/list/columns", ct)) listed.AddRange(Values(page));
        }
        catch (M365GraphException e) when (e.IsNotFound || e.IsForbidden)
        {
            return notes;
        }
        var libraryId = _dry ? Guid.Empty : (await libraries.ForAsync(workspace, root, ct)).Id;
        var existing = _dry ? [] : await db.LibraryColumns.Where(c => c.LibraryId == libraryId && c.OwnerKind == ColumnOwnerKind.Library).ToListAsync(ct);
        foreach (var c in listed)
        {
            var name = Str(c, "name");
            var display = Str(c, "displayName") is { Length: > 0 } d ? d : name;
            if (name is "Title" or "_ExtendedDescription")
            {
                fields.Add(new LibraryField(name, null, name, false));
                continue;
            }
            var hidden = c.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True;
            var readOnly = c.TryGetProperty("readOnly", out var ro) && ro.ValueKind == JsonValueKind.True;
            if (hidden || M365Lists.SkippedColumns.Contains(name) || LibrarySystemColumns.Contains(name) || Str(c, "columnGroup") == "_Hidden"
                || readOnly && !c.TryGetProperty("calculated", out _)) continue;
            var typed = M365Lists.TypeOf(c, out var skipped);
            if (typed is null || typed.Value.Type == ColumnType.Lookup)
            {
                notes.Add($"Cột thư viện \"{display}\" không chuyển ({skipped ?? "tra cứu trong thư viện"}).");
                continue;
            }
            var (type, kind, multi, note) = typed.Value;
            if (note is not null) notes.Add($"Cột thư viện \"{display}\": {note}.");
            var column = existing.FirstOrDefault(x => x.Name == display && x.Type == type);
            if (column is null && !_dry)
            {
                var baseKey = ColumnValues.KeyOf(display) is { Length: > 0 } k ? k : "cot";
                var key = baseKey;
                for (var i = 2; existing.Any(x => x.Key == key); i++) key = $"{baseKey}_{i}";
                column = new LibraryColumn
                {
                    LibraryId = libraryId, WorkspaceId = workspace, OwnerKind = ColumnOwnerKind.Library, Key = key, Name = display, Type = type, Multi = multi,
                    SortOrder = existing.Count == 0 ? 1 : existing.Max(x => x.SortOrder) + 1, Description = note ?? (Str(c, "description") is { Length: > 0 } desc ? desc : null),
                };
                if (c.TryGetProperty("choice", out var ch) && ch.TryGetProperty("choices", out var choices))
                    column.Choices = [.. choices.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).Distinct()];
                db.LibraryColumns.Add(column);
                existing.Add(column);
            }
            fields.Add(new LibraryField(name, column, kind, multi));
        }
        if (!_dry) await db.SaveChangesAsync(ct);
        return notes;
    }

    /// <summary>A file's values in the library's columns, from its list item.</summary>
    private async Task ColumnValuesAsync(M365Source source, string itemId, StoredFile file, List<LibraryField> columns, Action<string> problem, CancellationToken ct)
    {
        var item = await graph.GetAsync(_session, $"/drives/{Uri.EscapeDataString(source.SourceId)}/items/{Uri.EscapeDataString(itemId)}/listItem?expand=fields", ct);
        if (!item.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object) return;
        var siteId = Uri.EscapeDataString(source.SiteId ?? "");
        foreach (var f in columns)
        {
            if (f.Column is null)
            {
                var text = Str(fields, f.SourceName).Trim();
                if (f.SourceName == "Title") file.Title = text.Length == 0 ? null : text.Length > 500 ? text[..500] : text;
                else file.Description = text.Length == 0 ? null : text.Length > 4000 ? text[..4000] : text;
                continue;
            }
            var value = await lists.ValueAsync(f.Kind, f.Multi, f.SourceName, f.Column.Name, fields, siteId, problem, ct);
            var row = await db.FileColumnValues.FirstOrDefaultAsync(v => v.FileId == file.Id && v.ColumnId == f.Column.Id, ct);
            if (value.ValueKind == JsonValueKind.Null)
            {
                if (row is not null) db.FileColumnValues.Remove(row);
                continue;
            }
            try
            {
                var (json, text, number, date) = ColumnValues.Normalize(f.Column, value);
                row ??= db.FileColumnValues.Add(new FileColumnValue { FileId = file.Id, ColumnId = f.Column.Id }).Entity;
                row.Value = json;
                row.TextValue = text;
                row.NumberValue = number;
                row.DateValue = date;
            }
            catch (AppException e)
            {
                problem($"Cột \"{f.Column.Name}\" của tệp \"{file.Name}\": {e.Message}");
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<string?> DefaultDriveAsync(string siteId, CancellationToken ct)
    {
        try
        {
            return Str(await graph.GetAsync(_session, $"/sites/{Uri.EscapeDataString(siteId)}/drive?$select=id", ct), "id");
        }
        catch (M365GraphException e) when (e.IsNotFound) { return null; }
    }

    /// <summary>
    /// Graph does not read SharePoint navigation (decision Q1): the site's navigation gets a link to each library and list moved, once, after
    /// what the site already has.
    /// </summary>
    private async Task NavigationAsync(Site site, IEnumerable<Guid?> libraries, CancellationToken ct)
    {
        var order = await db.NavigationNodes.Where(n => n.SiteId == site.Id && n.Area == NavigationArea.Site && n.ParentId == null && n.DeletedAt == null).MaxAsync(n => (int?)n.SortOrder, ct) ?? 0;
        foreach (var library in libraries.OfType<Guid>().Distinct())
        {
            if (await db.NavigationNodes.AnyAsync(n => n.SiteId == site.Id && n.Area == NavigationArea.Site && n.TargetKind == NavigationTargetKind.Library && n.TargetId == library && n.DeletedAt == null, ct))
                continue;
            var name = await db.Folders.Where(f => f.Id == library).Select(f => f.Name).FirstAsync(ct);
            db.NavigationNodes.Add(new NavigationNode
            {
                Area = NavigationArea.Site, SiteId = site.Id, Title = name, TargetKind = NavigationTargetKind.Library, TargetId = library, SortOrder = ++order, TenantId = site.TenantId,
            });
        }
        await db.SaveChangesAsync(ct);
        var moved = await db.M365Sources.Where(s => s.MigrationId == _m.Id && s.Kind == "list" && s.TargetId != null).Select(s => s.TargetId!.Value).ToListAsync(ct);
        foreach (var list in await db.Lists.Where(l => l.SiteId == site.Id && moved.Contains(l.Id) && l.DeletedAt == null).ToListAsync(ct))
            await listSchema.SetNavigationAsync(site, list, true, ct);
    }

    /// <summary>The library of the site with that name (the default "Documents" of a site made by an earlier run), or a new one.</summary>
    private async Task<Guid?> LibraryAsync(Guid workspaceId, string name, CancellationToken ct)
    {
        var clean = M365Names.Clean(name).Name;
        if (await db.Folders.Where(f => f.WorkspaceId == workspaceId && f.ParentId == null && f.IsLibrary && !f.IsDeleted && f.Name == clean).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct)
            is { } found) return found;
        var library = await Libraries.Libraries.CreateFolderLibraryAsync(db, workspaceId, clean, clock, ct);
        await db.SaveChangesAsync(ct);
        return library.Id;
    }

    private async Task<M365Source> SourceAsync(string kind, string? siteId, string sourceId, string name, CancellationToken ct)
    {
        var s = await db.M365Sources.FirstOrDefaultAsync(x => x.MigrationId == _m.Id && x.Kind == kind && x.SourceId == sourceId, ct);
        if (s is not null || _dry) return s ?? new M365Source { MigrationId = _m.Id, Kind = kind, SiteId = siteId, SourceId = sourceId, Name = name };
        s = new M365Source { MigrationId = _m.Id, Kind = kind, SiteId = siteId, SourceId = sourceId, Name = name };
        db.M365Sources.Add(s);
        await db.SaveChangesAsync(ct);
        return s;
    }

    /// <summary>The BlueID person of a UPN: by sign-in name, then by email (the OneDrive owner's mail at Entra).</summary>
    private async Task<User?> PersonAsync(string upn, CancellationToken ct)
    {
        var lower = upn.ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == lower && !u.IsGuest && !u.IsApp, ct);
        if (user is not null) return user;
        var hash = protector.Hash(lower);
        user = await db.Users.FirstOrDefaultAsync(u => u.EmailHash == hash && !u.IsGuest && !u.IsApp, ct);
        if (user is not null) return user;
        try
        {
            var entra = await graph.GetAsync(_session, $"/users/{Uri.EscapeDataString(upn)}?$select=mail", ct);
            var mail = Str(entra, "mail").Trim().ToLowerInvariant();
            if (mail.Length == 0) return null;
            var mailHash = protector.Hash(mail);
            return await db.Users.FirstOrDefaultAsync(u => (u.Username.ToLower() == mail || u.EmailHash == mailHash) && !u.IsGuest && !u.IsApp, ct);
        }
        catch (M365GraphException) { return null; }
    }

    /// <summary>One drive: a delta pass from where the last run stopped (or the last complete pass), page by page.</summary>
    private async Task<(M365RunStats, List<string>)> DriveAsync(M365Source source, Guid workspace, Guid? root, CancellationToken ct)
    {
        var stats = new M365RunStats();
        var problems = new List<string>();
        void Problem(string text)
        {
            if (problems.Count < ProblemsShown) problems.Add(text);
        }
        var known = _dry ? [] : await db.M365Items.Where(i => i.MigrationId == _m.Id && i.SourceRowId == source.Id).ToDictionaryAsync(i => i.SourceKey, ct);
        // Source folder id → BlueDrive folder (null: the drive's top, i.e. the library or the personal drive's root).
        var folders = known.Values.Where(i => i.Kind == "folder" && i.Status != "failed").ToDictionary(i => i.SourceKey, i => i.TargetId);
        var paths = known.Values.Where(i => i.Kind == "folder").ToDictionary(i => i.SourceKey, i => i.Path);
        string? rootKey = known.Values.FirstOrDefault(i => i.Kind == "root")?.SourceKey;
        var driveId = Uri.EscapeDataString(source.SourceId);
        var url = (_dry ? null : source.NextLink ?? source.DeltaLink) ?? $"/drives/{driveId}/root/delta?{Select}";
        var waiting = new List<JsonElement>();
        while (true)
        {
            JsonElement page;
            try
            {
                page = await graph.GetAsync(_session, url, ct);
            }
            catch (M365GraphException e) when (e.Status == 410)
            {
                // The saved position expired: everything again; what was moved is recognised by its id and cTag.
                url = e.Location ?? $"/drives/{driveId}/root/delta?{Select}";
                source.NextLink = null;
                source.DeltaLink = null;
                continue;
            }
            waiting.AddRange(Values(page));
            // Delta does not promise parents before children: whatever's parent is not known yet waits for a later page.
            bool progress;
            do
            {
                progress = false;
                foreach (var item in waiting.ToList())
                {
                    var id = item.GetProperty("id").GetString()!;
                    if (item.TryGetProperty("root", out _))
                    {
                        rootKey = id;
                        folders[id] = root;
                        paths[id] = "";
                        if (!_dry && !known.ContainsKey(id)) known[id] = await RecordAsync(source, id, "root", "", root, null, 0, "done", null, ct);
                        waiting.Remove(item);
                        progress = true;
                        continue;
                    }
                    if (item.TryGetProperty("deleted", out _))
                    {
                        if (known.TryGetValue(id, out var gone) && gone.Status != "deleted_at_source")
                        {
                            stats.DeletedAtSource++;
                            Problem($"Đã xoá ở nguồn (giữ trong BlueDrive): {gone.Path}");
                            gone.Status = "deleted_at_source";
                            gone.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                            await db.SaveChangesAsync(ct);
                        }
                        waiting.Remove(item);
                        progress = true;
                        continue;
                    }
                    var parentId = item.TryGetProperty("parentReference", out var pr) && pr.TryGetProperty("id", out var pid) ? pid.GetString() : null;
                    if (parentId is null || !folders.TryGetValue(parentId, out var parentFolder)) continue;
                    var parentPath = paths.GetValueOrDefault(parentId, "");
                    try
                    {
                        Guid? node = item.TryGetProperty("folder", out _) ? await FolderAsync(source, item, id, workspace, parentFolder, parentPath, known, folders, paths, stats, Problem, ct)
                            : item.TryGetProperty("file", out _) ? await FileAsync(source, item, id, workspace, parentFolder, parentPath, known, stats, Problem, ct)
                            : null;
                        if (node is { } moved && _options.Permissions)
                            foreach (var note in await permissions.ApplyAsync(_run, source.SourceId, id, parentId, moved, workspace, $"{parentPath}/{Str(item, "name")}", ct))
                                Problem(note);
                    }
                    catch (Exception e) when (e is AppException or M365GraphException or IOException or HttpRequestException)
                    {
                        stats.Failed++;
                        var path = $"{parentPath}/{Str(item, "name")}";
                        Problem($"Lỗi: {path} — {e.Message}");
                        if (!_dry) await FailAsync(source, id, item.TryGetProperty("folder", out _) ? "folder" : "file", path, e.Message, known, ct);
                    }
                    waiting.Remove(item);
                    progress = true;
                }
            } while (progress && waiting.Count > 0);

            var next = page.TryGetProperty("@odata.nextLink", out var n) ? n.GetString() : null;
            var delta = page.TryGetProperty("@odata.deltaLink", out var d) ? d.GetString() : null;
            if (!_dry)
            {
                source.NextLink = next;
                if (delta is not null) source.DeltaLink = delta;
                source.Status = next is null ? "done" : "running";
                await db.SaveChangesAsync(ct);
            }
            if (next is null) break;
            url = next;
        }
        foreach (var orphan in waiting)
        {
            stats.Failed++;
            Problem($"Không tìm thấy thư mục cha của \"{Str(orphan, "name")}\" ở nguồn — bỏ qua.");
        }
        if (!_dry)
        {
            source.TargetId = root ?? (workspace == Guid.Empty ? null : workspace);
            source.StatsJson = JsonSerializer.Serialize(stats, M365Handlers.Json);
            await db.SaveChangesAsync(ct);
        }
        return (stats, problems);
    }

    /// <summary>The folder's BlueDrive id when it was made now; null when an earlier run made it.</summary>
    private async Task<Guid?> FolderAsync(M365Source source, JsonElement item, string id, Guid workspace, Guid? parent, string parentPath, Dictionary<string, M365Item> known,
        Dictionary<string, Guid?> folders, Dictionary<string, string> paths, M365RunStats stats, Action<string> problem, CancellationToken ct)
    {
        var sourceName = Str(item, "name");
        var path = $"{parentPath}/{sourceName}";
        if (known.TryGetValue(id, out var done) && done.Status != "failed")
        {
            folders[id] = done.TargetId;
            paths[id] = done.Path;
            return null;
        }
        var (clean, changed) = M365Names.Clean(sourceName);
        Guid? target = Guid.NewGuid();
        if (!_dry)
        {
            var folder = new Folder { WorkspaceId = workspace, ParentId = parent };
            folder.Name = await StorageNames.UniqueFolderNameAsync(db, workspace, parent, clean, folder.Id, ct);
            changed |= folder.Name != sourceName;
            folder.Path = StorageNames.FolderPath(parent is { } p ? await db.Folders.FirstAsync(f => f.Id == p, ct) : null, folder.Id);
            db.Folders.Add(folder);
            await db.SaveChangesAsync(ct);
            target = folder.Id;
            if (changed) problem($"Đổi tên: {path} → {folder.Name}");
            var row = await RecordAsync(source, id, "folder", path, target, null, 0, changed ? "renamed" : "done", changed ? folder.Name : null, ct, done);
            known[id] = row;
        }
        else if (changed) problem($"Sẽ đổi tên: {path} → {clean}");
        if (changed) stats.Renamed++;
        stats.Folders++;
        folders[id] = target;
        paths[id] = path;
        return target;
    }

    /// <summary>The file's BlueDrive id when it was moved or updated now (empty in a dry run); null when unchanged.</summary>
    private async Task<Guid?> FileAsync(M365Source source, JsonElement item, string id, Guid workspace, Guid? parent, string parentPath, Dictionary<string, M365Item> known,
        M365RunStats stats, Action<string> problem, CancellationToken ct)
    {
        var sourceName = Str(item, "name");
        var path = $"{parentPath}/{sourceName}";
        var tag = Str(item, "cTag");
        var size = item.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var s) ? s : 0;
        var hash = item.GetProperty("file").TryGetProperty("hashes", out var hs) && hs.TryGetProperty("quickXorHash", out var q) ? q.GetString() : null;
        known.TryGetValue(id, out var before);
        if (before is { Status: "done" or "renamed" } && before.Tag == tag)
        {
            stats.Unchanged++;
            return null;
        }
        var (clean, changed) = M365Names.Clean(sourceName);
        if (_dry)
        {
            stats.Files++;
            stats.Bytes += size;
            if (changed)
            {
                stats.Renamed++;
                problem($"Sẽ đổi tên: {path} → {clean}");
            }
            return Guid.Empty;
        }
        var modified = item.TryGetProperty("lastModifiedDateTime", out var lm) && lm.TryGetDateTime(out var at) ? at.ToUniversalTime() : clock.GetUtcNow().UtcDateTime;
        var by = item.TryGetProperty("lastModifiedBy", out var lb) && lb.TryGetProperty("user", out var lu) ? Str(lu, "displayName") : "";
        var contentPath = $"/drives/{Uri.EscapeDataString(source.SourceId)}/items/{Uri.EscapeDataString(id)}/content";
        await quota.EnsureAvailableAsync(workspace, size, ct);

        StoredFile? file = before?.TargetId is { } existing && before.Status != "failed" ? await db.Files.FirstOrDefaultAsync(f => f.Id == existing && !f.IsDeleted, ct) : null;
        var isNew = file is null;
        if (file is null)
        {
            var info = types.FromName(clean);
            file = new StoredFile
            {
                WorkspaceId = workspace, FolderId = parent, Name = await StorageNames.UniqueFileNameAsync(db, workspace, parent, clean, null, ct),
                Extension = info.Extension, MimeType = info.MimeType, MediaType = info.MediaType, ApprovalStatus = ApprovalStatus.Approved,
                UploaderOrganizationId = await db.Users.Where(u => u.Id == _actor).Select(u => u.OrganizationId).FirstOrDefaultAsync(ct),
            };
            changed |= file.Name != sourceName;
        }

        var next = isNew ? 1 : (await db.FileVersions.Where(v => v.FileId == file.Id).MaxAsync(v => (int?)v.VersionNo, ct) ?? 0) + 1;
        var added = new List<FileVersion>();
        // Older versions first (spec 4.2: the N most recent before the current one), each with its own date and author.
        if (isNew && _options.Versions > 0)
        {
            var listed = new List<JsonElement>();
            await foreach (var page in graph.PagesAsync(_session, $"/drives/{Uri.EscapeDataString(source.SourceId)}/items/{Uri.EscapeDataString(id)}/versions", ct))
                listed.AddRange(Values(page));
            // Newest first; the first is the current version, fetched below from /content.
            foreach (var v in listed.Skip(1).Take(_options.Versions).Reverse())
            {
                var vid = v.GetProperty("id").GetString()!;
                var vsize = v.TryGetProperty("size", out var vs) && vs.TryGetInt64(out var vl) ? vl : 0;
                var vpath = $"/drives/{Uri.EscapeDataString(source.SourceId)}/items/{Uri.EscapeDataString(id)}/versions/{Uri.EscapeDataString(vid)}/content";
                var (stored, _, retries) = await DownloadAsync(vpath, vsize, null, ct);
                stats.RangeRetries += retries;
                var vat = v.TryGetProperty("lastModifiedDateTime", out var vm) && vm.TryGetDateTime(out var vd) ? vd.ToUniversalTime() : modified;
                var vby = v.TryGetProperty("lastModifiedBy", out var vb) && vb.TryGetProperty("user", out var vu) ? Str(vu, "displayName") : "";
                added.Add(Version(file.Id, next++, stored, vat, $"Phiên bản {vid} từ Microsoft 365{(vby.Length > 0 ? $", sửa bởi {vby}" : "")}"));
                stats.Versions++;
            }
        }
        var (current, quickXor, currentRetries) = await DownloadAsync(contentPath, size, hash, ct);
        stats.RangeRetries += currentRetries;
        var mismatch = hash is not null && quickXor != hash;
        added.Add(Version(file.Id, next, current, modified, $"Chuyển từ Microsoft 365{(by.Length > 0 ? $", sửa bởi {by}" : "")}"));

        file.SizeBytes = current.SizeBytes;
        file.ChecksumSha256 = current.Sha256;
        file.ThumbnailKey = null;
        file.PreviewKey = null;
        file.ScanStatus = scan.InitialStatus(current.SizeBytes);
        foreach (var v in added)
        {
            await libraries.StampAsync(file, v, publish: true, ct);
            if (isNew) file.Versions.Add(v);
            else db.FileVersions.Add(v);
        }
        if (isNew) db.Files.Add(file);
        await db.SaveChangesAsync(ct);
        if (isNew) await libraries.ApplyDefaultsAsync(file, ct);
        if (_libraryColumns.TryGetValue(source.SourceId, out var columns) && columns.Count > 0) await ColumnValuesAsync(source, id, file, columns, problem, ct);
        else await libraries.PruneAsync(file, ct);
        var created = item.TryGetProperty("createdDateTime", out var cd) && cd.TryGetDateTime(out var born) ? born.ToUniversalTime() : (DateTime?)null;
        await FileDates.KeepAsync(db, file.Id, added[^1].Id, modified, clock.GetUtcNow().UtcDateTime, isNew, ct, created);
        await quota.AddUsageAsync(workspace, added.Sum(v => v.SizeBytes), ct);
        jobs.EnqueueFileProcessing(file.Id, added[^1].Id);

        if (changed) problem($"Đổi tên: {path} → {file.Name}");
        if (mismatch)
        {
            stats.HashMismatches++;
            problem($"Mã băm khác nguồn (QuickXorHash): {path}");
        }
        var status = mismatch ? "hash_mismatch" : changed ? "renamed" : "done";
        known[id] = await RecordAsync(source, id, "file", path, file.Id, tag, current.SizeBytes, status, changed ? file.Name : null, ct, before, hash, quickXor);
        if (isNew)
        {
            stats.Files++;
            if (changed) stats.Renamed++;
        }
        else stats.Updated++;
        stats.Bytes += current.SizeBytes;
        return file.Id;
    }

    /// <summary>
    /// Downloads into BlueDrive's store (encrypted, deduplicated like an upload). A content whose QuickXorHash differs from Graph's is fetched
    /// once more (spec 3, step 6); still different, it is kept and reported.
    /// </summary>
    private async Task<(StoredContent Stored, string QuickXor, int Retries)> DownloadAsync(string contentPath, long size, string? expected, CancellationToken ct)
    {
        var retries = 0;
        for (var attempt = 1; ; attempt++)
        {
            await using var stream = new M365Download(graph, _session, c => graph.DownloadUrlAsync(_session, contentPath, c), size, graph.ChunkBytes);
            var stored = await content.SaveAsync(stream, "files", ct);
            retries += stream.Retries;
            if (stream.Position != size)
                throw new IOException($"Tải được {stream.Position} trên {size} byte.");
            var got = stream.QuickXorHash;
            if (expected is null || got == expected || attempt == 2) return (stored, got, retries);
            if (!await db.FileVersions.AnyAsync(v => v.StorageKey == stored.StorageKey, ct)) await content.DeleteAsync(stored.StorageKey, ct);
        }
    }

    private FileVersion Version(Guid fileId, int no, StoredContent s, DateTime at, string note) => new()
    {
        FileId = fileId, VersionNo = no, StorageKey = s.StorageKey, SizeBytes = s.SizeBytes, Checksum = s.Sha256, CreatedBy = _actor, CreatedAt = at,
        ChangeNote = note.Length > 500 ? note[..500] : note, IsEncrypted = s.IsEncrypted, WrappedKey = s.WrappedKey,
    };

    private async Task<M365Item> RecordAsync(M365Source source, string key, string kind, string path, Guid? target, string? tag, long size, string status, string? note,
        CancellationToken ct, M365Item? row = null, string? sourceHash = null, string? targetHash = null)
    {
        row ??= await db.M365Items.FirstOrDefaultAsync(i => i.MigrationId == _m.Id && i.SourceRowId == source.Id && i.SourceKey == key, ct);
        if (row is null)
        {
            row = new M365Item { MigrationId = _m.Id, SourceRowId = source.Id, SourceKey = key };
            db.M365Items.Add(row);
        }
        row.Kind = kind;
        row.Path = path.Length > 2000 ? path[..2000] : path;
        row.TargetId = target;
        row.Tag = tag;
        row.Size = size;
        row.Status = status;
        row.Note = note;
        row.SourceHash = sourceHash;
        row.TargetHash = targetHash;
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return row;
    }

    private async Task FailAsync(M365Source source, string key, string kind, string path, string message, Dictionary<string, M365Item> known, CancellationToken ct)
    {
        // A change half made (a folder added before the error) is not kept as done: the next run tries again.
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified).ToList())
            if (entry.Entity is not M365Source and not M365Migration) entry.State = entry.State == EntityState.Added ? EntityState.Detached : EntityState.Unchanged;
        known.TryGetValue(key, out var row);
        known[key] = await RecordAsync(source, key, kind, path, row?.TargetId, null, 0, "failed", message.Length > 1000 ? message[..1000] : message, ct, row);
    }

    private static IEnumerable<JsonElement> Values(JsonElement page) =>
        page.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static string Str(JsonElement e, string property) =>
        e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}

/// <summary>SharePoint names in BlueDrive (spec 4.2): characters BlueDrive refuses become "_", at most 200 characters keeping the extension.</summary>
public static class M365Names
{
    public const int MaxLength = 200;
    private static readonly char[] Refused = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    public static (string Name, bool Changed) Clean(string source)
    {
        var name = new string(source.Select(c => char.IsControl(c) || Refused.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (name.Length == 0 || name is "." or "..") name = "_";
        if (name.Length > MaxLength)
        {
            var ext = Path.GetExtension(name);
            if (ext.Length > 20) ext = "";
            name = name[..(MaxLength - ext.Length)].TrimEnd() + ext;
        }
        return (name, name != source);
    }
}
