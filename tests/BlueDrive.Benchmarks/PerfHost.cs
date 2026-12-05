using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Testing.BlueId;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace BlueDrive.Benchmarks;

/// <summary>
/// The real API (in memory) on a throw-away PostgreSQL 16 container, as the integration tests run it: people sign in through the test BlueID
/// (tests/BlueDrive.FakeBlueId), the only sign-in of BlueDrive since step B9.
/// </summary>
public sealed class PerfHost : WebApplicationFactory<Program>
{
    public FakeBlueId BlueId { get; } = new();

    /// <summary>The administrator (BlueID app roles Drive.Admin + Site.Admin).</summary>
    public FakeBlueId.Person Admin { get; } = FakeBlueId.Person.Member(["drive.standard", "site.standard"], ["Drive.Admin", "Site.Admin"]);

    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("bluedrive_perf").WithUsername("bluedrive").WithPassword("bluedrive_perf")
        // Memory for large sorts and the 1M-row inserts.
        .WithCommand("-c", "shared_buffers=512MB", "-c", "work_mem=64MB", "-c", "maintenance_work_mem=512MB", "-c", "max_wal_size=4GB", "-c", "synchronous_commit=off",
            // Statements slower than 300 ms are written to the container log (docker logs) with their parameters.
            "-c", "log_min_duration_statement=300")
        .Build();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bluedrive-perf-" + Guid.NewGuid().ToString("N"));

    public string ConnectionString => _pg.GetConnectionString();

    public async Task StartAsync()
    {
        await _pg.StartAsync();
        Directory.CreateDirectory(_root);
        _ = Server; // migrations + reference data
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseContentRoot(ApiDirectory());
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("Logging:Directory", Path.Combine(_root, "logs"));
        builder.UseSetting("Logging:Database", "false");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");
        builder.UseSetting("Jwt:Secret", "perf_benchmark_secret_perf_benchmark_secret_0001");
        builder.UseSetting("Seed:Demo", "false");
        builder.UseSetting("Storage:LocalRoot", Path.Combine(_root, "storage"));
        builder.UseSetting("Storage:MasterKey", Convert.ToBase64String(new byte[32]));
        builder.UseSetting("Backup:Root", Path.Combine(_root, "backups"));
        builder.UseSetting("OnlyOffice:JwtSecret", "perf_onlyoffice_secret_at_least_32_chars");
        builder.UseSetting("OnlyOffice:PublicUrl", "http://public.test/office");
        builder.UseSetting("OnlyOffice:InternalUrl", "http://localhost");
        builder.UseSetting("OnlyOffice:CallbackBaseUrl", "http://localhost");
        builder.UseSetting("RateLimit:Disabled", "true");
        var keyFile = Path.Combine(_root, "bluedrive.key.pem");
        File.WriteAllText(keyFile, BlueId.ClientKeyPem());
        builder.UseSetting("BlueId:Issuer", FakeBlueId.Issuer);
        builder.UseSetting("BlueId:Resource", FakeBlueId.Resource);
        builder.UseSetting("BlueId:ClientId", FakeBlueId.ClientId);
        builder.UseSetting("BlueId:KeyFile", keyFile);
        builder.UseSetting("BlueId:KeyId", FakeBlueId.ClientKeyId);
        builder.UseSetting("BlueId:TenantId", FakeBlueId.TenantA);
        // Directory rounds only when the seeder asks (a full round would disable the people cloned in SQL).
        builder.UseSetting("BlueId:DirectorySyncMinutes", "0");
        builder.ConfigureServices(services => services.AddSingleton(new BlueDrive.Api.Infrastructure.BlueIdBackchannel(BlueId.Handler)));
    }

    /// <summary>One directory round (groups the seeder made at the test BlueID).</summary>
    public Task SyncDirectoryAsync() => Services.GetRequiredService<BlueDrive.Api.Infrastructure.BlueIdDirectorySync>().RunOnceAsync(CancellationToken.None);

    /// <summary>src/BlueDrive.Api, found from where the benchmark runs.</summary>
    private static string ApiDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var api = Path.Combine(dir.FullName, "src", "BlueDrive.Api");
            if (Directory.Exists(api)) return api;
        }
        throw new DirectoryNotFoundException("Không tìm thấy thư mục src/BlueDrive.Api.");
    }

    /// <summary>A client of the person with a fresh BlueID access token (their first call also creates them in BlueDrive).</summary>
    public HttpClient Client(FakeBlueId.Person who)
    {
        var authed = CreateClient();
        authed.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", BlueId.AccessToken(who));
        authed.Timeout = TimeSpan.FromMinutes(10);
        return authed;
    }

    /// <summary>A person cloned in SQL (user name and id of the row), as the test BlueID would sign them in.</summary>
    public HttpClient Client(Guid userId, string username) =>
        Client(new FakeBlueId.Person(userId, FakeBlueId.TenantA, username, username, ["drive.standard", "site.standard"], []));

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage res)
    {
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"{(int)res.StatusCode} {res.RequestMessage?.RequestUri}: {text}");
        return JsonDocument.Parse(string.IsNullOrEmpty(text) ? "{}" : text).RootElement.Clone();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _pg.DisposeAsync();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }
}
