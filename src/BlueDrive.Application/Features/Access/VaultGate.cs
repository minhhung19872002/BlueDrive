using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Access;

/// <summary>
/// OD-013: whether a person's Personal Vault is open for this request. It opens per sign-in session, after a two-step sign-in made for it
/// (<see cref="Storage.OpenVaultCommand"/>), and closes by itself. Whoever has no such session — the desktop app, WebDAV links, app tokens,
/// the Worker — always finds it closed.
/// </summary>
public interface IVaultGate
{
    Task<bool> IsOpenAsync(Guid userId, CancellationToken ct = default);

    /// <summary>The person's vault when they have one and it is closed: what lists leave out.</summary>
    Task<Guid?> ClosedAsync(Guid userId, CancellationToken ct = default);

    /// <summary>For requests whose own token was given while the vault was open (an online editor reading and saving its document).</summary>
    void OpenForRequest(Guid userId);

    /// <summary>For signed addresses, which are read without a session of their own: they work while the session that got them has the vault open.</summary>
    void ReadAs(Guid userId, string sessionId);

    /// <summary>This request touched something in a vault: its answer must not stay in the browser's cache.</summary>
    bool Used { get; }
}

public sealed class VaultGate(IAppDbContext db, ICurrentUser me, TimeProvider clock) : IVaultGate
{
    private Guid? _granted;
    private (Guid User, string Session)? _ticket;
    private bool? _open;

    public bool Used { get; private set; }

    public void OpenForRequest(Guid userId) => _granted = userId;

    public void ReadAs(Guid userId, string sessionId) => _ticket = (userId, sessionId);

    public async Task<bool> IsOpenAsync(Guid userId, CancellationToken ct = default)
    {
        Used = true;
        if (_granted == userId) return true;
        var session = _ticket is { } t && t.User == userId ? t.Session : me.UserId == userId ? me.SignIn?.SessionId : null;
        if (session is null) return false;
        var now = clock.GetUtcNow().UtcDateTime;
        return _open ??= await db.VaultSessions.AnyAsync(s => s.UserId == userId && s.SessionId == session && s.ExpiresAt > now, ct);
    }

    public async Task<Guid?> ClosedAsync(Guid userId, CancellationToken ct = default)
    {
        var vault = await db.Workspaces.AsNoTracking().Where(w => w.OwnerId == userId && w.Type == WorkspaceType.Vault).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);
        if (vault is null) return null;
        var used = Used;
        var open = await IsOpenAsync(userId, ct);
        Used = used; // looking for what to leave out is not touching it
        return open ? null : vault;
    }
}
