using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-051 / SP-183: "Request files" — an anyone link to a folder that only takes uploads.</summary>
[Collection(ApiCollection.Name)]
public class FileRequestTests(ApiFactory factory)
{
    private static Task<HttpResponseMessage> SendAsync(HttpClient c, string token, string name, string? sender)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes("nội dung"));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(content, "file", name);
        if (sender is not null) form.Add(new StringContent(sender), "senderName");
        return c.PostAsync($"/api/v1/public/s/{token}/request/files", form);
    }

    [Fact]
    public async Task Anyone_with_the_request_uploads_without_seeing_the_folder_and_the_file_is_the_requesters()
    {
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Hồ sơ nộp" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await StorageTests.UploadAsync(owner, ws, folder, "bí mật.txt", Encoding.UTF8.GetBytes("x"));

        var created = await owner.PostAsJsonAsync("/api/v1/share-links/file-requests", new { folderId = folder });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var link = await created.ReadJsonAsync();
        link.GetProperty("fileRequest").GetBoolean().Should().BeTrue();
        link.GetProperty("url").GetString().Should().Contain("/r/");
        var token = link.GetProperty("token").GetString()!;

        var anon = factory.CreateClient();
        var info = await (await anon.GetAsync($"/api/v1/public/s/{token}/request")).ReadJsonAsync();
        info.GetProperty("folderName").GetString().Should().Be("Hồ sơ nộp");
        info.GetProperty("requestedByName").GetString().Should().NotBeNullOrEmpty();
        // The share-link side shows nothing of it: no folder listing for whoever holds the address.
        (await anon.GetAsync($"/api/v1/public/s/{token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await anon.PostAsJsonAsync($"/api/v1/public/s/{token}/open", new { })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await SendAsync(anon, token, "bai-nop.txt", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the sender says who they are");
        var sent = await SendAsync(anon, token, "bai-nop.txt", "Nguyễn Lan");
        sent.StatusCode.Should().Be(HttpStatusCode.OK, await sent.Content.ReadAsStringAsync());
        (await sent.ReadJsonAsync()).GetProperty("name").GetString().Should().Be("Nguyễn Lan - bai-nop.txt");
        // A second file of the same name is kept as another copy, never over the first (the sender cannot replace anything).
        (await (await SendAsync(anon, token, "bai-nop.txt", "Nguyễn Lan")).ReadJsonAsync()).GetProperty("name").GetString().Should().NotBe("Nguyễn Lan - bai-nop.txt");

        var items = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={folder}")).ReadJsonAsync()).GetProperty("items").EnumerateArray().ToList();
        var file = items.Single(i => i.GetProperty("name").GetString() == "Nguyễn Lan - bai-nop.txt");
        file.GetProperty("createdBy").GetGuid().Should().Be(ownerId);
        items.Should().HaveCount(3);

        // Stopping the request (revoking the link) closes it.
        (await owner.DeleteAsync($"/api/v1/share-links/{link.GetProperty("id").GetGuid()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SendAsync(anon, token, "muon.txt", "Nguyễn Lan")).StatusCode.Should().Be(HttpStatusCode.Gone);
    }

    [Fact]
    public async Task Only_people_who_may_upload_and_share_there_can_ask_and_a_request_ends_with_their_right()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Riêng" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var (other, otherId, _) = await factory.CreateUserClientAsync("bien_tap");
        (await other.PostAsJsonAsync("/api/v1/share-links/file-requests", new { folderId = folder })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Someone given full control asks for files; once that access is taken away, the request no longer takes any.
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        var grant = await owner.PostAsJsonAsync($"/api/v1/items/{folder}/permissions", new { targets = new[] { new { kind = "user", id = otherId } }, levelId = levels["owner"], notify = false });
        grant.IsSuccessStatusCode.Should().BeTrue(await grant.Content.ReadAsStringAsync());
        var res = await other.PostAsJsonAsync("/api/v1/share-links/file-requests", new { folderId = folder });
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        var token = (await res.ReadJsonAsync()).GetProperty("token").GetString()!;
        var anon = factory.CreateClient();
        (await SendAsync(anon, token, "a.txt", "Khách")).StatusCode.Should().Be(HttpStatusCode.OK);

        var rows = (await (await owner.GetAsync($"/api/v1/items/{folder}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray()
            .Where(e => e.GetProperty("principalId").GetGuid() == otherId).ToList();
        foreach (var row in rows) (await owner.DeleteAsync($"/api/v1/items/{folder}/permissions/{row.GetProperty("id").GetGuid()}")).EnsureSuccessStatusCode();
        (await SendAsync(anon, token, "b.txt", "Khách")).StatusCode.Should().Be(HttpStatusCode.Gone);
    }
}
