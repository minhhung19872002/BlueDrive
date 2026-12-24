using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Features.CloudImport;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Node = BlueDrive.IntegrationTests.Infrastructure.FakeClouds.Node;

namespace BlueDrive.IntegrationTests;

/// <summary>Runs only where a key for a real Google account is given.</summary>
public sealed class GoogleLiveFactAttribute : FactAttribute
{
    public static string? Key => Environment.GetEnvironmentVariable("GOOGLE_LIVE_KEY") is { Length: > 0 } k ? k : null;
    public GoogleLiveFactAttribute()
    {
        if (Key is null) Skip = "GOOGLE_LIVE_KEY and GOOGLE_LIVE_FOLDER are not set.";
    }
}

/// <summary>SP-307: files from Google Workspace, Dropbox and Box, against the three services in memory.</summary>
[Collection(ApiCollection.Name)]
public class CloudMigrationTests(ApiFactory factory)
{
    private const string Base = "/api/v1/migrations/cloud";
    private FakeClouds Clouds => factory.Clouds;

    private static async Task<JsonElement> Ok(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    private async Task<Guid> ConnectAsync(HttpClient admin, string provider)
    {
        var c = await Ok(await admin.PostAsJsonAsync($"{Base}/connections", new { name = $"Old {provider}", provider, credential = Clouds.Credential(provider) }));
        c.ToString().Should().NotContain("PRIVATE KEY").And.NotContain(FakeClouds.Secret).And.NotContain(FakeClouds.Refresh);
        var id = c.GetProperty("id").GetGuid();
        (await Ok(await admin.PostAsync($"{Base}/connections/{id}/check", null))).GetProperty("checkError").ValueKind.Should().Be(JsonValueKind.Null);
        return id;
    }

    /// <summary>The Worker's part, here in the test.</summary>
    private async Task<JsonElement> RunAsync(HttpClient admin, Guid id, bool dry = false)
    {
        await Ok(await admin.PostAsync($"{Base}/{id}/{(dry ? "dry-run" : "run")}", null));
        (await admin.PostAsync($"{Base}/{id}/run", null)).StatusCode.Should().Be(HttpStatusCode.Conflict, "one run at a time");
        await using (var scope = factory.Services.CreateAsyncScope()) await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunCloudMigrationCommand(id, dry));
        var m = (await Ok(await admin.GetAsync(Base))).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id);
        m.GetProperty("status").GetString().Should().Be(dry ? "dry_run_done" : "completed", m.ToString());
        return m.GetProperty(dry ? "dryRun" : "lastRun");
    }

    private static (int Files, int Folders, int Updated, int Unchanged, int Skipped, int Failed) Totals(JsonElement run)
    {
        int N(string p) => run.GetProperty("totals").GetProperty(p).GetInt32();
        return (N("files"), N("folders"), N("updated"), N("unchanged"), N("skipped"), N("failed"));
    }

    private static async Task<Dictionary<string, JsonElement>> ItemsAsync(HttpClient c, Guid ws, Guid? folder = null) =>
        (await Ok(await c.GetAsync($"/api/v1/workspaces/{ws}/items?pageSize=200{(folder is { } f ? $"&folderId={f}" : "")}"))).GetProperty("items").EnumerateArray()
        .ToDictionary(i => i.GetProperty("name").GetString()!);

    private async Task<byte[]> ReadAsync(HttpClient c, JsonElement file)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var id = file.GetProperty("id").GetGuid();
            var version = await db.Files.Where(f => f.Id == id).Select(f => f.CurrentVersionId ?? f.Versions.First().Id).FirstAsync();
            await scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Media.IFileProcessor>().ProcessAsync(id, version, CancellationToken.None);
        }
        var url = (await Ok(await c.GetAsync($"/api/v1/files/{file.GetProperty("id").GetGuid()}/download-url"))).GetProperty("url").GetString()!;
        return await factory.CreateClient().GetByteArrayAsync(url);
    }

    /// <summary>A personal Google account: no Workspace and so no delegation, only a folder shared with the service account.</summary>
    [Fact]
    public async Task Without_an_administrator_a_folder_shared_with_the_service_account_moves_to_a_space()
    {
        var admin = await factory.AdminClientAsync();
        var n = Guid.NewGuid().ToString("N");
        var sub = new Node { Id = $"s{n}", Name = "Sub", Folder = true };
        Clouds.Trees[$"google-folder:{n}"] = [sub, new Node { Id = $"a{n}", Name = "top.txt", Content = "top"u8.ToArray() }, new Node { Id = $"b{n}", Parent = sub.Id, Name = "deep.txt", Content = "deep"u8.ToArray() },
            new Node { Id = $"c{n}", Parent = sub.Id, Name = "Notes", GoogleKind = "document", Content = "PK-docx"u8.ToArray() }];
        Clouds.Shared[$"google-folder:{n}"] = "BlueDrive Test";
        var c = await Ok(await admin.PostAsJsonAsync($"{Base}/connections", new { name = "Personal", provider = "google", credential = new CloudCredential(Clouds.ServiceAccountJson) }));
        var connection = c.GetProperty("id").GetGuid();
        (await Ok(await admin.PostAsync($"{Base}/connections/{connection}/check", null))).GetProperty("checkError").ValueKind.Should().Be(JsonValueKind.Null);
        (await Ok(await admin.GetAsync($"{Base}/connections/{connection}/shared-drives"))).EnumerateArray().Select(d => (d.GetProperty("id").GetString(), d.GetProperty("name").GetString()))
            .Should().Contain((n, "BlueDrive Test"));
        var space = (await Ok(await admin.PostAsJsonAsync("/api/v1/workspaces", new { name = $"G {n}", type = "group" }))).GetProperty("id").GetGuid();
        var id = (await Ok(await admin.PostAsJsonAsync(Base, new { connectionId = connection, name = "One folder", options = new { sharing = true, versions = 5 },
            mappings = new[] { new { source = n, shared = true, sourceName = "BlueDrive Test", targetWorkspaceId = space } } }))).GetProperty("id").GetGuid();

        Totals(await RunAsync(admin, id)).Should().Be((3, 1, 0, 0, 0, 0));
        var top = await ItemsAsync(admin, space);
        top.Keys.Should().BeEquivalentTo(["Sub", "top.txt"]);
        (await ReadAsync(admin, top["top.txt"])).Should().Equal("top"u8.ToArray());
        (await ItemsAsync(admin, space, top["Sub"].GetProperty("id").GetGuid())).Keys.Should().BeEquivalentTo(["deep.txt", "Notes.docx"]);
        Totals(await RunAsync(admin, id)).Should().Be((0, 0, 0, 3, 0, 0));
    }

    /// <summary>
    /// The same against Google itself, by hand: GOOGLE_LIVE_KEY is a service account's key file, GOOGLE_LIVE_FOLDER the local copy of the one folder
    /// shared with it (same name). Run alone, since the other tests need the services in memory.
    /// </summary>
    [GoogleLiveFact]
    public async Task A_folder_of_a_real_Google_account_arrives_byte_for_byte()
    {
        var local = Environment.GetEnvironmentVariable("GOOGLE_LIVE_FOLDER")!;
        var name = Path.GetFileName(local);
        var admin = await factory.AdminClientAsync();
        var c = await Ok(await admin.PostAsJsonAsync($"{Base}/connections", new { name = "Google", provider = "google", credential = new CloudCredential(await File.ReadAllTextAsync(GoogleLiveFactAttribute.Key!)) }));
        var connection = c.GetProperty("id").GetGuid();
        var check = await Ok(await admin.PostAsync($"{Base}/connections/{connection}/check", null));
        check.GetProperty("checkError").ValueKind.Should().Be(JsonValueKind.Null, check.ToString());
        var drive = (await Ok(await admin.GetAsync($"{Base}/connections/{connection}/shared-drives"))).EnumerateArray().Should().ContainSingle("only the test folder is shared").Subject;
        drive.GetProperty("name").GetString().Should().Be(name);
        var space = (await Ok(await admin.PostAsJsonAsync("/api/v1/workspaces", new { name = $"G {Guid.NewGuid():N}", type = "group" }))).GetProperty("id").GetGuid();
        var id = (await Ok(await admin.PostAsJsonAsync(Base, new { connectionId = connection, name = "Live", options = new { sharing = true, versions = 5 },
            mappings = new[] { new { source = drive.GetProperty("id").GetString(), shared = true, sourceName = name, targetWorkspaceId = space } } }))).GetProperty("id").GetGuid();
        var files = Directory.GetFiles(local, "*", SearchOption.AllDirectories).Length;
        var folders = Directory.GetDirectories(local, "*", SearchOption.AllDirectories).Length;

        var first = await RunAsync(admin, id);
        Totals(first).Should().Be((files, folders, 0, 0, 0, 0), first.ToString());
        await SameAsync(local, null);
        Totals(await RunAsync(admin, id)).Should().Be((0, 0, 0, files, 0, 0));

        async Task SameAsync(string dir, Guid? folder)
        {
            var items = await ItemsAsync(admin, space, folder);
            items.Keys.Should().BeEquivalentTo(Directory.GetFileSystemEntries(dir).Select(Path.GetFileName));
            foreach (var f in Directory.GetFiles(dir)) (await ReadAsync(admin, items[Path.GetFileName(f)])).Should().Equal(await File.ReadAllBytesAsync(f));
            foreach (var d in Directory.GetDirectories(dir)) await SameAsync(d, items[Path.GetFileName(d)].GetProperty("id").GetGuid());
        }
    }

    [Theory, InlineData("google"), InlineData("dropbox"), InlineData("box")]
    public async Task A_persons_files_move_to_their_drive_and_a_second_run_brings_only_what_changed(string provider)
    {
        var admin = await factory.AdminClientAsync();
        var (lan, _, lanUpn) = await factory.CreateUserClientAsync("bien_tap");
        var old = $"lan-{Guid.NewGuid():N}@old.test";
        var n = Guid.NewGuid().ToString("N");
        var big = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Dân số Việt Nam 2021. ", 220_000)));
        var plan = new Node { Id = $"a{n}", Name = "Kế hoạch", Folder = true };
        var text = new Node { Id = $"b{n}", Parent = plan.Id, Name = "số liệu.txt", Content = big };
        var odd = new Node { Id = $"c{n}", Name = "Báo cáo: quý 1?.txt", Content = "một"u8.ToArray() };
        var tree = new List<Node> { plan, text, odd };
        if (provider == "google")
            tree.AddRange([new Node { Id = $"d{n}", Name = "Biên bản", GoogleKind = "document", Content = "PK-docx"u8.ToArray() }, new Node { Id = $"e{n}", Name = "Khảo sát", GoogleKind = "form" },
                new Node { Id = $"f{n}", Name = "Quá lớn", GoogleKind = "document", Content = new byte[2000] }]);
        else if (provider == "dropbox") tree.Add(new Node { Id = $"e{n}", Name = "Bảng.gsheet", Blocked = true });
        else tree.Add(new Node { Id = $"e{n}", Name = "Của người khác", Folder = true, Owner = "minh@old.test" });
        Clouds.Trees[$"{provider}:{old}"] = tree;

        var connection = await ConnectAsync(admin, provider);
        var created = await Ok(await admin.PostAsJsonAsync(Base, new { connectionId = connection, name = "Đợt 1", mappings = new[] { new { source = old, targetEmail = (string?)lanUpn }, new { source = "nobody@old.test", targetEmail = (string?)lanUpn } } }));
        var id = created.GetProperty("id").GetGuid();

        var google = provider == "google";
        Totals(await RunAsync(admin, id, dry: true)).Should().Be((google ? 4 : 2, 1, 0, 0, 1, 1), "one person is not at the source");
        var ws = await StorageTests.PersonalWorkspaceAsync(lan);
        (await ItemsAsync(lan, ws)).Should().BeEmpty("a dry run writes nothing");

        // Throttled twice and cut off half way: the run waits, then goes on from the byte reached.
        Clouds.Busy = 2;
        Clouds.Breaks[text.Id] = true;
        var first = await RunAsync(admin, id);
        Totals(first).Should().Be((google ? 3 : 2, 1, 0, 0, 1, google ? 2 : 1), first.ToString());
        Clouds.Ranges.Should().Contain(r => r.StartsWith(text.Id + ":"));

        var top = await ItemsAsync(lan, ws);
        top.Keys.Should().BeEquivalentTo(google ? ["Kế hoạch", "Báo cáo_ quý 1_.txt", "Biên bản.docx"] : ["Kế hoạch", "Báo cáo_ quý 1_.txt"]);
        var inside = await ItemsAsync(lan, ws, top["Kế hoạch"].GetProperty("id").GetGuid());
        (await ReadAsync(lan, inside["số liệu.txt"])).Should().Equal(big);
        inside["số liệu.txt"].GetProperty("updatedAt").GetDateTime().ToUniversalTime().Should().Be(text.Modified);

        // Unchanged is not downloaded again; what changed is a new version of the same file; what is gone at the source stays.
        Clouds.Downloads.Clear();
        text.Content = "mới"u8.ToArray();
        text.Modified = text.Modified.AddDays(2);
        tree.Remove(odd);
        var second = await RunAsync(admin, id);
        Totals(second).Should().Be((0, 0, 1, google ? 1 : 0, 1, google ? 2 : 1), second.ToString());
        Clouds.Downloads.Should().Contain(text.Id).And.NotContain($"d{n}");
        var after = await ItemsAsync(lan, ws, top["Kế hoạch"].GetProperty("id").GetGuid());
        after.Should().ContainSingle();
        after["số liệu.txt"].GetProperty("id").GetGuid().Should().Be(inside["số liệu.txt"].GetProperty("id").GetGuid());
        (await ReadAsync(lan, after["số liệu.txt"])).Should().Equal(text.Content);
        (await ItemsAsync(lan, ws)).Should().ContainKey("Báo cáo_ quý 1_.txt");

        // The report reads in the language of the one who looks at it.
        var english = new HttpRequestMessage(HttpMethod.Get, Base);
        english.Headers.AcceptLanguage.ParseAdd("en");
        (await Ok(await admin.SendAsync(english))).EnumerateArray().Single(m => m.GetProperty("id").GetGuid() == id).GetProperty("lastRun").GetProperty("sources").EnumerateArray()
            .SelectMany(s => s.GetProperty("problems").EnumerateArray()).Select(p => p.GetString()).Should().Contain("nobody@old.test does not exist at the source.");
        (await admin.GetAsync($"{Base}/{id}/report/export")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.DeleteAsync($"{Base}/connections/{connection}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Ok(await admin.DeleteAsync($"{Base}/connections/{connection}/credential"))).GetProperty("hasCredential").GetBoolean().Should().BeFalse();
        (await admin.PostAsync($"{Base}/connections/{connection}/check", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory, InlineData("google"), InlineData("dropbox")]
    public async Task A_shared_drive_goes_to_a_Space_once(string provider)
    {
        var admin = await factory.AdminClientAsync();
        var (lan, lanId, lanUpn) = await factory.CreateUserClientAsync("bien_tap");
        var old = $"lan-{Guid.NewGuid():N}@old.test";
        var n = Guid.NewGuid().ToString("N");
        var shared = provider == "google" ? $"D{n}" : Random.Shared.NextInt64(10_000_000, 99_999_999).ToString();
        Clouds.Shared[$"{provider}:{shared}"] = "Phòng Kế toán";
        Clouds.Trees[$"{provider}:{shared}"] = [new Node { Id = $"s{n}", Name = "Quỹ.txt", Content = "quỹ"u8.ToArray(), Shares = [$"{(provider == "google" ? "writer" : "editor")}:{old}"] }];
        // At Dropbox the team folder also shows among the person's own.
        var mine = new List<Node> { new() { Id = $"m{n}", Name = "Riêng.txt", Content = "riêng"u8.ToArray() } };
        if (provider == "dropbox")
            mine.AddRange([new Node { Id = $"t{n}", Name = "Phòng Kế toán", Folder = true, SharedId = shared }, new Node { Id = $"s{n}", Parent = $"t{n}", Name = "Quỹ.txt", Content = "quỹ"u8.ToArray() }]);
        Clouds.Trees[$"{provider}:{old}"] = mine;

        var connection = await ConnectAsync(admin, provider);
        (await Ok(await admin.GetAsync($"{Base}/connections/{connection}/shared-drives"))).EnumerateArray().Select(d => (d.GetProperty("id").GetString(), d.GetProperty("name").GetString()))
            .Should().Contain((shared, "Phòng Kế toán"));
        var space = (await Ok(await admin.PostAsJsonAsync("/api/v1/workspaces", new { name = $"Kế toán {n}", type = "group" }))).GetProperty("id").GetGuid();
        var personal = await StorageTests.PersonalWorkspaceAsync(lan);
        (await admin.PostAsJsonAsync(Base, new { connectionId = connection, name = "x", mappings = new[] { new { source = shared, shared = true, targetWorkspaceId = personal } } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a shared drive goes to a Space, not into somebody's Drive");
        var id = (await Ok(await admin.PostAsJsonAsync(Base, new
        {
            connectionId = connection, name = "Đợt 2",
            mappings = new object[] { new { source = old, targetEmail = lanUpn }, new { source = shared, shared = true, sourceName = "Phòng Kế toán", targetWorkspaceId = space } },
        }))).GetProperty("id").GetGuid();
        var run = await RunAsync(admin, id);
        Totals(run).Should().Be((2, 0, 0, 0, provider == "dropbox" ? 1 : 0, 0), run.ToString());
        var fund = (await ItemsAsync(admin, space))["Quỹ.txt"].GetProperty("id").GetGuid();
        (await AccessAsync(fund))[lanId.ToString()].Level.Should().Be(BlueDrive.Domain.Permissions.SystemLevels.Editor);
        run.ToString().Should().NotContain("member@old.test", "members of the drive are the Space's own matter");
        (await ItemsAsync(lan, personal)).Keys.Should().Equal("Riêng.txt");
    }

    private async Task<Dictionary<string, (Guid Level, bool Direct)>> AccessAsync(Guid item)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var node = await db.Securables.AsNoTracking().SingleAsync(s => s.Id == item);
        return (await db.AclEntries.AsNoTracking().Where(e => e.ScopeId == node.AclScopeId).ToListAsync()).GroupBy(e => e.PrincipalId.ToString())
            .ToDictionary(g => g.Key, g => (g.First().PermissionLevelId, node.HasUniqueAcl));
    }

    [Theory, InlineData("google"), InlineData("dropbox"), InlineData("box")]
    public async Task People_keep_the_access_they_had_and_files_their_older_versions(string provider)
    {
        var admin = await factory.AdminClientAsync();
        var (lan, _, lanUpn) = await factory.CreateUserClientAsync("bien_tap");
        var (minh, minhId, minhUpn) = await factory.CreateUserClientAsync("bien_tap");
        var (_, hoaId, hoaUpn) = await factory.CreateUserClientAsync("bien_tap");
        var n = Guid.NewGuid().ToString("N");
        var (oldLan, oldMinh, gone) = ($"lan-{n}@old.test", $"minh-{n}@old.test", $"gone-{n}@old.test");
        var (edit, view) = provider switch { "google" => ("writer", "reader"), _ => ("editor", "viewer") };
        var plan = new Node { Id = $"a{n}", Name = "Kế hoạch", Folder = true, SharedId = $"1{n}", Shares = [$"{view}:{oldMinh}"] };
        var text = new Node { Id = $"b{n}", Parent = plan.Id, Name = "a.txt", Content = "ba"u8.ToArray(), Older = ["một"u8.ToArray(), "hai"u8.ToArray()], Shares = [$"{edit}:{hoaUpn}", $"{view}:{gone}"] };
        var plain = new Node { Id = $"c{n}", Parent = plan.Id, Name = "b.txt", Content = "b"u8.ToArray() };
        // In Box access always goes on to what is below.
        var closed = new Node { Id = $"d{n}", Parent = plan.Id, Name = "Lương", Folder = true, SharedId = $"2{n}", Limited = provider != "box", Shares = [$"{view}:{hoaUpn}"] };
        var link = new Node { Id = $"e{n}", Name = "c.txt", Content = "c"u8.ToArray(), Link = true };
        Clouds.Trees[$"{provider}:{oldLan}"] = [plan, text, plain, closed, link];
        Clouds.Trees[$"{provider}:{oldMinh}"] = [];
        var connection = await ConnectAsync(admin, provider);
        var body = new
        {
            connectionId = connection, name = "Có chia sẻ", options = new { sharing = true, versions = 1 },
            mappings = new[] { new { source = oldLan, targetEmail = lanUpn }, new { source = oldMinh, targetEmail = minhUpn } },
        };
        (await admin.PostAsJsonAsync(Base, body with { options = new { sharing = true, versions = 99 } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var id = (await Ok(await admin.PostAsJsonAsync(Base, body))).GetProperty("id").GetGuid();
        int Count(JsonElement run, string what) => run.GetProperty("totals").GetProperty(what).GetInt32();
        string[] Problems(JsonElement run) => [.. run.GetProperty("sources").EnumerateArray().SelectMany(s => s.GetProperty("problems").EnumerateArray()).Select(p => p.GetString()!)];

        Count(await RunAsync(admin, id, dry: true), "shared").Should().Be(3);
        var run = await RunAsync(admin, id);
        (Count(run, "shared"), Count(run, "versions"), Count(run, "failed")).Should().Be((3, 1, 0), run.ToString());
        Problems(run).Should().Contain($"Không có {gone} trong BlueDrive: 1 mục chưa chia sẻ được với họ.");
        // Dropbox does not say in its listing that there is a link.
        Problems(run).Any(p => p.Contains("liên kết chia sẻ")).Should().Be(provider != "dropbox");

        var ws = await StorageTests.PersonalWorkspaceAsync(lan);
        var top = await ItemsAsync(lan, ws);
        var planId = top["Kế hoạch"].GetProperty("id").GetGuid();
        var inside = await ItemsAsync(lan, ws, planId);
        Guid Id(string name) => inside[name].GetProperty("id").GetGuid();
        var (viewer, editor) = (BlueDrive.Domain.Permissions.SystemLevels.Viewer, BlueDrive.Domain.Permissions.SystemLevels.Editor);
        (await AccessAsync(planId))[minhId.ToString()].Level.Should().Be(viewer);
        var onText = await AccessAsync(Id("a.txt"));
        onText[minhId.ToString()].Level.Should().Be(viewer);
        onText[hoaId.ToString()].Level.Should().Be(editor);
        (await AccessAsync(Id("b.txt"))).Should().NotContainKey(hoaId.ToString());
        var onClosed = await AccessAsync(Id("Lương"));
        onClosed[hoaId.ToString()].Level.Should().Be(viewer);
        onClosed.ContainsKey(minhId.ToString()).Should().Be(provider == "box", "a folder closed to those of the folder above stays closed");
        (await minh.GetAsync($"/api/v1/files/{Id("b.txt")}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AccessAsync(top["c.txt"].GetProperty("id").GetGuid())).Should().NotContainKey(minhId.ToString(), "a link shares with nobody by name");

        var versions = (await Ok(await lan.GetAsync($"/api/v1/files/{Id("a.txt")}/versions"))).EnumerateArray().ToList();
        versions.Select(v => v.GetProperty("versionNo").GetInt32()).Should().Equal(2, 1);
        versions[1].GetProperty("sizeBytes").GetInt64().Should().Be("hai"u8.Length);
        versions[1].GetProperty("createdAt").GetDateTime().ToUniversalTime().Should().Be(text.Modified.AddDays(-1));

        // What is taken away in BlueDrive stays away; who was missing gets access once they are here.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var acl = scope.ServiceProvider.GetRequiredService<BlueDrive.Application.Features.Access.AclEditor>();
            var closedId = Id("Lương");
            foreach (var item in new[] { Id("a.txt"), closedId })
                await acl.RevokeAsync(await db.AclEntries.Where(e => e.ScopeId == item && e.PrincipalId == hoaId).Select(e => e.Id).SingleAsync(), CancellationToken.None);
            await db.CloudMigrationItems.Where(i => i.MigrationId == id && i.TargetId == closedId).ExecuteUpdateAsync(u => u.SetProperty(i => i.Unshared, hoaUpn));
        }
        await RunAsync(admin, id);
        (await AccessAsync(Id("a.txt"))).Should().NotContainKey(hoaId.ToString());
        (await AccessAsync(Id("Lương")))[hoaId.ToString()].Level.Should().Be(viewer);
    }

    [Theory, InlineData("google"), InlineData("dropbox"), InlineData("box")]
    public async Task Files_move_when_sharing_cannot_be_read(string provider)
    {
        var admin = await factory.AdminClientAsync();
        var (lan, _, lanUpn) = await factory.CreateUserClientAsync("bien_tap");
        var n = Guid.NewGuid().ToString("N");
        var old = $"lan-{n}@old.test";
        // Google lists the sharing of a person's own files with them; only a shared drive has to be asked.
        var google = provider == "google";
        var space = (await Ok(await admin.PostAsJsonAsync("/api/v1/workspaces", new { name = $"S {n}", type = "group" }))).GetProperty("id").GetGuid();
        if (google) Clouds.Shared[$"google:D{n}"] = "Ổ chung";
        Clouds.Trees[google ? $"google:D{n}" : $"{provider}:{old}"] =
        [
            new Node { Id = $"a{n}", Name = "Mở", Folder = true, SharedId = $"1{n}", Shares = ["viewer:x@old.test"] },
            new Node { Id = $"b{n}", Name = "Kín", Folder = true, Limited = true },
        ];
        var id = (await Ok(await admin.PostAsJsonAsync(Base, new
        {
            connectionId = await ConnectAsync(admin, provider), name = "x",
            mappings = new object[] { google ? new { source = $"D{n}", shared = true, targetWorkspaceId = space } : new { source = old, targetEmail = lanUpn } },
        }))).GetProperty("id").GetGuid();
        Clouds.SharingRefused = true;
        try
        {
            var run = await RunAsync(admin, id);
            Totals(run).Should().Be((0, 2, 0, 0, 0, 0), run.ToString());
            run.GetProperty("sources")[0].GetProperty("problems").EnumerateArray().Select(p => p.GetString()).Should().ContainSingle(p => p!.StartsWith("Không đọc được quyền chia sẻ:"));
            if (google) (await AccessAsync((await ItemsAsync(admin, space))["Kín"].GetProperty("id").GetGuid())).Values.Should().OnlyContain(v => v.Direct, "it does not open up to the Space");
        }
        finally { Clouds.SharingRefused = false; }
    }

    [Fact]
    public async Task Only_administrators_and_only_a_working_credential()
    {
        var (member, _, _) = await factory.CreateUserClientAsync("bien_tap");
        (await member.GetAsync($"{Base}/connections")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await member.PostAsJsonAsync($"{Base}/connections", new { name = "x", provider = "box", credential = Clouds.Credential("box") })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var admin = await factory.AdminClientAsync();
        (await admin.PostAsJsonAsync($"{Base}/connections", new { name = "x", provider = "google", credential = new { serviceAccountJson = "{\"client_email\":\"a@b\"}", adminEmail = FakeClouds.Admin } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var wrong = await Ok(await admin.PostAsJsonAsync($"{Base}/connections", new { name = "x", provider = "box", credential = Clouds.Credential("box") with { ClientSecret = "wrong" } }));
        var check = await Ok(await admin.PostAsync($"{Base}/connections/{wrong.GetProperty("id").GetGuid()}/check", null));
        check.GetProperty("checkError").GetString().Should().Be("Không đăng nhập được: Wrong credential");
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<AppDbContext>().CloudConnections.AsNoTracking().SingleAsync(c => c.Id == wrong.GetProperty("id").GetGuid())).ProtectedCredential
                .Should().NotContain("wrong").And.NotContain(FakeClouds.App);
        (await admin.DeleteAsync($"{Base}/connections/{wrong.GetProperty("id").GetGuid()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
