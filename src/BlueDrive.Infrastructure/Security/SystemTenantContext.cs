using BlueDrive.Application.Abstractions;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Infrastructure.Security;

/// <summary>
/// The tenant of a background job (Worker). With the built-in sign-in there is one tenant. With BlueID, until steps B7e/B8 BlueDrive serves
/// one tenant (<c>BlueId:TenantId</c>) and jobs run for it; then each job states its tenant (<see cref="TenantId"/> set before it runs,
/// docs/chuyen-sang-blueid.md 3.7 "Việc nền") — a job without one fails instead of touching every tenant.
/// </summary>
public sealed class SystemTenantContext(IConfiguration config) : ITenantContext, ITenantSwitch
{
    private Guid? _tenant = string.Equals(config["Identity:Mode"], "blueid", StringComparison.OrdinalIgnoreCase)
        ? Tenancy.FromBlueId(config["BlueId:TenantId"])
        : Tenancy.DefaultTenantId;

    public bool HasTenant => _tenant.HasValue;

    public void Use(Guid tenantId) => _tenant = tenantId;

    public Guid TenantId
    {
        get => _tenant ?? throw new MissingTenantException();
        set => _tenant = value;
    }
}
