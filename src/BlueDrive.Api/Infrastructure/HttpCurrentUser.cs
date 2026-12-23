using System.Security.Claims;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;

namespace BlueDrive.Api.Infrastructure;

public sealed class HttpCurrentUser(IHttpContextAccessor accessor, IConfiguration config, TimeProvider clock) : ICurrentUser, IActingUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;
    private Guid? _actingFor;

    public void ActAs(Guid userId) => _actingFor = userId;

    public Guid? UserId => _actingFor ?? (Guid.TryParse(Principal?.FindFirstValue("sub") ?? Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null);
    public string? Username => Principal?.FindFirstValue("preferred_username") ?? Principal?.Identity?.Name;
    public Guid? DeviceId => Guid.TryParse(Principal?.FindFirstValue("did"), out var id) ? id : null;
    public string? ActingClient => BlueIdSetup.ActingClient(Principal);
    // Not for a token acting for the person: another product, or a support session of the platform operator.
    public SignInInfo? SignIn => !_actingFor.HasValue && Principal?.FindFirst("act") is null && Principal?.FindFirstValue("sid") is { Length: > 0 } sid
                                 && long.TryParse(Principal.FindFirstValue("auth_time"), out var at)
        ? new SignInInfo(sid, Principal.FindFirstValue("acr"), DateTimeOffset.FromUnixTimeSeconds(at).UtcDateTime) : null;
    /// <summary>
    /// The web keeps the claims of its sign-in for as long as its cookie lives, and BlueID vouches for a device for 7 days (contract 8.7):
    /// an older answer is no answer.
    /// </summary>
    public bool? ManagedDevice => bool.TryParse(Principal?.FindFirstValue("managed_device"), out var managed)
                                  && long.TryParse(Principal!.FindFirstValue("iat"), out var iat)
                                  && clock.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(iat) < TimeSpan.FromDays(7) ? managed : null;
    public bool OnUnmanagedDevice => !_actingFor.HasValue && UserId.HasValue && Principal?.FindFirstValue("idtyp") != "app" && ManagedDevice != true
                                     && !config.GetValue(UnmanagedDevices.DisabledKey, false);
    public string? Ip => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString();
    public bool IsAuthenticated => _actingFor.HasValue || (Principal?.Identity?.IsAuthenticated == true && UserId.HasValue);
    public Guid RequireUserId() => UserId ?? throw new UnauthorizedException();
}

/// <summary>
/// The tenant of an API request (docs/chuyen-sang-blueid.md 3.7): with BlueID, the <c>tid</c> of the signed-in token or BFF session (the
/// BlueID gate has already refused tenants this installation does not serve); with the built-in sign-in, the one default tenant.
/// Until step B8 BlueDrive serves one BlueID tenant (<c>BlueId:TenantId</c>): requests without a person (public links, content tickets,
/// ONLYOFFICE callbacks, BlueID's own calls) and start-up work belong to it. B8 resolves those from the object they name instead.
/// </summary>
public sealed class HttpTenantContext(IHttpContextAccessor accessor, IConfiguration config) : ITenantContext, ITenantSwitch
{
    private readonly Guid? _served = Tenancy.FromBlueId(config["BlueId:TenantId"]);
    private Guid? _chosen;

    // A tenant chosen by platform code (ITenantSwitch), else the signed-in tid, else (until B8c-2 resolves them from the object they name)
    // the configured tenant for requests without a person.
    private Guid? Current => _chosen
        ?? (accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user && user.FindFirstValue("tid") is { } tid ? Tenancy.FromBlueId(tid) : _served);

    public void Use(Guid tenantId) => _chosen = tenantId;

    public bool HasTenant => Current.HasValue;

    public Guid TenantId => Current ?? throw new MissingTenantException();
}
