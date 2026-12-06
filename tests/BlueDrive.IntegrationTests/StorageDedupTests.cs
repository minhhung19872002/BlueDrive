using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using BlueDrive.Application.Abstractions;
using BlueDrive.Infrastructure.Jobs;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.Infrastructure.Storage;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// Server-side deduplication (Sync-Phase 12, Infrastructure/Storage/DedupStore.cs): file versions are stored as content-defined chunks shared
/// within a tenant; every reader still gets the plain file (downloads with ranges included); deleting releases chunks, the collector removes
/// the unused ones; two tenants never share a chunk; older whole blobs are moved to chunks by a job.
/// </summary>
[Collection(ApiCollection.Name)]
public class StorageDedupTests(ApiFactory factory)
{
    // Random text (binary files with a made-up extension are refused at upload): FastCDC cuts it like any content.
    private static byte[] Random(int size, int seed)
    {
        var r = new System.Random(seed);
        var data = new byte[size];
        for (var i = 0; i < size; i++) data[i] = (byte)(r.Next(0, 10) == 0 ? ' ' : 'a' + r.Next(26));
        return data;
    }

    private async Task<(Guid FileId, string Key, string Wrapped)> UploadAsync(HttpClient c, Guid ws, string name, byte[] data, Guid? target = null)
    {
        var file = await StorageTests.UploadAsync(c, ws, null, name, data, target: target);
        var id = file.GetProperty("fileId").GetGuid();
        using var scope = factory.Services.CreateScope();
        var v = await scope.ServiceProvider.GetRequiredService<AppDbContext>().FileVersions.IgnoreQueryFilters().Where(x => x.FileId == id)
            .OrderByDescending(x => x.VersionNo).FirstAsync();
        return (id, v.StorageKey, v.WrappedKey!);
    }

    private async Task<byte[]> DownloadAsync(HttpClient c, Guid fileId, RangeHeaderValue? range = null)
    {
        var url = (await (await c.GetAsync($"/api/v1/files/{fileId}/download-url")).ReadJsonAsync()).GetProperty("url").GetString()!;
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = range;
        var res = await factory.CreateClient().SendAsync(req);
        res.StatusCode.Should().Be(range is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent);
        return await res.Content.ReadAsByteArrayAsync();
    }

