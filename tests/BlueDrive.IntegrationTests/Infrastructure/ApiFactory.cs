using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>Boots the real API against a throw-away PostgreSQL 16 container.</summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("bluedrive_test")
        .WithUsername("bluedrive")
        .WithPassword("bluedrive_test")
        .Build();

    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "bluedrive-it-" + Guid.NewGuid().ToString("N"));
    public string ConnectionString => _pg.GetConnectionString();
    public ContainerPgTools PgTools => field ??= new ContainerPgTools(_pg);
    public const string OnlyOfficeSecret = "integration_onlyoffice_secret_32_chars!!";

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Directory.CreateDirectory(StorageRoot);
        // Force host startup (migrations + seed) once for the whole collection.
        _ = Server;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString + ";Include Error Detail=true");
        builder.UseSetting("Logging:Directory", Path.Combine(StorageRoot, "logs"));
        builder.UseSetting("Logging:Database", "false");
        builder.UseSetting("Jwt:Secret", "integration_test_secret_integration_test_secret");
        builder.UseSetting("Seed:Demo", "false");
        // As docker-compose passes a variable nobody set: empty, not missing.
        builder.UseSetting("BlueId:EventBearerToken", "");
        builder.UseSetting("Picker:AllowedOrigins", "https://mail.blue.test/, http://localhost:5173,https://mail.blue.test");
        builder.UseSetting("Storage:LocalRoot", Path.Combine(StorageRoot, "storage"));
        builder.UseSetting("Storage:MasterKey", Convert.ToBase64String(new byte[32]));
        // The free-disk reserve depends on the machine running the tests; DiskRoomTests cover it.
        builder.UseSetting("Storage:MinFreeGb", "0");
        builder.UseSetting("Backup:MinFreeGb", "0");
        builder.UseSetting("Backup:Root", Path.Combine(StorageRoot, "backups"));
        builder.UseSetting("OnlyOffice:JwtSecret", OnlyOfficeSecret);
        builder.UseSetting("OnlyOffice:PublicUrl", "http://public.test/office");
        builder.UseSetting("OnlyOffice:InternalUrl", "http://localhost");
        builder.UseSetting("OnlyOffice:CallbackBaseUrl", "http://localhost");
        builder.UseSetting("RateLimit:Disabled", "true");
        builder.UseSetting("Migration:M365:GraphBaseUrl", FakeGraph.GraphRoot);
        builder.UseSetting("Migration:M365:LoginBaseUrl", FakeGraph.LoginRoot);
        builder.UseSetting("Migration:M365:MaxBackoffSeconds", "1");
        // BlueOffice through WOPI: its discovery is the in-memory fake, which also signs its calls with its proof key.
        builder.UseSetting("Wopi:DiscoveryUrl", FakeBlueOffice.DiscoveryUrl);
        builder.UseSetting("Wopi:Issuer", "http://localhost");
        builder.UseSetting("Wopi:FilesBaseUrl", FakeBlueOffice.FilesBaseUrl);
        builder.UseSetting("Migration:M365:MaxAttempts", "4");
        builder.UseSetting("Migration:M365:ChunkBytes", "65536");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton(this);
            services.AddSingleton<BlueDrive.Infrastructure.Operations.IPgTools>(PgTools);
            // Document Server downloads are routed back into the in-memory test server.
            services.AddHttpClient("onlyoffice").ConfigurePrimaryHttpMessageHandler(() => Server.CreateHandler());
            // Microsoft 365 migration: Graph, its sign-in and its downloads are the in-memory fake.
            services.AddSingleton(Graph);
            services.AddHttpClient(BlueDrive.Infrastructure.M365.GraphClient.ClientName).ConfigurePrimaryHttpMessageHandler(() => Graph.CreateHandler());
            services.AddHttpClient(BlueDrive.Api.Wopi.WopiDiscovery.ClientName).ConfigurePrimaryHttpMessageHandler(() => Office.CreateHandler());
            services.AddSingleton<FakeEmailSender>();
            // BlueSite webhooks: an in-memory receiver, and notifications kept for the test to deliver.
            services.AddSingleton<FakeWebhookReceiver>();
            services.AddHttpClient(BlueDrive.Infrastructure.Content.WebhookTransport.ClientName)
                .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeWebhookReceiver>().CreateHandler());
            services.AddHttpClient(BlueDrive.Infrastructure.Content.WikimediaImages.ClientName).ConfigurePrimaryHttpMessageHandler(() => WebImages.CreateHandler());
            services.AddHttpClient(BlueDrive.Infrastructure.CloudImport.CloudStorage.ClientName).ConfigurePrimaryHttpMessageHandler(() => GoogleLiveFactAttribute.Key is null ? Clouds.CreateHandler() : new SocketsHttpHandler());
            services.AddSingleton<RecordingWebhookQueue>();
            services.AddScoped<BlueDrive.Application.Features.Extensibility.IWebhookQueue>(sp => sp.GetRequiredService<RecordingWebhookQueue>());
            services.AddScoped<BlueDrive.Application.Abstractions.IEmailSender>(sp => sp.GetRequiredService<FakeEmailSender>());
            services.AddSingleton<RecordingUserEmailQueue>();
            services.AddSingleton<RecordingPushQueue>();
            services.AddScoped<BlueDrive.Application.Features.Settings.IPushQueue>(sp => sp.GetRequiredService<RecordingPushQueue>());
            services.AddSingleton<BlueDrive.Application.Features.Settings.IPushAvailability, RecordingPushQueue.Availability>();
            services.AddScoped<BlueDrive.Application.Abstractions.IUserEmailQueue>(sp => sp.GetRequiredService<RecordingUserEmailQueue>());
        });
        ConfigureMore(builder);
    }

    /// <summary>BlueOffice as a WOPI client (discovery and proof keys).</summary>
    public FakeBlueOffice Office { get; } = new();

    /// <summary>Wikimedia Commons for the image picker.</summary>
    public FakeWikimedia WebImages { get; } = new();

    /// <summary>Google Drive, Dropbox and Box for the migration tests.</summary>
    public FakeClouds Clouds { get; } = new();

    /// <summary>Microsoft Graph for the Microsoft 365 migration tests.</summary>
    public FakeGraph Graph { get; } = new();

    /// <summary>The fake BlueID people sign in through (step B9a: BlueID is the only sign-in).</summary>
    public FakeBlueId BlueId { get; } = new();

    public RecordedEvents Recorded { get; } = new();

    /// <summary>The administrator of the served tenant (Drive.Admin and Site.Admin at BlueID, both licences).</summary>
    public FakeBlueId.Person Admin { get; } = FakeBlueId.Person.Member(["drive.standard", "site.standard"], ["Drive.Admin", "Site.Admin"]);

    /// <summary>Sign-in through the fake BlueID (Identity:Mode = blueid), tenant A served and the platform's.</summary>
    protected virtual void ConfigureMore(IWebHostBuilder builder)
    {
        var keyFile = Path.Combine(StorageRoot, "bluedrive.key.pem");
        Directory.CreateDirectory(StorageRoot);
        File.WriteAllText(keyFile, BlueId.ClientKeyPem());
        builder.UseSetting("Identity:Mode", "blueid");
        builder.UseSetting("BlueId:Issuer", FakeBlueId.Issuer);
        builder.UseSetting("BlueId:Resource", FakeBlueId.Resource);
        builder.UseSetting("BlueId:ClientId", FakeBlueId.ClientId);
        builder.UseSetting("BlueId:KeyFile", keyFile);
        builder.UseSetting("BlueId:KeyId", FakeBlueId.ClientKeyId);
        builder.UseSetting("BlueId:TenantId", FakeBlueId.TenantA);
        builder.UseSetting("BlueId:AdminResource", FakeBlueId.AdminResource);
        builder.UseSetting("BlueId:AdminUrl", FakeBlueId.AdminUrl);
        // The directory sync runs when a test (or an event) asks, not on a timer.
        builder.UseSetting("BlueId:DirectorySyncMinutes", "0");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton(new BlueDrive.Api.Infrastructure.BlueIdBackchannel(BlueId.Handler));
            services.AddHttpClient(BlueDrive.Api.BlueAdmin.LauncherTiles.ClientName).ConfigurePrimaryHttpMessageHandler(() => BlueId.Handler);
            // A second event handler that records what the package hands to handlers (BlueIdPackageContractTests).
            services.AddSingleton(Recorded);
            services.AddScoped<BlueID.AspNetCore.IBlueIdEventHandler, RecordingEventHandler>();
        });
    }

    /// <summary>A client calling the API with a BlueID access token (a fresh one: no shared token runs out during a long run).</summary>
    public HttpClient BearerClient(FakeBlueId.Person who, string? token = null)
    {
        var c = CreateClient();
        c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token ?? BlueId.AccessToken(who));
        return c;
    }

    /// <summary>
    /// Whole-system operations (rebuilding the permission model, purging a Space) take more than HttpClient's default 100 s once a full run
    /// has filled the database; they are admin repair tools, not interactive calls.
    /// </summary>
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.Timeout = TimeSpan.FromMinutes(5);
        // The tests check the Vietnamese messages the code writes; English (the default without this header) has its own test.
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("vi");
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        // CI: PostgreSQL's own log is kept for the failure diagnostics (a server that stopped mid-run, 2026-11-30).
        if (Environment.GetEnvironmentVariable("BLUEDRIVE_PG_LOG_DIR") is { Length: > 0 } logDir)
        {
            var (stdout, stderr) = await _pg.GetLogsAsync();
            Directory.CreateDirectory(logDir);
            await File.WriteAllTextAsync(Path.Combine(logDir, $"postgres-{GetType().Name}-{Guid.NewGuid():N}.log"), stdout + stderr);
            // And the API's own log: a 500 in a test shows only the status code; the exception is here (BlueIdTenantTests, 2026-12-07).
            var appLogs = Path.Combine(StorageRoot, "logs");
            if (Directory.Exists(appLogs))
                foreach (var file in Directory.GetFiles(appLogs, "*.log"))
                {
                    await using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    await using var target = File.Create(Path.Combine(logDir, $"app-{GetType().Name}-{Guid.NewGuid():N}.log"));
                    await source.CopyToAsync(target);
                }
        }
        await _pg.DisposeAsync();
        try { Directory.Delete(StorageRoot, true); } catch (IOException) { }
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
