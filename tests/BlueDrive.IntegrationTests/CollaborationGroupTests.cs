using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.Infrastructure.Persistence.Migrations;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>P-DRIVE-24: the site of a BlueID collaboration group (contract 1.84, 8.7) — who gets in, who owns it and when it goes, as at BlueID.</summary>
[Collection(BlueIdApiCollection.Name)]
public class CollaborationGroupTests(BlueIdApiFactory factory)
{
    private FakeBlueIdDirectory Directory => factory.BlueId.Directory;

    private FakeBlueId.Person Someone(bool guest = false)
    {
        var p = FakeBlueId.Person.Member(licenses: ["drive.standard", "site.standard"]) with { Guest = guest };
        Directory.PutUser(p, accountType: guest ? "GUEST" : "MEMBER");
        return p;
    }

    [Fact]
    public async Task A_group_gets_one_site_that_follows_its_members_and_owners_and_sleeps_while_it_is_deleted()
    {
        var (first, second, third, member, stranger) = (Someone(), Someone(), Someone(), Someone(), Someone());
        var group = Guid.NewGuid();
        var name = "Dự án " + group.ToString("N")[..8];
        Directory.PutCollaborationGroup(group, name, [first.Sub, second.Sub, third.Sub]);
        Directory.AddMember(group, "user", member.Sub);
        await SyncAsync();
        await SyncAsync();

        var site = (await SitesOfAsync(group)).Should().ContainSingle("a second round makes no second site").Subject;
        (await OwnersAsync(site.SpaceId)).Should().BeEquivalentTo([first.Sub, second.Sub, third.Sub], "every page of the owners is read");
        var opened = $"/api/v1/workspaces/{site.SpaceId}";
        (await factory.BearerClient(member).GetAsync(opened)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.BearerClient(first).GetAsync(opened)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.BearerClient(stranger).GetAsync(opened)).StatusCode.Should().NotBe(HttpStatusCode.OK, "the group is private");

        // Owners changed at BlueID: the former one is out (not a member of the group), the rest stay.
        Directory.PutCollaborationGroup(group, name + " A", [second.Sub]);
        await SyncAsync();
        (await OwnersAsync(site.SpaceId)).Should().Equal(second.Sub);
        (await factory.BearerClient(first).GetAsync(opened)).StatusCode.Should().NotBe(HttpStatusCode.OK);
        (await SpaceAsync(site.SpaceId)).Name.Should().Be(name + " A");
        // A group left without owners keeps the last ones: somebody has to manage the site.
        Directory.PutCollaborationGroup(group, name + " A", []);
        await SyncAsync();
        (await OwnersAsync(site.SpaceId)).Should().Equal(second.Sub);

        // Deleted at BlueID, still restorable: the site is in the trash and nobody gets in.
        Directory.Remove("groups", group);
        (await EventAsync("group.deleted", group, 5, new() { ["restoreUntil"] = "2027-01-26T00:00:00Z", ["permanent"] = false })).Should().Be(HttpStatusCode.Accepted);
        (await SitesOfAsync(group)).Single().DeletedAt.Should().NotBeNull();
        (await factory.BearerClient(member).GetAsync(opened)).StatusCode.Should().NotBe(HttpStatusCode.OK);
        (await PrincipalsAsync(member.Sub)).Should().NotContain(group, "what else was shared with the group is closed too");

        // Restored: the same site and the same members, though the round says nothing about them (its net result is no change).
        Directory.PutCollaborationGroup(group, name + " A", [second.Sub]);
        await SyncAsync();
        var back = (await SitesOfAsync(group)).Should().ContainSingle().Subject;
        (back.Id, back.DeletedAt).Should().Be((site.Id, null));
        (await factory.BearerClient(member).GetAsync(opened)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Gone for good: the site stays in the trash as an ordinary one, for the time deleted sites are kept.
        Directory.Remove("groups", group, "hardDeleted");
        await SyncAsync();
        (await SitesOfAsync(group)).Should().BeEmpty();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Sites.AsNoTracking().SingleAsync(s => s.Id == site.Id)).DeletedAt.Should().NotBeNull();
        (await db.UserGroups.AnyAsync(g => g.Id == group)).Should().BeFalse();
        (await db.WorkspaceGroupMembers.AnyAsync(m => m.PrincipalId == group)).Should().BeFalse();
    }

