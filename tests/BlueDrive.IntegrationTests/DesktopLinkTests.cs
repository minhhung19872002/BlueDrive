using System.Net;
using System.Net.Http.Json;
using System.Xml.Linq;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-130: Word, Excel and PowerPoint open a file from its private address, lock it and save it back.</summary>
[Collection(ApiCollection.Name)]
public class DesktopLinkTests(ApiFactory factory)
{
    private static readonly XNamespace D = "DAV:";

    private static async Task<(string Uri, string Path)> LinkAsync(HttpClient person, Guid file)
    {
        var made = await (await person.PostAsync($"/api/v1/files/{file}/desktop-link", null)).ReadJsonAsync();
        var uri = made.GetProperty("uri").GetString()!;
        return (uri, new Uri(uri[(uri.LastIndexOf('|') + 1)..]).PathAndQuery);
    }

    private static async Task ShareAsync(HttpClient owner, Guid file, Guid user, string level) =>
        (await owner.PostAsJsonAsync("/api/v1/shares", new { resourceType = "file", resourceId = file, targets = new[] { new { type = "user", id = user } }, accessLevel = level }))
            .EnsureSuccessStatusCode();

    /// <summary>A request as the desktop program sends it: no sign-in of any kind.</summary>
    private async Task<HttpResponseMessage> Dav(string method, string path, string? ifLock = null, string? lockToken = null, byte[]? body = null, string? depth = null)
    {
        using var program = factory.CreateClient();
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (ifLock is not null) request.Headers.TryAddWithoutValidation("If", $"(<{ifLock}>)");
        if (lockToken is not null) request.Headers.TryAddWithoutValidation("Lock-Token", $"<{lockToken}>");
        if (depth is not null) request.Headers.TryAddWithoutValidation("Depth", depth);
        if (body is not null) request.Content = new ByteArrayContent(body);
        return await program.SendAsync(request);
    }

    private async Task<string> LockAsync(string path)
    {
        var r = await Dav("LOCK", path, body: "<D:lockinfo xmlns:D=\"DAV:\"/>"u8.ToArray());
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return r.Headers.GetValues("Lock-Token").Single().Trim('<', '>');
    }

    private static async Task<string> ModeAsync(HttpClient person, Guid file) =>
        (await (await person.GetAsync($"/api/v1/office/config/{file}")).ReadJsonAsync()).GetProperty("mode").GetString()!;

