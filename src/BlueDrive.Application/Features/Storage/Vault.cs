using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

/// <param name="WorkspaceId">Null until the person sets their vault up.</param>
/// <param name="ExpiresAt">When it closes by itself, while it is open in this session.</param>
public sealed record VaultDto(Guid? WorkspaceId, bool Open, DateTime? ExpiresAt);

public sealed record GetVaultQuery : IRequest<VaultDto>;

/// <summary>Opens the vault in this session; the first time it is made. Refused (<see cref="ErrorCodes.VaultSignIn"/>) without a fresh two-step sign-in.</summary>
public sealed record OpenVaultCommand : IRequest<VaultDto>;

/// <summary>The person is still working in the open vault: its time starts again.</summary>
public sealed record ExtendVaultCommand : IRequest<VaultDto>;

/// <summary>Closes the vault in every session of the person, or only in this one (<paramref name="Here"/>: a phone that was put away).</summary>
public sealed record LockVaultCommand(bool Here = false) : IRequest<VaultDto>;

/// <summary>
/// OD-013 Personal Vault: a second drive of the person (<see cref="WorkspaceType.Vault"/>) that only opens after they signed in again with two
/// steps, and closes after <see cref="OpenFor"/> without activity. Its files count in the quota of their own drive.
/// </summary>
public sealed class VaultHandlers(IAppDbContext db, ICurrentUser me, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<GetVaultQuery, VaultDto>, IRequestHandler<OpenVaultCommand, VaultDto>, IRequestHandler<ExtendVaultCommand, VaultDto>,
      IRequestHandler<LockVaultCommand, VaultDto>
{
    public const string Name = "Kho cá nhân";

    /// <summary>Like OneDrive on the web: it locks after 20 minutes without activity.</summary>
    public static readonly TimeSpan OpenFor = TimeSpan.FromMinutes(20);

    /// <summary>How long after signing in the vault may be opened with that sign-in.</summary>
    public static readonly TimeSpan SignInFor = TimeSpan.FromMinutes(5);

    private static readonly string[] TwoSteps = ["urn:blueid:acr:mfa", "urn:blueid:acr:phr"];

    public async Task<VaultDto> Handle(GetVaultQuery q, CancellationToken ct) => await StateAsync(me.RequireUserId(), ct);

    public async Task<VaultDto> Handle(OpenVaultCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var state = await StateAsync(uid, ct);
        if (state.Open) return state;
        var now = clock.GetUtcNow().UtcDateTime;
        var row = me.SignIn is { } s ? await db.VaultSessions.FirstOrDefaultAsync(x => x.UserId == uid && x.SessionId == s.SessionId, ct) : null;
        // One sign-in opens the vault once: after locking it, the same sign-in does not open it again.
        if (me.SignIn is not { } signIn || !TwoSteps.Contains(signIn.Assurance) || signIn.At < now - SignInFor || (row is not null && signIn.At <= row.SignedInAt))
            throw new AppException("Hãy đăng nhập lại bằng hai bước để mở Kho cá nhân.", 403) { Code = ErrorCodes.VaultSignIn };
        var created = state.WorkspaceId is null;
        var id = state.WorkspaceId ?? await CreateAsync(uid, ct);
        await db.VaultSessions.Where(x => x.UserId == uid && x.ExpiresAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        if (row is null) db.VaultSessions.Add(row = new VaultSession { UserId = uid, SessionId = signIn.SessionId });
        row.SignedInAt = signIn.At;
        row.ExpiresAt = now + OpenFor;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(created ? AuditAction.Create : AuditAction.View, ResourceType.Workspace, id, Name, id, new { vault = "opened" }), ct);
        return new VaultDto(id, true, row.ExpiresAt);
    }

    public async Task<VaultDto> Handle(ExtendVaultCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var now = clock.GetUtcNow().UtcDateTime;
        if (me.SignIn is { } s)
            await db.VaultSessions.Where(x => x.UserId == uid && x.SessionId == s.SessionId && x.ExpiresAt > now)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.ExpiresAt, now + OpenFor), ct);
        return await StateAsync(uid, ct);
    }

    public async Task<VaultDto> Handle(LockVaultCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var now = clock.GetUtcNow().UtcDateTime;
        var session = me.SignIn?.SessionId;
        var closed = await db.VaultSessions.Where(x => x.UserId == uid && x.ExpiresAt > now && (!cmd.Here || x.SessionId == session)).ExecuteUpdateAsync(u => u.SetProperty(x => x.ExpiresAt, now), ct);
        var state = await StateAsync(uid, ct);
        if (closed > 0 && state.WorkspaceId is { } id)
            await audit.LogAsync(new AuditEntry(AuditAction.View, ResourceType.Workspace, id, Name, id, new { vault = "locked" }), ct);
        return state;
    }

    private async Task<VaultDto> StateAsync(Guid uid, CancellationToken ct)
    {
        var id = await db.Workspaces.AsNoTracking().Where(w => w.OwnerId == uid && w.Type == WorkspaceType.Vault).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);
        if (id is null || me.SignIn is not { } s) return new VaultDto(id, false, null);
        var now = clock.GetUtcNow().UtcDateTime;
        var until = await db.VaultSessions.AsNoTracking().Where(x => x.UserId == uid && x.SessionId == s.SessionId && x.ExpiresAt > now)
            .Select(x => (DateTime?)x.ExpiresAt).FirstOrDefaultAsync(ct);
        return new VaultDto(id, until is not null, until);
    }

    private async Task<Guid> CreateAsync(Guid uid, CancellationToken ct)
    {
        var drive = await db.Workspaces.AsNoTracking().FirstOrDefaultAsync(w => w.OwnerId == uid && w.Type == WorkspaceType.Personal, ct)
                    ?? throw new ForbiddenException("Tài khoản này không có Tài liệu của tôi nên không có Kho cá nhân.");
        // No quota of its own: QuotaService counts its files on the personal drive.
        var vault = new Workspace { Name = Name, OwnerId = uid, OrganizationId = drive.OrganizationId, Type = WorkspaceType.Vault, AllowSync = false };
        vault.Members.Add(new WorkspaceMember { WorkspaceId = vault.Id, UserId = uid, MemberRole = WorkspaceMemberRole.Owner, AddedAt = clock.GetUtcNow().UtcDateTime });
        db.Workspaces.Add(vault);
        await db.SaveChangesAsync(ct);
        return vault.Id;
    }
}

public static class VaultRules
{
    /// <summary>Something others can reach does not go into the vault: its sharing has to stop first (inside, nothing is shared).</summary>
    public static async Task EnsureNotSharedAsync(IAppDbContext db, Access.AclEditor acl, Guid itemId, Guid ownerId, DateTime now, CancellationToken ct)
    {
        var node = await db.Securables.FirstOrDefaultAsync(s => s.Id == itemId, ct);
        if (node is null) return;
        var scopes = await acl.UniqueScopesUnderAsync(node, ct);
        if (await db.AclEntries.AnyAsync(e => scopes.Contains(e.ScopeId) && e.Source != AclSource.SpaceDefault && e.PrincipalId != ownerId
                                              && (e.ExpiresAt == null || e.ExpiresAt > now), ct))
            throw new AppException($"\"{node.Name}\" đang được chia sẻ. Hãy ngừng chia sẻ trước khi đưa vào Kho cá nhân.", 409);
    }
}
