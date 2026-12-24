using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Features.Access;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// Step B3 of the move to BlueID (docs/chuyen-sang-blueid.md 3.5): the BlueID directory — units, people, security groups and nested groups —
/// kept in BlueDrive from the directory delta (contract 8.5) and from events (7.2), feeding the unchanged permission engine.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class BlueIdDirectoryTests(BlueIdApiFactory factory)
{
    private FakeBlueId BlueId => factory.BlueId;
    private FakeBlueIdDirectory Directory => factory.BlueId.Directory;

    [Fact]
    public async Task The_delta_brings_units_people_and_security_groups_with_nesting_into_the_permission_model()
    {
        var (root, child) = (Guid.NewGuid(), Guid.NewGuid());
        Directory.PutUnit(root, null, "Khối Kỹ thuật");
        Directory.PutUnit(child, root, "Phòng Hạ tầng");
        var (lan, minh, guest) = (FakeBlueId.Person.Member(), FakeBlueId.Person.Member(), FakeBlueId.Person.Member(licenses: []));
        Directory.PutUser(lan, child);
        Directory.PutUser(minh, root);
        Directory.PutUser(guest, accountType: "GUEST");
        var (outer, inner, list) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Directory.PutGroup(outer, "Kỹ thuật " + outer.ToString()[..6]);
        Directory.PutGroup(inner, "Hạ tầng " + inner.ToString()[..6]);
        Directory.PutGroup(list, "Bản tin " + list.ToString()[..6], type: "DISTRIBUTION");
        Directory.AddMember(outer, "user", lan.Sub);
        Directory.AddMember(outer, "group", inner);
        Directory.AddMember(inner, "user", minh.Sub);
        Directory.AddMember(list, "user", guest.Sub);

        await SyncAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var units = await db.Organizations.AsNoTracking().Where(o => o.Id == root || o.Id == child).ToDictionaryAsync(o => o.Id);
        units[child].Path.Should().Be($"/{root}/{child}/");
        units[child].Name.Should().Be("Phòng Hạ tầng");
        units.Values.Should().OnlyContain(o => o.FromBlueId && o.IsActive);

        var people = await db.Users.AsNoTracking().Where(u => u.Id == lan.Sub || u.Id == minh.Sub || u.Id == guest.Sub).ToDictionaryAsync(u => u.Id);
        people[lan.Sub].OrganizationId.Should().Be(child, "people exist before they ever sign in");
        people[lan.Sub].Username.Should().Be(lan.Upn);
        people[lan.Sub].Licenses.Should().Equal("drive.standard");
        people[guest.Sub].IsGuest.Should().BeTrue();

        (await db.UserGroups.AnyAsync(g => g.Id == list)).Should().BeFalse("a distribution list carries no permissions");
        (await db.GroupNestings.AnyAsync(n => n.ParentGroupId == outer && n.ChildGroupId == inner)).Should().BeTrue();

        // The permission model: Minh counts for the inner group, the outer one through nesting, his unit and the tree of it.
        var minhIs = await db.PrincipalMemberships.AsNoTracking().Where(m => m.UserId == minh.Sub).Select(m => m.PrincipalId).ToListAsync();
        minhIs.Should().Contain([inner, outer, root, PermissionProjection.UnitTreeOf(root)]);
        var lanIs = await db.PrincipalMemberships.AsNoTracking().Where(m => m.UserId == lan.Sub).Select(m => m.PrincipalId).ToListAsync();
        lanIs.Should().Contain([outer, child, PermissionProjection.UnitTreeOf(child), PermissionProjection.UnitTreeOf(root)]).And.NotContain(inner);
    }

    [Fact]
    public async Task Someone_added_to_a_group_at_BlueID_can_open_what_is_shared_with_the_group_and_loses_it_when_removed()
    {
        var owner = FakeBlueId.Person.Member();
        var reader = FakeBlueId.Person.Member();
        // BlueID's directory and its events tell the same story (a delta round may run in between).
        Directory.PutUser(owner);
        Directory.PutUser(reader);
        var ownerClient = factory.BearerClient(owner);
        var readerClient = factory.BearerClient(reader);
        (await readerClient.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var group = Guid.NewGuid();
        Directory.PutGroup(group, "Dự án " + group.ToString()[..6]);
        (await PostEventAsync(BlueId.SecurityEvent("group.created", "group", group.ToString(), 1, new() { ["name"] = "Dự án " + group.ToString()[..6], ["type"] = "SECURITY" })))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);

        var drive = await StorageTests.PersonalWorkspaceAsync(ownerClient);
        var file = (await StorageTests.UploadAsync(ownerClient, drive, null, "ke-hoach.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await ownerClient.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray()
            .ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await ownerClient.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { new { kind = "group", id = group } }, levelId = levels["viewer"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await readerClient.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        Directory.AddMember(group, "user", reader.Sub);
        var added = new Dictionary<string, object> { ["added"] = new[] { new Dictionary<string, object> { ["type"] = "user", ["id"] = reader.Sub.ToString() } }, ["removed"] = Array.Empty<object>() };
        (await PostEventAsync(BlueId.SecurityEvent("group.membership_changed", "group", group.ToString(), 2, added))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await readerClient.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK, "added to the group at BlueID");

        Directory.RemoveMember(group, "user", reader.Sub);
        var removed = new Dictionary<string, object> { ["added"] = Array.Empty<object>(), ["removed"] = new[] { new Dictionary<string, object> { ["type"] = "user", ["id"] = reader.Sub.ToString() } } };
        (await PostEventAsync(BlueId.SecurityEvent("group.membership_changed", "group", group.ToString(), 3, removed))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await readerClient.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "taken out of the group");

        // The group deleted at BlueID: its grant goes with it.
        Directory.Remove("groups", group);
        (await PostEventAsync(BlueId.SecurityEvent("group.deleted", "group", group.ToString(), 4))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        await using var scope = factory.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().UserGroups.AnyAsync(g => g.Id == group)).Should().BeFalse();
    }

    [Fact]
    public async Task A_later_round_moves_units_renames_groups_and_takes_members_out()
    {
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Directory.PutUnit(a, null, "A");
        Directory.PutUnit(b, a, "B");
        var person = FakeBlueId.Person.Member();
        Directory.PutUser(person, b);
        var group = Guid.NewGuid();
        Directory.PutGroup(group, "Nhóm " + group.ToString()[..6]);
        Directory.AddMember(group, "user", person.Sub);
        await SyncAsync();
        (await MembershipsAsync(person.Sub)).Should().Contain([group, PermissionProjection.UnitTreeOf(a)]);

        // B moves under a new root C; the group is renamed; the person leaves the group.
        Directory.PutUnit(c, null, "C");
        Directory.PutUnit(b, c, "B");
        Directory.PutGroup(group, "Đổi tên " + group.ToString()[..6]);
        Directory.RemoveMember(group, "user", person.Sub);
        await SyncAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Organizations.AsNoTracking().SingleAsync(o => o.Id == b)).Path.Should().Be($"/{c}/{b}/");
        (await db.UserGroups.AsNoTracking().SingleAsync(g => g.Id == group)).Name.Should().StartWith("Đổi tên");
        var now = await MembershipsAsync(person.Sub);
        now.Should().Contain(PermissionProjection.UnitTreeOf(c)).And.NotContain(PermissionProjection.UnitTreeOf(a), "the person's unit moved with B");
        now.Should().NotContain(group);
    }

    [Fact]
    public async Task An_expired_delta_token_starts_over_and_whatever_is_no_longer_at_BlueID_goes()
    {
        var person = FakeBlueId.Person.Member();
        var group = Guid.NewGuid();
        var unit = Guid.NewGuid();
        Directory.PutUnit(unit, null, "Tạm");
        Directory.PutUser(person, unit);
        Directory.PutGroup(group, "Tạm " + group.ToString()[..6]);
        Directory.AddMember(group, "user", person.Sub);
        await SyncAsync();

        // Gone at BlueID while BlueDrive's token aged out: the restarted round is the whole live set (DeltaRound.IsFullSync).
        Directory.Remove("groups", group);
        Directory.Remove("users", person.Sub);
        Directory.Remove("orgUnits", unit);
        Directory.ExpireTokens();
        await SyncAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.UserGroups.AnyAsync(g => g.Id == group)).Should().BeFalse();
        (await db.Users.AsNoTracking().SingleAsync(u => u.Id == person.Sub)).IsActive.Should().BeFalse();
        (await db.Organizations.AsNoTracking().SingleAsync(o => o.Id == unit)).IsActive.Should().BeFalse();
    }

    /// <summary>The event may be missed; the directory round then ends the sign-ins of who was disabled, removed or lost the licence.</summary>
    [Fact]
    public async Task Who_the_directory_no_longer_lets_in_is_signed_out_and_the_others_are_not()
    {
        var people = Enumerable.Range(0, 4).Select(_ => FakeBlueId.Person.Member()).ToArray();
        var clients = people.Select(p =>
        {
            Directory.PutUser(p);
            return factory.BearerClient(p, BlueId.AccessToken(p, DateTime.UtcNow.AddSeconds(-5)));
        }).ToArray();
        await SyncAsync();
        foreach (var c in clients) (await c.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        Directory.PutUser(people[0], status: "DISABLED");
        Directory.PutUser(people[1] with { Licenses = [] });
        Directory.Remove("users", people[2].Sub);
        Directory.PutUser(people[3] with { Name = "Đổi Tên" });
        await SyncAsync();

        var answers = new List<HttpStatusCode>();
        foreach (var c in clients) answers.Add((await c.GetAsync("/api/v1/auth/me")).StatusCode);
        answers.Should().Equal(HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.OK);

        // Let in again at BlueID: a new sign-in works.
        Directory.PutUser(people[0]);
        await SyncAsync();
        (await factory.BearerClient(people[0], BlueId.AccessToken(people[0], DateTime.UtcNow.AddSeconds(2))).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>tenant.suspended / tenant.resumed may be missed too: the round follows the state BlueID lists, and only a state it names.</summary>
    [Fact]
    public async Task A_missed_suspension_or_resumption_is_made_good_by_the_round()
    {
        var client = factory.BearerClient(FakeBlueId.Person.Member());
        async Task<HttpStatusCode> MeAsync() => (await client.GetAsync("/api/v1/auth/me")).StatusCode;
        (await MeAsync()).Should().Be(HttpStatusCode.OK);
        try
        {
            BlueId.TenantStates[FakeBlueId.TenantA] = "SUSPENDED";
            await SyncAsync();
            (await MeAsync()).Should().Be(HttpStatusCode.Unauthorized);

            BlueId.TenantStates.Clear();
            await SyncAsync();
            (await MeAsync()).Should().Be(HttpStatusCode.Unauthorized, "a tenant that is not listed keeps its state");
        }
        finally
        {
            BlueId.TenantStates[FakeBlueId.TenantA] = "ACTIVE";
            await SyncAsync();
            BlueId.TenantStates.Clear();
        }
        (await MeAsync()).Should().Be(HttpStatusCode.OK);
        await SyncAsync();
        (await MeAsync()).Should().Be(HttpStatusCode.OK, "an empty list locks nobody out");
    }

    [Fact]
    public async Task Unit_and_person_events_apply_at_once()
    {
        var unit = Guid.NewGuid();
        (await PostEventAsync(BlueId.SecurityEvent("org_unit.created", "org_unit", unit.ToString(), 1,
            new() { ["id"] = unit.ToString(), ["name"] = "Ban Pháp chế" }))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        Directory.PutUnit(unit, null, "Ban Pháp chế");
        var person = FakeBlueId.Person.Member();
        Directory.PutUser(person);
        (await factory.BearerClient(person).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // BlueID moves the person to the unit: the event names the changed field, the directory gives the value.
        Directory.PutUser(person, unit);
        (await PostEventAsync(BlueId.SecurityEvent("user.updated", "user", person.Sub.ToString(), 1, new() { ["changed"] = new[] { "orgUnitId" } })))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Organizations.AsNoTracking().SingleAsync(o => o.Id == unit)).Name.Should().Be("Ban Pháp chế");
        (await db.Users.AsNoTracking().SingleAsync(u => u.Id == person.Sub)).OrganizationId.Should().Be(unit);
        (await MembershipsAsync(person.Sub)).Should().Contain(PermissionProjection.UnitTreeOf(unit));
    }

    [Fact]
    public async Task A_BlueDrive_role_given_to_a_BlueID_group_follows_membership_and_administrator_roles_stay_with_BlueID()
    {
        var admin = factory.BearerClient(FakeBlueId.Person.Member(roles: ["Drive.Admin"]));
        var member = FakeBlueId.Person.Member();
        Directory.PutUser(member);
        var memberClient = factory.BearerClient(member);
        (await memberClient.GetAsync("/api/v1/organizations")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // A role of BlueDrive (functions "org.view"), given to a BlueID group.
        var code = "nhom_" + Random.Shared.Next(1000, 9999);
        var role = (await (await admin.PostAsJsonAsync("/api/v1/roles", new { code, name = "Xem đơn vị " + code })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/v1/roles/{role}/permissions", new[] { "org.view" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var group = Guid.NewGuid();
        Directory.PutGroup(group, "Xem đơn vị " + group.ToString()[..6]);
        Directory.AddMember(group, "user", member.Sub);
        await SyncAsync();
        (await admin.PutAsJsonAsync($"/api/v1/user-groups/{group}/roles", new { roleIds = new[] { role } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await admin.GetAsync($"/api/v1/user-groups/{group}/roles")).ReadJsonAsync()).EnumerateArray().Select(e => e.GetGuid()).Should().Equal(role);
        (await memberClient.GetAsync("/api/v1/organizations")).StatusCode.Should().Be(HttpStatusCode.OK, "a member of the group has the group's role");

        // Taken out of the group at BlueID: the role goes with it.
        Directory.RemoveMember(group, "user", member.Sub);
        var removed = new Dictionary<string, object> { ["added"] = Array.Empty<object>(), ["removed"] = new[] { new Dictionary<string, object> { ["type"] = "user", ["id"] = member.Sub.ToString() } } };
        (await PostEventAsync(BlueId.SecurityEvent("group.membership_changed", "group", group.ToString(), 50, removed))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await memberClient.GetAsync("/api/v1/organizations")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // The administrator roles follow Drive.Admin / Site.Admin at BlueID: never given by hand, to a group or to a person.
        var roles = (await (await admin.GetAsync("/api/v1/roles")).ReadJsonAsync()).EnumerateArray().ToDictionary(r => r.GetProperty("code").GetString()!, r => r.GetProperty("id").GetGuid());
        (await admin.PutAsJsonAsync($"/api/v1/user-groups/{group}/roles", new { roleIds = new[] { roles["quan_tri"] } })).IsSuccessStatusCode.Should().BeFalse();
        (await admin.PutAsJsonAsync($"/api/v1/users/{member.Sub}/roles", new { roleIds = new[] { roles["quan_tri_site"] } })).IsSuccessStatusCode.Should().BeFalse();
        (await admin.PutAsJsonAsync($"/api/v1/users/{member.Sub}/roles", new { roleIds = new[] { role } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await memberClient.GetAsync("/api/v1/organizations")).StatusCode.Should().Be(HttpStatusCode.OK, "a role given to the person directly");
    }

    [Fact]
    public async Task People_groups_and_units_are_read_only_in_BlueDrive()
    {
        var admin = factory.BearerClient(FakeBlueId.Person.Member(roles: ["Drive.Admin"]));
        var someone = FakeBlueId.Person.Member();
        (await factory.BearerClient(someone).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // No local editing: the endpoints are gone since step B9 (404 or 405).
        (await admin.PostAsJsonAsync("/api/v1/user-groups", new { name = "Nhóm tự tạo" })).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await admin.PostAsJsonAsync("/api/v1/organizations", new { code = "TU_TAO", name = "Đơn vị tự tạo", type = "phong_ban" })).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await admin.PutAsJsonAsync($"/api/v1/users/{someone.Sub}", new { username = "khac", fullName = "Khác" })).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await admin.DeleteAsync($"/api/v1/users/{someone.Sub}")).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await admin.PostAsync($"/api/v1/users/{someone.Sub}/lock", null)).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        // Reading stays.
        (await admin.GetAsync("/api/v1/users")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetAsync("/api/v1/user-groups")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetAsync("/api/v1/organizations/tree")).StatusCode.Should().Be(HttpStatusCode.OK);

        using var anonymous = factory.CreateClient();
        var mode = await (await anonymous.GetAsync("/api/v1/auth/mode")).ReadJsonAsync();
        mode.GetProperty("mode").GetString().Should().Be("bff");
        mode.GetProperty("directoryUrl").GetString().Should().Be(FakeBlueId.Issuer, "the web links people and groups to the BlueID portal");
    }

    private Task SyncAsync() => factory.Services.GetRequiredService<BlueIdDirectorySync>().RunOnceAsync(CancellationToken.None);

    private async Task<List<Guid>> MembershipsAsync(Guid user)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().PrincipalMemberships.AsNoTracking()
            .Where(m => m.UserId == user).Select(m => m.PrincipalId).ToListAsync();
    }

    private async Task<HttpResponseMessage> PostEventAsync(string set)
    {
        using var c = factory.CreateClient();
        var content = new StringContent(set, Encoding.ASCII);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/secevent+jwt");
        return await c.PostAsync("/blueid/events", content);
    }
}