    [Fact]
    public async Task A_desktop_program_opens_locks_and_saves_a_file_by_its_private_address()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (editor, editorId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "Hợp đồng 100% #1.docx", WopiTests.Docx("mot"))).GetProperty("fileId").GetGuid();
        await ShareAsync(owner, file, editorId, "edit");

        var (uri, path) = await LinkAsync(owner, file);
        uri.Should().StartWith("ms-word:ofe|u|http").And.EndWith(".docx").And.NotContain("%25").And.NotContain("%23");
        (await Dav("OPTIONS", path)).Headers.GetValues("DAV").Single().Should().Be("1, 2");
        var found = XDocument.Parse(await (await Dav("PROPFIND", path, depth: "0")).Content.ReadAsStringAsync());
        found.Descendants(D + "getcontentlength").Single().Value.Should().Be(WopiTests.Docx("mot").Length.ToString());
        var folder = await Dav("PROPFIND", path[..path.LastIndexOf('/')], depth: "1");
        folder.StatusCode.Should().Be(HttpStatusCode.MultiStatus);
        XDocument.Parse(await folder.Content.ReadAsStringAsync()).Descendants(D + "response").Should().HaveCount(2);
        var read = await Dav("GET", path);
        (await read.Content.ReadAsByteArrayAsync()).Should().NotBeEmpty();
        using (var program = factory.CreateClient())
        {
            var again = new HttpRequestMessage(HttpMethod.Get, path);
            again.Headers.IfNoneMatch.Add(read.Headers.ETag!);
            (await program.SendAsync(again)).StatusCode.Should().Be(HttpStatusCode.NotModified, "Word leaves Protected View only then");
        }
        var head = await Dav("HEAD", path);
        head.Headers.ETag.Should().Be(read.Headers.ETag);

        // Locked: nobody else saves, the second program is told by whom, the web editor opens read-only.
        (await ModeAsync(editor, file)).Should().Be("edit");
        var held = await LockAsync(path);
        var (_, other) = await LinkAsync(editor, file);
        await Dav("GET", other);
        var refused = await Dav("LOCK", other);
        ((int)refused.StatusCode).Should().Be(423);
        (await refused.Content.ReadAsStringAsync()).Should().Contain("activelock").And.NotContain(held);
        ((int)(await Dav("PUT", other, body: WopiTests.Docx("chen ngang"))).StatusCode).Should().Be(423);
        (await ModeAsync(editor, file)).Should().Be("view");
        (await Dav("LOCK", path, ifLock: held)).StatusCode.Should().Be(HttpStatusCode.OK, "the holder renews it");

        // Saving makes a version, again and again.
        (await Dav("PUT", path, ifLock: held, body: WopiTests.Docx("hai"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Dav("PUT", path, ifLock: held, body: WopiTests.Docx("ba"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await owner.GetAsync($"/api/v1/files/{file}/versions")).ReadJsonAsync()).EnumerateArray().Should().HaveCount(3);
        (await Dav("UNLOCK", path, lockToken: held)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ModeAsync(editor, file)).Should().Be("edit");

        // The other program still has the first version: it does not overwrite the third.
        var late = await LockAsync(other);
        (await Dav("PUT", other, ifLock: late, body: WopiTests.Docx("cu"))).StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        await Dav("UNLOCK", other, lockToken: late);
    }

    [Fact]
    public async Task An_address_gives_no_more_than_the_persons_rights_and_ends()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "bang.xlsx", WopiTests.Docx("bang"))).GetProperty("fileId").GetGuid();
        var picture = (await StorageTests.UploadAsync(owner, ws, null, "ghi chu.txt", "xin chao"u8.ToArray())).GetProperty("fileId").GetGuid();
        (await owner.PostAsync($"/api/v1/files/{picture}/desktop-link", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await reader.PostAsync($"/api/v1/files/{file}/desktop-link", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var own = (await StorageTests.UploadAsync(reader, await StorageTests.PersonalWorkspaceAsync(reader), null, "rieng.docx", WopiTests.Docx("rieng"))).GetProperty("fileId").GetGuid();
        await ShareAsync(owner, file, readerId, "download");
        var (uri, path) = await LinkAsync(reader, file);
        uri.Should().StartWith("ms-excel:ofv|u|");
        (await Dav("GET", path)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Dav("LOCK", path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Dav("PUT", path, body: WopiTests.Docx("sua"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Dav("GET", path[..(path.LastIndexOf('/') + 1)] + "khac.xlsx")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Dav("GET", "/dav/" + new string('a', 32) + "/bang.xlsx")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var shares = await (await owner.GetAsync($"/api/v1/shares?resourceType=file&resourceId={file}")).ReadJsonAsync();
        foreach (var share in shares.EnumerateArray()) await owner.DeleteAsync($"/api/v1/shares/{share.GetProperty("id").GetGuid()}");
        (await Dav("GET", path)).StatusCode.Should().Be(HttpStatusCode.NotFound, "the right was taken back");

        // Signed out everywhere (password changed) after the link was made, though the account stays active. The signed address of a
        // download ends with it too.
        var signed = (await (await reader.GetAsync($"/api/v1/files/{own}/download-url")).ReadJsonAsync()).GetProperty("url").GetString()!;
        (await Dav("GET", signed)).StatusCode.Should().Be(HttpStatusCode.OK);
        // So does the page of a link that asks to sign in.
        var link = (await (await reader.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = own, requireLogin = true })).ReadJsonAsync()).GetProperty("token").GetString();
        var opened = (await (await reader.PostAsJsonAsync($"/api/v1/public/s/{link}/open", new { })).ReadJsonAsync()).GetProperty("accessToken").GetString()!;
        var page = $"/api/v1/public/s/{link}/content?access={Uri.EscapeDataString(opened)}";
        (await Dav("GET", page)).StatusCode.Should().Be(HttpStatusCode.OK);
        var (_, theirs) = await LinkAsync(reader, own);
        (await Dav("GET", theirs)).StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.Services.GetRequiredService<BlueID.AspNetCore.IBlueIdRevocations>()
            .RevokeUserAsync(FakeBlueId.TenantA, readerId.ToString(), DateTimeOffset.UtcNow, "password_changed", default);
        (await Dav("GET", theirs)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Dav("GET", signed)).StatusCode.Should().Be(HttpStatusCode.Gone);
        (await Dav("GET", page)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var (_, mine) = await LinkAsync(owner, file);
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().DesktopLinks.IgnoreQueryFilters().Where(l => l.FileId == file)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        (await Dav("GET", mine)).StatusCode.Should().Be(HttpStatusCode.NotFound, "it was not used for too long");
    }
}
