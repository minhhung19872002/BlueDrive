using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-013 Personal Vault: opens after a two-step sign-in, closes by itself, and everything about its files is closed with it.</summary>
[Collection(ApiCollection.Name)]
public class VaultTests(ApiFactory factory)
{
    private static string S(JsonElement e, string name) => e.GetProperty(name).GetString()!;

    /// <summary>The person in a new session, signed in again just now with one or two steps.</summary>
    private HttpClient Session(FakeBlueId.Person who, string acr, string? sid = null, DateTime? at = null) =>
        factory.BearerClient(who, factory.BlueId.AccessToken(who, sid: sid ?? Guid.NewGuid().ToString("N"), acr: acr, authTime: at));

    private static async Task<string> CodeAsync(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.TryGetProperty("code", out var c) ? c.GetString()! : "";

    private static async Task<Guid> UploadAsync(HttpClient client, Guid ws, string name, string text)
    {
        using var form = new MultipartFormDataContent { { new StringContent(ws.ToString()), "workspaceId" }, { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(text)), "file", name } };
        return (await (await client.PostAsync("/api/v1/files/upload", form)).ReadJsonAsync()).GetProperty("fileId").GetGuid();
    }

    private static async Task<List<string>> NamesAsync(HttpClient client, string url)
    {
        var body = await (await client.GetAsync(url)).ReadJsonAsync();
        var rows = body.ValueKind == JsonValueKind.Array ? body : body.GetProperty("items");
        return [.. rows.EnumerateArray().Select(i => i.TryGetProperty("name", out var n) ? n.GetString()! : S(i.GetProperty("item"), "name"))];
    }

    [Fact]
    public async Task The_vault_opens_with_a_two_step_sign_in_and_hides_its_files_from_every_other_session()
    {
        var who = FakeBlueId.Person.Member(["drive.standard", "site.standard"]);
        var usual = factory.BearerClient(who);
        var me = await (await usual.GetAsync("/api/v1/auth/me")).ReadJsonAsync();
        var drive = me.GetProperty("personalWorkspaceId").GetGuid();

        // One step, or two steps some time ago: not enough.
        (await usual.GetFromJsonAsync<JsonElement>("/api/v1/vault")).GetProperty("open").GetBoolean().Should().BeFalse();
        foreach (var weak in new[] { Session(who, FakeBlueId.OneStep), Session(who, FakeBlueId.TwoStep, at: DateTime.UtcNow.AddMinutes(-20)) })
        {
            var refused = await weak.PostAsync("/api/v1/vault/open", null);
            refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await CodeAsync(refused)).Should().Be("vault_sign_in");
        }

        var sid = Guid.NewGuid().ToString("N");
        var at = DateTime.UtcNow;
        var strong = Session(who, FakeBlueId.TwoStep, sid, at);
        var opened = await (await strong.PostAsync("/api/v1/vault/open", null)).ReadJsonAsync();
        opened.GetProperty("open").GetBoolean().Should().BeTrue();
        var vault = opened.GetProperty("workspaceId").GetGuid();
        opened.GetProperty("expiresAt").GetDateTime().ToUniversalTime().Should().BeCloseTo(DateTime.UtcNow.AddMinutes(20), TimeSpan.FromMinutes(1));

        var word = "ho-chieu-" + Guid.NewGuid().ToString("N")[..8];
        var file = await UploadAsync(strong, vault, word + ".txt", "so ho chieu cua toi");
        (await NamesAsync(strong, $"/api/v1/workspaces/{vault}/items")).Should().Contain(word + ".txt");
        (await strong.PutAsJsonAsync("/api/v1/favorites", new { itemType = "file", itemId = file, starred = true })).IsSuccessStatusCode.Should().BeTrue();

