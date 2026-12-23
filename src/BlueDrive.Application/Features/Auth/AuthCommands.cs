using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Monitoring;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Auth;

/// <param name="WebOnlyDevice">OD-086: this device is not the organisation's, which allows only the web there, without downloading.</param>
public sealed record UserProfileDto(
    Guid Id, string Username, string FullName, string? Email, string? Phone, Guid? OrganizationId, string? OrganizationName,
    string? Position, Guid? AvatarFileId, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions,
    long QuotaBytes, long UsedBytes, DateTime? LastLoginAt, Guid? PersonalWorkspaceId, bool IsGuest = false, bool WebOnlyDevice = false);

public static class AuthHelpers
{
    public static async Task<UserProfileDto> BuildProfileAsync(IAppDbContext db, IPermissionService perms, ISensitiveDataProtector pii, Guid userId, CancellationToken ct)
    {
        var u = await db.Users.AsNoTracking().Include(x => x.Organization).FirstOrDefaultAsync(x => x.Id == userId, ct) ?? throw new UnauthorizedException();
        var roles = await db.UserRoles.Where(r => r.UserId == userId).Select(r => r.Role!.Name).ToListAsync(ct);
        var permissions = await perms.GetPermissionsAsync(userId, ct);
        var personalWs = await db.Workspaces.Where(w => w.OwnerId == userId && w.Type == WorkspaceType.Personal).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);
        return new UserProfileDto(u.Id, u.Username, u.FullName, pii.Unprotect(u.Email), pii.Unprotect(u.Phone), u.OrganizationId, u.Organization?.Name,
            u.Position, u.AvatarFileId, roles, permissions.OrderBy(p => p).ToList(), u.QuotaBytes, u.UsedBytes, u.LastLoginAt, personalWs, u.IsGuest);
    }
}

// ---------- Refresh (rotation + reuse detection + idle timeout) ----------
// ---------- Me ----------
public sealed record GetMeQuery : IRequest<UserProfileDto>;

public sealed class GetMeHandler(IAppDbContext db, ICurrentUser user, IPermissionService perms, ISensitiveDataProtector pii, Access.DevicePolicy devices) : IRequestHandler<GetMeQuery, UserProfileDto>
{
    public async Task<UserProfileDto> Handle(GetMeQuery q, CancellationToken ct) => await AuthHelpers.BuildProfileAsync(db, perms, pii, user.RequireUserId(), ct)
        with { WebOnlyDevice = await devices.OrganizationAsync(ct) == UnmanagedDeviceAccess.WebOnly };
}

// ---------- Forgot / reset password ----------
