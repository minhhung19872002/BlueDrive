using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BlueDrive.Infrastructure.Media;
using BlueDrive.IntegrationTests.Infrastructure;
using BlueDrive.Sync.Agent;
using BlueDrive.Sync.Client;
using BlueDrive.Sync.Core;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>SP-307: a folder of a file server copied into BlueDrive (<c>bluedrive-sync import</c>), from a real disk through the real API.</summary>
[Collection(ApiCollection.Name)]
public class FolderImportTests(ApiFactory factory) : IDisposable
{
    private readonly DirectoryInfo _source = Directory.CreateTempSubdirectory("bd-import-");
    private static readonly DateTime Old = new(2019, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    public void Dispose() => _source.Delete(true);

    private void Write(string path, byte[] data, DateTime modified)
    {
        var full = Path.Combine(_source.FullName, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, data);
        File.SetLastWriteTimeUtc(full, modified);
    }

    private async Task<(HttpClient User, HttpClient Device, string Root)> SignInAsync()
    {
        var (user, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var store = new MemoryTokenStore();
        store.Save(await DesktopSessions.EnrollAsync(factory, user, "PC-CHUYEN"));
        var device = BlueDriveHttp.Create(factory.Server.BaseAddress, store, new DesktopAuthenticator(factory.Server.BaseAddress, factory.Server.CreateHandler()), factory.Server.CreateHandler());
        return (user, device, (await new HttpRemoteStore(device).RootsAsync(CancellationToken.None)).First(r => r.Kind == "personal").Name);
    }

    private Task<ImportSummary> RunAsync(HttpClient device, string to, bool scan = false) =>
        new FolderImport(new HttpRemoteStore(device, new RemoteStoreOptions { SmallUploadBytes = 64 * 1024, ChunkBytes = 100 * 1024 }), new BlueDriveApi(device),
            new ImportOptions { ScanOnly = scan }).RunAsync(_source.FullName, to, CancellationToken.None);

    private static async Task<List<JsonElement>> ItemsAsync(HttpClient user, Guid ws, string? folder) =>
        [.. (await (await user.GetAsync($"/api/v1/workspaces/{ws}/items?pageSize=100{(folder is null ? "" : $"&folderId={folder}")}")).ReadJsonAsync()).GetProperty("items").EnumerateArray()];

    private static string Id(List<JsonElement> items, string name) => items.Single(i => i.GetProperty("name").GetString() == name).GetProperty("id").GetString()!;

    [Fact]
    public async Task A_folder_is_checked_copied_with_its_dates_and_continued_later()
    {
        var (user, device, root) = await SignInAsync();
        using var _ = device;
        var big = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 30_000).Select(i => $"{i};{i * 7}\n")));
        Write("Kế toán/2019/công nợ.csv", big, Old); // sent in pieces
        Write("Kế toán/ghi chú.txt", Encoding.UTF8.GetBytes("bản 1"), Old.AddDays(1));
        Write("ảnh.png", StorageTests.Png, Old.AddDays(2));
        Write("cai-dat.exe", [1, 2, 3], Old);
        Write("~$ghi chú.txt", [1], Old);
        Directory.CreateDirectory(Path.Combine(_source.FullName, "Trống"));

        // The scan says what will happen and writes nothing.
        var ws = await StorageTests.PersonalWorkspaceAsync(user);
        var scan = await RunAsync(device, $"{root}/Từ máy chủ cũ", scan: true);
        scan.Count(ImportResult.Added).Should().Be(3);
        scan.Lines.Single(l => l.Result == ImportResult.Failed).Path.Should().Be("cai-dat.exe");
        (await ItemsAsync(user, ws, null)).Should().BeEmpty();

        var first = await RunAsync(device, $"{root}/Từ máy chủ cũ");
        first.Lines.Where(l => l.Result == ImportResult.Added).Select(l => l.Path).Should().BeEquivalentTo("Kế toán/2019/công nợ.csv", "Kế toán/ghi chú.txt", "ảnh.png");
        first.Lines.Single(l => l.Result == ImportResult.Skipped).Path.Should().Be("~$ghi chú.txt");
        var top = await ItemsAsync(user, ws, Id(await ItemsAsync(user, ws, null), "Từ máy chủ cũ"));
        top.Select(i => i.GetProperty("name").GetString()).Should().BeEquivalentTo("Kế toán", "Trống", "ảnh.png");

        // The dates are the source's, also after the Worker has scanned the file and made its thumbnail.
        var photo = Id(top, "ảnh.png");
        var detail = await (await user.GetAsync($"/api/v1/files/{photo}")).ReadJsonAsync();
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IFileProcessor>().ProcessAsync(Guid.Parse(photo),
                detail.GetProperty("versions").EnumerateArray().Single().GetProperty("id").GetGuid(), CancellationToken.None);
        var accounting = await ItemsAsync(user, ws, Id(top, "Kế toán"));
        var shown = (await ItemsAsync(user, ws, Id(await ItemsAsync(user, ws, null), "Từ máy chủ cũ"))).Single(i => i.GetProperty("name").GetString() == "ảnh.png");
        shown.GetProperty("updatedAt").GetDateTime().Should().Be(Old.AddDays(2));
        (await ItemsAsync(user, ws, Id(accounting, "2019"))).Single().GetProperty("updatedAt").GetDateTime().Should().Be(Old);

        // Again: nothing is sent twice; changed at the source since → a new version; changed on BlueDrive since → left alone.
        (await RunAsync(device, $"{root}/Từ máy chủ cũ")).Count(ImportResult.Unchanged).Should().Be(3);
        Write("Kế toán/ghi chú.txt", Encoding.UTF8.GetBytes("bản 2, dài hơn"), Old.AddDays(9));
        await StorageTests.UploadAsync(user, ws, null, "ảnh.png", [.. StorageTests.Png, 0], target: Guid.Parse(photo));
        Write("mới.txt", Encoding.UTF8.GetBytes("mới"), Old);
        var again = await RunAsync(device, $"{root}/Từ máy chủ cũ");
        again.Lines.Single(l => l.Result == ImportResult.Updated).Path.Should().Be("Kế toán/ghi chú.txt");
        again.Lines.Single(l => l.Result == ImportResult.Added).Path.Should().Be("mới.txt");
        again.Lines.Where(l => l.Result == ImportResult.Skipped).Select(l => l.Path).Should().BeEquivalentTo("~$ghi chú.txt", "ảnh.png");
        var note = await (await user.GetAsync($"/api/v1/files/{Id(accounting, "ghi chú.txt")}")).ReadJsonAsync();
        note.GetProperty("versions").GetArrayLength().Should().Be(2);
        note.GetProperty("updatedAt").GetDateTime().Should().Be(Old.AddDays(9));
    }

    [Fact]
    public async Task A_wrong_place_is_named_and_the_report_opens_safely_in_excel()
    {
        var (_, device, root) = await SignInAsync();
        using var _ = device;
        Write("=1+1.txt", Encoding.UTF8.GetBytes("x"), Old);
        (await FluentActions.Awaiting(() => RunAsync(device, "Không có/abc")).Should().ThrowAsync<ArgumentException>()).Which.Message.Should().Contain(root);

        var report = Path.Combine(_source.FullName, "..", $"{_source.Name}.csv");
        try
        {
            ImportReport.Save(report, await RunAsync(device, root, scan: true), scan: true);
            File.ReadAllBytes(report)[..3].Should().Equal(0xEF, 0xBB, 0xBF);
            File.ReadAllText(report).Should().Contain("\"'=1+1.txt\",1,\"Sẽ thêm\"");
        }
        finally { File.Delete(report); }
    }
}
