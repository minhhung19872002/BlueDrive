using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Application.Features.M365;

public sealed record M365InventoryDrive(string Id, string Name, int Files, int Folders, long Bytes);

/// <summary>A list (not a library): <c>Template</c> is Graph's <c>list.template</c> (genericList, events, …).</summary>
public sealed record M365InventoryList(string Id, string Name, string Template, int Items);

public sealed record M365InventorySite(string Id, string Name, string Url, List<M365InventoryDrive> Drives, List<M365InventoryList> Lists, int Pages, int News,
    List<string> Errors);

/// <summary>A person's OneDrive and the BlueID person it goes to (<c>TargetUserId</c> null: nobody with that sign-in name or email).</summary>
public sealed record M365InventoryOneDrive(string Upn, string? DriveId, int Files, int Folders, long Bytes, Guid? TargetUserId, string? Error);

public sealed record M365InventoryPeople(int Total, int Matched, List<string> Unmatched, string? Error);

/// <summary>What a migration would move (spec 3, step 1), and what Graph cannot read.</summary>
public sealed record M365Inventory(DateTime ScannedAt, List<M365InventorySite> Sites, List<M365InventoryOneDrive> OneDrives, M365InventoryPeople People, int Throttled)
{
    public static M365Inventory? Read(string statsJson)
    {
        using var doc = JsonDocument.Parse(statsJson);
        return doc.RootElement.TryGetProperty("inventory", out var i) ? i.Deserialize<M365Inventory>(M365Handlers.Json) : null;
    }
}

/// <summary>Runs the scan of a migration (the Worker, queue <c>migration</c>).</summary>
public sealed record RunM365ScanCommand(Guid MigrationId) : IRequest<Unit>;

