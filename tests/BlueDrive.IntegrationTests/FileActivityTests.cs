using System.Net;
using System.Net.Http.Json;
using System.Text;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-139: a file's own activity in its details pane (who did what, when), for whoever may open the file.</summary>
[Collection(ApiCollection.Name)]
public class FileActivityTests(ApiFactory factory)
{
    [Fact]
    public async Task Shows_the_files_own_content_events_newest_first_and_hides_it_from_others()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var file = (await StorageTests.UploadAsync(c, ws, null, "hoat-dong.txt", Encoding.UTF8.GetBytes("v1"))).GetProperty("fileId").GetGuid();
        await StorageTests.UploadAsync(c, ws, null, "tep-khac.txt", Encoding.UTF8.GetBytes("x"));
        (await c.PutAsJsonAsync($"/api/v1/files/{file}/name", new { name = "hoat-dong-moi.txt" })).EnsureSuccessStatusCode();
        await c.GetAsync($"/api/v1/files/{file}/download");

        var res = await c.GetAsync($"/api/v1/files/{file}/activity");
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        var items = (await res.ReadJsonAsync()).GetProperty("items").EnumerateArray().ToList();
        var actions = items.Select(i => i.GetProperty("action").GetString()).ToList();
        actions.Should().StartWith("rename").And.Contain("upload");
        actions.Should().NotContain("download", "views and downloads are not activity lines");
        items.Should().NotContain(i => i.GetProperty("resourceName").GetString() == "tep-khac.txt", "only this file's events");
        items[0].GetProperty("fullName").GetString().Should().NotBeNullOrEmpty();
        items[0].TryGetProperty("detail", out _).Should().BeFalse("the audit detail is not shown");

        var (stranger, _, _) = await factory.CreateUserClientAsync("bien_tap");
        (await stranger.GetAsync($"/api/v1/files/{file}/activity")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task My_activity_lists_what_others_did_to_my_files()
    {
        // OD-176: a personal feed of other people's changes to one's own files (not one's own, not views).
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (friend, friendId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "ke-hoach.txt", Encoding.UTF8.GetBytes("v1"))).GetProperty("fileId").GetGuid();
        await (await owner.PostAsJsonAsync("/api/v1/shares", new { resourceType = "file", resourceId = file, targets = new[] { new { type = "user", id = friendId } }, accessLevel = 3 })).ReadJsonAsync();
        (await friend.PutAsJsonAsync($"/api/v1/files/{file}/name", new { name = "ke-hoach-2027.txt" })).EnsureSuccessStatusCode();
        await friend.GetAsync($"/api/v1/files/{file}/download");

        var mine = (await (await owner.GetAsync("/api/v1/me/activity")).ReadJsonAsync()).EnumerateArray().ToList();
        mine.Should().ContainSingle();
        mine[0].GetProperty("action").GetString().Should().Be("rename");
        mine[0].GetProperty("userId").GetGuid().Should().Be(friendId);
        mine[0].GetProperty("resourceId").GetGuid().Should().Be(file);
        (await (await friend.GetAsync("/api/v1/me/activity")).ReadJsonAsync()).GetArrayLength().Should().Be(0, "nobody touched the friend's own files");
    }

    [Fact]
    public async Task People_lists_who_I_share_with_both_ways()
    {
        // OD-007: the "People" view — collaborators and the items between us.
        var (me, meId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (friend, friendId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (other, otherId, _) = await factory.CreateUserClientAsync("bien_tap");
        var mine = (await StorageTests.UploadAsync(me, await StorageTests.PersonalWorkspaceAsync(me), null, "cua-toi.txt", Encoding.UTF8.GetBytes("a"))).GetProperty("fileId").GetGuid();
        var theirs = (await StorageTests.UploadAsync(friend, await StorageTests.PersonalWorkspaceAsync(friend), null, "cua-ban.txt", Encoding.UTF8.GetBytes("b"))).GetProperty("fileId").GetGuid();
        var toOther = (await StorageTests.UploadAsync(me, await StorageTests.PersonalWorkspaceAsync(me), null, "cho-nguoi-khac.txt", Encoding.UTF8.GetBytes("c"))).GetProperty("fileId").GetGuid();
        async Task Share(HttpClient c, Guid file, Guid to) =>
            await (await c.PostAsJsonAsync("/api/v1/shares", new { resourceType = "file", resourceId = file, targets = new[] { new { type = "user", id = to } }, accessLevel = 1 })).ReadJsonAsync();
        await Share(me, mine, friendId);
        await Share(friend, theirs, meId);
        await Share(me, toOther, otherId);

        var people = (await (await me.GetAsync("/api/v1/shares/people")).ReadJsonAsync()).EnumerateArray().ToList();
        var f = people.Single(p => p.GetProperty("user").GetProperty("id").GetGuid() == friendId);
        f.GetProperty("sharedWithMe").GetInt32().Should().Be(1);
        f.GetProperty("sharedByMe").GetInt32().Should().Be(1);
        people.Single(p => p.GetProperty("user").GetProperty("id").GetGuid() == otherId).GetProperty("sharedWithMe").GetInt32().Should().Be(0);
        people.Should().NotContain(p => p.GetProperty("user").GetProperty("id").GetGuid() == meId);

        var byMe = (await (await me.GetAsync($"/api/v1/shares/by-me?with={friendId}")).ReadJsonAsync()).GetProperty("items").EnumerateArray().ToList();
        byMe.Should().ContainSingle().Which.GetProperty("item").GetProperty("id").GetGuid().Should().Be(mine);
        var withMe = (await (await me.GetAsync($"/api/v1/shares/with-me?sharedBy={friendId}")).ReadJsonAsync()).GetProperty("items").EnumerateArray().ToList();
        withMe.Should().ContainSingle().Which.GetProperty("item").GetProperty("id").GetGuid().Should().Be(theirs);
        (await (await other.GetAsync("/api/v1/shares/people")).ReadJsonAsync()).EnumerateArray()
            .Should().ContainSingle().Which.GetProperty("user").GetProperty("id").GetGuid().Should().Be(meId);
    }
}
