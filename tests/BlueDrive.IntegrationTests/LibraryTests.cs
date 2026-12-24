using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>Perm-Phase 6 (spec 1.4): document libraries — major / minor versions, drafts, limits, check-out, a library of its own.</summary>
[Collection(ApiCollection.Name)]
public class LibraryTests(ApiFactory factory)
{
    private static async Task<HttpResponseMessage> RawUploadAsync(HttpClient c, Guid ws, Guid? folder, string name, byte[] bytes, Guid? target = null)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(content, "file", name);
        form.Add(new StringContent(ws.ToString()), "workspaceId");
        if (folder.HasValue) form.Add(new StringContent(folder.Value.ToString()), "folderId");
        if (target.HasValue) form.Add(new StringContent(target.Value.ToString()), "targetFileId");
        return await c.PostAsync("/api/v1/files/upload", form);
    }

    private static byte[] Png(int extra) => [.. StorageTests.Png, .. new byte[extra]];

    private static async Task<List<JsonElement>> VersionsAsync(HttpClient c, Guid file) =>
        (await (await c.GetAsync($"/api/v1/files/{file}")).ReadJsonAsync()).GetProperty("versions").EnumerateArray().ToList();

    private static string Label(JsonElement v) => $"{v.GetProperty("major").GetInt32()}.{v.GetProperty("minor").GetInt32()}";

    [Fact]
    public async Task Minor_versions_are_drafts_until_published_and_limits_hold()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, readerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space phiên bản", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var library = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Single();
        library.GetProperty("isDefault").GetBoolean().Should().BeTrue();
        var libId = library.GetProperty("id").GetGuid();
        (await owner.PutAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{libId}", new
        {
            name = "Tài liệu", versioning = "major_minor", majorLimit = 100, minorLimit = 2, requireCheckout = false, contentApproval = false,
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var file = (await StorageTests.UploadAsync(owner, ws, null, "du-thao.png", Png(10))).GetProperty("fileId").GetGuid();
        Label((await VersionsAsync(owner, file)).Single()).Should().Be("0.1");
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { new { kind = "user", id = readerId } }, levelId = levels["viewer"], notify = false })).ReadJsonAsync();
        // Only a draft so far: a reader does not see it, in a list or by its address.
        (await reader.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await reader.GetAsync("/api/v1/shares/with-me")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Should().NotContain(i => i.GetProperty("item").GetProperty("id").GetGuid() == file);

        (await (await owner.PostAsync($"/api/v1/files/{file}/publish", null)).ReadJsonAsync()).GetProperty("version").GetString().Should().Be("1.0");
        (await reader.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // A new draft: the reader keeps getting 1.0 and does not see the draft in the versions.
        await StorageTests.UploadAsync(owner, ws, null, "du-thao.png", Png(20), target: file);
        Label((await VersionsAsync(owner, file)).First()).Should().Be("1.1");
        (await VersionsAsync(reader, file)).Select(Label).Should().Equal("1.0");
        var dl = await (await reader.GetAsync($"/api/v1/files/{file}/download-url")).ReadJsonAsync();
        dl.GetProperty("sizeBytes").GetInt64().Should().Be(StorageTests.Png.Length + 10, "the published version's content");
        var draftId = (await VersionsAsync(owner, file)).First().GetProperty("id").GetGuid();
        (await reader.GetAsync($"/api/v1/files/{file}/download-url?versionId={draftId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Through a link too: the owner sees the draft on a restricted one, the reader and anyone on a public one the published version.
        async Task<int> ThroughLink(HttpClient visitor, bool requireLogin)
        {
            var link = (await (await owner.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = file, requireLogin })).ReadJsonAsync()).GetProperty("token").GetString();
            var access = (await (await visitor.PostAsJsonAsync($"/api/v1/public/s/{link}/open", new { })).ReadJsonAsync()).GetProperty("accessToken").GetString()!;
            return (await visitor.GetByteArrayAsync($"/api/v1/public/s/{link}/content?access={Uri.EscapeDataString(access)}")).Length - StorageTests.Png.Length;
        }
        (await ThroughLink(owner, requireLogin: true)).Should().Be(20);
        (await ThroughLink(reader, requireLogin: true)).Should().Be(10);
        (await ThroughLink(factory.CreateClient(), requireLogin: false)).Should().Be(10);

        // At most 2 minor versions after a major one: 1.1, 1.2, 1.3 → 1.2 and 1.3 stay.
        await StorageTests.UploadAsync(owner, ws, null, "du-thao.png", Png(30), target: file);
        await StorageTests.UploadAsync(owner, ws, null, "du-thao.png", Png(40), target: file);
        (await VersionsAsync(owner, file)).Select(Label).Should().Equal("1.3", "1.2", "1.0");
        (await owner.PostAsync($"/api/v1/files/{file}/publish", null)).IsSuccessStatusCode.Should().BeTrue();
        Label((await VersionsAsync(reader, file)).First()).Should().Be("2.0");
    }

    [Fact]
    public async Task Draft_item_security_shows_drafts_to_readers_editors_or_only_approvers()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (viewer, viewerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var (editor, editorId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (approver, approverId, _) = await factory.CreateUserClientAsync("phe_duyet");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space bản nháp", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        foreach (var (id, role) in new[] { (viewerId, "viewer"), (editorId, "editor"), (approverId, "approver") })
            (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { id }, role })).IsSuccessStatusCode.Should().BeTrue();
        var lib = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Single();
        lib.GetProperty("draftVisibility").GetString().Should().Be("editors");
        var libId = lib.GetProperty("id").GetGuid();
        Task<HttpResponseMessage> Save(string drafts, bool approval) => owner.PutAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{libId}", new
        {
            name = "Tài liệu", versioning = "major_minor", majorLimit = 100, minorLimit = 10, requireCheckout = false, contentApproval = approval, draftVisibility = drafts,
        });
        var file = Guid.Empty;
        async Task<bool> Sees(HttpClient c) => (await c.GetAsync($"/api/v1/files/{file}")).StatusCode == HttpStatusCode.OK;
        async Task<bool> Lists(HttpClient c) => (await (await c.GetAsync($"/api/v1/workspaces/{ws}/items")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Any(i => i.GetProperty("id").GetGuid() == file);

        // Any user who can read items: a reader gets the draft, in the list, by its address and in its versions.
        (await Save("readers", false)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        file = (await StorageTests.UploadAsync(owner, ws, null, "nhap.png", Png(10))).GetProperty("fileId").GetGuid();
        (await Sees(viewer)).Should().BeTrue();
        (await Lists(viewer)).Should().BeTrue();
        (await VersionsAsync(viewer, file)).Select(Label).Should().Equal("0.1");
        (await (await viewer.GetAsync($"/api/v1/files/{file}/download-url?inline=true")).ReadJsonAsync()).GetProperty("sizeBytes").GetInt64().Should().Be(StorageTests.Png.Length + 10);

        // Only users who can edit items (the default): the reader no longer sees it, an editor does.
        (await Save("editors", false)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Sees(viewer)).Should().BeFalse();
        (await Lists(viewer)).Should().BeFalse();
        (await Sees(editor)).Should().BeTrue();
        (await Lists(editor)).Should().BeTrue();

        // Only users who can approve items (and the author): needs content approval, as in SharePoint.
        (await Save("approvers", false)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Save("approvers", true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Sees(editor)).Should().BeFalse();
        (await Lists(editor)).Should().BeFalse();
        (await Sees(viewer)).Should().BeFalse();
        (await Sees(approver)).Should().BeTrue();
        (await Lists(approver)).Should().BeTrue();
        (await Sees(owner)).Should().BeTrue("the author always sees their draft");
        (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Single()
            .GetProperty("draftVisibility").GetString().Should().Be("approvers");
    }

    [Fact]
    public async Task Tags_of_files_share_the_keywords_of_the_organisation()
    {
        var run = Guid.NewGuid().ToString("N")[..8];
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space từ khoá", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var lib = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Single().GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{lib}/columns", new { name = "Thẻ", type = "tags" })).ReadJsonAsync();
        var a = (await StorageTests.UploadAsync(owner, ws, null, "a.png", Png(1))).GetProperty("fileId").GetGuid();
        var b = (await StorageTests.UploadAsync(owner, ws, null, "b.png", Png(2))).GetProperty("fileId").GetGuid();
        (await owner.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { a }, values = new { the = new[] { $"Hợp đồng {run}" } } })).EnsureSuccessStatusCode();
        (await owner.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { b }, values = new { the = new[] { $"HỢP ĐỒNG {run}" } } })).EnsureSuccessStatusCode();
        (await (await owner.GetAsync($"/api/v1/files/{b}/columns")).ReadJsonAsync()).EnumerateArray().Single(x => x.GetProperty("column").GetProperty("key").GetString() == "the")
            .GetProperty("value").EnumerateArray().Select(x => x.GetString()).Should().Equal($"Hợp đồng {run}");
        (await (await owner.GetAsync($"/api/v1/keywords?q={Uri.EscapeDataString($"hop dong {run}")}")).ReadJsonAsync()).EnumerateArray().Select(x => x.GetString())
            .Should().Equal($"Hợp đồng {run}");
        // The options every form loads stay without them.
        (await (await owner.GetAsync("/api/v1/catalogs/options")).Content.ReadAsStringAsync()).Should().NotContain(run);
    }

    /// <summary>SP-172: files of a document set share column values however they get there, and the set has versions that can be restored.</summary>
    [Fact]
    public async Task A_document_set_shares_values_and_restores_its_versions()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (viewer, viewerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space hồ sơ", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { viewerId }, role = "viewer" })).ReadJsonAsync();
        var lib = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Single().GetProperty("id").GetGuid();
        var cols = $"/api/v1/workspaces/{ws}/libraries/{lib}/columns";
        await (await owner.PostAsJsonAsync(cols, new { name = "Khách hàng", type = "text", required = true })).ReadJsonAsync();
        await (await owner.PostAsJsonAsync(cols, new { name = "Giá trị", type = "number" })).ReadJsonAsync();
        await (await owner.PostAsJsonAsync(cols, new { name = "Mã", type = "text", unique = true })).ReadJsonAsync();
        async Task<JsonElement> Column(Guid file, string key) => (await (await owner.GetAsync($"/api/v1/files/{file}/columns")).ReadJsonAsync()).EnumerateArray().Single(c => c.GetProperty("column").GetProperty("key").GetString() == key);
        async Task<string?> Customer(Guid file) => (await Column(file, "khach_hang")).GetProperty("value").GetString();
        async Task<Guid> Up(Guid? folder, string name, byte n) => (await StorageTests.UploadAsync(owner, ws, folder, name, Png(n))).GetProperty("fileId").GetGuid();
        async Task Transfer(string how, string type, Guid id, Guid? target) =>
            (await owner.PostAsJsonAsync($"/api/v1/items/{how}", new { items = new[] { new { type, id } }, targetWorkspaceId = ws, targetFolderId = target })).IsSuccessStatusCode.Should().BeTrue();

        (await viewer.PostAsJsonAsync($"/api/v1/workspaces/{ws}/document-sets", new { name = "Không được" })).IsSuccessStatusCode.Should().BeFalse();
        var created = await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/document-sets", new { name = "Hợp đồng 12", description = "Hồ sơ hợp đồng" })).ReadJsonAsync();
        created.GetProperty("isDocumentSet").GetBoolean().Should().BeTrue();
        var set = created.GetProperty("id").GetGuid();
        var api = $"/api/v1/folders/{set}/document-set";
        (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/document-sets", new { parentId = set, name = "Bộ con" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var a = await Up(set, "a.png", 1);

        // Saved values go to the files there; a column without duplicates can't be shared; a reader may not change the set.
        (await owner.PutAsJsonAsync(api, new { shared = new { ma = "X" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await viewer.PutAsJsonAsync(api, new { shared = new { khach_hang = "X" } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.PutAsJsonAsync(api, new { description = "Hồ sơ hợp đồng", shared = new { khach_hang = "Công ty A" } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Customer(a)).Should().Be("Công ty A");
        (await Column(a, "khach_hang")).GetProperty("shared").GetBoolean().Should().BeTrue();

        // Uploaded, moved in (alone and inside a folder) and copied files get them; one file can't have another value, other columns are its own.
        var b = await Up(set, "b.png", 2);
        var outside = await Up(null, "c.png", 3);
        var sub = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Phụ lục" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var inner = await Up(sub, "d.png", 4);
        (await owner.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { outside }, values = new { khach_hang = "Công ty B" } })).StatusCode.Should().Be(HttpStatusCode.OK);
        await Transfer("move", "file", outside, set);
        await Transfer("move", "folder", sub, set);
        foreach (var f in new[] { b, outside, inner }) (await Customer(f)).Should().Be("Công ty A");
        (await owner.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { a }, values = new { khach_hang = "Khác" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { a }, values = new { gia_tri = 5 } })).StatusCode.Should().Be(HttpStatusCode.OK);

        // A version of the set: what changed since is shown and put back; what was deleted is told, not brought back.
        (await viewer.PostAsJsonAsync($"{api}/versions", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await (await owner.PostAsJsonAsync($"{api}/versions", new { comment = "Trước khi ký" })).ReadJsonAsync()).GetProperty("number").GetInt32().Should().Be(1);
        var before = (await VersionsAsync(owner, a)).Count;
        (await RawUploadAsync(owner, ws, set, "a.png", Png(9), a)).IsSuccessStatusCode.Should().BeTrue();
        (await owner.PutAsJsonAsync(api, new { shared = new { khach_hang = "Công ty C" } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "file", id = b } } })).IsSuccessStatusCode.Should().BeTrue();
        var detail = await (await owner.GetAsync(api)).ReadJsonAsync();
        var version = detail.GetProperty("versions").EnumerateArray().Single();
        version.GetProperty("fileCount").GetInt32().Should().Be(4);
        async Task<Dictionary<Guid, (string? State, string? Path)>> States(HttpClient c) => (await (await c.GetAsync($"{api}/versions/{version.GetProperty("id").GetGuid()}")).ReadJsonAsync()).EnumerateArray()
            .ToDictionary(f => f.GetProperty("fileId").GetGuid(), f => (f.GetProperty("state").GetString(), f.GetProperty("path").GetString()));
        (await States(owner)).Should().BeEquivalentTo(new Dictionary<Guid, (string?, string?)> { [a] = ("changed", ""), [b] = ("gone", ""), [outside] = ("same", ""), [inner] = ("same", "Phụ lục") });
        (await States(viewer)).Keys.Should().BeEquivalentTo([a, outside, inner]);
        var restored = await (await owner.PostAsJsonAsync($"{api}/versions/{version.GetProperty("id").GetGuid()}/restore", new { })).ReadJsonAsync();
        restored.GetProperty("restored").GetInt32().Should().Be(1);
        restored.GetProperty("skipped").EnumerateArray().Select(x => x.GetString()).Should().Equal("b.png");
        (await VersionsAsync(owner, a)).Count.Should().Be(before + 2, "the history stays: one version uploaded, one restored");
        (await States(owner))[a].State.Should().Be("same");
        (await Customer(a)).Should().Be("Công ty A");

        // A copy is a set of its own with the same values; no set goes into a set; back to a folder, the files keep their values.
        await Transfer("copy", "folder", set, null);
        var top = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/items")).ReadJsonAsync()).GetProperty("items").EnumerateArray().Where(i => i.GetProperty("isDocumentSet").GetBoolean()).Select(i => i.GetProperty("id").GetGuid()).ToList();
        var copy = top.Single(id => id != set);
        var copied = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={copy}")).ReadJsonAsync()).GetProperty("items").EnumerateArray().First(i => i.GetProperty("type").GetString() == "file").GetProperty("id").GetGuid();
        (await Customer(copied)).Should().Be("Công ty A");
        (await owner.PostAsJsonAsync("/api/v1/items/move", new { items = new[] { new { type = "folder", id = copy } }, targetWorkspaceId = ws, targetFolderId = set })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.DeleteAsync(api)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Column(a, "khach_hang")).GetProperty("shared").GetBoolean().Should().BeFalse();
        (await Customer(a)).Should().Be("Công ty A");
    }

    [Fact]
    public async Task Columns_views_quick_edit_and_templates()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space cột", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { memberId }, role = "editor" })).ReadJsonAsync();
        var lib = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Single().GetProperty("id").GetGuid();
        var cols = $"/api/v1/workspaces/{ws}/libraries/{lib}/columns";

        (await member.PostAsJsonAsync(cols, new { name = "Số hiệu", type = "text" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await (await owner.PostAsJsonAsync(cols, new { name = "Số hiệu", type = "text", required = true, unique = true, validation = "^[0-9]+/[A-Z]+$", validationMessage = "Số hiệu dạng 12/QĐ" })).ReadJsonAsync();
        await (await owner.PostAsJsonAsync(cols, new { name = "Lĩnh vực", type = "choice", choices = new[] { "Dân số", "Sức khỏe" }, defaultValue = "Dân số" })).ReadJsonAsync();
        await (await owner.PostAsJsonAsync(cols, new { name = "Kinh phí", type = "number", validation = "0..1000000000" })).ReadJsonAsync();
        var keys = (await (await owner.GetAsync(cols)).ReadJsonAsync()).EnumerateArray().Select(c => c.GetProperty("key").GetString()).ToList();
        keys.Should().Equal("so_hieu", "linh_vuc", "kinh_phi");

        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Quyết định" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await owner.PutAsJsonAsync($"/api/v1/folders/{folder}/column-defaults", new { values = new { linh_vuc = "Sức khỏe" } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var a = (await StorageTests.UploadAsync(member, ws, null, "a.png", Png(1))).GetProperty("fileId").GetGuid();
        var b = (await StorageTests.UploadAsync(member, ws, folder, "b.png", Png(2))).GetProperty("fileId").GetGuid();
        // Defaults: the column's at the top, the folder's inside it.
        string? Value(JsonElement cs, string key) => cs.EnumerateArray().Single(c => c.GetProperty("column").GetProperty("key").GetString() == key).GetProperty("value") is { ValueKind: not JsonValueKind.Null } v ? v.ToString() : null;
        Value(await (await member.GetAsync($"/api/v1/files/{a}/columns")).ReadJsonAsync(), "linh_vuc").Should().Be("Dân số");
        Value(await (await member.GetAsync($"/api/v1/files/{b}/columns")).ReadJsonAsync(), "linh_vuc").Should().Be("Sức khỏe");

        // Values are checked: format, choices, numbers, required, unique; several files at once (quick-edit grid).
        (await member.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { a }, values = new { so_hieu = "sai" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await member.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { a }, values = new { linh_vuc = "Khác" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await member.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { a }, values = new { kinh_phi = -5 } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await member.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { a }, values = new { so_hieu = (string?)null } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await member.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { a }, values = new { so_hieu = "12/QD", kinh_phi = 5000000 } })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await member.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { b }, values = new { so_hieu = "12/QD" } })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await member.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { b }, values = new { so_hieu = "13/QD", kinh_phi = 200 } })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await member.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { a, b }, values = new { linh_vuc = "Sức khỏe" } }))
            .IsSuccessStatusCode.Should().BeTrue();

        // A public view: flat, filtered, sorted by a number, grouped; only who manages the library makes public views; anyone a personal one.
        var views = $"/api/v1/workspaces/{ws}/libraries/{lib}/views";
        var body = new { name = "Theo kinh phí", isPublic = true, columns = new[] { "name", "so_hieu", "kinh_phi" }, sortBy = "kinh_phi", sortDescending = true,
            filters = new[] { new { column = "kinh_phi", op = "gt", value = (object)100 } }, groupBy = "linh_vuc", flat = true, isDefault = true };
        (await member.PostAsJsonAsync(views, body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var view = (await (await owner.PostAsJsonAsync(views, body)).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await member.PostAsJsonAsync(views, new { name = "Của tôi", isPublic = false, columns = new[] { "name" }, flat = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        var page = await (await member.GetAsync($"/api/v1/workspaces/{ws}/libraries/{lib}/items")).ReadJsonAsync();
        page.GetProperty("view").GetProperty("id").GetGuid().Should().Be(view, "the default view");
        var rows = page.GetProperty("items").EnumerateArray().ToList();
        rows.Select(r => r.GetProperty("item").GetProperty("id").GetGuid()).Should().Equal(a, b);
        rows.Should().OnlyContain(r => r.GetProperty("group").GetString() == "Sức khỏe");
        rows[0].GetProperty("values").GetProperty("so_hieu").GetString().Should().Be("12/QD");
        (await (await owner.GetAsync(views)).ReadJsonAsync()).EnumerateArray().Should().ContainSingle("the member's own view is theirs");

        // A template for "Mới": a copy in the folder, with the folder's defaults.
        var tpl = (await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{lib}/templates", new { fileId = a, name = "Mẫu quyết định" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var made = (await (await member.PostAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{lib}/templates/{tpl}/create", new { folderId = folder, name = "QĐ mới" })).ReadJsonAsync())
            .GetProperty("fileId").GetGuid();
        var madeDetail = await (await member.GetAsync($"/api/v1/files/{made}")).ReadJsonAsync();
        madeDetail.GetProperty("name").GetString().Should().Be("QĐ mới.png");
        madeDetail.GetProperty("folderId").GetGuid().Should().Be(folder);
        Value(await (await member.GetAsync($"/api/v1/files/{made}/columns")).ReadJsonAsync(), "linh_vuc").Should().Be("Sức khỏe");
    }

    [Fact]
    public async Task My_files_have_templates_of_their_own()
    {
        // OD-033: "New › From a template" in My files uses the personal drive's default library.
        var (me, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(me);
        var lib = (await (await me.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray()
            .Single(l => l.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetGuid();
        var source = (await StorageTests.UploadAsync(me, ws, null, "Báo cáo tuần.txt", "Tuần: ...\nViệc đã làm:"u8.ToArray())).GetProperty("fileId").GetGuid();
        var folder = (await (await me.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Tháng 12" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var templates = $"/api/v1/workspaces/{ws}/libraries/{lib}/templates";

        (await other.PostAsJsonAsync(templates, new { fileId = source })).StatusCode.Should().NotBe(HttpStatusCode.OK, "someone else's drive");
        var tpl = (await (await me.PostAsJsonAsync(templates, new { fileId = source })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await (await me.GetAsync(templates)).ReadJsonAsync()).EnumerateArray().Should().ContainSingle(t => t.GetProperty("name").GetString() == "Báo cáo tuần");

        var made = (await (await me.PostAsJsonAsync($"{templates}/{tpl}/create", new { folderId = folder, name = "Báo cáo tuần 51" })).ReadJsonAsync()).GetProperty("fileId").GetGuid();
        var detail = await (await me.GetAsync($"/api/v1/files/{made}")).ReadJsonAsync();
        detail.GetProperty("name").GetString().Should().Be("Báo cáo tuần 51.txt");
        detail.GetProperty("folderId").GetGuid().Should().Be(folder);
        (await me.DeleteAsync($"{templates}/{tpl}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await me.GetAsync(templates)).ReadJsonAsync()).GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Files_that_need_attention_lack_a_required_value_in_any_folder()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space chú ý", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var lib = (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Single().GetProperty("id").GetGuid();
        var items = $"/api/v1/workspaces/{ws}/libraries/{lib}/items";
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Hồ sơ" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var a = (await StorageTests.UploadAsync(owner, ws, null, "a.png", Png(3))).GetProperty("fileId").GetGuid();
        var b = (await StorageTests.UploadAsync(owner, ws, folder, "b.png", Png(4))).GetProperty("fileId").GetGuid();
        (await (await owner.GetAsync(items)).ReadJsonAsync()).GetProperty("needAttention").GetInt32().Should().Be(0, "no column is required");

        // A required column added later: every file lacks it, the one in the folder too.
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{lib}/columns", new { name = "Người duyệt", type = "text", required = true })).ReadJsonAsync();
        (await (await owner.GetAsync(items)).ReadJsonAsync()).GetProperty("needAttention").GetInt32().Should().Be(2);
        var page = await (await owner.GetAsync($"{items}?attention=true")).ReadJsonAsync();
        page.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("item").GetProperty("id").GetGuid()).Should().BeEquivalentTo([a, b]);

        (await owner.PutAsJsonAsync("/api/v1/files/columns", new { fileIds = new[] { b }, values = new { nguoi_duyet = "Lan" } })).EnsureSuccessStatusCode();
        page = await (await owner.GetAsync($"{items}?attention=true")).ReadJsonAsync();
        page.GetProperty("needAttention").GetInt32().Should().Be(1);
        page.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("item").GetProperty("id").GetGuid()).Should().Equal(a);
    }

    [Fact]
    public async Task Check_out_keeps_others_from_changing_and_a_library_of_its_own_has_its_rules()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (a, aId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (b, bId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space check-out", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { aId, bId }, role = "editor" })).ReadJsonAsync();

        // A library of its own: only images, and a check-out is required before changing content.
        (await a.PostAsJsonAsync($"/api/v1/workspaces/{ws}/libraries", new { name = "Ảnh chiến dịch" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var lib = (await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/libraries", new { name = "Ảnh chiến dịch" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await owner.PutAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{lib}", new
        {
            name = "Ảnh chiến dịch", versioning = "major", majorLimit = 100, minorLimit = 0, requireCheckout = true, contentApproval = false, allowedExtensions = new[] { "png" },
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.PutAsJsonAsync($"/api/v1/workspaces/{ws}/libraries/{lib}", new
        {
            name = "Ảnh chiến dịch", versioning = "major", majorLimit = 100, minorLimit = 0, requireCheckout = true, contentApproval = false, allowedExtensions = new[] { "exe" },
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "never wider than the system");
        (await (await owner.GetAsync($"/api/v1/workspaces/{ws}/libraries")).ReadJsonAsync()).EnumerateArray().Should().HaveCount(2);
        (await RawUploadAsync(a, ws, lib, "ghi-chu.txt", "ghi chu"u8.ToArray())).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        var file = (await StorageTests.UploadAsync(a, ws, lib, "poster.png", Png(1))).GetProperty("fileId").GetGuid();

        (await RawUploadAsync(a, ws, null, "poster.png", Png(2), file)).StatusCode.Should().Be(HttpStatusCode.Locked, "the library requires a check-out");
        (await a.PostAsync($"/api/v1/files/{file}/checkout/check_out", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var detail = await (await b.GetAsync($"/api/v1/files/{file}")).ReadJsonAsync();
        detail.GetProperty("checkedOutBy").GetGuid().Should().Be(aId);
        // Someone else: neither content nor name, and no check-out of their own.
        (await RawUploadAsync(b, ws, null, "poster.png", Png(3), file)).IsSuccessStatusCode.Should().BeFalse();
        (await b.PutAsJsonAsync($"/api/v1/files/{file}/name", new { name = "doi-ten.png" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.PostAsync($"/api/v1/files/{file}/checkout/check_out", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await b.PostAsync($"/api/v1/files/{file}/checkout/force_check_in", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await RawUploadAsync(a, ws, null, "poster.png", Png(4), file)).IsSuccessStatusCode.Should().BeTrue();
        (await a.PostAsJsonAsync($"/api/v1/files/{file}/checkout/check_in", new { note = "Đổi màu nền" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await VersionsAsync(a, file)).First().GetProperty("changeNote").GetString().Should().Be("Đổi màu nền");
        // The Space's manager takes a check-out back.
        (await b.PostAsync($"/api/v1/files/{file}/checkout/check_out", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.PostAsync($"/api/v1/files/{file}/checkout/force_check_in", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await b.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Should().Contain(n => n.GetProperty("type").GetString() == "checkout");
    }
}
