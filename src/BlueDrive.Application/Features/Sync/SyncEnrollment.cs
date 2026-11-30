using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Sync;

/// <summary>
/// BlueID mode (docs/chuyen-sang-blueid.md, "Thiết kế B4"): BlueDrive Desktop signs in at BlueID, then enrols its installation here with that
/// token. Same rules as the device part of the former <c>/connect/token</c>: one device per installation (a new sign-in on the same machine
/// reuses its active registration), a new device secret each time (signed remote wipe), the sync policy of the person applies.
/// </summary>
public sealed record EnrollDeviceCommand(string? Name, string? Os, string? AppVersion, string? MachineId) : IRequest<EnrolledDeviceDto>;

/// <param name="DeviceSecret">Shown once; the desktop keeps it in the protected store and checks signed remote-wipe orders with it.</param>
public sealed record EnrolledDeviceDto(Guid DeviceId, string DeviceSecret);

public sealed class EnrollDeviceHandler(IAppDbContext db, ICurrentUser me, ITokenService tokens, SyncPolicyService policy, ISensitiveDataProtector pii,
    IAuditLogger audit, TimeProvider clock) : IRequestHandler<EnrollDeviceCommand, EnrolledDeviceDto>
{
    public async Task<EnrolledDeviceDto> Handle(EnrollDeviceCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        await policy.EnsureAllowedAsync(uid, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var machineHash = string.IsNullOrWhiteSpace(cmd.MachineId) ? null : tokens.HashToken(cmd.MachineId.Trim());
        var dev = machineHash is null ? null
            : await db.Devices.FirstOrDefaultAsync(d => d.UserId == uid && d.MachineIdHash == machineHash && d.Status == DeviceStatus.Active, ct);
        if (dev is null)
        {
            dev = new SyncDevice { UserId = uid, MachineIdHash = machineHash, CreatedAt = now };
            db.Devices.Add(dev);
        }
        dev.Name = Trim(cmd.Name, 200) ?? "Máy tính";
        dev.Os = Trim(cmd.Os, 200) ?? "";
        dev.AppVersion = Trim(cmd.AppVersion, 50) ?? "";
        dev.LastSeenAt = now;
        dev.LastIp = me.Ip;
        var secret = tokens.GenerateOpaqueToken(32);
        dev.SecretProtected = pii.Protect(secret);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Login, Detail: new { device = $"BlueDrive Desktop – {dev.Name}", deviceId = dev.Id, source = "desktop_sync" }), ct);
        return new EnrolledDeviceDto(dev.Id, secret);
    }

    private static string? Trim(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, max)];
}
