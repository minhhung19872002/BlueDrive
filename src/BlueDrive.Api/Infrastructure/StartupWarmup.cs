using BlueDrive.Api.BlueAdmin;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Settings;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// Warms the API once it has started, so the first caller after a deploy is not the one who pays for it. BlueAdmin gives each product
/// 3 seconds for its home-page card and shows "not answering" otherwise; a cold process (EF model, query compilation, JIT, the
/// authentication handler's first use) took longer. It runs the summary card's and the adoption report's queries (no tenant's rows: an
/// empty tenant id, only the query shapes matter) and sends one unauthenticated request through the HTTP pipeline. Failures are logged
/// and ignored: it never stops the API.
/// </summary>
public sealed class StartupWarmup(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, IServer server, TimeProvider clock,
    ILogger<StartupWarmup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource();
        await using (lifetime.ApplicationStarted.Register(() => started.TrySetResult()))
        await using (stoppingToken.Register(() => started.TrySetCanceled()))
        {
            try
            {
                await started.Task;
            }
            catch (TaskCanceledException)
            {
                return;
            }
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(Guid.Empty);
            var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
            var now = clock.GetUtcNow().UtcDateTime;
            await BlueAdminOverviewController.CountsAsync(db, scope.ServiceProvider.GetRequiredService<ISettingsService>(), now, stoppingToken);
            await BlueAdminReportsController.AdoptionAsync(db, now.Date.AddDays(-7), now.Date, stoppingToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Start-up warm-up: the database part failed");
        }

        // The pipeline: routing, the BlueAdmin authentication handler and its key set. An unauthenticated call answers 401, which is enough.
        if (server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault() is { } address
            && Uri.TryCreate(address.Replace("://+", "://localhost").Replace("://*", "://localhost").Replace("://0.0.0.0", "://127.0.0.1").Replace("://[::]", "://127.0.0.1"),
                UriKind.Absolute, out var root))
        {
            try
            {
                using var http = new HttpClient { BaseAddress = root, Timeout = TimeSpan.FromSeconds(30) };
                using var request = new HttpRequestMessage(HttpMethod.Get, "blueadmin/v1/summary");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "warm-up");
                using var _ = await http.SendAsync(request, stoppingToken);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                logger.LogInformation("Start-up warm-up: the HTTP part did not answer ({Message})", e.Message);
            }
        }
        logger.LogInformation("Start-up warm-up done in {Elapsed} ms", watch.ElapsedMilliseconds);
    }
}
