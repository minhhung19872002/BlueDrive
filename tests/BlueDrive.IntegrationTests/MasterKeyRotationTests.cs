using System.Security.Cryptography;
using System.Text;
using BlueDrive.Application.Abstractions;
using BlueDrive.Infrastructure.Media;
using BlueDrive.Infrastructure.Operations;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.Infrastructure.Storage;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BlueDrive.IntegrationTests;

/// <summary>Replacing STORAGE_MASTER_KEY: a server started with the new key reads everything, one with the old key nothing.</summary>
[Collection(ApiCollection.Name)]
public class MasterKeyRotationTests(ApiFactory factory)
{
    private static readonly string OldKey = Convert.ToBase64String(new byte[32]);

    private Task<MasterKeyRotationReport> RotateAsync(string from, string to) =>
        new MasterKeyRotation(factory.Services.GetRequiredService<NpgsqlDataSource>(), Options.Create(new StorageOptions { MasterKey = from }), NullLogger<MasterKeyRotation>.Instance)
            .RotateAsync(to, CancellationToken.None);

    private static async Task<StoredFileCheckReport> CheckAsync(IServiceProvider services, bool quick)
    {
        using var scope = services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<StoredFileCheck>().RunAsync(quick, CancellationToken.None);
    }

    [Fact]
    public async Task A_full_check_finds_a_damaged_file_and_one_with_missing_contents()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var ids = new List<Guid>();
        foreach (var name in new[] { "lanh.txt", "sai.txt", "mat.txt" })
            ids.Add((await StorageTests.UploadAsync(c, ws, null, name, Encoding.UTF8.GetBytes("noi dung " + name))).GetProperty("fileId").GetGuid());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var versions = await db.FileVersions.AsNoTracking().Where(v => ids.Contains(v.FileId)).ToDictionaryAsync(v => v.FileId);
        var lost = versions[ids[2]].StorageKey + "-lost";
        await db.FileVersions.Where(v => v.FileId == ids[1]).ExecuteUpdateAsync(s => s.SetProperty(v => v.Checksum, new string('0', 64)));
        await db.FileVersions.Where(v => v.FileId == ids[2]).ExecuteUpdateAsync(s => s.SetProperty(v => v.StorageKey, lost));
        try
        {
            var full = (await CheckAsync(factory.Services, quick: false)).Problems;
            full.Should().NotContain(p => p.Contains(versions[ids[0]].StorageKey));
            full.Should().Contain(p => p.Contains(versions[ids[1]].StorageKey) && p.Contains("SHA-256")).And.Contain(p => p.Contains(lost));
            var quick = (await CheckAsync(factory.Services, quick: true)).Problems;
            quick.Should().NotContain(p => p.Contains(versions[ids[1]].StorageKey), "its keys are right").And.Contain(p => p.Contains(lost));
        }
        finally
        {
            foreach (var id in ids.Skip(1))
                await db.FileVersions.Where(v => v.FileId == id).ExecuteUpdateAsync(s => s.SetProperty(v => v.Checksum, versions[id].Checksum).SetProperty(v => v.StorageKey, versions[id].StorageKey));
        }
    }

    private static async Task<string> TextAsync(IServiceProvider services, string composed)
    {
        using var scope = services.CreateScope();
        var (key, encrypted, wrapped) = DerivedKeys.Parse(composed);
        await using var s = await scope.ServiceProvider.GetRequiredService<IFileContentService>().OpenReadAsync(key, encrypted, wrapped);
        using var reader = new StreamReader(s);
        return await reader.ReadToEndAsync();
    }

    [Fact]
    public async Task A_new_master_key_opens_everything_and_the_old_one_nothing()
    {
        var newKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var file = (await StorageTests.UploadAsync(c, ws, null, "goc.txt", "noi dung goc"u8.ToArray())).GetProperty("fileId").GetGuid();
        var copy = (await StorageTests.UploadAsync(c, ws, null, "ban sao.txt", "noi dung khac"u8.ToArray())).GetProperty("fileId").GetGuid();

        // A picture from before tenant keys (its key under the master key itself), shared by a file and its copy.
        string old, secret;
        using (var scope = factory.Services.CreateScope())
        {
            var sp = scope.ServiceProvider;
            var plainStore = new FileContentService(sp.GetRequiredService<IFileStorage>(), sp.GetRequiredService<IOptions<StorageOptions>>());
            old = DerivedKeys.Compose(await plainStore.SaveAsync(new MemoryStream(Encoding.UTF8.GetBytes("anh thu nho")), "thumbs/x"));
            await sp.GetRequiredService<AppDbContext>().Files.Where(f => f.Id == file || f.Id == copy).ExecuteUpdateAsync(s => s.SetProperty(f => f.ThumbnailKey, old));
            secret = sp.GetRequiredService<ISensitiveDataProtector>().Protect("lan@acme.test")!;
        }

        var rotated = false;
        try
        {
            (await RotateAsync(OldKey, newKey)).Rewrapped.Should().BeGreaterThanOrEqualTo(4, "a tenant key, two rows of the picture, a Data Protection key");
            rotated = true;
            (await RotateAsync(OldKey, newKey)).Rewrapped.Should().Be(0, "a second run finds everything done");

            await using var restarted = factory.WithWebHostBuilder(b => b.UseSetting("Storage:MasterKey", newKey));
            using var again = restarted.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            again.DefaultRequestHeaders.Authorization = c.DefaultRequestHeaders.Authorization;
            var url = (await (await again.GetAsync($"/api/v1/files/{file}/download-url")).ReadJsonAsync()).GetProperty("url").GetString()!;
            (await again.GetStringAsync(url)).Should().Be("noi dung goc");
            using var scope = restarted.Services.CreateScope();
            // (Other tests of the collection leave rows without contents: only what this test stored is looked at.)
            var keys = await scope.ServiceProvider.GetRequiredService<AppDbContext>().FileVersions.Where(v => v.FileId == file || v.FileId == copy).Select(v => v.StorageKey).ToListAsync();
            foreach (var quick in new[] { true, false })
            {
                (await CheckAsync(restarted.Services, quick)).Problems.Should().NotContain(p => keys.Any(p.Contains) || p.Contains("thumbs/x") || p.Contains("data_protection_keys"));
                (await CheckAsync(factory.Services, quick)).Problems.Should().Contain(p => p.Contains("thumbs/x"), "the old key opens nothing any more")
                    .And.Contain(p => p.Contains("data_protection_keys"));
            }
            var thumbs = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Files.AsNoTracking().Where(f => f.Id == file || f.Id == copy).Select(f => f.ThumbnailKey!).ToListAsync();
            thumbs.Distinct().Should().ContainSingle("the copy is still recognised as using the same picture").Which.Should().NotBe(old);
            (await TextAsync(restarted.Services, thumbs[0])).Should().Be("anh thu nho");
            scope.ServiceProvider.GetRequiredService<ISensitiveDataProtector>().Unprotect(secret).Should().Be("lan@acme.test");

            var withOldKey = () => TextAsync(factory.Services, thumbs[0]);
            await withOldKey.Should().ThrowAsync<CryptographicException>();
        }
        finally
        {
            // The other tests of this collection go on with the first key.
            if (rotated) await RotateAsync(newKey, OldKey);
        }
        var url2 = (await (await c.GetAsync($"/api/v1/files/{copy}/download-url")).ReadJsonAsync()).GetProperty("url").GetString()!;
        (await c.GetStringAsync(url2)).Should().Be("noi dung khac");
    }

    [Fact]
    public async Task A_key_that_does_not_open_stops_the_run_and_nothing_changes()
    {
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var file = (await StorageTests.UploadAsync(c, await StorageTests.PersonalWorkspaceAsync(c), null, "hong.txt", "x"u8.ToArray())).GetProperty("fileId").GetGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        async Task<List<byte[]>> TenantKeysAsync() => await db.Database.SqlQuery<byte[]>($"SELECT wrapped_data_key AS \"Value\" FROM tenants WHERE wrapped_data_key IS NOT NULL ORDER BY id").ToListAsync();
        var before = await TenantKeysAsync();
        await db.Files.Where(f => f.Id == file).ExecuteUpdateAsync(s => s.SetProperty(f => f.ThumbnailKey, "thumbs/x/y#" + Convert.ToBase64String(new byte[60])));
        try
        {
            var run = () => RotateAsync(OldKey, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            (await run.Should().ThrowAsync<CryptographicException>()).WithMessage("*files.thumbnail_key*");
            (await TenantKeysAsync()).Should().BeEquivalentTo(before);
        }
        finally
        {
            await db.Files.Where(f => f.Id == file).ExecuteUpdateAsync(s => s.SetProperty(f => f.ThumbnailKey, (string?)null));
        }
    }

    [Fact]
    public async Task Every_column_of_wrapped_keys_is_known_to_the_rotation()
    {
        using var scope = factory.Services.CreateScope();
        var found = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.SqlQuery<string>(
            $"SELECT CASE WHEN table_schema = 'public' THEN '' ELSE table_schema || '.' END || table_name || '.' || column_name AS \"Value\" FROM information_schema.columns WHERE column_name LIKE '%wrapped%'").ToListAsync();
        found.Should().BeEquivalentTo(MasterKeyRotation.TextColumns.Where(t => !t.Composed).Select(t => $"{t.Table}.{t.Column}").Append("tenants.wrapped_data_key"));
    }
}
