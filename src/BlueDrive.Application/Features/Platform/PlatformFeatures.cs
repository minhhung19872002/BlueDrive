using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.Application.Features.Platform;

// Step B8e (docs/chuyen-sang-blueid.md 3.7 "Quản trị"): what the platform's operators see — administrators of the platform tenant. A tenant's
// administrators see nothing of other tenants.

public sealed record PlatformInfoDto(bool Operator);

public sealed record GetPlatformInfoQuery : IRequest<PlatformInfoDto>;

public sealed class GetPlatformInfoHandler(ITenantContext tenant, PlatformTenant platform, ICurrentUser me, IPermissionService perms)
    : IRequestHandler<GetPlatformInfoQuery, PlatformInfoDto>
{
    public async Task<PlatformInfoDto> Handle(GetPlatformInfoQuery q, CancellationToken ct) =>
        new(platform.IsCurrent(tenant) && await perms.HasAsync(me.RequireUserId(), Security.Perm.SettingsView, ct));
}

public sealed record TenantRowDto(Guid Id, string Name, TenantStatus Status, DateTime CreatedAt, DateTime? ProvisionedAt, bool IsPlatform,
    long ActiveUsers, long StorageBytes, string? SitesUrl);

public sealed record ListTenantsQuery : IRequest<IReadOnlyList<TenantRowDto>>;

public sealed class ListTenantsHandler(ITenantContext tenant, PlatformTenant platform, ITenantStore tenants, IServiceScopeFactory scopes, ISiteAddresses addresses)
    : IRequestHandler<ListTenantsQuery, IReadOnlyList<TenantRowDto>>
{
    public async Task<IReadOnlyList<TenantRowDto>> Handle(ListTenantsQuery q, CancellationToken ct)
    {
        // Outside the platform tenant this list does not exist (no hint that other tenants are there).
        if (!platform.IsCurrent(tenant)) throw new NotFoundException("Không tìm thấy trang.");
        var rows = new List<TenantRowDto>();
        foreach (var t in await tenants.ListAsync(ct))
        {
            long users = 0, bytes = 0;
            if (t.Status != TenantStatus.Deleted)
            {
                // Each tenant's counts in its own scope (its tenant filter).
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ITenantSwitch>().Use(t.Id);
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                users = await db.Users.AsNoTracking().LongCountAsync(u => u.IsActive && !u.IsApp, ct);
                bytes = await db.Workspaces.AsNoTracking().SumAsync(w => (long?)w.UsedBytes, ct) ?? 0;
            }
            rows.Add(new TenantRowDto(t.Id, t.Name, t.Status, t.CreatedAt, t.ProvisionedAt, t.Id == platform.Id, users, bytes,
                await addresses.UrlAsync(t.Id, ct)));
        }
        return rows;
    }
}