public sealed class RunM365ScanHandler(IAppDbContext db, IM365Graph graph, ISensitiveDataProtector protector, TimeProvider clock, ILogger<RunM365ScanHandler> logger)
    : IRequestHandler<RunM365ScanCommand, Unit>
{
    /// <summary>Unmatched people listed in the inventory (the rest are counted).</summary>
    private const int UnmatchedShown = 500;

    public async Task<Unit> Handle(RunM365ScanCommand cmd, CancellationToken ct)
    {
        var m = await db.M365Migrations.FirstOrDefaultAsync(x => x.Id == cmd.MigrationId, ct) ?? throw new NotFoundException("Không tìm thấy lượt chuyển.");
        var connection = await db.M365Connections.AsNoTracking().FirstAsync(c => c.Id == m.ConnectionId, ct);
        var scope = JsonSerializer.Deserialize<M365Scope>(m.ScopeJson, M365Handlers.Json) ?? new M365Scope([], []);
        try
        {
            var secret = protector.Unprotect(connection.ProtectedSecret) ?? throw new AppException("Kết nối chưa có client secret (đã xoá hoặc chưa nhập).");
            var session = new M365Session(connection.DirectoryId, connection.ClientId, secret);
            var total = Math.Max(1, scope.Sites.Count + scope.OneDrives.Count + 1);
            var done = 0;
            async Task StepAsync()
            {
                m.Progress = Math.Min(99, ++done * 100 / total);
                m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(ct);
            }

            var sites = new List<M365InventorySite>();
            foreach (var site in scope.Sites)
            {
                sites.Add(await SiteAsync(session, site, ct));
                await StepAsync();
            }
            var people = await PeopleAsync(session, ct);
            await StepAsync();
            var oneDrives = new List<M365InventoryOneDrive>();
            foreach (var upn in scope.OneDrives)
            {
                oneDrives.Add(await OneDriveAsync(session, upn, people.Map, ct));
                await StepAsync();
            }
            var inventory = new M365Inventory(clock.GetUtcNow().UtcDateTime, sites, oneDrives, people.Summary, session.Throttled);
            // The runs' results stay: a new scan only replaces the inventory.
            var stats = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(m.StatsJson, M365Handlers.Json) ?? [];
            stats["inventory"] = JsonSerializer.SerializeToElement(inventory, M365Handlers.Json);
            m.StatsJson = JsonSerializer.Serialize(stats, M365Handlers.Json);
            m.Status = "scanned";
            m.Progress = 100;
            m.Error = null;
        }
        catch (Exception e) when (e is AppException or M365GraphException)
        {
            logger.LogWarning("Kiểm kê Microsoft 365 {Migration} lỗi: {Message}", m.Id, e.Message);
            m.Status = "failed";
            m.Error = e.Message;
        }
        m.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    private async Task<M365InventorySite> SiteAsync(M365Session session, M365SiteRef site, CancellationToken ct)
    {
        var errors = new List<string>();
        var drives = new List<M365InventoryDrive>();
        var lists = new List<M365InventoryList>();
        int pages = 0, news = 0;
        var id = Uri.EscapeDataString(site.Id);
        try
        {
            await foreach (var page in graph.PagesAsync(session, $"/sites/{id}/drives?$select=id,name", ct))
                foreach (var d in Values(page))
                    drives.Add(await DriveAsync(session, d.GetProperty("id").GetString()!, Str(d, "name"), ct));
        }
        catch (M365GraphException e) { errors.Add($"Thư viện: {e.Message}"); }
        try
        {
            await foreach (var page in graph.PagesAsync(session, $"/sites/{id}/lists?$select=id,displayName,list,system", ct))
                foreach (var l in Values(page))
                {
                    // Libraries are counted as drives; hidden and system lists are SharePoint's own.
                    if (l.TryGetProperty("system", out _)) continue;
                    var info = l.TryGetProperty("list", out var i) ? i : default;
                    var template = info.ValueKind == JsonValueKind.Object ? Str(info, "template") : "";
                    if (template == "documentLibrary" || (info.ValueKind == JsonValueKind.Object && info.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True))
                        continue;
                    var lid = l.GetProperty("id").GetString()!;
                    var items = 0;
                    await foreach (var p in graph.PagesAsync(session, $"/sites/{id}/lists/{Uri.EscapeDataString(lid)}/items?$select=id&$top=999", ct)) items += Values(p).Count();
                    lists.Add(new M365InventoryList(lid, Str(l, "displayName"), template, items));
                }
        }
        catch (M365GraphException e) { errors.Add($"Danh sách: {e.Message}"); }
        try
        {
            await foreach (var page in graph.PagesAsync(session, $"/sites/{id}/pages/microsoft.graph.sitePage?$select=id,promotionKind", ct))
                foreach (var p in Values(page))
                {
                    if (Str(p, "promotionKind") == "newsPost") news++;
                    else pages++;
                }
        }
        catch (M365GraphException e) { errors.Add($"Trang: {e.Message}"); }
        return new M365InventorySite(site.Id, site.Name, site.Url, drives, lists, pages, news, errors);
    }

    /// <summary>Folders, files and bytes of a drive, by a full delta pass (Graph's documented way to enumerate everything).</summary>
    private async Task<M365InventoryDrive> DriveAsync(M365Session session, string driveId, string name, CancellationToken ct)
    {
        int files = 0, folders = 0;
        long bytes = 0;
        await foreach (var page in graph.PagesAsync(session, $"/drives/{Uri.EscapeDataString(driveId)}/root/delta?$select=id,folder,file,size,deleted,root", ct))
            foreach (var item in Values(page))
            {
                if (item.TryGetProperty("deleted", out _) || item.TryGetProperty("root", out _)) continue;
                if (item.TryGetProperty("folder", out _)) folders++;
                else if (item.TryGetProperty("file", out _))
                {
                    files++;
                    if (item.TryGetProperty("size", out var s) && s.TryGetInt64(out var n)) bytes += n;
                }
            }
        return new M365InventoryDrive(driveId, name, files, folders, bytes);
    }

    private async Task<M365InventoryOneDrive> OneDriveAsync(M365Session session, string upn, IReadOnlyDictionary<string, Guid> people, CancellationToken ct)
    {
        var target = people.TryGetValue(upn, out var t) ? t : (Guid?)null;
        try
        {
            var drive = await graph.GetAsync(session, $"/users/{Uri.EscapeDataString(upn)}/drive?$select=id", ct);
            var counted = await DriveAsync(session, drive.GetProperty("id").GetString()!, upn, ct);
            return new M365InventoryOneDrive(upn, counted.Id, counted.Files, counted.Folders, counted.Bytes, target, null);
        }
        catch (M365GraphException e)
        {
            var reason = e.IsNotFound ? "Người này không có OneDrive (hoặc không tồn tại)." : e.IsForbidden ? "Ứng dụng không có quyền đọc OneDrive (Files.Read.All)." : e.Message;
            return new M365InventoryOneDrive(upn, null, 0, 0, 0, target, reason);
        }
    }

    /// <summary>
    /// Entra people → BlueID people of this tenant: by sign-in name (UPN = BlueDrive username), then by email (hashed, the email is stored
    /// encrypted). The map holds the UPN and the email (lower case) of every matched person.
    /// </summary>
    private async Task<(M365InventoryPeople Summary, Dictionary<string, Guid> Map)> PeopleAsync(M365Session session, CancellationToken ct)
    {
        var map = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var known = await db.Users.AsNoTracking().Where(u => !u.IsGuest && !u.IsApp).Select(u => new { u.Id, u.Username, u.EmailHash }).ToListAsync(ct);
        var byName = known.GroupBy(u => u.Username.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Id);
        var byEmail = known.Where(u => u.EmailHash != null).GroupBy(u => u.EmailHash!).ToDictionary(g => g.Key, g => g.First().Id);
        int total = 0, matched = 0;
        var unmatched = new List<string>();
        try
        {
            await foreach (var page in graph.PagesAsync(session, "/users?$select=id,userPrincipalName,mail,displayName&$top=999", ct))
                foreach (var u in Values(page))
                {
                    total++;
                    var upn = Str(u, "userPrincipalName").ToLowerInvariant();
                    var mail = Str(u, "mail").Trim().ToLowerInvariant();
                    Guid? id = byName.TryGetValue(upn, out var a) ? a
                        : mail.Length > 0 && byName.TryGetValue(mail, out var b) ? b
                        : mail.Length > 0 && protector.Hash(mail) is { } h && byEmail.TryGetValue(h, out var c) ? c
                        : protector.Hash(upn) is { } h2 && byEmail.TryGetValue(h2, out var d) ? d : null;
                    if (id is { } found)
                    {
                        matched++;
                        if (upn.Length > 0) map[upn] = found;
                        if (mail.Length > 0) map[mail] = found;
                    }
                    else if (unmatched.Count < UnmatchedShown) unmatched.Add(upn);
                }
            return (new M365InventoryPeople(total, matched, unmatched, null), map);
        }
        catch (M365GraphException e) when (e.IsForbidden)
        {
            return (new M365InventoryPeople(0, 0, [], "Ứng dụng không có quyền đọc người dùng (User.Read.All): không ghép được người."), map);
        }
    }

    private static IEnumerable<JsonElement> Values(JsonElement page) =>
        page.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static string Str(JsonElement e, string property) =>
        e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
