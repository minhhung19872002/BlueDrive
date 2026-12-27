using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Identity;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueID.AspNetCore;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// The BlueID directory delta (contract 8.5) of every provisioned BlueID tenant, one after the other, each in its own tenant (step B8c), through the package's <see cref="IBlueIdTenants.Directory"/> (contract
/// 3.4): units, then people, then groups — each round in one transaction with its delta token, under an advisory lock so that only one
/// API node runs it at a time (BlueID docs/11 7 "IBlueIdDirectoryClient", "Nhiều máy chủ"). Runs at start, every
/// <see cref="BlueIdSettings.DirectorySyncMinutes"/> minutes, and soon after an event that needs it. Events apply the changes they carry
/// at once (<see cref="BlueIdDirectoryEvents"/>); the delta is what makes the copy right in the end (docs/11 7: "Trạng thái đúng luôn đọc
/// lại được ở /directory/v1").
/// </summary>
public sealed class BlueIdDirectorySync(IServiceScopeFactory scopes, BlueIdSettings settings, IBlueIdTenants tenants, ITenantStore served, ISiteAddresses addresses, IBlueIdRevocations revocations, HubConnections hubs, TimeProvider clock,
    ILogger<BlueIdDirectorySync> log) : BackgroundService
{
    public static readonly string[] Kinds = ["orgUnits", "users", "groups"];
    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>Asks for a round soon (an event said something the delta will bring in full).</summary>
    public void RequestRun()
    {
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await TenantStatesAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Không đọc được trạng thái các tổ chức ở BlueID, thử lại ở lần sau");
        }
        // The default tenant is the built-in sign-in's, not a BlueID tenant.
        foreach (var tenant in (await served.ProvisionedAsync(ct)).Where(t => t != Tenancy.DefaultTenantId))
        {
            try
            {
                foreach (var kind in Kinds) await RoundAsync(tenant, kind, ct);
                await GuestAccessAsync(tenant, ct);
                await GroupSitesAsync(tenant, ct);
                await DemoDataAsync(tenant, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One tenant's failure does not stop the others; its next round starts from its last saved token.
                log.LogWarning(e, "Đồng bộ danh bạ BlueID của tenant {Tid} lỗi, thử lại ở lần sau", tenant);
            }
        }
    }

    /// <summary>
    /// A missed tenant.suspended / tenant.resumed made good (contract 1.70, 13.43). Only what BlueID says outright counts: a tenant missing
    /// from the list may just have no subscription, and an empty answer must not lock everyone out.
    /// </summary>
    private async Task TenantStatesAsync(CancellationToken ct)
    {
        // Ours first: an event that arrives while the list is read is newer than the list.
        var ours = (await served.ListAsync(ct)).ToDictionary(t => t.Id, t => t.Status);
        var at = clock.GetUtcNow();
        string? cursor = null;
        do
        {
            var page = await tenants.ListAsync(cursor, includeSuspended: true, ct);
            foreach (var t in page.Items)
            {
                if (Tenancy.FromBlueId(t.Id) is not { } id) continue;
                // The organisation's name in BlueSite's addresses (contract 1.80, 13.53), also of one nobody has signed in from yet: its address
                // may be where its first person comes. An answer without a name says nothing.
                if (t.Slug is not null && !await addresses.FollowAsync(id, t.Slug, t.FormerSlugs, ct))
                    log.LogWarning("Tên ngắn của tổ chức {Tid} đang thuộc tổ chức khác ở đây: giữ tên cũ", id);
                if (!ours.TryGetValue(id, out var known)) continue;
                if (known == TenantStatus.Active && t.Status == "SUSPENDED")
                {
                    await revocations.SuspendTenantAsync(id.ToString(), at, ct);
                    await served.SetStatusAsync(id, TenantStatus.Suspended, ct);
                    await hubs.CloseRevokedAsync(revocations, ct);
                }
                else if (known == TenantStatus.Suspended && (t.Status is "ACTIVE" or "TRIAL"))
                {
                    await revocations.ResumeTenantAsync(id.ToString(), ct);
                    await served.SetStatusAsync(id, TenantStatus.Active, ct);
                }
                else continue;
                log.LogWarning("Trạng thái của tổ chức {Tid} ở BlueID là {Status}: đã lỡ sự kiện, vừa làm theo", id, t.Status);
            }
            cursor = page.NextCursor;
        } while (cursor is not null);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var every = settings.DirectorySyncMinutes > 0 ? TimeSpan.FromMinutes(settings.DirectorySyncMinutes) : Timeout.InfiniteTimeSpan;
        if (settings.DirectorySyncMinutes <= 0) await _wake.WaitAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Đồng bộ danh bạ BlueID lỗi, thử lại ở lần sau");
            }
            try
            {
                await _wake.WaitAsync(every, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Trial operation (Seed:Demo=true): the tenant's demo data, once its people are here (step B9d).</summary>
    private async Task DemoDataAsync(Guid tenant, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(tenant);
        await scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.Seed.DemoData>().SeedAsync(ct);
    }

    /// <summary>
    /// The sites of the tenant's collaboration groups (contract 1.84): made when the group is new, owners kept as the group's. BlueID is asked
    /// outside the transaction; each group on its own, so one that fails waits for the next round without holding up the others.
    /// </summary>
    private async Task GroupSitesAsync(Guid tenant, CancellationToken ct)
    {
        List<Guid> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(tenant);
            due = await scope.ServiceProvider.GetRequiredService<GroupSiteKeeper>().DueAsync(ct);
        }
        foreach (var group in due)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(tenant);
                var owners = await scope.ServiceProvider.GetRequiredService<BlueIdGroups>().OwnersAsync(tenant, group, ct);
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await LockAsync(db, tenant.ToString(), ct);
                await scope.ServiceProvider.GetRequiredService<GroupSiteKeeper>().ApplyAsync(group, owners, ct);
                await tx.CommitAsync(ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Chưa dựng hoặc cập nhật được site của nhóm cộng tác {Group}, thử lại ở lần sau", group);
            }
        }
    }

    /// <summary>
    /// The organisation's switch for guests in collaboration groups (contract 1.89): it changes no group, so no delta round tells, and its one
    /// event may be missed. Read under the lock, so that an answer never undoes an event that came after it.
    /// </summary>
    private async Task GuestAccessAsync(Guid tenant, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(tenant);
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        if (!await db.UserGroups.AnyAsync(g => g.Collaboration && g.RemovedAt == null, ct)) return;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await LockAsync(db, tenant.ToString(), ct);
            var access = await scope.ServiceProvider.GetRequiredService<BlueIdGroups>().GuestAccessAsync(tenant, ct);
            await scope.ServiceProvider.GetRequiredService<BlueIdDirectory>().ApplyGuestAccessAsync(id => access.TryGetValue(id, out var a) ? a : null, ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Chưa đọc được thiết lập khách của các nhóm cộng tác ở tenant {Tid}, thử lại ở lần sau", tenant);
        }
    }

    private async Task RoundAsync(Guid tenant, string kind, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(tenant);
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var tid = tenant.ToString();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, tid, ct);
        var saved = await db.BlueIdDeltaTokens.FirstOrDefaultAsync(t => t.TenantId == tid && t.Kind == kind, ct);
        var round = await tenants.Directory(tid).DeltaAsync(kind, saved?.Token, ct);
        var apply = scope.ServiceProvider;
        switch (kind)
        {
            case "orgUnits":
                await apply.GetRequiredService<BlueIdDirectory>().ApplyUnitsAsync(
                    Live(round).Select(Unit).ToList(), Removed(round).Select(r => r.Id).ToList(), round.IsFullSync, ct);
                break;
            case "users":
                var at = clock.GetUtcNow();
                var refused = await apply.GetRequiredService<BlueIdUsers>().ApplyDirectoryAsync(
                    Live(round).Select(Person).OfType<DirectoryPerson>().ToList(), Removed(round).Select(r => (r.Id, r.Hard)).ToList(), round.IsFullSync, at, ct);
                // The event that should have said so may have been missed: their web sessions and tokens end here too. Recorded before the
                // round is saved, so a round that fails half-way does it again.
                await RevokeAsync(apply.GetRequiredService<IBlueIdRevocations>(), tid, refused, at, ct);
                break;
            case "groups":
                var live = Live(round).ToList();
                await apply.GetRequiredService<BlueIdDirectory>().ApplyGroupsAsync(live.Select(Group).ToList(), Removed(round).Select(r => r.Id).ToList(),
                    live.Where(g => g.TryGetProperty("membersDelta", out _)).ToDictionary(g => g.GetProperty("id").GetGuid(), g => Members(g.GetProperty("membersDelta"))),
                    round.IsFullSync, ct, Removed(round).Where(r => !r.Hard).Select(r => r.Id).ToList());
                break;
        }
        if (saved is null) db.BlueIdDeltaTokens.Add(saved = new BlueIdDeltaToken { TenantId = tid, Kind = kind });
        saved.Token = round.DeltaToken;
        saved.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        log.LogInformation("Danh bạ BlueID {Kind}: {Count} thay đổi{Full}", kind, round.Items.Count, round.IsFullSync ? " (đồng bộ đầy đủ)" : "");
    }

    public static async Task RevokeAsync(IBlueIdRevocations revocations, string tid, IEnumerable<(Guid Sub, string Reason)> refused, DateTimeOffset at, CancellationToken ct)
    {
        foreach (var (sub, reason) in refused) await revocations.RevokeUserAsync(tid, sub.ToString(), at, reason, ct);
    }

    /// <summary>One writer of a tenant's directory copy at a time, across API nodes: delta rounds and directory events alike.</summary>
    public static Task LockAsync(IAppDbContext db, string tid, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"bluedrive:blueid-directory:" + tid}))", ct);

    // ---- The objects of the directory API (contract 8.3), read leniently: a MINOR version may add fields.

    private static IEnumerable<JsonElement> Live(DeltaRound round) =>
        round.Items.Where(i => i.ValueKind == JsonValueKind.Object && !i.TryGetProperty("@removed", out _) && BlueIdIds.TryParse(Str(i, "id"), out _));

    private static IEnumerable<(Guid Id, bool Hard)> Removed(DeltaRound round) =>
        round.Items.Where(i => i.ValueKind == JsonValueKind.Object && i.TryGetProperty("@removed", out _) && BlueIdIds.TryParse(Str(i, "id"), out _))
            .Select(i => (Guid.Parse(Str(i, "id")!), Str(i.GetProperty("@removed"), "reason") == "hardDeleted"));

    public static DirectoryUnit Unit(JsonElement u) =>
        new(Guid.Parse(Str(u, "id")!), BlueIdIds.TryParse(Str(u, "parentId"), out var p) ? p : null, Str(u, "name") ?? "");

    /// <summary>A person, or null for a resource account (rooms, shared mailboxes: contract 8.6 — not people of BlueDrive).</summary>
    public static DirectoryPerson? Person(JsonElement u)
    {
        var type = Str(u, "accountType");
        if (string.Equals(type, "RESOURCE", StringComparison.OrdinalIgnoreCase)) return null;
        var status = Str(u, "status");
        var enabled = !u.TryGetProperty("accountEnabled", out var e) || e.ValueKind != JsonValueKind.False;
        var active = enabled && (status is null || string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase));
        List<string>? licences = u.TryGetProperty("licenses", out var l) && l.ValueKind == JsonValueKind.Array
            ? l.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : Str(x, "sku")).OfType<string>().ToList()
            : null;
        return new DirectoryPerson(Guid.Parse(Str(u, "id")!), Str(u, "userPrincipalName"), Str(u, "displayName"), Str(u, "mail"),
            string.Equals(type, "GUEST", StringComparison.OrdinalIgnoreCase), active, BlueIdIds.TryParse(Str(u, "orgUnitId"), out var unit) ? unit : null, licences);
    }

    public static DirectoryGroup Group(JsonElement g) =>
        new(Guid.Parse(Str(g, "id")!), Str(g, "displayName") ?? Str(g, "name") ?? "", Str(g, "description"), IsSecurity(Str(g, "type")),
            IsCollaboration(Str(g, "type")), Flag(g, "allowGuests"), IsOpen(g), GuestAccess(g));

    /// <summary>A BlueID before 1.89 does not say: guests have access (contract 8.7).</summary>
    public static bool GuestAccess(JsonElement g) => Flag(g, "guestAccess") ?? true;

    public static bool IsCollaboration(string? type) => string.Equals(type, "COLLABORATION", StringComparison.OrdinalIgnoreCase);

    public static bool? IsOpen(JsonElement g) => Str(g, "visibility") is { } v ? string.Equals(v, "PUBLIC", StringComparison.OrdinalIgnoreCase) : null;

    public static bool? Flag(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    /// <summary>Security groups (and mail-enabled security groups) carry permissions; distribution lists do not (groupClaims = SECURITY).</summary>
    public static bool IsSecurity(string? type) =>
        type is null || string.Equals(type, "SECURITY", StringComparison.OrdinalIgnoreCase) || string.Equals(type, "MAIL_SECURITY", StringComparison.OrdinalIgnoreCase);

    public static DirectoryMembers Members(JsonElement delta) => new(Refs(delta, "added"), Refs(delta, "removed"));

    private static List<DirectoryMember> Refs(JsonElement delta, string name) =>
        delta.ValueKind == JsonValueKind.Object && delta.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(m => BlueIdIds.TryParse(Str(m, "id"), out _))
                .Select(m => new DirectoryMember(string.Equals(Str(m, "type"), "group", StringComparison.OrdinalIgnoreCase), Guid.Parse(Str(m, "id")!))).ToList()
            : [];

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>What BlueDrive reads of groups in <c>/directory/v1</c> (contract 8.2) beyond the package, which reads people and deltas only.</summary>
public sealed class BlueIdGroups(BlueIdTokenClient tokens, IHttpClientFactory http, BlueIdSettings settings)
{
    public async Task<IReadOnlyList<Guid>> OwnersAsync(Guid tenant, Guid group, CancellationToken ct)
    {
        var owners = new List<Guid>();
        await foreach (var o in ItemsAsync(tenant, $"groups/{group}/owners?top=500", ct))
            if (o.TryGetProperty("id", out var id) && BlueIdIds.TryParse(id.GetString(), out var sub)) owners.Add(sub);
        return owners;
    }

    /// <summary>Every collaboration group of the tenant, and whether guests in it see its content.</summary>
    public async Task<IReadOnlyDictionary<Guid, bool>> GuestAccessAsync(Guid tenant, CancellationToken ct)
    {
        var access = new Dictionary<Guid, bool>();
        await foreach (var g in ItemsAsync(tenant, "groups?top=500&filter=" + Uri.EscapeDataString("type eq \"COLLABORATION\""), ct))
            if (g.TryGetProperty("id", out var id) && BlueIdIds.TryParse(id.GetString(), out var group)) access[group] = BlueIdDirectorySync.GuestAccess(g);
        return access;
    }

    private async IAsyncEnumerable<JsonElement> ItemsAsync(Guid tenant, string path, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var issuer = settings.Issuer.EndsWith('/') ? settings.Issuer : settings.Issuer + "/";
        var token = await tokens.GetAsync(issuer + "directory", "directory.read.all", tenant.ToString(), ct);
        using var client = http.CreateClient(BlueIdDefaults.HttpClient);
        string? cursor = null;
        do
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{issuer}directory/v1/{path}" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var res = await client.SendAsync(req, ct);
            res.EnsureSuccessStatusCode();
            using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            var data = body.RootElement.GetProperty("data");
            foreach (var item in data.GetProperty("items").EnumerateArray()) yield return item;
            cursor = data.TryGetProperty("nextCursor", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
        } while (cursor is not null);
    }
}

/// <summary>Directory events (contract 7.2): applied at once from their payload; what a payload does not carry comes with the next delta round.</summary>
public sealed class BlueIdDirectoryEvents(IAppDbContext db, BlueIdDirectory directory, BlueIdUsers users, IBlueIdTenants tenants, BlueIdDirectorySync sync,
    IBlueIdRevocations revocations, TimeProvider clock)
{
    private static readonly HashSet<string> Types =
        ["org_unit.created", "org_unit.updated", "org_unit.deleted", "group.created", "group.deleted", "group.membership_changed", "group.updated", "group.restored", "user.created", "user.updated",
            "tenant.collaboration_groups_changed"];

    public async Task HandleAsync(BlueIdEvent e, CancellationToken ct)
    {
        if (!BlueIdIds.TryParse(e.SubjectId, out var id) || !Types.Contains(e.Type)) return;
        // Under the lock of the delta rounds: an event and a round never edit the same rows at once.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await BlueIdDirectorySync.LockAsync(db, e.TenantId, ct);
        await ApplyAsync(e, id, ct);
        await tx.CommitAsync(ct);
    }

    private async Task ApplyAsync(BlueIdEvent e, Guid id, CancellationToken ct)
    {
        switch (e.Type)
        {
            case "org_unit.created" or "org_unit.updated":
                await directory.ApplyUnitsAsync([BlueIdDirectorySync.Unit(e.Payload)], [], false, ct);
                break;
            case "org_unit.deleted":
                await directory.ApplyUnitsAsync([], [id], false, ct);
                break;
            case "group.created":
                await directory.ApplyGroupsAsync([new DirectoryGroup(id, Text(e.Payload, "name") ?? "", null, BlueIdDirectorySync.IsSecurity(Text(e.Payload, "type")),
                        BlueIdDirectorySync.IsCollaboration(Text(e.Payload, "type")), BlueIdDirectorySync.Flag(e.Payload, "allowGuests"), BlueIdDirectorySync.IsOpen(e.Payload))],
                    [], new Dictionary<Guid, DirectoryMembers>(), false, ct);
                // Its members, and the owners its site needs, are read in the round.
                if (BlueIdDirectorySync.IsCollaboration(Text(e.Payload, "type"))) sync.RequestRun();
                break;
            case "group.deleted":
                await directory.ApplyGroupsAsync([], [id], new Dictionary<Guid, DirectoryMembers>(), false, ct,
                    BlueIdDirectorySync.Flag(e.Payload, "permanent") == true ? null : [id]);
                break;
            case "group.membership_changed":
                await directory.ApplyGroupsAsync([], [], new Dictionary<Guid, DirectoryMembers> { [id] = BlueIdDirectorySync.Members(e.Payload) }, false, ct);
                // A member BlueDrive has not heard of yet (person, nested group) comes with the delta.
                sync.RequestRun();
                break;
            case "group.updated" or "group.restored":
                // The payload names the changed fields only (contract 7.2): the delta brings the group.
                sync.RequestRun();
                break;
            case "tenant.collaboration_groups_changed":
                // At once, as closing the groups to guests must not wait; then read again, group by group, as the contract asks (7.2).
                var may = BlueIdDirectorySync.Flag(e.Payload, "guestsMayAccess");
                await directory.ApplyGuestAccessAsync(_ => may, ct);
                sync.RequestRun();
                break;
            case "user.created" or "user.updated" when e.SubjectType == "user":
                // Name, unit, guest… are read from the directory (the payload lists changed field names only).
                if (await tenants.Directory(e.TenantId).GetUserAsync(e.SubjectId, ct) is { } u && BlueIdDirectorySync.Person(u) is { } person)
                {
                    var at = clock.GetUtcNow();
                    await BlueIdDirectorySync.RevokeAsync(revocations, e.TenantId, await users.ApplyDirectoryAsync([person], [], false, at, ct), at, ct);
                }
                break;
        }
    }

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
