using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.Infrastructure.Jobs;

public static class HangfireSetup
{
    public const string QueueDefault = "default", QueueScan = "scan", QueueMedia = "media", QueueReports = "reports", QueueMaintenance = "maintenance", QueueMigration = "migration", QueueOcr = "ocr";

    /// <summary>Registers Hangfire with PostgreSQL storage. API enqueues only; the Worker runs the server.</summary>
    public static IServiceCollection AddBlueDriveHangfire(this IServiceCollection services, IConfiguration config, bool runServer)
    {
        var cs = config.GetConnectionString("Default")!;
        var options = new PostgreSqlStorageOptions
        {
            SchemaName = "hangfire",
            PrepareSchemaIfNecessary = true,
            QueuePollInterval = TimeSpan.FromSeconds(2),
        };
        // The storage of this host, registered before AddHangfire (which only adds one when missing): Hangfire's global
        // JobStorage.Current is shared by every host of a process, so with several hosts (the test factories) the last one built wins and
        // the others enqueue into — and read statistics from — its database, failing once it stops ("connection refused",
        // "unexpected postmaster exit", seen on CI 2026-11-30).
        services.AddSingleton<JobStorage>(_ => new PostgreSqlStorage(new Hangfire.PostgreSql.Factories.NpgsqlConnectionFactory(cs, options), options));
        // Jobs run in the tenant they were enqueued for (step B7e); also registered before AddHangfire.
        services.AddSingleton<JobActivator>(sp => new TenantJobActivator(sp.GetRequiredService<IServiceScopeFactory>()));
        services.AddHangfire((sp, c) => c
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseStorage(sp.GetRequiredService<JobStorage>())
            .UseActivator(sp.GetRequiredService<JobActivator>()));
        // Every job enqueued by the application records the tenant of the request or job that enqueued it.
        services.AddScoped<IBackgroundJobClient>(sp => new TenantJobClient(sp.GetRequiredService<JobStorage>(),
            sp.GetRequiredService<Hangfire.Common.IJobFilterProvider>(), sp.GetRequiredService<BlueDrive.Application.Abstractions.ITenantContext>()));
        if (runServer)
        {
            services.AddHangfireServer(o =>
            {
                o.ServerName = $"worker-{Environment.MachineName}";
                o.Queues = [QueueDefault, QueueMedia, QueueReports, QueueMaintenance, QueueMigration];
                o.WorkerCount = config.GetValue("Worker:Concurrency", Math.Max(2, Environment.ProcessorCount / 2));
            });
            // Malware scans get their own workers: they gate downloads by other users, and are quick next to thumbnails.
            services.AddHangfireServer(o =>
            {
                o.ServerName = $"scan-{Environment.MachineName}";
                o.Queues = [QueueScan];
                o.WorkerCount = config.GetValue("Worker:ScanConcurrency", 2);
            });
            // One picture at a time, away from the queues people wait for.
            services.AddHangfireServer(o =>
            {
                o.ServerName = $"ocr-{Environment.MachineName}";
                o.Queues = [QueueOcr];
                o.WorkerCount = 1;
            });
        }
        return services;
    }
}

/// <summary>Implemented by modules that own recurring Hangfire jobs; invoked by the Worker at startup.</summary>
public interface IRecurringJobRegistration
{
    Task RegisterAsync(CancellationToken ct);
}
