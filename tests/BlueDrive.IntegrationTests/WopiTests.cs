using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueDrive as the WOPI host of BlueOffice (BlueOffice docs/wopi-bluedrive.md, contract 1.0).</summary>
[Collection(ApiCollection.Name)]
public class WopiTests(ApiFactory factory)
{
    private FakeBlueOffice Office => factory.Office;

    /// <summary>A small Word document (a zip with its content types).</summary>
    internal static byte[] Docx(string text)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
                w.Write("<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
            using (var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open())) w.Write($"<w:document><w:t>{text}</w:t></w:document>");
        }
        return ms.ToArray();
    }

    private async Task<HttpResponseMessage> Wopi(HttpMethod method, string path, string token, Action<HttpRequestMessage>? more = null, HttpContent? body = null)
    {
        using var client = factory.CreateClient();
        var request = Office.Request(method, path, token);
        request.Content = body;
        more?.Invoke(request);
        return await client.SendAsync(request);
    }

    private Task<HttpResponseMessage> Override(Guid file, string token, string what, string? lockId = null, string? oldLock = null) =>
        Wopi(HttpMethod.Post, file.ToString(), token, r =>
        {
            r.Headers.Add("X-WOPI-Override", what);
            if (lockId is not null) r.Headers.Add("X-WOPI-Lock", lockId);
            if (oldLock is not null) r.Headers.Add("X-WOPI-OldLock", oldLock);
        });

    private static string LockOf(HttpResponseMessage r) => r.Headers.TryGetValues("X-WOPI-Lock", out var v) ? v.Single() : "(none)";

    private static string ItemVersion(HttpResponseMessage r) => r.Headers.GetValues("X-WOPI-ItemVersion").Single();

    [Fact]
    public async Task BlueOffice_opens_reads_locks_and_saves_a_file_as_the_person_with_signed_calls()
    {
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var original = Docx("ban dau");
        var file = (await StorageTests.UploadAsync(owner, ws, null, "hop-dong.docx", original)).GetProperty("fileId").GetGuid();

        var types = await (await owner.GetAsync("/api/v1/wopi/extensions")).ReadJsonAsync();
        types.GetProperty("open").EnumerateArray().Select(e => e.GetString()).Should().Equal("docx", "odt", "xlsx");
        types.GetProperty("edit").EnumerateArray().Select(e => e.GetString()).Should().Equal("docx", "xlsx");
        types.GetProperty("create").EnumerateArray().Select(e => e.GetString()).Should().Equal("docx");

        // Opening: BlueDoc edits docx; the token goes in the form, WOPISrc in the URL.
        var launch = await (await owner.PostAsync($"/api/v1/files/{file}/office", null)).ReadJsonAsync();
        launch.GetProperty("app").GetString().Should().Be("BlueDoc");
        launch.GetProperty("action").GetString().Should().Be("edit");
        launch.GetProperty("actionUrl").GetString().Should()
            .Be($"https://office.blue.test/edit?action=edit&ui=vi-VN&WOPISrc={Uri.EscapeDataString($"{FakeBlueOffice.FilesBaseUrl}/{file}")}");
        launch.GetProperty("accessTokenTtl").GetInt64().Should().BeGreaterThan(DateTimeOffset.UtcNow.AddHours(9).ToUnixTimeMilliseconds());
        var token = launch.GetProperty("accessToken").GetString()!;

        // The token as BlueOffice checks it: the published key, aud blueoffice, the person, the tenant, the file.
        using (var anonymous = factory.CreateClient())
        {
            var jwks = new JsonWebKeySet(await anonymous.GetStringAsync("/api/v1/wopi/jwks.json"));
            var checkedToken = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(token, new TokenValidationParameters
            {
                ValidIssuer = "http://localhost", ValidAudience = "blueoffice", IssuerSigningKeys = jwks.GetSigningKeys(),
            });
            checkedToken.IsValid.Should().BeTrue();
            checkedToken.Claims["sub"].Should().Be(ownerId.ToString());
            checkedToken.Claims["fid"].Should().Be(file.ToString());
            checkedToken.Claims["tid"].ToString().Should().NotBeNullOrEmpty();
        }

        var info = await (await Wopi(HttpMethod.Get, file.ToString(), token)).ReadJsonAsync();
        info.GetProperty("BaseFileName").GetString().Should().Be("hop-dong.docx");
        info.GetProperty("Size").GetInt64().Should().Be(original.Length);
        info.GetProperty("UserId").GetString().Should().Be(ownerId.ToString());
        info.GetProperty("UserCanWrite").GetBoolean().Should().BeTrue();
        info.GetProperty("SupportsLocks").GetBoolean().Should().BeTrue();
        info.GetProperty("DisableExport").GetBoolean().Should().BeFalse();
        // PostMessage: the host page is the web app; Close, Share and Versions go to BlueDrive's own screens.
        info.GetProperty("PostMessageOrigin").GetString().Should().Be("http://localhost");
        info.GetProperty("ClosePostMessage").GetBoolean().Should().BeTrue();
        info.GetProperty("FileSharingPostMessage").GetBoolean().Should().BeTrue();
        info.GetProperty("FileVersionPostMessage").GetBoolean().Should().BeTrue();
        info.GetProperty("FileSharingUrl").GetString().Should().Be($"http://localhost/files/{file}");
        var version = info.GetProperty("Version").GetString()!;

        var got = await Wopi(HttpMethod.Get, $"{file}/contents", token);
        got.StatusCode.Should().Be(HttpStatusCode.OK);
        (await got.Content.ReadAsByteArrayAsync()).Should().Equal(original);
        ItemVersion(got).Should().Be(version);

        // Writing a file with content needs the lock (contract 5).
        var edited = Docx("da sua");
        var unlocked = await Wopi(HttpMethod.Post, $"{file}/contents", token, r => r.Headers.Add("X-WOPI-Override", "PUT"), new ByteArrayContent(edited));
        unlocked.StatusCode.Should().Be(HttpStatusCode.Conflict);
        LockOf(unlocked).Should().BeEmpty();

        (await Override(file, token, "LOCK", "A")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Override(file, token, "LOCK", "A")).StatusCode.Should().Be(HttpStatusCode.OK, "the same lock refreshes");
        var other = await Override(file, token, "LOCK", "B");
        other.StatusCode.Should().Be(HttpStatusCode.Conflict);
        LockOf(other).Should().Be("A");
        LockOf(await Override(file, token, "GET_LOCK")).Should().Be("A");
        var wrongLock = await Wopi(HttpMethod.Post, $"{file}/contents", token, r => { r.Headers.Add("X-WOPI-Override", "PUT"); r.Headers.Add("X-WOPI-Lock", "B"); },
            new ByteArrayContent(edited));
        wrongLock.StatusCode.Should().Be(HttpStatusCode.Conflict);
        LockOf(wrongLock).Should().Be("A");

        var saved = await Wopi(HttpMethod.Post, $"{file}/contents", token, r => { r.Headers.Add("X-WOPI-Override", "PUT"); r.Headers.Add("X-WOPI-Lock", "A"); },
            new ByteArrayContent(edited));
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        var newVersion = ItemVersion(saved);
        newVersion.Should().NotBe(version);
        (await (await Wopi(HttpMethod.Get, file.ToString(), token)).ReadJsonAsync()).GetProperty("Version").GetString().Should().Be(newVersion);
        (await (await Wopi(HttpMethod.Get, $"{file}/contents", token)).Content.ReadAsByteArrayAsync()).Should().Equal(edited);
        (await (await owner.GetAsync($"/api/v1/files/{file}/versions")).ReadJsonAsync()).GetArrayLength().Should().Be(2);

        (await Override(file, token, "REFRESH_LOCK", "A")).StatusCode.Should().Be(HttpStatusCode.OK);
        LockOf(await Override(file, token, "UNLOCK", "B")).Should().Be("A");
        (await Override(file, token, "LOCK", "C", oldLock: "B")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Override(file, token, "LOCK", "C", oldLock: "A")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Override(file, token, "UNLOCK", "C")).StatusCode.Should().Be(HttpStatusCode.OK);
        LockOf(await Override(file, token, "GET_LOCK")).Should().BeEmpty();
        (await Override(file, token, "REFRESH_LOCK", "C")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Override(file, token, "DELETE")).StatusCode.Should().Be(HttpStatusCode.NotImplemented);

        // PUT_RELATIVE: a conflict copy next to the file, under a free name; an exact name that is taken is never overwritten.
        info.GetProperty("UserCanNotWriteRelative").GetBoolean().Should().BeFalse();
        var copy = Docx("ban sao"); // once: a zip carries the time it was made
        Task<HttpResponseMessage> Copy(string header, string utf7) => Wopi(HttpMethod.Post, file.ToString(), token,
            r => { r.Headers.Add("X-WOPI-Override", "PUT_RELATIVE"); r.Headers.Add(header, utf7); }, new ByteArrayContent(copy));
        var copied = await (await Copy("X-WOPI-SuggestedTarget", "B+AOE-o c+AOE-o.docx")).ReadJsonAsync();
        copied.GetProperty("Name").GetString().Should().Be("Báo cáo.docx");
        var copyUrl = new Uri(copied.GetProperty("Url").GetString()!);
        var copyId = Guid.Parse(copyUrl.Segments[^1]);
        copyId.Should().NotBe(file);
        var copyToken = System.Web.HttpUtility.ParseQueryString(copyUrl.Query)["access_token"]!;
        (await (await Wopi(HttpMethod.Get, $"{copyId}/contents", copyToken)).Content.ReadAsByteArrayAsync()).Should().Equal(copy);
        (await (await Copy("X-WOPI-SuggestedTarget", "B+AOE-o c+AOE-o.docx")).ReadJsonAsync()).GetProperty("Name").GetString().Should().NotBe("Báo cáo.docx");
        var taken = await Copy("X-WOPI-RelativeTarget", "B+AOE-o c+AOE-o.docx");
        taken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        BlueDrive.Api.Wopi.WopiUtf7.Decode(taken.Headers.GetValues("X-WOPI-ValidRelativeTarget").Single()).Should().StartWith("Báo cáo ").And.EndWith(".docx");
        (await Copy("X-WOPI-SuggestedTarget", "virus.exe")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "file", id = copyId } } })).EnsureSuccessStatusCode();

        // RENAME_FILE: the stem in UTF-7, the extension kept; under someone else's lock 409; an empty name 400 with a message.
        info.GetProperty("SupportsRename").GetBoolean().Should().BeTrue();
        info.GetProperty("UserCanRename").GetBoolean().Should().BeTrue();
        Task<HttpResponseMessage> Rename(string utf7, string? lockId = null) => Wopi(HttpMethod.Post, file.ToString(), token, r =>
        {
            r.Headers.Add("X-WOPI-Override", "RENAME_FILE");
            r.Headers.Add("X-WOPI-RequestedName", utf7);
            if (lockId is not null) r.Headers.Add("X-WOPI-Lock", lockId);
        });
        (await Override(file, token, "LOCK", "R")).StatusCode.Should().Be(HttpStatusCode.OK);
        // A second editor opening while BlueOffice holds the WOPI lock may still rename (the lock is checked on the rename itself).
        var whileLocked = await (await Wopi(HttpMethod.Get, file.ToString(), token)).ReadJsonAsync();
        whileLocked.GetProperty("UserCanRename").GetBoolean().Should().BeTrue();
        whileLocked.GetProperty("UserCanWrite").GetBoolean().Should().BeTrue();
        var clash = await Rename("B+AOE-o c+AOE-o", "S");
        clash.StatusCode.Should().Be(HttpStatusCode.Conflict);
        LockOf(clash).Should().Be("R");
        var renamed = await Rename("B+AOE-o c+AOE-o", "R");
        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await renamed.ReadJsonAsync()).GetProperty("Name").GetString().Should().Be("Báo cáo");
        (await (await owner.GetAsync($"/api/v1/files/{file}")).ReadJsonAsync()).GetProperty("name").GetString().Should().Be("Báo cáo.docx");
        (await Override(file, token, "UNLOCK", "R")).StatusCode.Should().Be(HttpStatusCode.OK);
        var empty = await Rename("  ");
        empty.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        empty.Headers.GetValues("X-WOPI-InvalidFileNameError").Single().Should().NotBeNullOrWhiteSpace();
        (await (await Rename("1+-1")).ReadJsonAsync()).GetProperty("Name").GetString().Should().Be("1+1");

        // Tokens: another file's, or not BlueDrive's, are refused as expired (401).
        var another = (await StorageTests.UploadAsync(owner, ws, null, "khac.docx", Docx("khac"))).GetProperty("fileId").GetGuid();
        (await Wopi(HttpMethod.Get, another.ToString(), token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Wopi(HttpMethod.Get, file.ToString(), "not-a-token")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Calls_without_BlueOffices_proof_are_refused_and_a_rotated_key_is_read_again()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "chung-thuc.docx", Docx("x"))).GetProperty("fileId").GetGuid();
        var token = (await (await owner.PostAsync($"/api/v1/files/{file}/office", null)).ReadJsonAsync()).GetProperty("accessToken").GetString()!;
        using var client = factory.CreateClient();

        (await client.SendAsync(Office.Request(HttpMethod.Get, file.ToString(), token, signWith: System.Security.Cryptography.RSA.Create(2048))))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError, "a proof from another key (contract 6)");
        (await client.SendAsync(Office.Request(HttpMethod.Get, file.ToString(), token, at: DateTime.UtcNow.AddMinutes(-25))))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError, "older than 20 minutes");
        (await client.SendAsync(Office.Request(HttpMethod.Get, file.ToString(), token, at: DateTime.UtcNow.AddMinutes(25))))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError, "more than 20 minutes ahead");
        var unsigned = new HttpRequestMessage(HttpMethod.Get, $"{FakeBlueOffice.FilesBaseUrl}/{file}?access_token={token}");
        (await client.SendAsync(unsigned)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // BlueOffice rotates its key: the cached discovery does not know it, BlueDrive reads it again; the old key still verifies.
        var previous = Office.Proof;
        Office.Rotate();
        (await client.SendAsync(Office.Request(HttpMethod.Get, file.ToString(), token))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.SendAsync(Office.Request(HttpMethod.Get, file.ToString(), token, signWith: previous))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_viewer_opens_read_only_and_losing_access_closes_the_session()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (viewer, viewerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "bao-cao.docx", Docx("bao cao"))).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray()
            .ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions",
            new { targets = new[] { new { kind = "user", id = viewerId } }, levelId = levels["viewer"], notify = false })).EnsureSuccessStatusCode();

        var launch = await (await viewer.PostAsync($"/api/v1/files/{file}/office", null)).ReadJsonAsync();
        launch.GetProperty("action").GetString().Should().Be("view");
        var token = launch.GetProperty("accessToken").GetString()!;
        var info = await (await Wopi(HttpMethod.Get, file.ToString(), token)).ReadJsonAsync();
        info.GetProperty("UserCanWrite").GetBoolean().Should().BeFalse();
        info.GetProperty("DisableExport").GetBoolean().Should().BeFalse();
        info.GetProperty("UserCanNotWriteRelative").GetBoolean().Should().BeTrue();
        (await Override(file, token, "LOCK", "V")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // The owner's editor holds the lock; the viewer reads it but cannot release, refresh or replace it.
        var ownerToken = (await (await owner.PostAsync($"/api/v1/files/{file}/office", null)).ReadJsonAsync()).GetProperty("accessToken").GetString()!;
        (await Override(file, ownerToken, "LOCK", "O")).StatusCode.Should().Be(HttpStatusCode.OK);
        LockOf(await Override(file, token, "GET_LOCK")).Should().Be("O");
        (await Override(file, token, "UNLOCK", "O")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Override(file, token, "REFRESH_LOCK", "O")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Override(file, token, "LOCK", "V", oldLock: "O")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        LockOf(await Override(file, ownerToken, "GET_LOCK")).Should().Be("O");

        // The grant removed: the next call says the file is gone for them (404), not that the token expired.
        var entries = (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray();
        var entry = entries.Single(e => e.GetProperty("principalId").GetGuid() == viewerId).GetProperty("id").GetGuid();
        (await owner.DeleteAsync($"/api/v1/items/{file}/permissions/{entry}")).EnsureSuccessStatusCode();
        (await Wopi(HttpMethod.Get, file.ToString(), token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Signed out everywhere by BlueID (password changed) while the editor is open: it ends too, though the account stays active.
        (await Wopi(HttpMethod.Get, file.ToString(), ownerToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        var ownerJwt = new JsonWebToken(ownerToken);
        await factory.Services.GetRequiredService<BlueID.AspNetCore.IBlueIdRevocations>()
            .RevokeUserAsync(ownerJwt.GetClaim("tid").Value, ownerJwt.Subject, DateTimeOffset.UtcNow, "password_changed", default);
        (await Wopi(HttpMethod.Get, file.ToString(), ownerToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        ws = await StorageTests.PersonalWorkspaceAsync(owner);

        // A type BlueOffice does not open.
        var png = (await StorageTests.UploadAsync(owner, ws, null, "anh.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var refused = await owner.PostAsync($"/api/v1/files/{png}/office", null);
        refused.StatusCode.Should().Be(HttpStatusCode.NotFound);
        JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("office_not_supported");
    }

    /// <summary>"View only" is shown with a watermark and without copying, which BlueOffice cannot do: the built-in editor keeps such files.</summary>
    [Fact]
    public async Task A_watermarked_file_does_not_open_in_BlueOffice()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (viewer, viewerId, _) = await factory.CreateUserClientAsync("chi_xem");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "mat.docx", Docx("mat"))).GetProperty("fileId").GetGuid();
        var level = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray()
            .Single(l => l.GetProperty("code").GetString() == "view_only").GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions",
            new { targets = new[] { new { kind = "user", id = viewerId } }, levelId = level, notify = false })).EnsureSuccessStatusCode();
        var refused = await viewer.PostAsync($"/api/v1/files/{file}/office", null);
        refused.StatusCode.Should().Be(HttpStatusCode.NotFound);
        JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("office_not_supported");
        (await viewer.GetAsync($"/api/v1/office/config/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>ONLYOFFICE takes no WOPI lock: BlueDrive keeps the two editors from saving over one another.</summary>
    [Fact]
    public async Task BlueOffice_and_ONLYOFFICE_do_not_edit_the_same_file_at_once()
    {
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "chung.docx", Docx("goc"))).GetProperty("fileId").GetGuid();
        using var anon = factory.CreateClient();
        async Task<int> Callback(int status, string? url = null) => (await (await anon.PostAsJsonAsync($"/api/office/callback/{file}",
            new { token = CollaborationTests.SignForDocumentServer(new { key = "k", status, url, users = new[] { ownerId.ToString() } }) })).ReadJsonAsync()).GetProperty("error").GetInt32();
        async Task<JsonElement> Launch() => await (await owner.PostAsync($"/api/v1/files/{file}/office", null)).ReadJsonAsync();
        async Task<JsonElement> Builtin() => await (await owner.GetAsync($"/api/v1/office/config/{file}")).ReadJsonAsync();

        // Being edited in ONLYOFFICE: BlueOffice reads.
        (await Callback(1)).Should().Be(0);
        var launch = await Launch();
        launch.GetProperty("action").GetString().Should().Be("view");
        var token = launch.GetProperty("accessToken").GetString()!;
        async Task<JsonElement> Info() => await (await Wopi(HttpMethod.Get, file.ToString(), token)).ReadJsonAsync();
        (await Info()).GetProperty("UserCanWrite").GetBoolean().Should().BeFalse();
        (await Info()).GetProperty("ReadOnly").GetBoolean().Should().BeTrue();
        var refused = await Override(file, token, "LOCK", "A");
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        LockOf(refused).Should().Be("onlyoffice");

        // Closed there, but the save did not come through: still theirs. ONLYOFFICE calls again and the version is stored.
        (await Callback(2, "http://public.test/office/api/v1/content/none")).Should().Be(1);
        (await Info()).GetProperty("UserCanWrite").GetBoolean().Should().BeFalse();
        var before = (await Info()).GetProperty("Version").GetString();
        var edited = (await StorageTests.UploadAsync(owner, ws, null, "ban-sua.docx", Docx("sua o onlyoffice"))).GetProperty("fileId").GetGuid();
        var url = (await (await owner.GetAsync($"/api/v1/files/{edited}/download-url")).ReadJsonAsync()).GetProperty("url").GetString();
        (await Callback(2, $"http://public.test/office{url}")).Should().Be(0);
        var info = await Info();
        info.GetProperty("UserCanWrite").GetBoolean().Should().BeTrue();
        info.GetProperty("Version").GetString().Should().NotBe(before, "a room that began earlier sees a conflict instead of overwriting");

        // Being edited in BlueOffice: ONLYOFFICE reads, and edits again once the lock is gone.
        (await Override(file, token, "LOCK", "A")).StatusCode.Should().Be(HttpStatusCode.OK);
        var builtin = await Builtin();
        builtin.GetProperty("mode").GetString().Should().Be("view");
        builtin.GetProperty("lockedInBlueOffice").GetBoolean().Should().BeTrue();
        (await Launch()).GetProperty("action").GetString().Should().Be("edit", "others join in BlueOffice");
        (await Override(file, token, "UNLOCK", "A")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Builtin()).GetProperty("mode").GetString().Should().Be("edit");
    }

    [Theory]
    [InlineData(null, 600)]
    [InlineData("16", 16)]
    [InlineData("0", 600)]
    public void A_token_lasts_ten_hours_unless_configured(string? minutes, int expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Wopi:TokenMinutes"] = minutes }).Build();
        var options = BlueDrive.Api.Wopi.WopiOptions.From(config);
        var keys = factory.Services.GetRequiredService<BlueDrive.Api.Wopi.WopiKeys>();
        var (token, expires) = new BlueDrive.Api.Wopi.WopiTokens(options, keys, TimeProvider.System).Issue(Guid.NewGuid(), "A", "t", Guid.NewGuid());
        var jwt = new JsonWebToken(token);
        (jwt.ValidTo - jwt.IssuedAt).Should().Be(TimeSpan.FromMinutes(expected));
        jwt.ValidTo.Should().BeCloseTo(expires, TimeSpan.FromSeconds(1), "the page is told the same end");
    }

    [Fact]
    public async Task The_organisation_chooses_which_editor_opens_Office_files()
    {
        var admin = await factory.AdminClientAsync();
        async Task<bool> Preferred() => (await (await admin.GetAsync("/api/v1/wopi/extensions")).ReadJsonAsync()).GetProperty("preferred").GetBoolean();
        (await Preferred()).Should().BeFalse("the built-in editor until the organisation says otherwise");
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["office.open_in_blueoffice"] = true })).EnsureSuccessStatusCode();
        try { (await Preferred()).Should().BeTrue(); }
        finally { (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["office.open_in_blueoffice"] = false })).EnsureSuccessStatusCode(); }
    }

    [Fact]
    public async Task New_creates_an_empty_file_that_BlueOffice_opens_with_editnew_and_writes_once_without_a_lock()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var created = await (await owner.PostAsJsonAsync("/api/v1/office/new", new { workspaceId = ws, folderId = (Guid?)null, kind = "docx", name = "Bien ban", empty = true }))
            .ReadJsonAsync();
        var file = created.GetProperty("fileId").GetGuid();
        (await owner.PostAsJsonAsync("/api/v1/office/new", new { workspaceId = ws, kind = "txt", empty = true })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var launch = await (await owner.PostAsync($"/api/v1/files/{file}/office", null)).ReadJsonAsync();
        launch.GetProperty("action").GetString().Should().Be("editnew");
        launch.GetProperty("actionUrl").GetString().Should().StartWith("https://office.blue.test/edit?action=editnew&ui=vi-VN&WOPISrc=");
        var token = launch.GetProperty("accessToken").GetString()!;
        var info = await (await Wopi(HttpMethod.Get, file.ToString(), token)).ReadJsonAsync();
        info.GetProperty("BaseFileName").GetString().Should().Be("Bien ban.docx");
        info.GetProperty("Size").GetInt64().Should().Be(0);
        (await (await Wopi(HttpMethod.Get, $"{file}/contents", token)).Content.ReadAsByteArrayAsync()).Should().BeEmpty();

        // Contract 5: the empty file takes its first content without a lock; after that a write needs the lock.
        var first = Docx("noi dung dau tien");
        var put = await Wopi(HttpMethod.Post, $"{file}/contents", token, r => r.Headers.Add("X-WOPI-Override", "PUT"), new ByteArrayContent(first));
        put.StatusCode.Should().Be(HttpStatusCode.OK, await put.Content.ReadAsStringAsync());
        (await (await Wopi(HttpMethod.Get, $"{file}/contents", token)).Content.ReadAsByteArrayAsync()).Should().Equal(first);
        (await Wopi(HttpMethod.Post, $"{file}/contents", token, r => r.Headers.Add("X-WOPI-Override", "PUT"), new ByteArrayContent(Docx("lan hai"))))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await (await owner.PostAsync($"/api/v1/files/{file}/office", null)).ReadJsonAsync()).GetProperty("action").GetString().Should().Be("edit");
    }

    [Fact]
    public async Task BlueOffice_saves_a_document_larger_than_the_servers_default_body_limit()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "lon.docx", Docx("nho"))).GetProperty("fileId").GetGuid();

        // On Kestrel itself: the in-memory test server does not enforce Kestrel's 30 MB body limit. That host signs with its own key, so
        // the whole flow goes through it; the proof is over the configured files URL, so calls keep their path and only change port.
        await using var kestrel = factory.WithWebHostBuilder(_ => { });
        kestrel.UseKestrel(0);
        kestrel.StartServer();
        using var real = kestrel.CreateClient();
        real.Timeout = TimeSpan.FromMinutes(2);
        real.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;
        var token = (await (await real.PostAsync($"/api/v1/files/{file}/office", null)).ReadJsonAsync()).GetProperty("accessToken").GetString()!;
        HttpRequestMessage Call(HttpMethod method, string path, string? overrideOp)
        {
            var r = Office.Request(method, path, token);
            r.RequestUri = new UriBuilder(r.RequestUri!) { Host = real.BaseAddress!.Host, Port = real.BaseAddress.Port }.Uri;
            if (overrideOp is not null) r.Headers.Add("X-WOPI-Override", overrideOp);
            r.Headers.Add("X-WOPI-Lock", "L");
            return r;
        }
        (await real.SendAsync(Call(HttpMethod.Post, file.ToString(), "LOCK"))).StatusCode.Should().Be(HttpStatusCode.OK);

        // Over 30 MB: a document with a large embedded picture.
        byte[] big;
        using (var ms = new MemoryStream())
        {
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var w = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
                    w.Write("<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
                var noise = new byte[31 * 1024 * 1024];
                new Random(7).NextBytes(noise);
                using var pic = zip.CreateEntry("word/media/image1.bin", CompressionLevel.NoCompression).Open();
                pic.Write(noise);
            }
            big = ms.ToArray();
        }
        var put = Call(HttpMethod.Post, $"{file}/contents", "PUT");
        put.Content = new ByteArrayContent(big);
        var saved = await real.SendAsync(put);
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        (await (await real.SendAsync(Call(HttpMethod.Get, file.ToString(), null))).ReadJsonAsync()).GetProperty("Size").GetInt64().Should().Be(big.Length);
    }

    [Fact]
    public async Task Opening_a_file_while_BlueOffice_does_not_answer_says_so()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "khi-sap.docx", Docx("x"))).GetProperty("fileId").GetGuid();

        // A host of its own (same database), whose discovery cache is empty and whose BlueOffice never answers.
        await using var down = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddHttpClient(BlueDrive.Api.Wopi.WopiDiscovery.ClientName).ConfigurePrimaryHttpMessageHandler(() => new Unreachable())));
        using var client = down.CreateClient();
        client.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;

        var res = await client.PostAsync($"/api/v1/files/{file}/office", null);
        res.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString().Should().Be("office_unavailable");
        var types = await (await client.GetAsync("/api/v1/wopi/extensions")).ReadJsonAsync();
        types.GetProperty("open").GetArrayLength().Should().Be(0, "the button hides while BlueOffice does not answer");
    }

    private sealed class Unreachable : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("Connection refused");
    }
}
