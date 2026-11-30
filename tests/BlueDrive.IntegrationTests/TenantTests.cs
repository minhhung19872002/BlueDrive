using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>Step B7a (docs/chuyen-sang-blueid.md 3.7–3.8): tenants and the one place that knows where a tenant is kept.</summary>
[Collection(ApiCollection.Name)]
public class TenantTests(ApiFactory factory)
{
    [Fact]
    public async Task The_built_in_sign_in_has_one_tenant_that_owns_the_existing_data_and_keeps_its_files_where_they_are()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ITenantStore>();
        var tenant = await store.FindAsync(Tenancy.DefaultTenantId, default);
        tenant.Should().NotBeNull("seeded at start");
        tenant!.Status.Should().Be(TenantStatus.Active);
        (await store.PlacementAsync(Tenancy.DefaultTenantId, default)).Should().Be(new TenantPlacement(null, "", null), "the shared database and the files stored so far");
    }

    [Fact]
    public async Task A_tenant_is_created_once_however_many_nodes_meet_it_and_gets_a_store_prefix_of_its_own()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ITenantStore>();
        var id = Guid.NewGuid();
        var created = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => store.EnsureAsync(id, "Công ty A", default).AsTask()));
        created.Should().OnlyContain(t => t.Id == id && t.Name == "Công ty A");
        (await store.PlacementAsync(id, default)).StoragePrefix.Should().Be($"t/{id:N}/");
        await store.SetStatusAsync(id, TenantStatus.Suspended, default);
        (await store.FindAsync(id, default))!.Status.Should().Be(TenantStatus.Suspended);
        await store.SetStatusAsync(id, TenantStatus.Deleted, default);
        await store.SetStatusAsync(id, TenantStatus.Active, default);
        (await store.FindAsync(id, default))!.Status.Should().Be(TenantStatus.Deleted, "a deleted tenant never comes back");
        await FluentActions.Awaiting(() => store.PlacementAsync(Guid.NewGuid(), default).AsTask()).Should().ThrowAsync<MissingTenantException>();
    }

    /// <summary>Step B7b: what EF reads and writes is the tenant's own.</summary>
    [Fact]
    public async Task Each_tenant_reads_and_writes_only_its_own_rows_and_names_are_unique_within_a_tenant()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<Microsoft.EntityFrameworkCore.DbContextOptions<AppDbContext>>();
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        AppDbContext Of(Guid tenant) => new(options, new FixedTenant(tenant));
        var code = "vai-tro-" + Guid.NewGuid().ToString("N")[..8];

        await using (var db = Of(a)) { db.Roles.Add(new Domain.Entities.Role { Code = code, Name = "A" }); await db.SaveChangesAsync(); }
        await using (var db = Of(b)) { db.Roles.Add(new Domain.Entities.Role { Code = code, Name = "B" }); await db.SaveChangesAsync(); }
        await using (var db = Of(a))
        {
            var mine = await db.Roles.AsNoTracking().Where(r => r.Code == code).ToListAsync();
            mine.Should().ContainSingle().Which.Name.Should().Be("A", "the other tenant's row with the same code is not visible");
            db.Roles.Add(new Domain.Entities.Role { Code = code, Name = "A2" });
            await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>("a code is unique within a tenant");
        }
        await using (var db = Of(b))
        {
            var row = await db.Roles.SingleAsync(r => r.Code == code);
            db.Entry(row).Property("TenantId").CurrentValue.Should().Be(b, "a new row gets the tenant of the context");
            db.Entry(row).Property("TenantId").CurrentValue = a;
            await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<InvalidOperationException>("a row never moves to another tenant");
        }
        // The default tenant (the built-in sign-in) sees neither.
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Roles.AnyAsync(r => r.Code == code)).Should().BeFalse();
        await using (var db = new AppDbContext(options, new NoTenant()))
            await FluentActions.Awaiting(() => db.Roles.AnyAsync()).Should().ThrowAsync<MissingTenantException>("no tenant never means every tenant");
    }

    /// <summary>Step B7d: a tenant's blobs are under its prefix and encrypted with its own key; forgetting the key makes them unreadable.</summary>
    [Fact]
    public async Task Each_tenant_stores_files_under_its_prefix_with_its_own_key()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var storage = sp.GetRequiredService<IFileStorage>();
        var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<BlueDrive.Infrastructure.Storage.StorageOptions>>();
        var store = sp.GetRequiredService<ITenantStore>();
        var keyring = sp.GetRequiredService<BlueDrive.Infrastructure.Storage.TenantKeyring>();
        static async Task<string> ReadAsync(IFileContentService c, StoredContent s)
        {
            await using var stream = await c.OpenReadAsync(s.StorageKey, s.IsEncrypted, s.WrappedKey, default);
            return await new StreamReader(stream).ReadToEndAsync();
        }
        static MemoryStream Text(string s) => new(System.Text.Encoding.UTF8.GetBytes(s));

        // The default tenant (built-in sign-in): no prefix, as before; the blob key is wrapped by the tenant's key.
        var mine = sp.GetRequiredService<IFileContentService>();
        var a = await mine.SaveAsync(Text("của tổ chức mặc định"), "files");
        a.StorageKey.Should().StartWith("files/");
        a.WrappedKey.Should().StartWith($"t1:{Tenancy.DefaultTenantId:N}:");

        // Another tenant: its own prefix and key.
        var other = Guid.NewGuid();
        var theirs = new BlueDrive.Infrastructure.Storage.FileContentService(storage, options, new FixedTenant(other), store, keyring);
        var b = await theirs.SaveAsync(Text("của tổ chức khác"), "files");
        b.StorageKey.Should().StartWith($"t/{other:N}/files/");
        b.WrappedKey.Should().StartWith($"t1:{other:N}:");
        (await ReadAsync(theirs, b)).Should().Be("của tổ chức khác");
        (await ReadAsync(mine, a)).Should().Be("của tổ chức mặc định");

        // A blob stored before tenant keys (key wrapped by the master key) stays readable.
        var legacy = await new BlueDrive.Infrastructure.Storage.FileContentService(storage, options).SaveAsync(Text("trước B7d"), "files");
        legacy.WrappedKey.Should().NotStartWith("t1:");
        (await ReadAsync(mine, legacy)).Should().Be("trước B7d");

        // Forgetting the tenant's key (tenant.deleted, step B8) is a crypto-erase of its blobs.
        await using (var db = new AppDbContext(sp.GetRequiredService<Microsoft.EntityFrameworkCore.DbContextOptions<AppDbContext>>()))
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE tenants SET wrapped_data_key = NULL WHERE id = {other}");
        var fresh = new BlueDrive.Infrastructure.Storage.TenantKeyring(sp.GetRequiredService<Npgsql.NpgsqlDataSource>(), store,
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()), options);
        var erased = new BlueDrive.Infrastructure.Storage.FileContentService(storage, options, new FixedTenant(other), store, fresh);
        await FluentActions.Awaiting(() => ReadAsync(erased, b)).Should().ThrowAsync<System.Security.Cryptography.CryptographicException>();
    }

    private sealed class NoTenant : ITenantContext
    {
        public bool HasTenant => false;
        public Guid TenantId => throw new MissingTenantException();
    }
}

