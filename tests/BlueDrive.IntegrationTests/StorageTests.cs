using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>HSMT #18–24, #28, #39–40, #44–48, #57–62: lưu trữ lõi.</summary>
[Collection(ApiCollection.Name)]
public class StorageTests(ApiFactory factory)
{
    public static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public static async Task<Guid> PersonalWorkspaceAsync(HttpClient c)
        => (await (await c.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("personalWorkspaceId").GetGuid();

    public static async Task<JsonElement> UploadAsync(HttpClient c, Guid ws, Guid? folder, string name, byte[] bytes, string? relativePath = null, Guid? target = null)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(content, "file", name);
        form.Add(new StringContent(ws.ToString()), "workspaceId");
        if (folder.HasValue) form.Add(new StringContent(folder.Value.ToString()), "folderId");
        if (relativePath is not null) form.Add(new StringContent(relativePath), "relativePath");
        if (target.HasValue) form.Add(new StringContent(target.Value.ToString()), "targetFileId");
        return await (await c.PostAsync("/api/v1/files/upload", form)).ReadJsonAsync();
    }

    [Fact]
    public async Task Tus_resumable_upload_then_complete_creates_encrypted_file()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        var data = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Dân số và phát triển. ", 50_000)));
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));

        var create = new HttpRequestMessage(HttpMethod.Post, "/tus");
        create.Headers.Add("Tus-Resumable", "1.0.0");
        create.Headers.Add("Upload-Length", data.Length.ToString());
        create.Headers.Add("Upload-Metadata", $"filename {B64("báo cáo.txt")},workspaceId {B64(ws.ToString())}");
        create.Content = new ByteArrayContent([]);
        var created = await c.SendAsync(create);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var location = created.Headers.Location!.ToString();
        var tusId = location.TrimEnd('/').Split('/').Last();

        // Two chunks: simulates pause/resume.
        long offset = 0;
        foreach (var chunk in new[] { data[..400_000], data[400_000..] })
        {
            var patch = new HttpRequestMessage(HttpMethod.Patch, location);
            patch.Headers.Add("Tus-Resumable", "1.0.0");
            patch.Headers.Add("Upload-Offset", offset.ToString());
            patch.Content = new ByteArrayContent(chunk);
            patch.Content.Headers.ContentType = new MediaTypeHeaderValue("application/offset+octet-stream");
            (await c.SendAsync(patch)).StatusCode.Should().Be(HttpStatusCode.NoContent);
            offset += chunk.Length;
        }
        var head = new HttpRequestMessage(HttpMethod.Head, location);
        head.Headers.Add("Tus-Resumable", "1.0.0");
        (await c.SendAsync(head)).Headers.GetValues("Upload-Offset").Single().Should().Be(data.Length.ToString());

        var done = await (await c.PostAsJsonAsync($"/api/v1/uploads/{tusId}/complete", new { fileName = "báo cáo.txt", workspaceId = ws, tags = new[] { "dân số" } })).ReadJsonAsync();
        var fileId = done.GetProperty("fileId").GetGuid();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var v = await db.FileVersions.FirstAsync(x => x.FileId == fileId);
        v.IsEncrypted.Should().BeTrue();
        var raw = await File.ReadAllBytesAsync(Path.Combine(factory.StorageRoot, "storage", v.StorageKey.Replace('/', Path.DirectorySeparatorChar)));
        Encoding.UTF8.GetString(raw).Should().NotContain("Dân số", "content is encrypted at rest");

        var url = (await (await c.GetAsync($"/api/v1/files/{fileId}/download-url")).ReadJsonAsync()).GetProperty("url").GetString()!;
        var anon = factory.CreateClient();
        var full = await anon.GetByteArrayAsync(url);
        full.Should().Equal(data);
        var range = new HttpRequestMessage(HttpMethod.Get, url);
        range.Headers.Range = new RangeHeaderValue(100_000, 100_099);
        var partial = await anon.SendAsync(range);
        partial.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        (await partial.Content.ReadAsByteArrayAsync()).Should().Equal(data[100_000..100_100]);
    }

    [Fact]
    public async Task A_zip_lists_its_entries_for_who_may_view_it()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, body) in new[] { ("docs/a.txt", "alpha"), ("docs/sub/b.txt", "bravo bravo"), ("readme.md", "# hi") })
            {
                await using var w = new StreamWriter(zip.CreateEntry(path).Open());
                await w.WriteAsync(body);
            }
            zip.CreateEntry("empty/");
        }
        var file = (await UploadAsync(c, ws, null, "bundle.zip", buffer.ToArray())).GetProperty("fileId").GetGuid();

        var listing = await (await c.GetAsync($"/api/v1/files/{file}/archive")).ReadJsonAsync();
        listing.GetProperty("total").GetInt32().Should().Be(4);
        listing.GetProperty("truncated").GetBoolean().Should().BeFalse();
        var entries = listing.GetProperty("entries").EnumerateArray()
            .ToDictionary(e => e.GetProperty("path").GetString()!, e => (folder: e.GetProperty("isFolder").GetBoolean(), size: e.GetProperty("sizeBytes").GetInt64()));
        entries.Should().BeEquivalentTo(new Dictionary<string, (bool, long)>
        {
            ["docs/a.txt"] = (false, 5), ["docs/sub/b.txt"] = (false, 11), ["empty/"] = (true, 0), ["readme.md"] = (false, 4),
        });

        // Someone without access to the file sees nothing of it.
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        (await other.GetAsync($"/api/v1/files/{file}/archive")).IsSuccessStatusCode.Should().BeFalse();

        // Only a .zip is listed, and a damaged one says so.
        var text = (await UploadAsync(c, ws, null, "note.txt", "plain"u8.ToArray())).GetProperty("fileId").GetGuid();
        (await c.GetAsync($"/api/v1/files/{text}/archive")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var damaged = (await UploadAsync(c, ws, null, "broken.zip", [0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4, 5, 6, 7, 8])).GetProperty("fileId").GetGuid();
        var bad = await c.GetAsync($"/api/v1/files/{damaged}/archive");
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await bad.Content.ReadAsStringAsync()).Should().Contain("ZIP");
    }

    [Fact]
    public async Task Blocked_and_mismatched_files_are_rejected()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        var form = new MultipartFormDataContent { { new ByteArrayContent([0x4D, 0x5A, 0x90, 0]), "file", "setup.exe" }, { new StringContent(ws.ToString()), "workspaceId" } };
        var exe = await c.PostAsync("/api/v1/files/upload", form);
        exe.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        (await exe.Content.ReadAsStringAsync()).Should().Contain("thực thi");
        // Other products (BlueMail) branch on this code, not on the status or the text.
        JsonDocument.Parse(await exe.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("file_type_blocked");

        var fake = new MultipartFormDataContent { { new ByteArrayContent([0x4D, 0x5A, 0x90, 0, 1, 2, 3, 4]), "file", "anh.jpg" }, { new StringContent(ws.ToString()), "workspaceId" } };
        (await c.PostAsync("/api/v1/files/upload", fake)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
    }

    [Fact]
    public async Task Folder_upload_keeps_tree_and_drive_operations_work()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        await UploadAsync(c, ws, null, "a.png", Png, "Chiến dịch 2026/Ảnh/a.png");
        await UploadAsync(c, ws, null, "b.png", Png, "Chiến dịch 2026/Ảnh/b.png");
        var root = await (await c.GetAsync($"/api/v1/workspaces/{ws}/items")).ReadJsonAsync();
        var campaign = root.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("name").GetString() == "Chiến dịch 2026");
        var campaignId = campaign.GetProperty("id").GetGuid();
        var sub = await (await c.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={campaignId}")).ReadJsonAsync();
        var photos = sub.GetProperty("items")[0];
        photos.GetProperty("name").GetString().Should().Be("Ảnh");
        var photosId = photos.GetProperty("id").GetGuid();
        var files = await (await c.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={photosId}&sort=name")).ReadJsonAsync();
        files.GetProperty("total").GetInt32().Should().Be(2);
        var fileA = files.GetProperty("items")[0].GetProperty("id").GetGuid();

        var info = await (await c.GetAsync($"/api/v1/workspaces/{ws}/folder-info?folderId={photosId}")).ReadJsonAsync();
        info.GetProperty("breadcrumb").GetArrayLength().Should().Be(3);

        // Rename keeps extension, metadata bulk update, favorite, recent.
        (await c.PutAsJsonAsync($"/api/v1/files/{fileA}/name", new { name = "Ảnh bìa" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await (await c.PutAsJsonAsync("/api/v1/files/metadata", new { fileIds = new[] { fileA }, title = "Ảnh bìa chiến dịch", tags = new[] { "dân số", "2026" } })).ReadJsonAsync();
        var detail = await (await c.GetAsync($"/api/v1/files/{fileA}")).ReadJsonAsync();
        detail.GetProperty("name").GetString().Should().Be("Ảnh bìa.png");
        detail.GetProperty("tags").GetArrayLength().Should().Be(2);
        detail.GetProperty("location").GetArrayLength().Should().Be(3);
        (await c.PutAsJsonAsync("/api/v1/favorites", new { itemType = "file", itemId = fileA, starred = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await c.GetAsync("/api/v1/favorites")).ReadJsonAsync()).EnumerateArray().Should().Contain(i => i.GetProperty("id").GetGuid() == fileA);
        (await (await c.GetAsync("/api/v1/recent")).ReadJsonAsync()).EnumerateArray().Should().Contain(i => i.GetProperty("id").GetGuid() == fileA);

        // Copy folder, move file to root, zip download.
        await (await c.PostAsJsonAsync("/api/v1/items/copy", new { items = new[] { new { type = "folder", id = photosId } }, targetWorkspaceId = ws, targetFolderId = (Guid?)null })).ReadJsonAsync();
        await (await c.PostAsJsonAsync("/api/v1/items/move", new { items = new[] { new { type = "file", id = fileA } }, targetWorkspaceId = ws, targetFolderId = (Guid?)null })).ReadJsonAsync();
        var rootAfter = await (await c.GetAsync($"/api/v1/workspaces/{ws}/items")).ReadJsonAsync();
        rootAfter.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()).Should().Contain(["Ảnh", "Ảnh bìa.png", "Chiến dịch 2026"]);
        var bad = await c.PostAsJsonAsync("/api/v1/items/move", new { items = new[] { new { type = "folder", id = campaignId } }, targetWorkspaceId = ws, targetFolderId = photosId });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var zipUrl = (await (await c.PostAsJsonAsync("/api/v1/downloads/zip", new { items = new[] { new { type = "folder", id = campaignId } } })).ReadJsonAsync()).GetProperty("url").GetString()!;
        var zipBytes = await factory.CreateClient().GetByteArrayAsync(zipUrl);
        using var zip = new ZipArchive(new MemoryStream(zipBytes));
        zip.Entries.Select(e => e.FullName).Should().BeEquivalentTo(["Chiến dịch 2026/Ảnh/b.png"]);

        // Review B11: a zip holds at most download.zip_max_files files (and download.zip_max_gb): refused when the link is asked for,
        // and again when a link made before the limit (or before the folder grew) is opened.
        var admin = await factory.AdminClientAsync();
        object Both() => new { items = new object[] { new { type = "folder", id = campaignId }, new { type = "file", id = fileA } } };
        var early = (await (await c.PostAsJsonAsync("/api/v1/downloads/zip", Both())).ReadJsonAsync()).GetProperty("url").GetString()!;
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["download.zip_max_files"] = 1 })).EnsureSuccessStatusCode();
        try
        {
            (await c.PostAsJsonAsync("/api/v1/downloads/zip", Both())).StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
            (await factory.CreateClient().GetAsync(early)).StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
            (await c.PostAsJsonAsync("/api/v1/downloads/zip", new { items = new[] { new { type = "folder", id = campaignId } } })).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["download.zip_max_files"] = 10_000 })).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task Trash_restore_purge_and_quota_release()
    {
        var (c, userId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        var folder = await (await c.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Tạm" })).ReadJsonAsync();
        var folderId = folder.GetProperty("id").GetGuid();
        var f = await UploadAsync(c, ws, folderId, "x.png", Png);
        var fileId = f.GetProperty("fileId").GetGuid();
        async Task<long> Used() => (await (await c.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("usedBytes").GetInt64();
        (await Used()).Should().Be(Png.Length);

        await (await c.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "folder", id = folderId } } })).ReadJsonAsync();
        (await c.GetAsync($"/api/v1/files/{fileId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var trash = await (await c.GetAsync($"/api/v1/workspaces/{ws}/trash")).ReadJsonAsync();
        var entry = trash.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == folderId);
        entry.GetProperty("deletedByName").GetString().Should().NotBeNullOrEmpty();
        (await Used()).Should().Be(Png.Length, "space is released only on permanent deletion");

        await (await c.PostAsJsonAsync("/api/v1/trash/restore", new { items = new[] { new { type = "folder", id = folderId } } })).ReadJsonAsync();
        (await c.GetAsync($"/api/v1/files/{fileId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        await (await c.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "file", id = fileId } } })).ReadJsonAsync();
        await (await c.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "folder", id = folderId } } })).ReadJsonAsync();
        // Trash holding both a file (media type stored as text) and a folder (no media type) lists both.
        var mixed = (await (await c.GetAsync($"/api/v1/workspaces/{ws}/trash")).ReadJsonAsync()).GetProperty("items").EnumerateArray().ToList();
        mixed.Single(i => i.GetProperty("id").GetGuid() == fileId).GetProperty("mediaType").GetString().Should().Be("image");
        mixed.Single(i => i.GetProperty("id").GetGuid() == folderId).GetProperty("mediaType").ValueKind.Should().Be(JsonValueKind.Null);
        // File's parent is gone (spec 8.1): restoring the file makes a folder of the same name again, the deleted one stays in the trash.
        await (await c.PostAsJsonAsync("/api/v1/trash/restore", new { items = new[] { new { type = "file", id = fileId } } })).ReadJsonAsync();
        var remade = (await (await c.GetAsync($"/api/v1/files/{fileId}")).ReadJsonAsync()).GetProperty("folderId").GetGuid();
        remade.Should().NotBe(folderId);
        (await (await c.GetAsync($"/api/v1/workspaces/{ws}/folder-info?folderId={remade}")).ReadJsonAsync()).GetProperty("name").GetString().Should().Be("Tạm");

        await (await c.PostAsJsonAsync("/api/v1/items/delete", new { items = new object[] { new { type = "file", id = fileId }, new { type = "folder", id = remade } } })).ReadJsonAsync();
        // Emptying the trash moves it to the second stage, which only an administrator sees for a user's own drive; emptying that deletes for good.
        var first = await (await c.PostAsync($"/api/v1/workspaces/{ws}/trash/empty", null)).ReadJsonAsync();
        first.GetProperty("purged").GetInt32().Should().Be(3, "the file, the remade folder and the first folder, in one update");
        first.GetProperty("remaining").GetInt32().Should().Be(0);
        (await Used()).Should().Be(Png.Length, "the second stage still holds it");
        (await c.GetAsync($"/api/v1/workspaces/{ws}/trash?stage=2")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var admin = await factory.AdminClientAsync();
        (await (await admin.GetAsync($"/api/v1/workspaces/{ws}/trash?stage=2")).ReadJsonAsync()).GetProperty("items").EnumerateArray().Should().Contain(i => i.GetProperty("id").GetGuid() == fileId);
        (await (await admin.PostAsync($"/api/v1/workspaces/{ws}/trash/empty?stage=2", null)).ReadJsonAsync()).GetProperty("remaining").GetInt32().Should().Be(0);
        (await Used()).Should().Be(0);
        using var scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditLogs.AnyAsync(a => a.UserId == userId && a.Action == Domain.Enums.AuditAction.Purge)).Should().BeTrue();
    }

    [Fact]
    public async Task Retention_job_purges_expired_trash_files_and_folders()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        var folderId = (await (await c.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Hết hạn" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var fileId = (await UploadAsync(c, ws, null, "het-han.png", Png)).GetProperty("fileId").GetGuid();
        var keptId = (await UploadAsync(c, ws, null, "moi-xoa.png", Png)).GetProperty("fileId").GetGuid();
        await (await c.PostAsJsonAsync("/api/v1/items/delete", new
        {
            items = new object[] { new { type = "folder", id = folderId }, new { type = "file", id = fileId }, new { type = "file", id = keptId } },
        })).ReadJsonAsync();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = DateTime.UtcNow.AddDays(-400);
        await db.Files.Where(f => f.Id == fileId).ExecuteUpdateAsync(s => s.SetProperty(f => f.DeletedAt, old));
        await db.Folders.Where(f => f.Id == folderId).ExecuteUpdateAsync(s => s.SetProperty(f => f.DeletedAt, old));

        var purged = await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new Application.Features.Storage.PurgeExpiredTrashCommand());

        purged.Should().BeGreaterThanOrEqualTo(2);
        (await db.Files.IgnoreQueryFilters().AnyAsync(f => f.Id == fileId)).Should().BeFalse();
        (await db.Folders.IgnoreQueryFilters().AnyAsync(f => f.Id == folderId)).Should().BeFalse();
        (await db.Files.IgnoreQueryFilters().AnyAsync(f => f.Id == keptId)).Should().BeTrue("deleted today, still within retention");
    }

    [Fact]
    public async Task Quota_is_enforced_before_upload()
    {
        var admin = await factory.AdminClientAsync();
        var (c, userId, _) = await factory.CreateUserClientAsync("bien_tap");
        await (await admin.PutAsJsonAsync("/api/v1/quotas/personal", new { userIds = new[] { userId }, quotaGb = 0.0000001 })).ReadJsonAsync(); // ~107 bytes
        var ws = await PersonalWorkspaceAsync(c);
        var form = new MultipartFormDataContent { { new ByteArrayContent(new byte[500]), "file", "big.txt" }, { new StringContent(ws.ToString()), "workspaceId" } };
        var res = await c.PostAsync("/api/v1/files/upload", form);
        res.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        (await res.Content.ReadAsStringAsync()).Should().Contain("Không đủ dung lượng");
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("quota_exceeded");
    }

    /// <summary>
    /// Review A1: completing a tus upload that fails for a reason that can go away (storage full) keeps the received bytes — once the
    /// storage is raised, completing again creates the file without uploading again; a final failure (invalid metadata) discards them.
    /// </summary>
    [Fact]
    public async Task A_completed_upload_survives_a_failure_that_can_go_away()
    {
        var admin = await factory.AdminClientAsync();
        var (c, userId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        var data = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 500).Select(i => $"dòng {i:D4}\n")));
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
        var create = new HttpRequestMessage(HttpMethod.Post, "/tus");
        create.Headers.Add("Tus-Resumable", "1.0.0");
        create.Headers.Add("Upload-Length", data.Length.ToString());
        create.Headers.Add("Upload-Metadata", $"filename {B64("giu-lai.txt")},workspaceId {B64(ws.ToString())}");
        create.Content = new ByteArrayContent([]);
        var location = (await c.SendAsync(create)).Headers.Location!.ToString();
        var tusId = location.TrimEnd('/').Split('/').Last();
        var patch = new HttpRequestMessage(HttpMethod.Patch, location);
        patch.Headers.Add("Tus-Resumable", "1.0.0");
        patch.Headers.Add("Upload-Offset", "0");
        patch.Content = new ByteArrayContent(data);
        patch.Content.Headers.ContentType = new MediaTypeHeaderValue("application/offset+octet-stream");
        (await c.SendAsync(patch)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Task<HttpResponseMessage> Complete(object body) => c.PostAsJsonAsync($"/api/v1/uploads/{tusId}/complete", body);
        var meta = new { fileName = "giu-lai.txt", workspaceId = ws };

        // Someone else filled the storage meanwhile.
        await (await admin.PutAsJsonAsync("/api/v1/quotas/personal", new { userIds = new[] { userId }, quotaGb = 0.0000001 })).ReadJsonAsync();
        (await Complete(meta)).StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        await (await admin.PutAsJsonAsync("/api/v1/quotas/personal", new { userIds = new[] { userId }, quotaGb = 10.0 })).ReadJsonAsync();
        var done = await Complete(meta);
        done.StatusCode.Should().Be(HttpStatusCode.OK, await done.Content.ReadAsStringAsync());
        var url = (await (await c.GetAsync($"/api/v1/files/{(await done.ReadJsonAsync()).GetProperty("fileId").GetGuid()}/download-url")).ReadJsonAsync())
            .GetProperty("url").GetString()!;
        (await factory.CreateClient().GetByteArrayAsync(url)).Should().Equal(data);
        (await Complete(meta)).StatusCode.Should().Be(HttpStatusCode.NotFound, "the bytes went into the file");
    }

    /// <summary>Review C3: new versions of one file saved at the same moment each get their own number, none fails.</summary>
    [Fact]
    public async Task Versions_saved_at_the_same_moment_each_get_a_number()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        var file = (await UploadAsync(c, ws, null, "dong-thoi.png", Png)).GetProperty("fileId").GetGuid();
        async Task<HttpStatusCode> NewVersion(int i)
        {
            var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(Png.Concat(new byte[i + 1]).ToArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(content, "file", "dong-thoi.png");
            form.Add(new StringContent(ws.ToString()), "workspaceId");
            form.Add(new StringContent(file.ToString()), "targetFileId");
            return (await c.PostAsync("/api/v1/files/upload", form)).StatusCode;
        }
        (await Task.WhenAll(Enumerable.Range(0, 6).Select(NewVersion))).Should().AllSatisfy(s => s.Should().Be(HttpStatusCode.OK));
        var numbers = (await (await c.GetAsync($"/api/v1/files/{file}/versions")).ReadJsonAsync()).EnumerateArray()
            .Select(v => v.GetProperty("versionNo").GetInt32()).OrderBy(n => n).ToList();
        numbers.Should().Equal(Enumerable.Range(1, 7));
    }

    /// <summary>Review D2: a folder is copied whole in one save — nested folders and files, nothing from the trash.</summary>
    [Fact]
    public async Task A_folder_copy_brings_the_whole_tree_but_not_the_trash()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        async Task<Guid> Folder(string name, Guid? parent) =>
            (await (await c.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, parentId = parent, name })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var top = await Folder("Hồ sơ gốc", null);
        var sub = await Folder("Năm 2026", top);
        var deep = await Folder("Quý 1", sub);
        var gone = await Folder("Bỏ đi", top);
        await UploadAsync(c, ws, top, "muc-luc.png", Png);
        await UploadAsync(c, ws, deep, "bao-cao.png", Png);
        await UploadAsync(c, ws, gone, "khong-chep.png", Png);
        await (await c.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "folder", id = gone } } })).ReadJsonAsync();

        await (await c.PostAsJsonAsync("/api/v1/items/copy", new { items = new[] { new { type = "folder", id = top } }, targetWorkspaceId = ws, targetFolderId = (Guid?)null })).ReadJsonAsync();
        var tree = (await (await c.GetAsync($"/api/v1/workspaces/{ws}/folder-tree")).ReadJsonAsync()).EnumerateArray().ToList();
        var copy = tree.Single(n => n.GetProperty("name").GetString() == "Hồ sơ gốc (1)");
        var copySub = copy.GetProperty("children").EnumerateArray().Should().ContainSingle().Subject;
        copySub.GetProperty("name").GetString().Should().Be("Năm 2026");
        var copyDeep = copySub.GetProperty("children").EnumerateArray().Should().ContainSingle().Subject;
        var copyDeepId = copyDeep.GetProperty("id").GetGuid();
        copyDeepId.Should().NotBe(deep);
        var deepItems = (await (await c.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={copyDeepId}")).ReadJsonAsync()).GetProperty("items").EnumerateArray().ToList();
        deepItems.Select(i => i.GetProperty("name").GetString()).Should().Equal("bao-cao.png");
        var topItems = (await (await c.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={copy.GetProperty("id").GetGuid()}")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("name").GetString()).ToList();
        topItems.Should().BeEquivalentTo(["Năm 2026", "muc-luc.png"]);
    }

    /// <summary>Review C6: two folders moved into each other at the same moment — one move happens, the other is refused, no loop.</summary>
    [Fact]
    public async Task Folders_moved_into_each_other_at_once_make_no_loop()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        for (var round = 0; round < 3; round++)
        {
            async Task<Guid> Folder(string name) => (await (await c.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name })).ReadJsonAsync()).GetProperty("id").GetGuid();
            var a = await Folder($"A{round}");
            var b = await Folder($"B{round}");
            Task<HttpResponseMessage> Move(Guid what, Guid into) =>
                c.PostAsJsonAsync("/api/v1/items/move", new { items = new[] { new { type = "folder", id = what } }, targetWorkspaceId = ws, targetFolderId = into });
            var results = await Task.WhenAll(Move(a, b), Move(b, a));
            results.Count(r => r.IsSuccessStatusCode).Should().Be(1);
            using var scope = factory.Services.CreateScope();
            var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Folders.AsNoTracking().Where(f => f.Id == a || f.Id == b)
                .Select(f => new { f.Id, f.ParentId }).ToListAsync();
            rows.Count(r => r.ParentId == null).Should().Be(1, "one of the two stays at the top, the other inside it");
        }
    }

    /// <summary>Review C2: devices pushing a new version from the same revision at once — one wins, the others get 412 (conflict copy).</summary>
    [Fact]
    public async Task Versions_pushed_from_the_same_revision_at_once_let_one_win()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        var first = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes("bản đầu")), "file", "dong-bo.txt" }, { new StringContent(ws.ToString()), "workspaceId" } };
        var fileId = (await (await c.PostAsync("/api/v1/files/upload", first)).ReadJsonAsync()).GetProperty("fileId").GetGuid();
        long revision;
        using (var scope = factory.Services.CreateScope())
            revision = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Files.Where(f => f.Id == fileId).Select(f => f.Revision).SingleAsync();
        async Task<HttpStatusCode> Push(int i)
        {
            var form = new MultipartFormDataContent
            {
                { new ByteArrayContent(Encoding.UTF8.GetBytes($"sửa trên máy {i}")), "file", "dong-bo.txt" }, { new StringContent(ws.ToString()), "workspaceId" },
                { new StringContent(fileId.ToString()), "targetFileId" }, { new StringContent($"\"{revision}\""), "base_etag" },
            };
            return (await c.PostAsync("/api/v1/files/upload", form)).StatusCode;
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(Push));
        results.Count(r => r == HttpStatusCode.OK).Should().Be(1);
        results.Where(r => r != HttpStatusCode.OK).Should().OnlyContain(r => r == HttpStatusCode.PreconditionFailed);
    }

    /// <summary>Review C1: siblings never share a name, however close together they are made.</summary>
    [Fact]
    public async Task Siblings_made_at_the_same_moment_get_distinct_names()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        async Task<HttpResponseMessage> Upload(int i)
        {
            var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes($"bản {i}")), "file", "Báo cáo.txt" }, { new StringContent(ws.ToString()), "workspaceId" } };
            return await c.PostAsync("/api/v1/files/upload", form);
        }
        var uploads = await Task.WhenAll(Enumerable.Range(0, 6).Select(Upload));
        uploads.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK);
        var names = new List<string>();
        foreach (var r in uploads) names.Add((await r.ReadJsonAsync()).GetProperty("name").GetString()!.ToLowerInvariant());
        names.Should().OnlyHaveUniqueItems();

        var folders = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => c.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = i % 2 == 0 ? "Tài liệu" : "TÀI LIỆU" })));
        folders.Count(r => r.IsSuccessStatusCode).Should().Be(1);
        folders.Where(r => !r.IsSuccessStatusCode).Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Conflict);
    }

    /// <summary>Review C4: uploads finishing together cannot pass the quota between them — room for one, one is stored.</summary>
    [Fact]
    public async Task Uploads_finishing_together_stay_within_the_quota()
    {
        var admin = await factory.AdminClientAsync();
        var (c, userId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        await (await admin.PutAsJsonAsync("/api/v1/quotas/personal", new { userIds = new[] { userId }, quotaGb = 4_500d / (1024 * 1024 * 1024) })).ReadJsonAsync();
        async Task<HttpStatusCode> Upload(int i)
        {
            var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(new string('a', 3_000))), "file", $"nua-{i}.txt" }, { new StringContent(ws.ToString()), "workspaceId" } };
            return (await c.PostAsync("/api/v1/files/upload", form)).StatusCode;
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(Upload));
        results.Count(r => r == HttpStatusCode.OK).Should().Be(1);
        results.Count(r => r == HttpStatusCode.RequestEntityTooLarge).Should().Be(3);
        (await (await c.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("usedBytes").GetInt64().Should().Be(3_000);
    }

    [Fact]
    public async Task Group_workspace_members_lock_and_new_version()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (outsider, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Nhóm Truyền thông", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { memberId }, role = "editor" })).ReadJsonAsync();
        var up = await UploadAsync(member, ws, null, "poster.png", Png);
        var fileId = up.GetProperty("fileId").GetGuid();
        (await outsider.GetAsync($"/api/v1/files/{fileId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await member.GetAsync("/api/v1/workspaces")).ReadJsonAsync()).EnumerateArray().Should().Contain(w => w.GetProperty("id").GetGuid() == ws);

        var v2 = await UploadAsync(member, ws, null, "poster.png", Png, target: fileId);
        v2.GetProperty("versionNo").GetInt32().Should().Be(2);

        (await owner.PostAsync($"/api/v1/workspaces/{ws}/lock", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var locked = await member.PutAsJsonAsync($"/api/v1/files/{fileId}/name", new { name = "khác" });
        ((int)locked.StatusCode).Should().Be(423);
        (await member.GetAsync($"/api/v1/files/{fileId}")).StatusCode.Should().Be(HttpStatusCode.OK, "a locked workspace stays readable");
    }

    [Fact]
    public async Task Macro_enabled_office_files_upload_and_open_read_only_online()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        // Like SharePoint: .xlsm / .docm / .pptm are accepted (scanned like any file); online they are only shown, macros never run there.
        var zipHeader = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00 };
        foreach (var name in new[] { "bang-tinh.xlsm", "van-ban.docm", "trinh-chieu.pptm" })
        {
            var up = await UploadAsync(c, ws, null, name, zipHeader);
            var id = up.GetProperty("fileId").GetGuid();
            var cfg = await (await c.GetAsync($"/api/v1/office/config/{id}")).ReadJsonAsync();
            cfg.GetProperty("mode").GetString().Should().Be("view", $"{name} opens read-only");
        }
        // Executables stay refused whatever the list says.
        var form = new MultipartFormDataContent { { new ByteArrayContent([0x4D, 0x5A, 0x90, 0x00]), "file", "chay.exe" }, { new StringContent(ws.ToString()), "workspaceId" } };
        (await c.PostAsync("/api/v1/files/upload", form)).IsSuccessStatusCode.Should().BeFalse();
    }

    /// <summary>OD-196: the phone sends each photo once — a name already in the month's folder is refused, never kept twice.</summary>
    [Fact]
    public async Task The_phone_uploads_photos_to_the_camera_roll_once()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var folder = await (await c.PostAsync("/api/v1/me/special-folders/camera-roll", null)).ReadJsonAsync();
        folder.GetProperty("name").GetString().Should().Be("Camera roll");
        var (ws, id) = (folder.GetProperty("workspaceId").GetGuid(), folder.GetProperty("id").GetGuid());

        async Task<HttpResponseMessage> Send(string path)
        {
            var photo = new ByteArrayContent(Png);
            photo.Headers.ContentType = new("image/png");
            using var form = new MultipartFormDataContent
            {
                { new StringContent(ws.ToString()), "workspaceId" }, { new StringContent(id.ToString()), "folderId" },
                { new StringContent(path), "relativePath" }, { new StringContent("fail"), "conflict" }, { photo, "file", path.Split('/')[^1] },
            };
            return await c.PostAsync("/api/v1/files/upload", form);
        }

        (await Send("2026/12/20261222_101530_IMG_0001.png")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Send("2026/12/20261222_101530_IMG_0001.png")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Send("2026/12/20261222_101531_IMG_0001.png")).StatusCode.Should().Be(HttpStatusCode.OK);

        var year = (await (await c.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={id}")).ReadJsonAsync()).GetProperty("items").EnumerateArray().Single();
        year.GetProperty("name").GetString().Should().Be("2026");
        var month = (await (await c.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={year.GetProperty("id").GetGuid()}")).ReadJsonAsync()).GetProperty("items").EnumerateArray().Single();
        (await (await c.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={month.GetProperty("id").GetGuid()}")).ReadJsonAsync()).GetProperty("total").GetInt32().Should().Be(2);
    }

    /// <summary>OD-052: only the content of a link for anyone, asked for by the embedded page, may be framed by another site.</summary>
    [Fact]
    public async Task A_public_link_may_be_framed_by_another_site_only_when_embedded()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);
        var file = (await UploadAsync(c, ws, null, "nhung.png", Png)).GetProperty("fileId").GetGuid();

        async Task<string> Content(bool requireLogin, HttpClient visitor)
        {
            var link = await (await c.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = file, allowDownload = false, requireLogin, scope = requireLogin ? "existing" : "anyone" })).ReadJsonAsync();
            var token = link.GetProperty("url").GetString()!.Split('/')[^1];
            var access = (await (await visitor.PostAsJsonAsync($"/api/v1/public/s/{token}/open", new { })).ReadJsonAsync()).GetProperty("accessToken").GetString()!;
            return $"/api/v1/public/s/{token}/content?access={Uri.EscapeDataString(access)}";
        }

        var anon = factory.CreateClient();
        var open = await Content(requireLogin: false, anon);
        (await anon.GetAsync(open)).Headers.GetValues("X-Frame-Options").Should().Equal("SAMEORIGIN");
        var framed = await anon.GetAsync(open + "&embed=true");
        framed.StatusCode.Should().Be(HttpStatusCode.OK);
        framed.Headers.Contains("X-Frame-Options").Should().BeFalse();

        var signedIn = await Content(requireLogin: true, c);
        (await c.GetAsync(signedIn + "&embed=true")).Headers.GetValues("X-Frame-Options").Should().Equal("SAMEORIGIN");
    }

    [Fact]
    public async Task Another_product_saves_attachments_in_a_special_folder_with_a_plain_put()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await PersonalWorkspaceAsync(c);

        // The folder is made once, at the root of the person's Drive, and found again.
        var folder = await (await c.PostAsync("/api/v1/me/special-folders/email-attachments", null)).ReadJsonAsync();
        var id = folder.GetProperty("id").GetGuid();
        folder.GetProperty("name").GetString().Should().Be("Email attachments");
        folder.GetProperty("workspaceId").GetGuid().Should().Be(ws);
        folder.GetProperty("webUrl").GetString().Should().EndWith($"/my-drive?folder={id}");
        (await (await c.PostAsync("/api/v1/me/special-folders/email-attachments", null)).ReadJsonAsync()).GetProperty("id").GetGuid().Should().Be(id);
        (await c.PostAsync("/api/v1/me/special-folders/outbox", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // The body is the file; a second copy gets " (1)" unless conflict=fail.
        var body = Encoding.UTF8.GetBytes("bao gia thang 12");
        var first = await (await c.PutAsync($"/api/v1/folders/{id}/content?name=bao-gia.txt", new ByteArrayContent(body))).ReadJsonAsync();
        first.GetProperty("name").GetString().Should().Be("bao-gia.txt");
        var second = await (await c.PutAsync($"/api/v1/folders/{id}/content?name=bao-gia.txt&conflict=rename", new ByteArrayContent(body))).ReadJsonAsync();
        second.GetProperty("name").GetString().Should().Be("bao-gia (1).txt");
        (await c.PutAsync($"/api/v1/folders/{id}/content?name=bao-gia.txt&conflict=fail", new ByteArrayContent(body))).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await c.PutAsync($"/api/v1/folders/{id}/content?name=bao-gia.txt&conflict=overwrite", new ByteArrayContent(body))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await c.PutAsync($"/api/v1/folders/{id}/content", new ByteArrayContent(body))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var listed = await (await c.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={id}")).ReadJsonAsync();
        listed.GetProperty("total").GetInt32().Should().Be(2);

        // Blocked types carry the code BlueMail reads; another person cannot write into this folder.
        var exe = await c.PutAsync($"/api/v1/folders/{id}/content?name=setup.exe", new ByteArrayContent([0x4D, 0x5A, 0x90, 0]));
        exe.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        JsonDocument.Parse(await exe.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("file_type_blocked");
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        (await other.PutAsync($"/api/v1/folders/{id}/content?name=x.txt", new ByteArrayContent(body))).IsSuccessStatusCode.Should().BeFalse();
        (await c.PutAsync($"/api/v1/folders/{Guid.NewGuid()}/content?name=x.txt", new ByteArrayContent(body))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_file_picker_lists_the_origins_it_may_send_to()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("chi_xem");
        (await (await c.GetAsync("/api/v1/picker/origins")).ReadJsonAsync()).EnumerateArray().Select(o => o.GetString())
            .Should().Equal("https://mail.blue.test", "http://localhost:5173");
        using var anonymous = factory.CreateClient();
        (await anonymous.GetAsync("/api/v1/picker/origins")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
