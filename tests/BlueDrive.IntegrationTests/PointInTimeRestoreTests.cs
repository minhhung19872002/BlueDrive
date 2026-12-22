using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-098, SP-271: a drive or a Space's library put back as it was at an earlier moment.</summary>
[Collection(ApiCollection.Name)]
public class PointInTimeRestoreTests(ApiFactory factory)
{
    private static async Task OkAsync(Task<HttpResponseMessage> call)
    {
        var r = await call;
        r.IsSuccessStatusCode.Should().BeTrue($"{r.RequestMessage!.RequestUri} said {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    private static object Items(params (string Type, Guid Id)[] items) => new { items = items.Select(i => new { type = i.Type, id = i.Id }) };

    private static async Task<Guid> FolderAsync(HttpClient c, Guid ws, Guid? parent, string name)
    {
        var r = await c.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, parentId = parent, name });
        return (await r.ReadJsonAsync()).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> FileAsync(HttpClient c, Guid ws, Guid? folder, string name, string text)
        => (await StorageTests.UploadAsync(c, ws, folder, name, Encoding.UTF8.GetBytes(text))).GetProperty("fileId").GetGuid();

    private static Task MoveAsync(HttpClient c, Guid ws, Guid? to, params (string Type, Guid Id)[] items)
        => OkAsync(c.PostAsJsonAsync("/api/v1/items/move", new { items = items.Select(i => new { type = i.Type, id = i.Id }), targetWorkspaceId = ws, targetFolderId = to }));

    /// <summary>Every live path of the drive with the size of its file.</summary>
    private static async Task<List<string>> TreeAsync(HttpClient c, Guid ws, Guid? folder = null, string at = "")
    {
        var list = (await (await c.GetAsync($"/api/v1/workspaces/{ws}/items?pageSize=200{(folder is { } f ? $"&folderId={f}" : "")}")).ReadJsonAsync()).GetProperty("items");
        var result = new List<string>();
        foreach (var i in list.EnumerateArray())
        {
            var path = $"{at}/{i.GetProperty("name").GetString()}";
            if (i.GetProperty("type").GetString() == "folder")
            {
                result.Add(path + "/");
                result.AddRange(await TreeAsync(c, ws, i.GetProperty("id").GetGuid(), path));
            }
            else result.Add($"{path} {i.GetProperty("sizeBytes").GetInt64()}");
        }
        return result;
    }

    private static async Task<DateTime> MomentAsync()
    {
        await Task.Delay(50);
        var at = DateTime.UtcNow;
        await Task.Delay(50);
        return at;
    }

    private static async Task<JsonElement> RestoreAsync(HttpClient c, Guid ws, DateTime at)
    {
        for (var i = 0; ; i++)
        {
            var r = await (await c.PostAsJsonAsync($"/api/v1/workspaces/{ws}/point-restore", new { at })).ReadJsonAsync();
            if (!r.GetProperty("more").GetBoolean() || i > 20) return r;
        }
    }

    [Fact]
    public async Task A_drive_goes_back_to_an_earlier_moment_and_forward_again()
    {
        var (me, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(me);
        var plans = await FolderAsync(me, ws, null, "Plans");
        var old = await FolderAsync(me, ws, plans, "Old");
        var other = await FolderAsync(me, ws, null, "Other");
        var budget = await FileAsync(me, ws, plans, "budget.txt", "one");
        var deep = await FileAsync(me, ws, old, "deep.txt", "deep");
        var a = await FileAsync(me, ws, other, "a.txt", "a");
        var b = await FileAsync(me, ws, other, "b.txt", "bb");
        var untouched = await FileAsync(me, ws, other, "untouched.txt", "same");
        var binned = await FileAsync(me, ws, other, "binned.txt", "was in the trash");
        await OkAsync(me.PostAsJsonAsync("/api/v1/items/delete", Items(("file", binned))));
        var before = await TreeAsync(me, ws);
        var at = await MomentAsync();

        // New content, swapped names, two folders put into each other the other way round, trash both ways.
        await StorageTests.UploadAsync(me, ws, plans, "budget.txt", Encoding.UTF8.GetBytes("a longer text"), target: budget);
        await OkAsync(me.PutAsJsonAsync($"/api/v1/files/{a}/name", new { name = "tmp.txt" }));
        await OkAsync(me.PutAsJsonAsync($"/api/v1/files/{b}/name", new { name = "a.txt" }));
        await OkAsync(me.PutAsJsonAsync($"/api/v1/files/{a}/name", new { name = "b.txt" }));
        await MoveAsync(me, ws, null, ("folder", old));
        await MoveAsync(me, ws, old, ("folder", plans));
        var added = await FolderAsync(me, ws, null, "Added");
        await FileAsync(me, ws, added, "new.txt", "new");
        await MoveAsync(me, ws, added, ("file", deep));
        await OkAsync(me.PostAsJsonAsync("/api/v1/trash/restore", Items(("file", binned))));
        await OkAsync(me.PostAsJsonAsync("/api/v1/items/delete", Items(("folder", other))));
        await FolderAsync(me, ws, null, "Other");
        var after = await TreeAsync(me, ws);
        after.Should().NotBeEquivalentTo(before);
        var later = await MomentAsync();

        var days = await (await me.GetAsync($"/api/v1/workspaces/{ws}/point-restore/days?offsetMinutes=420")).ReadJsonAsync();
        days.EnumerateArray().Sum(d => d.GetProperty("changes").GetInt32()).Should().BeGreaterThan(15);
        var changes = (await (await me.GetAsync($"/api/v1/workspaces/{ws}/point-restore/changes")).ReadJsonAsync()).GetProperty("items");
        changes[0].GetProperty("op").GetString().Should().Be("create");
        changes[0].GetProperty("name").GetString().Should().Be("Other");
        var preview = await (await me.GetAsync($"/api/v1/workspaces/{ws}/point-restore/preview?at={at:O}")).ReadJsonAsync();
        preview.GetProperty("toTrash").GetInt32().Should().Be(3, "Added, new.txt and the second Other");
        preview.GetProperty("fromTrash").GetInt32().Should().Be(1);
        preview.GetProperty("content").GetInt32().Should().Be(1);
        preview.GetProperty("unavailable").GetInt32().Should().Be(0);

        var run = await RestoreAsync(me, ws, at);
        run.GetProperty("failed").GetInt32().Should().Be(0, run.ToString());
        (await TreeAsync(me, ws)).Should().BeEquivalentTo(before);
        (await me.GetAsync($"/api/v1/files/{untouched}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await RestoreAsync(me, ws, at)).GetProperty("done").GetInt32().Should().Be(0, "it is already as it was");

        // The restore itself can be undone.
        run = await RestoreAsync(me, ws, later);
        run.GetProperty("failed").GetInt32().Should().Be(0, run.ToString());
        (await TreeAsync(me, ws)).Should().BeEquivalentTo(after);

        (await me.PostAsJsonAsync($"/api/v1/workspaces/{ws}/point-restore", new { at = DateTime.UtcNow.AddDays(-31) })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await me.PostAsJsonAsync($"/api/v1/workspaces/{ws}/point-restore", new { at = DateTime.UtcNow.AddDays(1) })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var (stranger, _, _) = await factory.CreateUserClientAsync("bien_tap");
        (await stranger.PostAsJsonAsync($"/api/v1/workspaces/{ws}/point-restore", new { at })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.GetAsync($"/api/v1/workspaces/{ws}/point-restore/changes")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_library_goes_back_only_for_who_manages_the_space()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var created = await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = $"Restore {Guid.NewGuid():N}", type = "group" });
        var ws = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        await OkAsync(owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { memberId }, role = "editor" }));
        var file = await FileAsync(member, ws, null, "report.txt", "first");
        var at = await MomentAsync();
        await StorageTests.UploadAsync(member, ws, null, "report.txt", Encoding.UTF8.GetBytes("damaged by mistake"), target: file);
        await FileAsync(member, ws, null, "extra.txt", "x");

        (await member.PostAsJsonAsync($"/api/v1/workspaces/{ws}/point-restore", new { at })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await member.GetAsync($"/api/v1/workspaces/{ws}/point-restore/days")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var changes = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/point-restore/changes")).ReadJsonAsync()).GetProperty("items");
        changes.EnumerateArray().Select(c => c.GetProperty("name").GetString()).Should().StartWith(new[] { "extra.txt", "report.txt" });
        changes[0].GetProperty("by").GetString().Should().NotBeNullOrEmpty();
        (await RestoreAsync(owner, ws, at)).GetProperty("failed").GetInt32().Should().Be(0);
        (await TreeAsync(owner, ws)).Should().Equal("/report.txt 5");
    }
}
