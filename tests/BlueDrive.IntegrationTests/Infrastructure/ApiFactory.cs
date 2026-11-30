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
    public const string AdminPassword = "Admin@12345";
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
        builder.UseSetting("Seed:AdminPassword", AdminPassword);
        builder.UseSetting("Seed:Demo", "false");
        builder.UseSetting("Storage:LocalRoot", Path.Combine(StorageRoot, "storage"));
        builder.UseSetting("Storage:MasterKey", Convert.ToBase64String(new byte[32]));
        builder.UseSetting("Backup:Root", Path.Combine(StorageRoot, "backups"));
        builder.UseSetting("OnlyOffice:JwtSecret", OnlyOfficeSecret);
        builder.UseSetting("OnlyOffice:PublicUrl", "http://public.test/office");
        builder.UseSetting("OnlyOffice:InternalUrl", "http://localhost");
        builder.UseSetting("OnlyOffice:CallbackBaseUrl", "http://localhost");
        builder.UseSetting("RateLimit:Disabled", "true");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton(this);
            services.AddSingleton<BlueDrive.Infrastructure.Operations.IPgTools>(PgTools);
            // Document Server downloads are routed back into the in-memory test server.
            services.AddHttpClient("onlyoffice").ConfigurePrimaryHttpMessageHandler(() => Server.CreateHandler());
            services.AddSingleton<FakeEmailSender>();
            // BlueSite webhooks: an in-memory receiver, and notifications kept for the test to deliver.
            services.AddSingleton<FakeWebhookReceiver>();
            services.AddHttpClient(BlueDrive.Infrastructure.Content.WebhookTransport.ClientName)
                .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeWebhookReceiver>().CreateHandler());
            services.AddSingleton<RecordingWebhookQueue>();
            services.AddScoped<BlueDrive.Application.Features.Extensibility.IWebhookQueue>(sp => sp.GetRequiredService<RecordingWebhookQueue>());
            services.AddScoped<BlueDrive.Application.Abstractions.IEmailSender>(sp => sp.GetRequiredService<FakeEmailSender>());
        });
        ConfigureMore(builder);
    }

    /// <summary>Settings of a variant of the API (BlueIdApiFactory: sign-in through the fake BlueID).</summary>
    protected virtual void ConfigureMore(IWebHostBuilder builder)
    {
    }

    /// <summary>
    /// Whole-system operations (rebuilding the permission model, purging a Space) take more than HttpClient's default 100 s once a full run
    /// has filled the database; they are admin repair tools, not interactive calls.
    /// </summary>
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.Timeout = TimeSpan.FromMinutes(5);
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
