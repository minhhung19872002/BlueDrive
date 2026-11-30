using System.Security.Claims;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;

namespace BlueDrive.Api.Infrastructure;

public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public Guid? UserId => Guid.TryParse(Principal?.FindFirstValue("sub") ?? Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public string? Username => Principal?.FindFirstValue("preferred_username") ?? Principal?.Identity?.Name;
    public Guid? SessionId => Guid.TryParse(Principal?.FindFirstValue("sid"), out var id) ? id : null;
    public Guid? DeviceId => Guid.TryParse(Principal?.FindFirstValue("did"), out var id) ? id : null;
    public string? Ip => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString();
    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true && UserId.HasValue;
    public Guid RequireUserId() => UserId ?? throw new UnauthorizedException();
}

/// <summary>
/// The tenant of an API request (docs/chuyen-sang-blueid.md 3.7): with BlueID, the <c>tid</c> of the signed-in token or BFF session (the
/// BlueID gate has already refused tenants this installation does not serve); with the built-in sign-in, the one default tenant.
/// </summary>
public sealed class HttpTenantContext(IHttpContextAccessor accessor, IConfiguration config) : ITenantContext
{
    private readonly bool _blueId = BlueIdSetup.Enabled(config);

    private Guid? Current => !_blueId ? Tenancy.DefaultTenantId
        : accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user ? Tenancy.FromBlueId(user.FindFirstValue("tid")) : null;

    public bool HasTenant => Current.HasValue;

    public Guid TenantId => Current ?? throw new MissingTenantException();
}