    private async Task<List<(string Id, int Refs, string ObjectKey)>> ChunksOfAsync(string blobKey)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = (await db.StorageBlobs.IgnoreQueryFilters().SingleAsync(b => b.Key == blobKey)).ChunkIds.Split(',');
        var rows = await db.StorageChunks.IgnoreQueryFilters().Where(c => ids.Contains(c.Id)).ToListAsync();
        return ids.Select(i => rows.Single(r => r.Id == i)).Select(r => (r.Id, r.Refs, r.ObjectKey)).ToList();
    }

    private string PathOf(string key) => Path.Combine(factory.StorageRoot, "storage", key.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public async Task The_same_content_is_stored_once_and_an_edit_adds_only_the_changed_chunks()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var data = Random(3 * 1024 * 1024 + 123, 1);
        var a = await UploadAsync(c, ws, "bao-cao.txt", data);
        DedupStore.IsDeduplicated(a.Wrapped).Should().BeTrue();
        var b = await UploadAsync(c, ws, "bao-cao-ban-sao.txt", data);
        b.Key.Should().NotBe(a.Key, "two files, two manifests");
        var chunksA = await ChunksOfAsync(a.Key);
        var chunksB = await ChunksOfAsync(b.Key);
        chunksB.Select(x => x.Id).Should().Equal(chunksA.Select(x => x.Id), "the same bytes are the same chunks");
        chunksA.Should().OnlyContain(x => x.Refs == 2);
        chunksA.Count.Should().BeGreaterThan(5);
        // Stored once, encrypted: no chunk object holds the plaintext.
        foreach (var (_, _, objectKey) in chunksA.Take(3))
        {
            var raw = await File.ReadAllBytesAsync(PathOf(objectKey));
            raw.AsSpan().IndexOf(data.AsSpan(200_000, 64)).Should().Be(-1);
        }

        // Readers get the file, and any range of it (a range across two chunks too).
        (await DownloadAsync(c, b.FileId)).Should().Equal(data);
        var cross = await ChunksOfAsync(a.Key);
        (await DownloadAsync(c, a.FileId, new RangeHeaderValue(1_000_000, 1_400_000))).Should().Equal(data[1_000_000..1_400_001]);

        // An edit in the middle of the file: the new version shares every chunk but the ones around the edit.
        var edited = (byte[])data.Clone();
        Random(4096, 2).CopyTo(edited, 1_500_000);
        var v2 = await UploadAsync(c, ws, "bao-cao.txt", edited, a.FileId); // a new version of the same file
        v2.FileId.Should().Be(a.FileId);
        var chunks2 = await ChunksOfAsync(v2.Key);
        var fresh = chunks2.Select(x => x.Id).Except(chunksA.Select(x => x.Id)).ToList();
        fresh.Count.Should().BeInRange(1, 3);
        (await DownloadAsync(c, a.FileId)).Should().Equal(edited);
        cross.Should().NotBeEmpty();
    }

    // Blobs of a tenant of its own, saved directly: no file version is left pointing at a deleted blob (the data export reads every file).
    [Fact]
    public async Task Deleting_releases_chunks_and_the_collector_removes_only_unused_ones()
    {
        var data = Random(900_000, 3);
        var tenant = Guid.CreateVersion7();
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ITenantStore>().EnsureAsync(tenant, null, default);
        var dedup = scope.ServiceProvider.GetRequiredService<DedupStore>();
        var prefix = $"t/{tenant:N}/";
        var a = await dedup.SaveAsync(new MemoryStream(data), tenant, prefix, "files", default);
        var b = await dedup.SaveAsync(new MemoryStream(data), tenant, prefix, "files", default);
        var chunks = await ChunksOfAsync(a.StorageKey);

        (await dedup.DeleteAsync(a.StorageKey, default)).Should().BeTrue();
        (await dedup.DeleteAsync(a.StorageKey, default)).Should().BeFalse("a blob releases its chunks once");
        File.Exists(PathOf(a.StorageKey)).Should().BeFalse();
        (await ChunksOfAsync(b.StorageKey)).Should().OnlyContain(x => x.Refs == 1);
        await dedup.CollectAsync(tenant, default, TimeSpan.Zero);
        chunks.Should().OnlyContain(x => File.Exists(PathOf(x.ObjectKey)), "the other blob still uses them");
        await using (var read = await dedup.OpenReadAsync(b.StorageKey, b.WrappedKey!, default))
        using (var ms = new MemoryStream())
        {
            await read.CopyToAsync(ms);
            ms.ToArray().Should().Equal(data);
        }

        (await dedup.DeleteAsync(b.StorageKey, default)).Should().BeTrue();
        (await dedup.CollectAsync(tenant, default, TimeSpan.FromHours(1))).Should().Be(0, "unused chunks stay for the grace period");
        (await dedup.CollectAsync(tenant, default, TimeSpan.Zero)).Should().Be(chunks.Select(x => x.Id).Distinct().Count());
        chunks.Should().OnlyContain(x => !File.Exists(PathOf(x.ObjectKey)));
    }

    [Fact]
    public async Task Writers_of_the_same_content_at_once_all_count_and_two_tenants_never_share()
    {
        var data = Random(700_000, 4);
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        using var scope = factory.Services.CreateScope();
        var dedup = scope.ServiceProvider.GetRequiredService<DedupStore>();
        var tenants = scope.ServiceProvider.GetRequiredService<ITenantStore>();
        await tenants.EnsureAsync(tenantA, null, default);
        await tenants.EnsureAsync(tenantB, null, default);

        var saved = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => dedup.SaveAsync(new MemoryStream(data), tenantA, $"t/{tenantA:N}/", "files", default)));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = (await db.StorageBlobs.IgnoreQueryFilters().SingleAsync(x => x.Key == saved[0].StorageKey)).ChunkIds.Split(',');
        (await db.StorageChunks.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync()).Should().OnlyContain(x => x.Refs == 6);
        foreach (var s in saved)
        {
            s.Sha256.Should().Be(Convert.ToHexStringLower(SHA256.HashData(data)));
            await using var read = await dedup.OpenReadAsync(s.StorageKey, s.WrappedKey!, default);
            using var ms = new MemoryStream();
            await read.CopyToAsync(ms);
            ms.ToArray().Should().Equal(data);
        }

        var other = await dedup.SaveAsync(new MemoryStream(data), tenantB, $"t/{tenantB:N}/", "files", default);
        var otherIds = (await db.StorageBlobs.IgnoreQueryFilters().SingleAsync(x => x.Key == other.StorageKey)).ChunkIds.Split(',');
        otherIds.Should().NotIntersectWith(ids, "chunk names are keyed by the tenant: no sharing, nothing learnt across tenants");
        // A tenant's manifest does not open with another tenant's key.
        var foreign = async () => await (await dedup.OpenReadAsync(saved[0].StorageKey, $"{DedupStore.Marker}{tenantB:N}", default)).ReadAsync(new byte[16]);
        await foreign.Should().ThrowAsync<CryptographicException>();
    }

    [Fact]
    public async Task Versions_stored_whole_before_are_moved_to_chunks_by_the_job()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var data = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Kế hoạch truyền thông dân số năm 2027. ", 20_000)));
        var up = await UploadAsync(c, ws, "ke-hoach.txt", data);
        var tenant = await TenantOfAsync(up.Key);
        // Make it an old-style version: stored whole (blob key wrapped by the master key), as before deduplication.
        string legacyKey;
        using (var scope = factory.Services.CreateScope())
        {
            var sp = scope.ServiceProvider;
            var whole = new FileContentService(sp.GetRequiredService<IFileStorage>(), sp.GetRequiredService<IOptions<StorageOptions>>());
            var stored = await whole.SaveAsync(new MemoryStream(data), $"t/{tenant:N}/legacy");
            legacyKey = stored.StorageKey;
            var db = sp.GetRequiredService<AppDbContext>();
            await db.FileVersions.IgnoreQueryFilters().Where(v => v.FileId == up.FileId)
                .ExecuteUpdateAsync(u => u.SetProperty(v => v.StorageKey, stored.StorageKey).SetProperty(v => v.WrappedKey, stored.WrappedKey));
            await sp.GetRequiredService<DedupStore>().DeleteAsync(up.Key, default);
        }
        (await DownloadAsync(c, up.FileId)).Should().Equal(data, "the whole blob still reads");

        using (var scope = factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(tenant);
            (await scope.ServiceProvider.GetRequiredService<DedupConvertJob>().RunAsync(default)).Should().BeGreaterThan(0);
            var v = await scope.ServiceProvider.GetRequiredService<AppDbContext>().FileVersions.FirstAsync(x => x.FileId == up.FileId);
            DedupStore.IsDeduplicated(v.WrappedKey).Should().BeTrue();
        }
        File.Exists(PathOf(legacyKey)).Should().BeFalse("the whole blob goes once the version moved");
        (await DownloadAsync(c, up.FileId)).Should().Equal(data);
        (await DownloadAsync(c, up.FileId, new RangeHeaderValue(500_000, 500_999))).Should().Equal(data[500_000..501_000]);
    }

    private async Task<Guid> TenantOfAsync(string blobKey)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.StorageBlobs.IgnoreQueryFilters().Where(b => b.Key == blobKey).Select(b => EF.Property<Guid>(b, "TenantId")).SingleAsync();
    }
}
