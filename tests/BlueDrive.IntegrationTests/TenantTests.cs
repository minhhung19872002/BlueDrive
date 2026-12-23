using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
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

        // The served tenant: its own prefix; the blob key is wrapped by the tenant's key. (The default tenant of the built-in sign-in keeps
        // the empty prefix: TenantStore.PrefixOf.)
        var served = Guid.Parse(FakeBlueId.TenantA);
        var mine = sp.GetRequiredService<IFileContentService>();
        var a = await mine.SaveAsync(Text("của tổ chức mặc định"), "files");
        a.StorageKey.Should().StartWith($"t/{served:N}/files/");
        // File versions are deduplicated (chunks named and keyed from the tenant key): the marker names the tenant.
        a.WrappedKey.Should().Be($"c1:{served:N}");
        BlueDrive.Infrastructure.MultiTenancy.TenantStore.PrefixOf(Tenancy.DefaultTenantId).Should().BeEmpty("files stored before tenants stay where they are");

        // Another tenant: its own prefix and key.
        var other = Guid.NewGuid();
        var dedup = sp.GetRequiredService<BlueDrive.Infrastructure.Storage.DedupStore>();
        var theirs = new BlueDrive.Infrastructure.Storage.FileContentService(storage, options, new FixedTenant(other), store, keyring, dedup);
        var b = await theirs.SaveAsync(Text("của tổ chức khác"), "files");
        b.StorageKey.Should().StartWith($"t/{other:N}/files/");
        b.WrappedKey.Should().Be($"c1:{other:N}");
        // Blobs stored whole (thumbnails, reports…) keep the tenant-wrapped blob key.
        (await theirs.SaveAsync(Text("ảnh thu nhỏ"), "thumbs")).WrappedKey.Should().StartWith($"t1:{other:N}:");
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
        var erased = new BlueDrive.Infrastructure.Storage.FileContentService(storage, options, new FixedTenant(other), store, fresh,
            new BlueDrive.Infrastructure.Storage.DedupStore(storage, sp.GetRequiredService<Npgsql.NpgsqlDataSource>(), fresh, TimeProvider.System,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<BlueDrive.Infrastructure.Storage.DedupStore>.Instance));
        await FluentActions.Awaiting(() => ReadAsync(erased, b)).Should().ThrowAsync<System.Security.Cryptography.CryptographicException>();
    }

    /// <summary>Step B7e: SignalR groups are per tenant — an announcement to "all" of another tenant never reaches this tenant's connections.</summary>
    [Fact]
    public async Task Realtime_messages_stay_within_their_tenant()
    {
        var admin = await factory.AdminClientAsync();
        var token = admin.DefaultRequestHeaders.Authorization!.Parameter!;
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/notifications"), o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>(token);
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            }).Build();
        var got = new System.Collections.Concurrent.ConcurrentQueue<string>();
        hub.On<System.Text.Json.JsonElement>("announcement",
            p => got.Enqueue(p.GetProperty("from").GetString()!));
        await hub.StartAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<Microsoft.EntityFrameworkCore.DbContextOptions<AppDbContext>>();
        var data = scope.ServiceProvider.GetRequiredService<Npgsql.NpgsqlDataSource>();
        var all = Application.Features.Operations.RealtimeGroups.AllUsers;
        // Sent first: if it leaked, it would arrive before the second one (one channel, in order).
        await using (var other = new AppDbContext(options, new FixedTenant(Guid.NewGuid())))
            await new BlueDrive.Infrastructure.Realtime.DbNotificationPublisher(other, data, TimeProvider.System, new RecordingPushQueue.Availability(), new RecordingPushQueue()).BroadcastToGroupAsync(all, "announcement", new { from = "other" });
        await using (var mine = new AppDbContext(options, new FixedTenant(Guid.Parse(FakeBlueId.TenantA))))
            await new BlueDrive.Infrastructure.Realtime.DbNotificationPublisher(mine, data, TimeProvider.System, new RecordingPushQueue.Availability(), new RecordingPushQueue()).BroadcastToGroupAsync(all, "announcement", new { from = "mine" });

        for (var i = 0; i < 100 && !got.Contains("mine"); i++) await Task.Delay(100);
        got.Should().Equal(["mine"], "the other tenant's announcement is not delivered here");
    }

    /// <summary>Step B7e: a job records the tenant that enqueued it and runs in that tenant.</summary>
    [Fact]
    public async Task Background_jobs_run_in_the_tenant_that_enqueued_them()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var storage = sp.GetRequiredService<Hangfire.JobStorage>();
        var other = Guid.NewGuid();
        var client = new BlueDrive.Infrastructure.Jobs.TenantJobClient(storage, sp.GetRequiredService<Hangfire.Common.IJobFilterProvider>(), new FixedTenant(other));
        var job = Hangfire.Common.Job.FromExpression<BlueDrive.Infrastructure.Jobs.TrashRetentionJob>(j => j.RunAsync(CancellationToken.None));
        // Scheduled far ahead: no Worker in these tests, and it must never run.
        var id = client.Create(job, new Hangfire.States.ScheduledState(TimeSpan.FromDays(365)));
        try
        {
            using var connection = storage.GetConnection();
            connection.GetJobParameter(id, BlueDrive.Infrastructure.Jobs.TenantJobClient.Parameter).Should().Contain(other.ToString());
            // The DI client carries the scope's tenant (here the served BlueID tenant: no person, the configured one).
            var mine = sp.GetRequiredService<Hangfire.IBackgroundJobClient>().Create(job, new Hangfire.States.ScheduledState(TimeSpan.FromDays(365)));
            connection.GetJobParameter(mine, BlueDrive.Infrastructure.Jobs.TenantJobClient.Parameter).Should().Contain(FakeBlueId.TenantA);
            Hangfire.BackgroundJobClientExtensions.Delete(new Hangfire.BackgroundJobClient(storage), mine);

            // The Worker side: the job's scope has the job's tenant.
            var services = new ServiceCollection()
                .AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build())
                .AddScoped<BlueDrive.Infrastructure.Security.SystemTenantContext>().BuildServiceProvider();
            var activator = new BlueDrive.Infrastructure.Jobs.TenantJobActivator(services.GetRequiredService<IServiceScopeFactory>());
            var jobScope = activator.BeginScope(new Hangfire.JobActivatorContext(connection, new Hangfire.BackgroundJob(id, job, DateTime.UtcNow), new Hangfire.JobCancellationToken(false)));
            ((BlueDrive.Infrastructure.Security.SystemTenantContext)jobScope.Resolve(typeof(BlueDrive.Infrastructure.Security.SystemTenantContext))).TenantId.Should().Be(other);
            jobScope.DisposeScope();
        }
        finally
        {
            Hangfire.BackgroundJobClientExtensions.Delete(new Hangfire.BackgroundJobClient(storage), id);
        }
    }

    /// <summary>Step B7e: a tenant's policies are its own; platform settings are the same for every tenant.</summary>
    [Fact]
    public async Task Settings_are_the_tenants_own_over_the_platforms()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var options = sp.GetRequiredService<Microsoft.EntityFrameworkCore.DbContextOptions<AppDbContext>>();
        var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var user = sp.GetRequiredService<ICurrentUser>();
        ISettingsService Of(AppDbContext db) => new BlueDrive.Infrastructure.Settings.SettingsService(db, cache, user, TimeProvider.System);
        await using var a = new AppDbContext(options, new FixedTenant(Guid.NewGuid()));
        await using var b = new AppDbContext(options, new FixedTenant(Guid.NewGuid()));
        const string policy = Application.Settings.SettingKeys.SessionIdleMinutes, platform = Application.Settings.SettingKeys.BackupRetentionCount;

        var before = await Of(b).GetAsync(policy, -1);
        await Of(a).SetAsync(policy, 12345);
        (await Of(a).GetAsync(policy, -1)).Should().Be(12345);
        (await Of(b).GetAsync(policy, -1)).Should().Be(before, "another tenant keeps the platform's value (or the default)");

        var kept = await a.SystemSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == platform);
        try
        {
            await Of(a).SetAsync(platform, 31);
            (await Of(b).GetAsync(platform, 7)).Should().Be(31, "a platform setting is the same for every tenant");
            b.TenantSettings.Add(new Domain.Entities.TenantSetting { Key = platform, ValueJson = "2", UpdatedAt = DateTime.UtcNow });
            await b.SaveChangesAsync();
            cache.Clear();
            (await Of(b).GetAsync(platform, 7)).Should().Be(31, "a tenant row never overrides a platform setting");
        }
        finally
        {
            // The platform row as it was (none, or its value).
            if (kept is null) await a.SystemSettings.Where(x => x.Key == platform).ExecuteDeleteAsync();
            else await a.SystemSettings.Where(x => x.Key == platform).ExecuteUpdateAsync(u => u.SetProperty(x => x.ValueJson, kept.ValueJson));
            cache.Clear();
        }
    }

    /// <summary>Step B8a: the built-in permission levels and "Everyone" keep their fixed ids in every tenant.</summary>
    [Fact]
    public async Task Fixed_ids_of_the_permission_model_exist_once_per_tenant()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<Microsoft.EntityFrameworkCore.DbContextOptions<AppDbContext>>();
        await using var other = new AppDbContext(options, new FixedTenant(Guid.NewGuid()));
        var viewer = Domain.Permissions.SystemLevels.All.Single(l => l.Id == Domain.Permissions.SystemLevels.Viewer);
        other.PermissionLevels.Add(new Domain.Entities.PermissionLevel { Id = viewer.Id, Code = viewer.Code, Name = viewer.Name, Permissions = viewer.Permissions, IsSystem = true });
        other.Principals.Add(new Domain.Entities.Principal { Id = Domain.Common.StableGuid.Everyone, Kind = PrincipalKind.Everyone, DisplayName = "Mọi người" });
        await other.SaveChangesAsync();
        (await other.PermissionLevels.CountAsync(l => l.Id == viewer.Id)).Should().Be(1);
        // The default tenant still has its own row under the same id.
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().PermissionLevels.CountAsync(l => l.Id == viewer.Id)).Should().Be(1);
    }

    /// <summary>Step B8a: a web part token (bsw_) names its tenant and is signed with that tenant's key.</summary>
    [Fact]
    public void Web_part_tokens_carry_their_tenant_and_another_tenant_cannot_be_written_in()
    {
        using var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        Application.Features.Extensibility.WebPartTokens Of(Guid t) => new(sp.GetRequiredService<Application.Security.ITokenService>(), TimeProvider.System, new FixedTenant(t));
        var (token, _) = Of(a).Issue(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, ["sites.read"]);
        Of(b).Verify(token)!.Value.TenantId.Should().Be(a, "the tenant comes from the token, whoever checks it");
        // Rewriting the tenant inside the token breaks its signature.
        var body = token[4..token.IndexOf('.')];
        var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(body.Replace('-', '+').Replace('_', '/').PadRight(body.Length + (4 - body.Length % 4) % 4, '=')));
        var forged = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json.Replace(a.ToString(), b.ToString()))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Of(a).Verify("bsw_" + forged + token[token.IndexOf('.')..]).Should().BeNull();
    }

    /// <summary>Step B8b: a tenant met for the first time gets its reference data once — and none of the old tender's.</summary>
    [Fact]
    public async Task A_new_tenant_is_provisioned_once_with_system_roles_and_labels_only()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var options = sp.GetRequiredService<Microsoft.EntityFrameworkCore.DbContextOptions<AppDbContext>>();
        var store = sp.GetRequiredService<ITenantStore>();
        var id = Guid.NewGuid();
        await using var db = new AppDbContext(options, new FixedTenant(id));
        var provisioner = new BlueDrive.Infrastructure.MultiTenancy.TenantProvisioner(db, store, sp.GetRequiredService<IPermissionService>());
        await Task.WhenAll(provisioner.EnsureAsync(default), new BlueDrive.Infrastructure.MultiTenancy.TenantProvisioner(
            new AppDbContext(options, new FixedTenant(id)), store, sp.GetRequiredService<IPermissionService>()).EnsureAsync(default));

        (await store.FindAsync(id, default))!.ProvisionedAt.Should().NotBeNull();
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).ToListAsync();
        roles.Select(r => r.Code).Should().OnlyHaveUniqueItems("two nodes provisioning at once make one set")
            .And.Contain([Application.Security.Perm.Roles.Admin, Application.Security.Perm.Roles.Viewer, Application.Security.Perm.Roles.AppReader]);
        roles.Single(r => r.Code == Application.Security.Perm.Roles.Admin).Permissions.Should().HaveCount(Application.Security.Perm.All.Count);
        (await db.SensitivityLabels.CountAsync()).Should().Be(3);
        (await db.Catalogs.AnyAsync()).Should().BeFalse("the old tender's catalogues stay with the default tenant");
        (await db.Organizations.AnyAsync()).Should().BeFalse("units come from BlueID's directory");
        (await db.Users.AnyAsync()).Should().BeFalse("no local admin");
    }

    /// <summary>Step B8c-2: a recurring job is enqueued once per active tenant, in that tenant; a suspended tenant's jobs stop.</summary>
    [Fact]
    public async Task Recurring_jobs_are_enqueued_once_for_every_active_tenant()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ITenantStore>();
        var (active, suspended) = (Guid.NewGuid(), Guid.NewGuid());
        foreach (var t in new[] { active, suspended })
        {
            await store.EnsureAsync(t, null, default);
            await store.MarkProvisionedAsync(t, default);
        }
        await store.SetStatusAsync(suspended, TenantStatus.Suspended, default);
        var job = new BlueDrive.Infrastructure.Jobs.EveryTenantJob(store, factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<BlueDrive.Infrastructure.Jobs.EveryTenantJob>.Instance);
        var since = DateTime.UtcNow.AddSeconds(-1);
        var count = await job.RunAsync(typeof(BlueDrive.Infrastructure.Jobs.TrashRetentionJob).FullName!, default);

        await using var conn = new Npgsql.NpgsqlConnection(factory.ConnectionString);
        await conn.OpenAsync();
        async Task<long> JobsOfAsync(Guid tenant)
        {
            await using var cmd = new Npgsql.NpgsqlCommand("""
                SELECT count(*) FROM hangfire.job j JOIN hangfire.jobparameter p ON p.jobid = j.id
                WHERE j.createdat >= @since AND j.statename = 'Enqueued' AND j.invocationdata::text LIKE '%TrashRetentionJob%' AND p.name = 'tenant' AND p.value::text LIKE @tenant
                """, conn);
            cmd.Parameters.AddWithValue("since", since);
            cmd.Parameters.AddWithValue("tenant", $"%{tenant}%");
            return (long)(await cmd.ExecuteScalarAsync())!;
        }
        try
        {
            (await JobsOfAsync(active)).Should().Be(1);
            (await JobsOfAsync(suspended)).Should().Be(0, "a suspended tenant's background work stops");
            (await JobsOfAsync(Tenancy.DefaultTenantId)).Should().Be(1);
            var provisioned = await store.ProvisionedAsync(default);
            count.Should().Be(provisioned.Count - 1, "every provisioned tenant but the suspended one");
        }
        finally
        {
            await using var cleanup = new Npgsql.NpgsqlCommand("DELETE FROM hangfire.job WHERE createdat >= @since AND invocationdata::text LIKE '%TrashRetentionJob%'", conn);
            cleanup.Parameters.AddWithValue("since", since);
            await cleanup.ExecuteNonQueryAsync();
        }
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

    /// <summary>
    /// A person met for the first time is written by their first requests and by the directory round that meeting their tenant starts,
    /// at the same moment: whichever insert loses must not turn the request into a 500 (CI, 2026-12-07).
    /// </summary>
    [Fact]
    public async Task First_requests_of_a_new_person_in_parallel_all_succeed()
    {
        var person = FakeBlueId.Person.Member(licenses: ["drive.standard"], tenant: Guid.NewGuid().ToString());
        var client = factory.BearerClient(person);
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.GetAsync("/api/v1/auth/me")));
        replies.Select(r => r.StatusCode).Should().AllBeEquivalentTo(HttpStatusCode.OK);
    }

    /// <summary>Step B8c: every tenant with a BlueDrive licence is served; each sees only its own people, sites and names.</summary>
    [Fact]
    public async Task Every_licensed_tenant_is_served_and_sees_only_its_own_data()
    {
        var other = Guid.NewGuid().ToString();
        var theirAdmin = FakeBlueId.Person.Member(roles: ["Drive.Admin"], licenses: ["drive.standard", "site.standard"], tenant: other);
        var ourAdmin = FakeBlueId.Person.Member(roles: ["Drive.Admin"], licenses: ["drive.standard", "site.standard"]);
        var them = factory.BearerClient(theirAdmin);
        var us = factory.BearerClient(ourAdmin);
        (await them.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK, "a licensed tenant is provisioned when first met");
        (await us.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<ITenantStore>().FindAsync(Guid.Parse(other), default))!.ProvisionedAt.Should().NotBeNull();

        // People: each tenant's own.
        static async Task<List<Guid>> PeopleAsync(HttpClient c) =>
            (await (await c.GetAsync("/api/v1/users?pageSize=500")).ReadJsonAsync()).GetProperty("items").EnumerateArray().Select(u => u.GetProperty("id").GetGuid()).ToList();
        var theirs = await PeopleAsync(them);
        theirs.Should().Contain(theirAdmin.Sub).And.NotContain(ourAdmin.Sub);
        (await PeopleAsync(us)).Should().Contain(ourAdmin.Sub).And.NotContain(theirAdmin.Sub);

        // Sites: the same address in both tenants (unique within a tenant only), each invisible to the other.
        var alias = "chung" + Guid.NewGuid().ToString("N")[..8];
        var theirSite = (await SiteTests.CreateSiteAsync(them, "Site của họ", alias)).GetProperty("id").GetGuid();
        var ourSite = (await SiteTests.CreateSiteAsync(us, "Site của mình", alias)).GetProperty("id").GetGuid();
        theirSite.Should().NotBe(ourSite);
        (await us.GetAsync($"/api/v1/sites/{theirSite}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await them.GetAsync($"/api/v1/sites/{ourSite}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await them.GetAsync($"/api/v1/sites/by-alias/{alias}")).ReadJsonAsync()).GetProperty("site").GetProperty("id").GetGuid().Should().Be(theirSite);
    }

    /// <summary>Step B8c-2: a request without a person runs in the tenant of the object it names (here a public link).</summary>
    [Fact]
    public async Task A_public_link_of_any_tenant_opens_in_that_tenant()
    {
        var owner = factory.BearerClient(FakeBlueId.Person.Member(tenant: Guid.NewGuid().ToString()));
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var fileId = (await StorageTests.UploadAsync(owner, ws, null, "anh.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var link = await (await owner.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = fileId, allowDownload = true })).ReadJsonAsync();
        var token = link.GetProperty("token").GetString()!;

        using var anon = factory.CreateClient();
        (await anon.GetAsync($"/api/v1/public/s/{token}")).StatusCode.Should().Be(HttpStatusCode.OK, "the link's tenant, not the configured one");
        var grant = await (await anon.PostAsJsonAsync($"/api/v1/public/s/{token}/open", new { })).ReadJsonAsync();
        var access = Uri.EscapeDataString(grant.GetProperty("accessToken").GetString()!);
        var view = await anon.GetAsync($"/api/v1/public/s/{token}/content?access={access}");
        view.StatusCode.Should().Be(HttpStatusCode.OK);
        (await view.Content.ReadAsByteArrayAsync()).Should().Equal(StorageTests.Png, "the file decrypts with its tenant's key");
        (await anon.GetAsync($"/api/v1/public/s/{token}x")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>Step B8d: a tenant BlueID deletes loses its rows, files and data key; other tenants keep theirs.</summary>
    [Fact]
    public async Task A_tenant_BlueID_deletes_is_purged_of_its_rows_files_and_key()
    {
        var tid = Guid.NewGuid();
        var person = FakeBlueId.Person.Member(licenses: ["drive.standard", "site.standard"], tenant: tid.ToString());
        var c = factory.BearerClient(person);
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        (await StorageTests.UploadAsync(c, ws, null, "se-xoa.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        await SiteTests.CreateSiteAsync(c, "Site sẽ xoá");
        var neighbour = FakeBlueId.Person.Member();
        (await factory.BearerClient(neighbour).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PostEventAsync(factory.BlueId.SecurityEvent("tenant.deleted", "tenant", tid.ToString(), 1, tenant: tid.ToString())))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ITenantStore>();
        (await store.FindAsync(tid, default))!.Status.Should().Be(TenantStatus.Deleted);
        var prefix = (await store.PlacementAsync(tid, default)).StoragePrefix;
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        (await storage.ListAsync(prefix).ToListAsync()).Should().NotBeEmpty("the tenant's files are under its prefix");

        await scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.MultiTenancy.TenantPurger>().RunAsync(tid, default);

        await using var conn = new Npgsql.NpgsqlConnection(factory.ConnectionString);
        await conn.OpenAsync();
        async Task<long> CountAsync(string sql)
        {
            await using var cmd = new Npgsql.NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("t", tid);
            return (long)(await cmd.ExecuteScalarAsync())!;
        }
        foreach (var table in new[] { "users", "workspaces", "files", "file_versions", "securables", "audit_logs", "site.sites", "roles", "principals" })
            (await CountAsync($"SELECT count(*) FROM {table} WHERE tenant_id = @t")).Should().Be(0, $"{table} keeps nothing of the deleted tenant");
        (await CountAsync("SELECT count(*) FROM tenants WHERE id = @t AND wrapped_data_key IS NOT NULL")).Should().Be(0, "its data key is forgotten");
        (await storage.ListAsync(prefix).ToListAsync()).Should().BeEmpty();
        (await CountAsync($"SELECT count(*) FROM users WHERE id = '{neighbour.Sub}' AND @t IS NOT NULL")).Should().Be(1, "another tenant keeps its people");
    }

    /// <summary>Step B8e: only the platform tenant's administrators operate the platform; another tenant's administrators run their own tenant.</summary>
    [Fact]
    public async Task Only_the_platform_tenants_administrators_operate_the_platform()
    {
        var other = Guid.NewGuid();
        var theirAdmin = factory.BearerClient(FakeBlueId.Person.Member(roles: ["Drive.Admin"], tenant: other.ToString()));
        var operatorAdmin = factory.BearerClient(FakeBlueId.Person.Member(roles: ["Drive.Admin"]));

        (await (await theirAdmin.GetAsync("/api/v1/platform")).ReadJsonAsync()).GetProperty("operator").GetBoolean().Should().BeFalse();
        (await theirAdmin.GetAsync("/api/v1/platform/tenants")).StatusCode.Should().Be(HttpStatusCode.NotFound, "no hint that other tenants exist");
        var key = Application.Settings.SettingKeys.BackupRetentionCount;
        var theirs = (await (await theirAdmin.GetAsync("/api/v1/settings")).ReadJsonAsync()).EnumerateArray().Single(x => x.GetProperty("key").GetString() == key);
        theirs.GetProperty("editable").GetBoolean().Should().BeFalse();
        (await theirAdmin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { [key] = 3 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        // Their own policies are theirs to change.
        (await theirAdmin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { [Application.Settings.SettingKeys.SessionIdleMinutes] = 45 }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await (await operatorAdmin.GetAsync("/api/v1/platform")).ReadJsonAsync()).GetProperty("operator").GetBoolean().Should().BeTrue();
        var rows = (await (await operatorAdmin.GetAsync("/api/v1/platform/tenants")).ReadJsonAsync()).EnumerateArray().ToList();
        rows.Should().Contain(r => r.GetProperty("id").GetGuid() == other && r.GetProperty("status").GetString() == "active");
        rows.Should().Contain(r => r.GetProperty("id").GetGuid() == Guid.Parse(FakeBlueId.TenantA) && r.GetProperty("isPlatform").GetBoolean());
    }

    /// <summary>
    /// Step B8f: another tenant's ids lead nowhere. An administrator of tenant B (every function of B) calls the read and write endpoints with
    /// the ids of tenant A's objects: nothing answers with A's data — not found or forbidden — and B's search finds nothing of A's.
    /// </summary>
    [Fact]
    public async Task Another_tenants_objects_are_never_reached_by_id_or_by_search()
    {
        var word = "khongtrung" + Guid.NewGuid().ToString("N")[..10];
        var a = factory.BearerClient(FakeBlueId.Person.Member(roles: ["Drive.Admin", "Site.Admin"], licenses: ["drive.standard", "site.standard"], tenant: Guid.NewGuid().ToString()));
        var b = factory.BearerClient(FakeBlueId.Person.Member(roles: ["Drive.Admin", "Site.Admin"], licenses: ["drive.standard", "site.standard"], tenant: Guid.NewGuid().ToString()));
        (await b.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Tenant A's objects.
        var ws = await StorageTests.PersonalWorkspaceAsync(a);
        var file = (await StorageTests.UploadAsync(a, ws, null, word + ".png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var link = await (await a.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = file, allowDownload = true })).ReadJsonAsync();
        var linkId = link.GetProperty("id").GetGuid();
        (await a.PostAsJsonAsync($"/api/v1/files/{file}/comments", new { content = word })).IsSuccessStatusCode.Should().BeTrue();
        var alias = "a" + Guid.NewGuid().ToString("N")[..10];
        var site = (await SiteTests.CreateSiteAsync(a, "Site " + word, alias)).GetProperty("id").GetGuid();
        var page = (await (await a.PostAsJsonAsync($"/api/v1/sites/{site}/pages", new { title = "Trang " + word, layout = "article" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var list = (await (await a.PostAsJsonAsync($"/api/v1/sites/{site}/lists", new { title = "Danh sách " + word })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var item = (await (await a.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = word } })).ReadJsonAsync()).GetProperty("id").GetGuid();

        // Every read of tenant B with A's ids.
        string[] reads =
        [
            $"/api/v1/files/{file}", $"/api/v1/files/{file}/versions", $"/api/v1/files/{file}/comments", $"/api/v1/files/{file}/download-url",
            $"/api/v1/items/{file}/permissions", $"/api/v1/workspaces/{ws}",
            $"/api/v1/share-links/{linkId}/qr", $"/api/v1/sites/{site}", $"/api/v1/sites/by-alias/{alias}", $"/api/v1/sites/{site}/lists",
            $"/api/v1/pages/{page}", $"/api/v1/pages/{page}/versions", $"/api/v1/pages/{page}/live/updates?epoch=0", $"/api/v1/lists/{list}", $"/api/v1/lists/{list}/columns",
            $"/api/v1/list-items/{item}", $"/api/v1/list-items/{item}/versions",
        ];
        foreach (var url in reads)
        {
            (await a.GetAsync(url)).IsSuccessStatusCode.Should().BeTrue($"{url} reads the object for its own tenant (control)");
            var r = await b.GetAsync(url);
            r.StatusCode.Should().BeOneOf([HttpStatusCode.NotFound, HttpStatusCode.Forbidden], $"{url} must not reach tenant A's object");
            (await r.Content.ReadAsStringAsync()).Should().NotContain(word, $"{url} must not show tenant A's data");
        }
        // Writes with A's ids change nothing.
        (await b.PutAsJsonAsync($"/api/v1/files/{file}/name", new { name = "doi-ten.png" })).IsSuccessStatusCode.Should().BeFalse();
        (await b.PostAsJsonAsync($"/api/v1/lists/{list}/items", new { values = new { title = "chen" } })).IsSuccessStatusCode.Should().BeFalse();
        (await b.DeleteAsync($"/api/v1/share-links/{linkId}")).IsSuccessStatusCode.Should().BeFalse();
        // The live editing session of a page (Phase 11): joining or sending a change with another tenant's id fails.
        (await b.PostAsync($"/api/v1/pages/{page}/live", null)).IsSuccessStatusCode.Should().BeFalse();
        (await b.PostAsJsonAsync($"/api/v1/pages/{page}/live/updates", new { epoch = 0, data = "AQ==" })).IsSuccessStatusCode.Should().BeFalse();
        (await a.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK, "tenant A's file is untouched");

        // Search: tenant A finds its word, tenant B finds nothing of it (no hit, no count).
        static async Task<string> SearchAsync(HttpClient c, string q) =>
            await (await c.PostAsJsonAsync("/api/v1/search/all", new { q, vertical = "all", pageSize = 20 })).Content.ReadAsStringAsync();
        (await SearchAsync(a, word)).Should().Contain(word, "tenant A finds its own (control)");
        (await SearchAsync(b, word)).Should().NotContain(word);
    }

    private async Task<HttpResponseMessage> PostEventAsync(string set)
    {
        using var c = factory.CreateClient();
        var content = new StringContent(set, Encoding.ASCII);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/secevent+jwt");
        return await c.PostAsync("/blueid/events", content);
    }
}
