using BlueDrive.Application.Abstractions;
using BlueDrive.Infrastructure.Security;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.Extensions.DependencyInjection;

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
