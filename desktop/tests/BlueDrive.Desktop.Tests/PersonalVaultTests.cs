using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using BlueDrive.Desktop.Services;
using BlueDrive.Desktop.ViewModels;
using BlueDrive.Desktop.Views;
using BlueDrive.Sync.Client;
using BlueDrive.Sync.Core;
using FluentAssertions;

namespace BlueDrive.Desktop.Tests;

/// <summary>OD-013 on the computer: a two-step sign-in of its own, copies that go when the vault closes, and no change ever lost.</summary>
public sealed class PersonalVaultTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bd-vault-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly World _world = new();
    private readonly MemoryTokenStore _account = new();

    public PersonalVaultTests() => _account.Save(new DeviceTokens(Jwt("lan"), "rt-main", 900, World.Device, "device-secret"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
        catch (IOException) { }
    }

    private static string Jwt(string sub) => $"e30.{DesktopAuthenticator.Base64Url(Encoding.UTF8.GetBytes($$"""{"sub":"{{sub}}"}"""))}.x";

    /// <summary>BlueDrive and BlueID as far as the vault needs them.</summary>
    private sealed class World : HttpMessageHandler
    {
        public static readonly Guid Device = Guid.NewGuid(), Vault = Guid.NewGuid();
        public string Person = "lan";
        public bool TwoSteps = true, Open, Offline;
        public int Enrolled;
        public readonly Dictionary<Guid, (string Name, byte[] Body)> Files = [];
        public readonly HashSet<string> Devices = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var path = r.RequestUri!.AbsolutePath;
            if (r.RequestUri.Host == "id.example")
                return path.EndsWith("/token")
                    ? Json(new { access_token = Jwt(Person), refresh_token = "rt-vault", expires_in = 900 })
                    : Json(new { authorization_endpoint = "https://id.example/authorize", token_endpoint = "https://id.example/token" });
            if (Offline) throw new HttpRequestException("offline");
            if (path == "/api/v1/auth/desktop") return Json(new { issuer = "https://id.example/", clientId = "bluedrive-desktop", resource = "r", scopes = "openid", redirectPath = "/oauth/callback" });
            if (path.EndsWith("/enroll")) Enrolled++;
            if (r.Headers.TryGetValues(DeviceAuthHandler.DeviceHeader, out var d)) Devices.Add(d.Single());
            switch (path)
            {
                case "/api/v1/vault/open" when !TwoSteps: return Json(new { detail = "Hãy đăng nhập lại.", code = "vault_sign_in" }, HttpStatusCode.Forbidden);
                case "/api/v1/vault/open": Open = true; break;
                case "/api/v1/vault/lock": Open = false; break;
            }
            if (path.StartsWith("/api/v1/vault")) return Json(new { workspaceId = Vault, open = Open, expiresAt = (DateTime?)null });
            if (!Open) return Json(new { detail = "Không tìm thấy." }, HttpStatusCode.NotFound);
            if (path == $"/api/v1/workspaces/{Vault}/items")
                return Json(new { items = Files.Select(f => new { id = f.Key, type = "file", name = f.Value.Name, sizeBytes = f.Value.Body.Length, createdAt = DateTime.UtcNow, updatedAt = (DateTime?)null }), total = Files.Count });
            if (path.EndsWith("/content") && path.StartsWith("/api/v1/files/"))
                return new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri($"/signed/{path.Split('/')[4]}", UriKind.Relative) } };
            if (path.StartsWith("/signed/")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Files[Guid.Parse(path.Split('/')[2])].Body) };
            if (path == "/api/v1/files/upload")
            {
                var form = await r.Content!.ReadAsMultipartFieldsAsync(ct);
                var id = form.Fields.TryGetValue("targetFileId", out var t) ? Guid.Parse(t) : Guid.NewGuid();
                if (t is not null && !Files.ContainsKey(id)) return Json(new { detail = "Không tìm thấy." }, HttpStatusCode.NotFound);
                Files[id] = (form.FileName, form.File);
                return Json(new { fileId = id, versionId = Guid.NewGuid(), versionNo = 2, name = form.FileName });
            }
            return new HttpResponseMessage(HttpStatusCode.NotImplemented) { Content = new StringContent(path) };
        }

        private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
    }

    private PersonalVault NewVault() => new("https://drive.example/", _account, _dir, new RemoteStoreOptions { MaxRetries = 1, RetryBaseDelay = TimeSpan.FromMilliseconds(1) }, _world) { Settle = TimeSpan.Zero };

    /// <summary>The browser: the person signs in and BlueID sends them back to the desktop.</summary>
    private static void Browser(Uri url)
    {
        var q = System.Web.HttpUtility.ParseQueryString(url.Query);
        q["twoSteps"].Should().Be("true");
        _ = Task.Run(async () =>
        {
            using var http = new HttpClient();
            (await http.GetStringAsync($"{q["redirect_uri"]}?code=c&state={Uri.EscapeDataString(q["state"]!)}")).Should().Contain("Đã xác nhận");
        });
    }

    private string[] Copies() => Directory.Exists(_dir) ? Directory.GetFiles(_dir, "*", SearchOption.AllDirectories) : [];

    [Fact]
    public async Task It_opens_with_two_steps_saves_what_is_edited_and_leaves_nothing_when_it_closes()
    {
        var id = Guid.NewGuid();
        _world.Files[id] = ("Hộ chiếu: Lan.txt", "số cũ"u8.ToArray());
        await using var vault = NewVault();
        await FluentActions.Awaiting(() => vault.ItemsAsync(null)).Should().ThrowAsync<RemotePermanentException>("it is closed");

        await vault.UnlockAsync(Browser);
        vault.IsOpen.Should().BeTrue();
        _world.Enrolled.Should().Be(0, "a second enrolment would change the secret of this installation");
        _world.Devices.Should().Equal(World.Device.ToString());
        _account.Load()!.RefreshToken.Should().Be("rt-main", "the sync engine keeps its own sign-in");

        var item = (await vault.ItemsAsync(null)).Single();
        var path = await vault.OpenAsync(item);
        Path.GetFileName(path).Should().NotContain(":");
        (await File.ReadAllTextAsync(path)).Should().Be("số cũ");
        await vault.TickAsync();
        _world.Files.Should().ContainSingle();

        await File.WriteAllTextAsync(path, "số mới");
        await vault.TickAsync();
        Encoding.UTF8.GetString(_world.Files[id].Body).Should().Be("số mới");

        // Saved just before closing: it still goes up.
        await File.WriteAllTextAsync(path, "số mới nhất");
        await vault.LockAsync();
        Encoding.UTF8.GetString(_world.Files[id].Body).Should().Be("số mới nhất");
        _world.Open.Should().BeFalse();
        vault.IsOpen.Should().BeFalse();
        Copies().Should().BeEmpty();
    }

    [Fact]
    public async Task A_change_that_could_not_be_sent_is_kept_and_goes_up_the_next_time()
    {
        var id = Guid.NewGuid();
        _world.Files[id] = ("di chúc.txt", "a"u8.ToArray());
        string path;
        await using (var vault = NewVault())
        {
            await vault.UnlockAsync(Browser);
            path = await vault.OpenAsync((await vault.ItemsAsync(null)).Single());
            await File.WriteAllTextAsync(path, "đã sửa");
            _world.Offline = true;
            await vault.TickAsync();
            vault.IsOpen.Should().BeTrue("no network does not close it here");
            vault.Problem.Should().Contain("di chúc.txt");
        }
        File.Exists(path).Should().BeTrue();

        // The app starts again: the changed copy is still there, and is sent once the vault opens.
        _world.Offline = false;
        await using var later = NewVault();
        File.Exists(path).Should().BeTrue();
        await later.UnlockAsync(Browser);
        Encoding.UTF8.GetString(_world.Files[id].Body).Should().Be("đã sửa");

        // Deleted in the vault while it was being edited: what was written comes back as a new file.
        await File.WriteAllTextAsync(path, "sửa tiếp");
        _world.Files.Clear();
        await later.TickAsync();
        _world.Files.Values.Single().Name.Should().StartWith("di chúc (");
        await later.LockAsync();
        Copies().Should().BeEmpty();
    }

    [Fact]
    public async Task Closed_from_elsewhere_or_wiped_the_copies_go()
    {
        _world.Files[Guid.NewGuid()] = ("a.txt", "a"u8.ToArray());
        await using var vault = NewVault();
        await vault.UnlockAsync(Browser);
        await vault.OpenAsync((await vault.ItemsAsync(null)).Single());
        _world.Open = false;
        await FluentActions.Awaiting(() => vault.ItemsAsync(null)).Should().ThrowAsync<RemotePermanentException>().WithMessage("*đã khoá*");
        vault.IsOpen.Should().BeFalse();
        Copies().Should().BeEmpty();

        await vault.UnlockAsync(Browser);
        await File.WriteAllTextAsync(await vault.OpenAsync((await vault.ItemsAsync(null)).Single()), "đã sửa");
        await vault.WipeAsync();
        Copies().Should().BeEmpty("a wiped device keeps nothing");
    }

    [Fact]
    public async Task Another_person_or_one_step_does_not_open_it()
    {
        await using var vault = NewVault();
        _world.Person = "minh";
        await FluentActions.Awaiting(() => vault.UnlockAsync(Browser)).Should().ThrowAsync<RemotePermanentException>().WithMessage("*tài khoản khác*");
        _world.Person = "lan";
        _world.TwoSteps = false;
        await FluentActions.Awaiting(() => vault.UnlockAsync(Browser)).Should().ThrowAsync<RemotePermanentException>().WithMessage("*hai bước*");
        vault.IsOpen.Should().BeFalse();
    }

    [AvaloniaFact]
    public async Task The_window_offers_to_open_it_and_lists_what_is_inside()
    {
        _world.Files[Guid.NewGuid()] = ("Hộ chiếu.pdf", new byte[2048]);
        await using var vault = NewVault();
        var w = new VaultWindow(new VaultViewModel(vault));
        w.Show();
        string[] Texts() => [.. w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];
        Texts().Should().Contain("Kho cá nhân đang khoá");
        await vault.UnlockAsync(Browser);
        for (var i = 0; i < 100 && !Texts().Contains("Hộ chiếu.pdf"); i++)
        {
            await Task.Delay(50);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        Texts().Should().Contain("Hộ chiếu.pdf").And.NotContain("Kho cá nhân đang khoá");
        await vault.LockAsync();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Texts().Should().Contain("Kho cá nhân đang khoá").And.NotContain("Hộ chiếu.pdf");
        w.Close();
    }
}

internal static class MultipartReading
{
    /// <summary>Enough of a multipart reader for what the desktop sends.</summary>
    public static async Task<(Dictionary<string, string> Fields, string FileName, byte[] File)> ReadAsMultipartFieldsAsync(this HttpContent content, CancellationToken ct)
    {
        var fields = new Dictionary<string, string>();
        var (name, file) = ("", Array.Empty<byte>());
        foreach (var part in (MultipartFormDataContent)content)
        {
            var d = part.Headers.ContentDisposition!;
            if (d.FileName is null) fields[d.Name!.Trim('"')] = await part.ReadAsStringAsync(ct);
            else (name, file) = (d.FileNameStar ?? d.FileName.Trim('"'), await part.ReadAsByteArrayAsync(ct));
        }
        return (fields, name, file);
    }
}