        // Its files count on the person's own quota; the vault is not one of their places or of the administrator's.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Workspaces.AsNoTracking().Where(w => w.Id == vault).Select(w => w.UsedBytes).SingleAsync()).Should().Be(0);
            (await db.Workspaces.AsNoTracking().Where(w => w.Id == drive).Select(w => w.UsedBytes).SingleAsync()).Should().Be(19);
        }
        (await strong.GetFromJsonAsync<JsonElement>("/api/v1/workspaces")).EnumerateArray().Select(w => w.GetProperty("id").GetGuid()).Should().NotContain(vault);

        // The same person in any other session, and the administrator: as if it were not there.
        var admin = await factory.AdminClientAsync();
        foreach (var other in new[] { usual, admin })
        {
            (await other.GetAsync($"/api/v1/workspaces/{vault}/items")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await other.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await other.GetAsync($"/api/v1/files/{file}/download-url")).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
            (await NamesAsync(other, "/api/v1/recent?take=50")).Should().NotContain(word + ".txt");
            (await NamesAsync(other, "/api/v1/favorites")).Should().NotContain(word + ".txt");
            (await other.GetStringAsync($"/api/v1/search?q={word}")).Should().NotContain(word + ".txt");
        }
        (await NamesAsync(strong, "/api/v1/favorites")).Should().Contain(word + ".txt");
        (await admin.PostAsJsonAsync("/api/v1/admin/emergency-access", new { workspaceId = vault, reason = "Kiểm tra kho cá nhân", hours = 1 })).IsSuccessStatusCode.Should().BeFalse();

        // A signed address carries no sign-in of its own (pictures in the mobile app, the document server): it works while the vault is open.
        var address = S(await (await strong.GetAsync($"/api/v1/files/{file}/download-url")).ReadJsonAsync(), "url");
        using var nobody = factory.CreateClient();
        var content = await nobody.GetAsync(address);
        (await content.Content.ReadAsStringAsync()).Should().Be("so ho chieu cua toi");
        content.Headers.CacheControl!.NoStore.Should().BeTrue();

        // Locked: closed in this session too, and the sign-in that opened it does not open it again.
        (await (await strong.PostAsync("/api/v1/vault/lock", null)).ReadJsonAsync()).GetProperty("open").GetBoolean().Should().BeFalse();
        strong = Session(who, FakeBlueId.TwoStep, sid, at);
        (await strong.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await nobody.GetAsync(address)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeAsync(await strong.PostAsync("/api/v1/vault/open", null))).Should().Be("vault_sign_in");
        var again = Session(who, FakeBlueId.TwoStep);
        (await (await again.PostAsync("/api/v1/vault/open", null)).ReadJsonAsync()).GetProperty("workspaceId").GetGuid().Should().Be(vault, "one vault per person");
        (await again.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task It_closes_after_twenty_minutes_and_what_was_deleted_from_it_is_closed_with_it()
    {
        var who = FakeBlueId.Person.Member(["drive.standard"]);
        var usual = factory.BearerClient(who);
        await (await usual.GetAsync("/api/v1/auth/me")).ReadJsonAsync();
        var sid = Guid.NewGuid().ToString("N");
        var strong = Session(who, FakeBlueId.TwoStep, sid);
        var vault = (await (await strong.PostAsync("/api/v1/vault/open", null)).ReadJsonAsync()).GetProperty("workspaceId").GetGuid();
        var file = await UploadAsync(strong, vault, "di-chuc.txt", "noi dung");
        (await strong.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "file", id = file } } })).IsSuccessStatusCode.Should().BeTrue();
        (await NamesAsync(strong, "/api/v1/trash/mine")).Should().Contain("di-chuc.txt");
        (await NamesAsync(usual, "/api/v1/trash/mine")).Should().NotContain("di-chuc.txt");
        (await usual.PostAsJsonAsync("/api/v1/trash/restore", new { items = new[] { new { type = "file", id = file } } })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        async Task SetAsync(DateTime until) =>
            (await db.VaultSessions.Where(x => x.SessionId == sid).ExecuteUpdateAsync(u => u.SetProperty(x => x.ExpiresAt, until))).Should().Be(1);

        // Still working in it: the time starts again. Left alone: it is closed, and working on does not open it.
        await SetAsync(DateTime.UtcNow.AddMinutes(1));
        (await (await strong.PostAsync("/api/v1/vault/extend", null)).ReadJsonAsync()).GetProperty("expiresAt").GetDateTime().ToUniversalTime().Should().BeAfter(DateTime.UtcNow.AddMinutes(15));
        await SetAsync(DateTime.UtcNow.AddSeconds(-1));
        (await (await strong.PostAsync("/api/v1/vault/extend", null)).ReadJsonAsync()).GetProperty("open").GetBoolean().Should().BeFalse();
        (await strong.GetAsync($"/api/v1/workspaces/{vault}/items")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await NamesAsync(strong, "/api/v1/trash/mine")).Should().NotContain("di-chuc.txt");

        // A phone that was put away closes it there only; locking it by hand closes it everywhere.
        var (phone, web) = (Session(who, FakeBlueId.TwoStep), Session(who, FakeBlueId.TwoStep));
        async Task<bool> OpenAsync(HttpClient c) => (await c.GetFromJsonAsync<JsonElement>("/api/v1/vault")).GetProperty("open").GetBoolean();
        foreach (var c in new[] { phone, web }) await (await c.PostAsync("/api/v1/vault/open", null)).ReadJsonAsync();
        await (await phone.PostAsync("/api/v1/vault/lock?here=true", null)).ReadJsonAsync();
        (await OpenAsync(phone), await OpenAsync(web)).Should().Be((false, true));
        await (await Session(who, FakeBlueId.OneStep).PostAsync("/api/v1/vault/lock", null)).ReadJsonAsync();
        (await OpenAsync(web)).Should().BeFalse();
    }

    [Fact]
    public async Task Nothing_shared_goes_in_and_nothing_inside_is_shared()
    {
        var who = FakeBlueId.Person.Member(["drive.standard"]);
        var usual = factory.BearerClient(who);
        var drive = (await (await usual.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("personalWorkspaceId").GetGuid();
        var (friend, friendId, _) = await factory.CreateUserClientAsync();
        var viewer = (await (await usual.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().Single(l => S(l, "code") == "viewer").GetProperty("id").GetGuid();
        var strong = Session(who, FakeBlueId.TwoStep);
        var vault = (await (await strong.PostAsync("/api/v1/vault/open", null)).ReadJsonAsync()).GetProperty("workspaceId").GetGuid();

        var shared = await UploadAsync(usual, drive, "chia-se.txt", "abc");
        await (await usual.PostAsJsonAsync($"/api/v1/items/{shared}/permissions", new { targets = new[] { new { kind = "user", id = friendId } }, levelId = viewer, notify = false })).ReadJsonAsync();
        (await friend.GetAsync($"/api/v1/files/{shared}")).StatusCode.Should().Be(HttpStatusCode.OK);
        Task<HttpResponseMessage> MoveAsync(Guid file, Guid to) =>
            strong.PostAsJsonAsync("/api/v1/items/move", new { items = new[] { new { type = "file", id = file } }, targetWorkspaceId = to });
        (await MoveAsync(shared, vault)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var mine = await UploadAsync(usual, drive, "rieng.txt", "abcd");
        (await MoveAsync(mine, vault)).IsSuccessStatusCode.Should().BeTrue();
        (await usual.GetAsync($"/api/v1/files/{mine}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await strong.PostAsJsonAsync($"/api/v1/items/{mine}/permissions", new { targets = new[] { new { kind = "user", id = friendId } }, levelId = viewer, notify = false })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await strong.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = mine, scope = "anyone", levelId = viewer, allowDownload = true })).IsSuccessStatusCode.Should().BeFalse();
        (await strong.PostAsync($"/api/v1/files/{mine}/desktop-link", null)).IsSuccessStatusCode.Should().BeFalse();

        // Out again: an ordinary file of their drive, counted once.
        (await MoveAsync(mine, drive)).IsSuccessStatusCode.Should().BeTrue();
        (await usual.GetAsync($"/api/v1/files/{mine}")).StatusCode.Should().Be(HttpStatusCode.OK);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Workspaces.AsNoTracking().Where(w => w.Id == drive).Select(w => w.UsedBytes).SingleAsync()).Should().Be(7);
    }

    [Fact]
    public async Task The_check_of_the_permission_model_leaves_vaults_out()
    {
        var who = FakeBlueId.Person.Member(["drive.standard"]);
        var strong = Session(who, FakeBlueId.TwoStep);
        var ws = (await (await strong.PostAsync("/api/v1/vault/open", null)).ReadJsonAsync()).GetProperty("workspaceId").GetGuid();
        await UploadAsync(strong, ws, "x.txt", "x");
        var admin = await factory.AdminClientAsync();
        (await admin.PostAsync("/api/v1/admin/permission-model/rebuild", null)).EnsureSuccessStatusCode();
        var report = await (await admin.GetAsync("/api/v1/admin/permission-model/verify?samples=3000&seed=7")).ReadJsonAsync();
        report.GetProperty("narrower").EnumerateArray().Select(d => d.GetProperty("itemId").GetGuid()).Should().NotContain(ws, "a closed vault is not a lost right");
    }

    [Fact]
    public async Task The_web_signs_in_again_with_two_steps_and_opens_it_in_the_new_session()
    {
        var who = FakeBlueId.Person.Member();
        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        browser.DefaultRequestHeaders.Add("X-BlueDrive-Csrf", "1");
        async Task SignInAsync(string url)
        {
            var authorize = (await browser.GetAsync(url)).Headers.Location!;
            var query = System.Web.HttpUtility.ParseQueryString(authorize.Query);
            var back = await browser.PostAsync(new Uri(query["redirect_uri"]!).AbsolutePath,
                new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = factory.BlueId.Authorize(authorize, who), ["state"] = query["state"]! }));
            back.StatusCode.Should().Be(HttpStatusCode.Redirect, await back.Content.ReadAsStringAsync());
        }

        await SignInAsync("/api/v1/auth/signin");
        (await CodeAsync(await browser.PostAsync("/api/v1/vault/open", null))).Should().Be("vault_sign_in");
        await SignInAsync("/api/v1/auth/signin?twoSteps=true&returnUrl=%2Fvault%3Fopen%3D1");
        (await (await browser.PostAsync("/api/v1/vault/open", null)).ReadJsonAsync()).GetProperty("open").GetBoolean().Should().BeTrue();
    }
}
