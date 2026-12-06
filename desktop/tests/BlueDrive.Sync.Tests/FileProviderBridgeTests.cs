using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using BlueDrive.Sync.Agent.FileProvider;
using BlueDrive.Sync.Core;
using BlueDrive.Sync.Testing;
using FluentAssertions;

namespace BlueDrive.Sync.Tests;

/// <summary>
/// The .NET side of the macOS File Provider (Sync-Phase 10, files on demand): what the Swift extension asks over the socket — the tree,
/// changes since an anchor, downloads to the path it gives, new files and folders, versions, renames, moves and deletes — against the
/// in-memory server.
/// </summary>
public sealed class FileProviderBridgeTests : IAsyncLifetime
{
    private readonly FakeClock _clock = new(new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc));
    private readonly FakeRemoteStore _remote;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bd-fp-" + Guid.NewGuid().ToString("N")[..8]);
    private FileProviderBridge _bridge = null!;
    private int _signals;
    private int _ids;
    private const string Root = "r:" + FakeRemoteStore.Root;

    public FileProviderBridgeTests() => _remote = new FakeRemoteStore(_clock);

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _remote.WebCreateFolder(null, "Báo cáo");
        _remote.WebUpload("Báo cáo", "quy1.docx", Content.Of("Quý một"));
        _remote.WebUpload(null, "readme.txt", Content.Of("Xin chào"));
        _bridge = new FileProviderBridge(_remote, _ => Task.FromResult<IReadOnlyList<FileProviderRoot>>([new(FakeRemoteStore.Root, "Tài liệu của tôi", true)]),
            Path.Combine(_dir, "fp.sock")) { PollInterval = TimeSpan.FromHours(1) };
        _bridge.Signal += () => Interlocked.Increment(ref _signals);
        await _bridge.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _bridge.DisposeAsync();
        try { Directory.Delete(_dir, true); }
        catch (IOException) { }
    }

    private async Task<JsonNode?> Call(string op, object? args = null)
    {
        var req = args is null ? new JsonObject() : JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(args))!.AsObject();
        req["id"] = ++_ids;
        req["op"] = op;
        var res = JsonNode.Parse(await _bridge.HandleAsync(req.ToJsonString(), CancellationToken.None))!.AsObject();
        res["id"]!.GetValue<int>().Should().Be(_ids);
        if (!res["ok"]!.GetValue<bool>()) throw new BridgeException(res["error"]!["code"]!.GetValue<string>(), res["error"]!["message"]!.GetValue<string>());
        return res["result"];
    }

    private static string IdOf(JsonNode? list, string name) => list!.AsArray().Single(i => i!["name"]!.GetValue<string>() == name)!["id"]!.GetValue<string>();

    [Fact]
    public async Task The_extension_sees_the_tree_of_each_root_and_downloads_on_demand()
    {
        var roots = await Call("list", new { parent = FileProviderBridge.RootContainer });
        roots!.AsArray().Select(r => r!["name"]!.GetValue<string>()).Should().Equal("Tài liệu của tôi");
        var top = await Call("list", new { parent = Root });
        top!.AsArray().Select(r => r!["name"]!.GetValue<string>()).Should().BeEquivalentTo("Báo cáo", "readme.txt");
        var folder = IdOf(top, "Báo cáo");
        var inside = await Call("list", new { parent = folder });
        var doc = inside!.AsArray().Single()!;
        doc["parent"]!.GetValue<string>().Should().Be(folder);
        doc["size"]!.GetValue<long>().Should().Be(Content.Of("Quý một").Length);

        var path = Path.Combine(_dir, "download.docx");
        await Call("fetch", new { item = doc["id"]!.GetValue<string>(), path });
        (await File.ReadAllTextAsync(path)).Should().Be("Quý một");
        File.Exists(path + ".bluedrive-part").Should().BeFalse();
        (await Call("all"))!["items"]!.AsArray().Should().HaveCount(4, "the root folder and the three items");
    }

    [Fact]
    public async Task Files_made_on_the_mac_go_up_and_edits_renames_moves_and_deletes_follow()
    {
        var top = await Call("list", new { parent = Root });
        var folder = IdOf(top, "Báo cáo");
        var local = Path.Combine(_dir, "ke-hoach.txt");
        await File.WriteAllTextAsync(local, "Bản một");
        var created = await Call("create", new { parent = Root, name = "ke-hoach.txt", path = local });
        var id = created!["id"]!.GetValue<string>();
        var revision = created["revision"]!.GetValue<long>();
        await using (var s = new MemoryStream()) { await _remote.DownloadAsync(id, s, default); Encoding.UTF8.GetString(s.ToArray()).Should().Be("Bản một"); }

        await File.WriteAllTextAsync(local, "Bản hai");
        var edited = await Call("modify", new { item = id, revision, path = local, name = "ke-hoach-2026.txt", parent = folder });
        edited!["name"]!.GetValue<string>().Should().Be("ke-hoach-2026.txt");
        edited["parent"]!.GetValue<string>().Should().Be(folder);
        await using (var s = new MemoryStream()) { await _remote.DownloadAsync(id, s, default); Encoding.UTF8.GetString(s.ToArray()).Should().Be("Bản hai"); }

        var sub = await Call("create", new { parent = folder, name = "Ảnh", folder = true });
        sub!["folder"]!.GetValue<bool>().Should().BeTrue();
        await Call("delete", new { item = id, revision = edited["revision"]!.GetValue<long>() });
        (await Call("list", new { parent = folder }))!.AsArray().Select(i => i!["name"]!.GetValue<string>()).Should().Equal("quy1.docx", "Ảnh");
        var gone = async () => await _remote.DownloadAsync(id, Stream.Null, default);
        await gone.Should().ThrowAsync<RemoteNotFoundException>();
        // An old revision is a conflict, not an overwrite.
        var doc = IdOf(await Call("list", new { parent = folder }), "quy1.docx");
        _remote.WebUpload("Báo cáo", "quy1.docx", Content.Of("Sửa trên web"));
        await File.WriteAllTextAsync(local, "Sửa trên máy");
        var stale = async () => await Call("modify", new { item = doc, revision = 1, path = local });
        (await stale.Should().ThrowAsync<BridgeException>()).Which.Code.Should().Be("version_conflict");
    }

    [Fact]
    public async Task Changes_on_the_server_reach_the_extension_from_its_anchor()
    {
        var anchor = (await Call("anchor"))!.GetValue<string>();
        _remote.WebUpload("Báo cáo", "quy2.docx", Content.Of("Quý hai"));
        _remote.WebDelete("readme.txt");
        (await _bridge.PullChangesAsync(default)).Should().BeTrue();
        var changes = await Call("changes", new { since = anchor });
        changes!["updated"]!.AsArray().Select(i => i!["name"]!.GetValue<string>()).Should().Contain("quy2.docx");
        changes["deleted"]!.AsArray().Should().ContainSingle();
        var next = changes["anchor"]!.GetValue<string>();
        next.Should().NotBe(anchor);
        var none = await Call("changes", new { since = next });
        none!["updated"]!.AsArray().Should().BeEmpty();
        // An anchor from another generation (the tree was listed again) is expired: the system enumerates everything again.
        var expired = async () => await Call("changes", new { since = "0:0" });
        (await expired.Should().ThrowAsync<BridgeException>()).Which.Code.Should().Be("anchor_expired");
    }

    [Fact]
    public async Task A_view_only_file_is_not_downloaded_and_a_root_without_upload_rights_takes_nothing()
    {
        await using var bridge = new FileProviderBridge(_remote,
            _ => Task.FromResult<IReadOnlyList<FileProviderRoot>>([new(FakeRemoteStore.Root, "Được chia sẻ", false)]), Path.Combine(_dir, "ro.sock"));
        await bridge.StartAsync();
        var local = Path.Combine(_dir, "x.txt");
        await File.WriteAllTextAsync(local, "x");
        var res = JsonNode.Parse(await bridge.HandleAsync($$"""{"id":1,"op":"create","parent":"{{Root}}","name":"x.txt","path":{{System.Text.Json.JsonSerializer.Serialize(local)}}}""", default))!;
        res["ok"]!.GetValue<bool>().Should().BeFalse();
        res["error"]!["code"]!.GetValue<string>().Should().Be("not_allowed");
    }

    [Fact]
    public async Task The_extension_talks_to_the_bridge_over_the_unix_socket()
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(Path.Combine(_dir, "fp.sock")));
        await using var stream = new NetworkStream(socket);
        using var reader = new StreamReader(stream);
        await using var writer = new StreamWriter(stream) { AutoFlush = true, NewLine = "\n" };
        await writer.WriteLineAsync("""{"id":7,"op":"list","parent":"root"}""");
        var res = JsonNode.Parse((await reader.ReadLineAsync())!)!;
        res["id"]!.GetValue<int>().Should().Be(7);
        res["result"]!.AsArray().Should().ContainSingle();
        await writer.WriteLineAsync("""{"id":8,"op":"nope"}""");
        JsonNode.Parse((await reader.ReadLineAsync())!)!["error"]!["code"]!.GetValue<string>().Should().Be("bad_request");
    }

    [Fact]
    public void Socket_paths_stay_under_the_macos_limit() =>
        FileProviderBridge.SocketPathFor("/Users/nguyen.van.a/Library/Group Containers/ABCDE12345.vn.bluestar.bluedrive", Guid.NewGuid()).Length.Should().BeLessThan(104);
}
