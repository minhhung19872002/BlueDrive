using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Security;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Infrastructure.Jobs;

/// <summary>
/// Background jobs carry their tenant (docs/chuyen-sang-blueid.md 3.7 "Việc nền", step B7e): a job enqueued in a request or another job
/// records the tenant of that request as the job parameter <see cref="Parameter"/>; <see cref="TenantJobActivator"/> runs it in that tenant.
/// </summary>
public sealed class TenantJobClient(JobStorage storage, IJobFilterProvider filters, ITenantContext tenant) : IBackgroundJobClientV2
{
    public const string Parameter = "tenant";

    private readonly BackgroundJobClient _inner = new(storage, filters);

    public JobStorage Storage => storage;

    public string Create(Job job, IState state) => Create(job, state, new Dictionary<string, object>());

    public string Create(Job job, IState state, IDictionary<string, object> parameters)
    {
        // A request without a tenant cannot start work for "every tenant": it fails here, like any other read or write.
        parameters[Parameter] = tenant.TenantId;
        return _inner.Create(job, state, parameters);
    }

    public bool ChangeState(string jobId, IState state, string expectedState) => _inner.ChangeState(jobId, state, expectedState);
}

/// <summary>
/// Runs each job in a DI scope whose tenant is the one the job was enqueued for. Recurring jobs have no such parameter: they keep the
/// Worker's tenant (the default one, or until step B8 the BlueID tenant BlueDrive serves); B8 runs them tenant by tenant.
/// </summary>
public sealed class TenantJobActivator(IServiceScopeFactory scopes) : JobActivator
{
    public override JobActivatorScope BeginScope(JobActivatorContext context)
    {
        var scope = scopes.CreateScope();
        if (context.GetJobParameter<Guid?>(TenantJobClient.Parameter) is { } tenant && scope.ServiceProvider.GetService<SystemTenantContext>() is { } current)
            current.TenantId = tenant;
        return new Scope(scope);
    }

    public override object ActivateJob(Type jobType) => throw new InvalidOperationException("Jobs are activated in a scope (BeginScope).");

    private sealed class Scope(IServiceScope scope) : JobActivatorScope
    {
        public override object Resolve(Type type) => ActivatorUtilities.GetServiceOrCreateInstance(scope.ServiceProvider, type);

        public override void DisposeScope() => scope.Dispose();
    }
}

/// <summary>
/// A recurring job of every tenant (step B8c-2): on its schedule, the job named by <c>jobType</c> (a class with <c>RunAsync(CancellationToken)</c>)
/// is enqueued once per provisioned, active tenant, in that tenant (the job parameter of <see cref="TenantJobClient"/>). A suspended tenant's
/// jobs stop (docs/chuyen-sang-blueid.md 3.7). Platform jobs (backups) are registered directly.
/// </summary>
public sealed class EveryTenantJob(ITenantStore tenants, IServiceScopeFactory scopes, ILogger<EveryTenantJob> log)
{
    [AutomaticRetry(Attempts = 0)]
    [Queue(HangfireSetup.QueueMaintenance)]
    public async Task<int> RunAsync(string jobType, CancellationToken ct)
    {
        var type = typeof(EveryTenantJob).Assembly.GetType(jobType, throwOnError: true)!;
        var method = type.GetMethod("RunAsync", [typeof(CancellationToken)]) ?? throw new InvalidOperationException($"{jobType} has no RunAsync(CancellationToken).");
        var enqueued = 0;
        foreach (var id in await tenants.ProvisionedAsync(ct))
        {
            if (await tenants.FindAsync(id, ct) is not { Status: TenantStatus.Active }) continue;
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(id);
            // The job's [Queue] picks its queue when the enqueued state is elected.
            scope.ServiceProvider.GetRequiredService<IBackgroundJobClient>().Create(new Job(type, method, CancellationToken.None), new EnqueuedState());
            enqueued++;
        }
        log.LogInformation("Việc định kỳ {Job}: đã xếp cho {Count} tổ chức", type.Name, enqueued);
        return enqueued;
    }
}
