using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Users;

// Step B3 (BlueID): people, groups and units come from BlueID; what BlueDrive still decides is which BlueDrive roles they have.

/// <param name="Reserved">Role codes BlueDrive does not give by hand (BlueID mode: the administrator roles follow Drive.Admin / Site.Admin).</param>
public sealed record SetGroupRolesCommand(Guid GroupId, IReadOnlyList<Guid> RoleIds, IReadOnlyList<string>? Reserved = null) : IRequest<Unit>;

/// <param name="Reserved">Role codes left as they are (BlueID mode: given and taken by BlueID roles); asking for one is refused.</param>
public sealed record SetUserRolesCommand(Guid UserId, IReadOnlyList<Guid> RoleIds, IReadOnlyList<string>? Reserved = null) : IRequest<Unit>;

public sealed record GroupRolesQuery(Guid GroupId) : IRequest<IReadOnlyList<Guid>>;

public sealed class RoleAssignmentHandlers(IAppDbContext db, IPermissionService perms, IAuditLogger audit)
    : IRequestHandler<SetGroupRolesCommand, Unit>, IRequestHandler<SetUserRolesCommand, Unit>, IRequestHandler<GroupRolesQuery, IReadOnlyList<Guid>>
{
    public async Task<IReadOnlyList<Guid>> Handle(GroupRolesQuery q, CancellationToken ct)
    {
        if (!await db.UserGroups.AnyAsync(g => g.Id == q.GroupId, ct)) throw new NotFoundException("Không tìm thấy nhóm người dùng.");
        return await db.GroupRoles.Where(r => r.GroupId == q.GroupId).Select(r => r.RoleId).ToListAsync(ct);
    }

    public async Task<Unit> Handle(SetGroupRolesCommand cmd, CancellationToken ct)
    {
        var group = await db.UserGroups.FirstOrDefaultAsync(g => g.Id == cmd.GroupId, ct) ?? throw new NotFoundException("Không tìm thấy nhóm người dùng.");
        if (group.Collaboration && cmd.RoleIds.Count > 0)
            throw new AppException("Không gán vai trò cho nhóm cộng tác: chủ nhóm tự thêm người vào nhóm. Hãy dùng nhóm bảo mật.");
        var wanted = await ValidAsync(cmd.RoleIds, cmd.Reserved, ct);
        var current = await db.GroupRoles.Where(r => r.GroupId == group.Id).ToListAsync(ct);
        foreach (var r in current.Where(r => !wanted.Contains(r.RoleId))) db.GroupRoles.Remove(r);
        foreach (var id in wanted.Where(id => current.All(r => r.RoleId != id))) db.GroupRoles.Add(new GroupRole { GroupId = group.Id, RoleId = id });
        await db.SaveChangesAsync(ct);
        perms.Invalidate();
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceName: $"Vai trò của nhóm {group.Name}",
            Detail: new { entity = "user_group", id = group.Id, roles = wanted }), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(SetUserRolesCommand cmd, CancellationToken ct)
    {
        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == cmd.UserId, ct) ?? throw new NotFoundException("Không tìm thấy người dùng.");
        var wanted = await ValidAsync(cmd.RoleIds, cmd.Reserved, ct);
        var reserved = await ReservedIdsAsync(cmd.Reserved, ct);
        user.UserRoles.RemoveAll(r => !reserved.Contains(r.RoleId) && !wanted.Contains(r.RoleId));
        foreach (var id in wanted.Where(id => user.UserRoles.All(r => r.RoleId != id))) user.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = id });
        await db.SaveChangesAsync(ct);
        perms.Invalidate();
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceName: $"Vai trò của {user.FullName}", Detail: new { entity = "user", id = user.Id, roles = wanted }), ct);
        return Unit.Value;
    }

    private async Task<HashSet<Guid>> ValidAsync(IReadOnlyList<Guid> ids, IReadOnlyList<string>? reserved, CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => new { r.Id, r.Code }).ToListAsync(ct);
        if (reserved is { Count: > 0 } && roles.FirstOrDefault(r => reserved.Contains(r.Code)) is { } held)
            throw new AppException($"Vai trò '{held.Code}' do BlueID quyết định (vai trò ứng dụng Drive.Admin / Site.Admin ở cổng BlueID), không gán ở đây.");
        return roles.Select(r => r.Id).ToHashSet();
    }

    private async Task<HashSet<Guid>> ReservedIdsAsync(IReadOnlyList<string>? reserved, CancellationToken ct) =>
        reserved is { Count: > 0 } ? (await db.Roles.AsNoTracking().Where(r => reserved.Contains(r.Code)).Select(r => r.Id).ToListAsync(ct)).ToHashSet() : [];
}