/// <summary>Step B7a with BlueID: a tenant is provisioned the first time it is met, and follows BlueID's tenant events.</summary>
[Collection(BlueIdApiCollection.Name)]
public class BlueIdTenantTests(BlueIdApiFactory factory)
{
    [Fact]
    public async Task The_served_tenant_is_provisioned_when_first_met_and_follows_BlueIDs_tenant_events()
    {
        (await factory.BearerClient(FakeBlueId.Person.Member()).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var tid = Guid.Parse(FakeBlueId.TenantA);
        async Task<TenantStatus?> StatusAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tid))?.Status;
        }
        (await StatusAsync()).Should().Be(TenantStatus.Active);

        try
        {
            (await PostEventAsync(factory.BlueId.SecurityEvent("tenant.suspended", "tenant", FakeBlueId.TenantA, BlueIdEventTests.NextTenantSeq(), new() { ["reason"] = "billing" })))
                .StatusCode.Should().Be(HttpStatusCode.Accepted);
            (await StatusAsync()).Should().Be(TenantStatus.Suspended);
        }
        finally
        {
            (await PostEventAsync(factory.BlueId.SecurityEvent("tenant.resumed", "tenant", FakeBlueId.TenantA, BlueIdEventTests.NextTenantSeq()))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        }
        (await StatusAsync()).Should().Be(TenantStatus.Active);
    }

    private async Task<HttpResponseMessage> PostEventAsync(string set)
    {
        using var c = factory.CreateClient();
        var content = new StringContent(set, Encoding.ASCII);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/secevent+jwt");
        return await c.PostAsync("/blueid/events", content);
    }
}
