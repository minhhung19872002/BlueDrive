using BlueDrive.Application.Abstractions;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Infrastructure.Security;

/// <summary>
/// The tenant of a background job (Worker). With the built-in sign-in there is one tenant; with BlueID a job states its tenant
/// (<see cref="TenantId"/> set before it runs, docs/chuyen-sang-blueid.md 3.7 "Việc nền") — a job without one fails instead of touching every tenant.
/// </summary>
public sealed class SystemTenantContext(IConfiguration config) : ITenantContext
{
    private Guid? _tenant = string.Equals(config["Identity:Mode"], "blueid", StringComparison.OrdinalIgnoreCase) ? null : Tenancy.DefaultTenantId;

    public bool HasTenant => _tenant.HasValue;

    public Guid TenantId
    {
        get => _tenant ?? throw new MissingTenantException();
        set => _tenant = value;
    }
}
