using System.Net;
using System.Net.Http.Json;
using System.Text;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>SP-177: "Pin to top" — up to three items of a folder shown above its list, pinned by whoever may edit the folder.</summary>
[Collection(ApiCollection.Name)]
public class PinnedItemTests(ApiFactory factory)
{
    [Fact]
    public async Task Up_to_three_items_are_pinned_for_everyone_who_sees_them_and_only_editors_pin()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Ghim" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var sub = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, parentId = folder, name = "Mẫu biểu" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var files = new List<Guid>();
        for (var i = 1; i <= 3; i++)
            files.Add((await StorageTests.UploadAsync(owner, ws, folder, $"quy-dinh-{i}.txt", Encoding.UTF8.GetBytes("x"))).GetProperty("fileId").GetGuid());

        foreach (var (type, id) in new[] { ("file", files[1]), ("folder", sub), ("file", files[0]) })
            (await owner.PutAsJsonAsync("/api/v1/pinned", new { resourceType = type, id, pinned = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var fourth = await owner.PutAsJsonAsync("/api/v1/pinned", new { resourceType = "file", id = files[2], pinned = true });
        fourth.StatusCode.Should().Be(HttpStatusCode.BadRequest, "three per folder, like SharePoint");

        var pinned = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/pinned?folderId={folder}")).ReadJsonAsync()).EnumerateArray().ToList();
        pinned.Select(p => p.GetProperty("id").GetGuid()).Should().Equal(files[1], sub, files[0]);
        pinned.Should().OnlyContain(p => p.GetProperty("isPinned").GetBoolean());
        // The listing marks them too (the menu offers "Unpin").
        var listed = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={folder}")).ReadJsonAsync()).GetProperty("items").EnumerateArray();
        listed.Single(i => i.GetProperty("id").GetGuid() == files[2]).GetProperty("isPinned").GetBoolean().Should().BeFalse();
        // Another folder (here the top) has its own pins.
        (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/pinned")).ReadJsonAsync()).GetArrayLength().Should().Be(0);

        // Someone who may only view the folder sees the pins but cannot change them.
        var (reader, readerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await owner.PostAsJsonAsync($"/api/v1/items/{folder}/permissions", new { targets = new[] { new { kind = "user", id = readerId } }, levelId = levels["viewer"], notify = false }))
            .EnsureSuccessStatusCode();
        (await (await reader.GetAsync($"/api/v1/workspaces/{ws}/pinned?folderId={folder}")).ReadJsonAsync()).GetArrayLength().Should().Be(3);
        (await reader.PutAsJsonAsync("/api/v1/pinned", new { resourceType = "file", id = files[0], pinned = false })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Unpinning frees a place; a deleted item no longer shows.
        (await owner.PutAsJsonAsync("/api/v1/pinned", new { resourceType = "file", id = files[0], pinned = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.PutAsJsonAsync("/api/v1/pinned", new { resourceType = "file", id = files[2], pinned = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "folder", id = sub } } })).EnsureSuccessStatusCode();
        (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/pinned?folderId={folder}")).ReadJsonAsync()).EnumerateArray()
            .Select(p => p.GetProperty("id").GetGuid()).Should().Equal(files[1], files[2]);
    }
}
