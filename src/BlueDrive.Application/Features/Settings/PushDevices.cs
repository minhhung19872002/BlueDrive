using System.Security.Cryptography;
using System.Text;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Settings;

/// <summary>Which phones this installation can send to (credentials of Google and Apple are set); the app asks for permission only then.</summary>
public interface IPushAvailability
{
    bool Android { get; }
    bool Ios { get; }
}

/// <summary>Has the Worker send a stored notification to one phone (OD-172).</summary>
public interface IPushQueue
{
    void Enqueue(Guid notificationId, Guid deviceId);
}

public sealed record PushAvailabilityDto(bool Android, bool Ios);

public sealed record GetPushAvailabilityQuery : IRequest<PushAvailabilityDto>;

/// <summary>The app on this phone, in this sign-in, receives the person's notifications. Called again whenever the app starts.</summary>
/// <param name="Token">The phone's FCM registration token or APNs device token.</param>
/// <param name="Sandbox">iOS: a build signed for development, reached through Apple's sandbox.</param>
public sealed record RegisterPushDeviceCommand(string Platform, string Token, string Language, bool Sandbox = false) : IRequest<Unit>;

public sealed class RegisterPushDeviceValidator : AbstractValidator<RegisterPushDeviceCommand>
{
    public RegisterPushDeviceValidator()
    {
        RuleFor(x => x.Platform).Must(p => p is PushDevice.Android or PushDevice.Ios);
        RuleFor(x => x.Token).NotEmpty().MaximumLength(1000);
        // An APNs token goes into the address of the call.
        RuleFor(x => x.Token).Matches("^[0-9a-fA-F]+$").When(x => x.Platform == PushDevice.Ios);
        RuleFor(x => x.Language).Must(l => l is "vi" or "en");
    }
}

/// <summary>Stops them for this sign-in (signing out of the app).</summary>
public sealed record RemovePushDeviceCommand : IRequest<Unit>;

public sealed class PushDeviceHandlers(IAppDbContext db, ICurrentUser me, ISensitiveDataProtector pii, IPushAvailability available, TimeProvider clock)
    : IRequestHandler<GetPushAvailabilityQuery, PushAvailabilityDto>, IRequestHandler<RegisterPushDeviceCommand, Unit>, IRequestHandler<RemovePushDeviceCommand, Unit>
{
    public Task<PushAvailabilityDto> Handle(GetPushAvailabilityQuery q, CancellationToken ct) => Task.FromResult(new PushAvailabilityDto(available.Android, available.Ios));

    public async Task<Unit> Handle(RegisterPushDeviceCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var session = me.SignIn?.SessionId ?? throw new ForbiddenException("Chỉ ứng dụng điện thoại đã đăng nhập mới nhận được thông báo đẩy.");
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(cmd.Token)));
        var now = clock.GetUtcNow().UtcDateTime;
        var token = pii.Protect(cmd.Token)!;
        // A phone has one token whoever signs in on it: the row moves to the new person, also from another tenant.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO push_devices (id, tenant_id, user_id, session_id, platform, token, token_hash, language, sandbox, created_at, last_seen_at)
            VALUES ({Guid.CreateVersion7()}, {db.TenantId}, {uid}, {session}, {cmd.Platform}, {token}, {hash}, {cmd.Language}, {cmd.Sandbox}, {now}, {now})
            ON CONFLICT (token_hash) DO UPDATE SET tenant_id = EXCLUDED.tenant_id, user_id = EXCLUDED.user_id, session_id = EXCLUDED.session_id,
                platform = EXCLUDED.platform, token = EXCLUDED.token, language = EXCLUDED.language, sandbox = EXCLUDED.sandbox, last_seen_at = EXCLUDED.last_seen_at
            """, ct);
        // A sign-in is on one phone: its earlier token was replaced.
        await db.PushDevices.Where(d => d.UserId == uid && d.SessionId == session && d.TokenHash != hash).ExecuteDeleteAsync(ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(RemovePushDeviceCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        if (me.SignIn?.SessionId is { } session) await db.PushDevices.Where(d => d.UserId == uid && d.SessionId == session).ExecuteDeleteAsync(ct);
        return Unit.Value;
    }
}