    [Fact]
    public async Task A_group_passed_over_by_an_older_version_gets_its_site_after_the_upgrade()
    {
        var (owner, member) = (Someone(), Someone());
        var group = Guid.NewGuid();
        Directory.PutGroup(group, "Nhóm cũ " + group.ToString("N")[..8], "DISTRIBUTION");
        await SyncAsync();
        // What the older version left behind: the round that told of the group is behind the token, and nothing was kept of it.
        Directory.PutCollaborationGroup(group, "Nhóm cũ " + group.ToString("N")[..8], [owner.Sub]);
        Directory.AddMember(group, "user", member.Sub);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var token = await scope.ServiceProvider.GetRequiredService<BlueID.AspNetCore.IBlueIdTenants>().Directory(FakeBlueId.TenantA).DeltaAsync("groups", null, default);
            await db.BlueIdDeltaTokens.Where(t => t.TenantId == FakeBlueId.TenantA && t.Kind == "groups").ExecuteUpdateAsync(s => s.SetProperty(t => t.Token, token.DeltaToken));
        }
        await SyncAsync();
        (await SitesOfAsync(group)).Should().BeEmpty("the delta does not repeat what it has told");

        await using (var scope = factory.Services.CreateAsyncScope())
            foreach (var sql in new ReadGroupsAgain().UpOperations.OfType<SqlOperation>())
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync(sql.Sql);
        await SyncAsync();
        var site = (await SitesOfAsync(group)).Should().ContainSingle().Subject;
        (await factory.BearerClient(member).GetAsync($"/api/v1/workspaces/{site.SpaceId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Guests_let_into_a_group_open_its_site_and_no_other_group_of_theirs()
    {
        var (owner, guest) = (Someone(), Someone(guest: true));
        var (open, security) = (Guid.NewGuid(), Guid.NewGuid());
        Directory.PutCollaborationGroup(open, "Đối tác " + open.ToString("N")[..8], [owner.Sub], allowGuests: true);
        Directory.PutGroup(security, "Bảo mật " + security.ToString("N")[..8]);
        Directory.AddMember(open, "user", guest.Sub);
        Directory.AddMember(security, "user", guest.Sub);
        await SyncAsync();

        var site = (await SitesOfAsync(open)).Single();
        (await SpaceAsync(site.SpaceId)).ExternalSharing.Should().BeNull("the organisation's level");
        (await PrincipalsAsync(guest.Sub)).Should().Contain([guest.Sub, open]).And.NotContain([security, StableGuidEveryone]);
        (await factory.BearerClient(guest).GetAsync($"/api/v1/workspaces/{site.SpaceId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Closed to guests at BlueID: nothing more is shared outside from the site; a guest still in the group stays until taken out there.
        Directory.PutCollaborationGroup(open, "Đối tác " + open.ToString("N")[..8], [owner.Sub]);
        await SyncAsync();
        (await SpaceAsync(site.SpaceId)).ExternalSharing.Should().Be(ExternalSharing.Off);
        (await PrincipalsAsync(guest.Sub)).Should().Contain(open);
        Directory.RemoveMember(open, "user", guest.Sub);
        await SyncAsync();
        (await PrincipalsAsync(guest.Sub)).Should().Equal(guest.Sub);
    }

    [Fact]
    public async Task Guests_stay_in_a_group_but_open_nothing_of_it_while_the_organisation_shows_them_no_group_content()
    {
        var (owner, member, guest) = (Someone(), Someone(), Someone(guest: true));
        var (group, other) = (Guid.NewGuid(), Guid.NewGuid());
        Directory.PutCollaborationGroup(group, "Khách " + group.ToString("N")[..8], [owner.Sub], allowGuests: true);
        Directory.PutCollaborationGroup(other, "Khác " + other.ToString("N")[..8], [owner.Sub], allowGuests: true);
        foreach (var g in new[] { group, other }) Directory.AddMember(g, "user", guest.Sub);
        Directory.AddMember(group, "user", member.Sub);
        await SyncAsync();
        var space = (await SitesOfAsync(group)).Single().SpaceId;
        var file = (await StorageTests.UploadAsync(factory.BearerClient(owner), space, null, "chung.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        await SeesAsync(guest, true);

        try
        {
            // The event closes every group at once; nobody else notices.
            Directory.GuestsMayAccess = false;
            (await EventAsync("tenant.collaboration_groups_changed", Guid.Parse(FakeBlueId.TenantA), BlueIdEventTests.NextTenantSeq(), new() { ["guestsMayAccess"] = false }, "tenant")).Should().Be(HttpStatusCode.Accepted);
            await SeesAsync(guest, false);
            await SeesAsync(member, true);
            (await PrincipalsAsync(guest.Sub)).Should().Equal(guest.Sub);
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                (await db.UserGroupMembers.CountAsync(m => m.UserId == guest.Sub)).Should().Be(2, "still a member of both");
                (await Application.Features.Pages.NewsDigestMail.RecipientsAsync(db, [], [group], CancellationToken.None)).Should().Contain(member.Sub).And.NotContain(guest.Sub);
            }
            // A round that brings the group for another reason keeps it closed.
            Directory.PutCollaborationGroup(group, "Khách mới " + group.ToString("N")[..8], [owner.Sub], allowGuests: true);
            await SyncAsync();
            await SeesAsync(guest, false);

            // Opened again with the event missed: the round reads it, although no group changed.
            Directory.GuestsMayAccess = true;
            await SyncAsync();
            await SeesAsync(guest, true);
            (await PrincipalsAsync(guest.Sub)).Should().Contain([group, other]);

            // Closed with the event missed, then a BlueID that does not say (before 1.89): guests have access.
            Directory.GuestsMayAccess = false;
            await SyncAsync();
            await SeesAsync(guest, false);
            Directory.GuestsMayAccess = null;
            await SyncAsync();
            await SeesAsync(guest, true);
        }
        finally
        {
            Directory.GuestsMayAccess = true;
            await SyncAsync();
        }

        async Task SeesAsync(FakeBlueId.Person who, bool sees)
        {
            foreach (var url in new[] { $"/api/v1/workspaces/{space}", $"/api/v1/files/{file}" })
            {
                var status = (await factory.BearerClient(who).GetAsync(url)).StatusCode;
                if (sees) status.Should().Be(HttpStatusCode.OK, url);
                else status.Should().BeOneOf([HttpStatusCode.NotFound, HttpStatusCode.Forbidden], url);
            }
        }
    }

    [Fact]
    public async Task A_group_anyone_may_create_never_takes_the_name_or_the_roles_of_a_security_group()
    {
        var owner = Someone();
        var (trap, real) = (Guid.NewGuid(), Guid.NewGuid());
        var name = "Được chia sẻ " + real.ToString("N")[..8];
        Directory.PutCollaborationGroup(trap, name, [owner.Sub]);
        await SyncAsync();
        Directory.PutGroup(real, name);
        await SyncAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.UserGroups.AsNoTracking().SingleAsync(g => g.Id == real)).Name.Should().Be(name, "policies find security groups by name");
        (await db.UserGroups.AsNoTracking().SingleAsync(g => g.Id == trap)).Name.Should().NotBe(name);
        (await SpaceAsync((await SitesOfAsync(trap)).Single().SpaceId)).Name.Should().Be(name, "the site shows the name given at BlueID");

        var admin = await factory.AdminClientAsync();
        var role = (await (await admin.GetAsync("/api/v1/roles")).ReadJsonAsync()).EnumerateArray().First(r => !r.GetProperty("code").GetString()!.StartsWith("quan_tri", StringComparison.Ordinal)).GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync($"/api/v1/user-groups/{trap}/roles", new { roleIds = new[] { role } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task BlueAdmin_sees_the_group_of_a_site_and_is_sent_to_the_group_for_what_the_group_decides()
    {
        var (owner, other) = (Someone(), Someone());
        var group = Guid.NewGuid();
        Directory.PutCollaborationGroup(group, "Nhóm " + group.ToString("N")[..8], [owner.Sub], visibility: "PUBLIC");
        await SyncAsync();
        var site = (await SitesOfAsync(group)).Single();
        site.Privacy.Should().Be(SitePrivacy.Public);
        (await factory.BearerClient(other).GetAsync($"/api/v1/workspaces/{site.SpaceId}")).StatusCode.Should().Be(HttpStatusCode.OK, "everyone in the organisation reads a public group's site");

        var admin = BlueAdmin();
        var url = $"/blueadmin/v1/sites/{site.Id}";
        var read = await admin.GetAsync(url);
        (await read.ReadJsonAsync()).GetProperty("data").GetProperty("groupId").GetString().Should().Be(group.ToString());
        var patch = new HttpRequestMessage(HttpMethod.Patch, url) { Content = JsonContent.Create(new { name = "Tên khác", owners = new[] { other.Sub.ToString() } }) };
        patch.Headers.TryAddWithoutValidation("If-Match", read.Headers.ETag!.Tag);
        await ManagedAsync(await admin.SendAsync(patch));
        (await SpaceAsync(site.SpaceId)).Name.Should().NotBe("Tên khác", "all or nothing");
        await ManagedAsync(await admin.DeleteAsync(url));
        // The group takes no guests: the site is not opened to them from here either.
        var sharing = new HttpRequestMessage(HttpMethod.Patch, url) { Content = JsonContent.Create(new { externalSharing = "ANYONE" }) };
        sharing.Headers.TryAddWithoutValidation("If-Match", read.Headers.ETag!.Tag);
        await ManagedAsync(await admin.SendAsync(sharing));
        var guest = Someone(guest: true);
        await SyncAsync();
        (await factory.BearerClient(owner).PostAsJsonAsync($"/api/v1/workspaces/{site.SpaceId}/members", new { userIds = new[] { guest.Sub }, role = "viewer" })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        async Task<JsonElement> GroupAsync() => (await (await admin.GetAsync($"/blueadmin/v1/groups/{group}")).ReadJsonAsync()).GetProperty("data");
        var open = await GroupAsync();
        (open.GetProperty("state").GetString(), open.GetProperty("siteId").GetString()).Should().Be(("PROVISIONED", site.Id.ToString()));
        open.GetProperty("url").GetString().Should().EndWith("/sites/" + site.UrlAlias);
        (await admin.GetAsync($"/blueadmin/v1/groups/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // The same in BlueDrive itself, for the owner.
        var mine = factory.BearerClient(owner);
        (await mine.DeleteAsync($"/api/v1/workspaces/{site.SpaceId}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await mine.DeleteAsync($"/api/v1/sites/{site.Id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);

        Directory.Remove("groups", group);
        await SyncAsync();
        var closed = await GroupAsync();
        (closed.GetProperty("state").GetString(), closed.GetProperty("url").ValueKind).Should().Be(("CLOSED", JsonValueKind.Null));
        await ManagedAsync(await admin.PostAsync($"{url}/restore", null));
        // Emptying the trash is still the administrator's; a group restored after that starts with a new, empty site.
        (await admin.PostAsync($"{url}/purge", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        Directory.PutCollaborationGroup(group, "Nhóm " + group.ToString("N")[..8], [owner.Sub]);
        await SyncAsync();
        (await SitesOfAsync(group)).Should().ContainSingle().Which.Id.Should().NotBe(site.Id);
    }

    [Fact]
    public async Task The_group_activity_report_has_a_row_for_every_group_with_a_site_also_an_idle_one()
    {
        var owner = Someone();
        var (busy, idle, waiting) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Directory.PutCollaborationGroup(busy, "Bận " + busy.ToString("N")[..8], [owner.Sub]);
        Directory.PutCollaborationGroup(idle, "Rảnh " + idle.ToString("N")[..8], [owner.Sub]);
        Directory.PutCollaborationGroup(waiting, "Chờ " + waiting.ToString("N")[..8], []);
        await SyncAsync();
        var space = (await SitesOfAsync(busy)).Single().SpaceId;
        var file = (await StorageTests.UploadAsync(factory.BearerClient(owner), space, null, "ke-hoach.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        (await factory.BearerClient(owner).GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        // Reports end yesterday, so today's activity is counted through the same query over today.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var today = DateTime.UtcNow.Date;
            var spaces = new[] { space, (await SitesOfAsync(idle)).Single().SpaceId };
            var activity = await Api.BlueAdmin.BlueAdminReportsController.SpaceActivityAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), spaces, today.AddDays(-1), today.AddDays(1), CancellationToken.None);
            activity[space].ActiveFiles.Should().Be(1, "one file, uploaded and opened, counts once");
            activity[space].Last.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(5));
        }

        var admin = BlueAdmin();
        var rows = new Dictionary<string, JsonElement>();
        string? cursor = null;
        do
        {
            var page = (await (await admin.GetAsync("/blueadmin/v1/reports/groupActivity?period=D7&top=2" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)))).ReadJsonAsync()).GetProperty("data");
            foreach (var r in page.GetProperty("rows").EnumerateArray()) rows.Add(r.GetProperty("group").GetProperty("id").GetString()!, r);
            cursor = page.GetProperty("nextCursor").GetString();
        } while (cursor is not null);
        var used = rows[busy.ToString()];
        used.GetProperty("files").GetInt32().Should().Be(1);
        used.GetProperty("storageUsed").GetInt64().Should().BePositive();
        rows[idle.ToString()].GetProperty("lastActivityDate").ValueKind.Should().Be(JsonValueKind.Null);
        rows[idle.ToString()].GetProperty("activeFiles").GetInt32().Should().Be(0);
        rows.Should().NotContainKey(waiting.ToString(), "its site is not made yet");
        var pending = (await (await admin.GetAsync($"/blueadmin/v1/groups/{waiting}")).ReadJsonAsync()).GetProperty("data");
        (pending.GetProperty("state").GetString(), pending.GetProperty("storageUsed").GetInt64()).Should().Be(("PENDING", 0L));
    }

    private HttpClient BlueAdmin()
    {
        var c = factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            factory.BlueId.AccessToken(FakeBlueId.Person.Member(roles: ["Drive.Admin", "Site.Admin"]), scope: "openid drive.admin"));
        return c;
    }

    private static readonly Guid StableGuidEveryone = Domain.Common.StableGuid.Everyone;

    private static async Task ManagedAsync(HttpResponseMessage r)
    {
        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("errors")[0].GetProperty("code").GetString().Should().Be("site_managed_by_group");
    }

    private Task SyncAsync() => factory.Services.GetRequiredService<BlueIdDirectorySync>().RunOnceAsync(CancellationToken.None);

    private async Task<List<Site>> SitesOfAsync(Guid group)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Sites.AsNoTracking().Where(s => s.GroupId == group).ToListAsync();
    }

    private async Task<Workspace> SpaceAsync(Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Workspaces.AsNoTracking().SingleAsync(w => w.Id == id);
    }

    private async Task<List<Guid>> OwnersAsync(Guid space)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().WorkspaceMembers.AsNoTracking()
            .Where(m => m.WorkspaceId == space && (m.MemberRole == WorkspaceMemberRole.Owner || m.MemberRole == WorkspaceMemberRole.Manager)).Select(m => m.UserId).ToListAsync();
    }

    private async Task<List<Guid>> PrincipalsAsync(Guid user)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().PrincipalMemberships.AsNoTracking().Where(m => m.UserId == user).Select(m => m.PrincipalId).ToListAsync();
    }

    private async Task<HttpStatusCode> EventAsync(string type, Guid subject, long seq, Dictionary<string, object> payload, string subjectType = "group")
    {
        using var c = factory.CreateClient();
        var content = new StringContent(factory.BlueId.SecurityEvent(type, subjectType, subject.ToString(), seq, payload), Encoding.ASCII);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/secevent+jwt");
        return (await c.PostAsync("/blueid/events", content)).StatusCode;
    }
}
