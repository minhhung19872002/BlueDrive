using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sharing;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Features.Workspaces;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Users;

/// <summary>What moving a leaver's personal drive did.</summary>
public sealed record DriveMove(Guid? SourceId, Guid TargetId, int Files, string? FolderName);

/// <summary>
/// The steps of a person leaving (spec 8.3), one at a time: used by BlueDrive's own offboarding page (all of them in one go) and by the BlueAdmin
/// contract (section 6, the steps the administrator ticks).
/// </summary>
public sealed class OffboardingSteps(IAppDbContext db, ISettingsService settings, MoveItemsHandler mover, LinkModel links, AclEditor acl, TimeProvider clock)
{
    /// <summary>The drive goes into "Dữ liệu từ &lt;tên&gt;" in the recipient's drive, every share kept (the move keeps own permissions).</summary>
    public async Task<DriveMove> MoveDriveAsync(Guid adminId, User user, User recipient, CancellationToken ct)
    {
        var source = await db.Workspaces.FirstOrDefaultAsync(w => w.OwnerId == user.Id && w.Type == WorkspaceType.Personal, ct);
        var target = await WorkspaceProvisioning.EnsurePersonalWorkspaceAsync(db, settings, recipient, ct);
        await db.SaveChangesAsync(ct);
        if (source is null) return new DriveMove(null, target.Id, 0, null);
        // Two queries: EF cannot translate Concat after projecting into a record constructor.
        var top = (await db.Folders.Where(f => f.WorkspaceId == source.Id && f.ParentId == null && !f.IsDeleted).Select(f => f.Id).ToListAsync(ct)).Select(id => new ItemRef("folder", id))
            .Concat((await db.Files.Where(f => f.WorkspaceId == source.Id && f.FolderId == null && !f.IsDeleted).Select(f => f.Id).ToListAsync(ct)).Select(id => new ItemRef("file", id))).ToList();
        var files = await db.Files.CountAsync(f => f.WorkspaceId == source.Id && !f.IsDeleted, ct);
        var folder = new Folder { WorkspaceId = target.Id, Name = await StorageNames.UniqueFolderNameAsync(db, target.Id, null, $"Dữ liệu từ {user.FullName}", null, ct) };
        folder.Path = StorageNames.FolderPath(null, folder.Id);
        db.Folders.Add(folder);
        await db.SaveChangesAsync(ct);
        if (top.Count > 0) await mover.MoveAsync(adminId, new MoveItemsCommand(top, target.Id, folder.Id), trusted: true, ct);
        // The organisation keeps what was in the person's vault too (OD-013): next to the rest, in a folder of its own.
        if (await db.Workspaces.AsNoTracking().Where(w => w.OwnerId == user.Id && w.Type == WorkspaceType.Vault).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct) is { } vault)
        {
            var kept = (await db.Folders.Where(f => f.WorkspaceId == vault && f.ParentId == null && !f.IsDeleted).Select(f => f.Id).ToListAsync(ct)).Select(id => new ItemRef("folder", id))
                .Concat((await db.Files.Where(f => f.WorkspaceId == vault && f.FolderId == null && !f.IsDeleted).Select(f => f.Id).ToListAsync(ct)).Select(id => new ItemRef("file", id))).ToList();
            if (kept.Count > 0)
            {
                files += await db.Files.CountAsync(f => f.WorkspaceId == vault && !f.IsDeleted, ct);
                var inside = new Folder { WorkspaceId = target.Id, ParentId = folder.Id, Name = await StorageNames.UniqueFolderNameAsync(db, target.Id, folder.Id, VaultHandlers.Name, null, ct) };
                inside.Path = StorageNames.FolderPath(folder, inside.Id);
                db.Folders.Add(inside);
                await db.SaveChangesAsync(ct);
                await mover.MoveAsync(adminId, new MoveItemsCommand(kept, target.Id, inside.Id), trusted: true, ct);
            }
        }
        return new DriveMove(source.Id, target.Id, files, folder.Name);
    }

    /// <summary>The sharing links the person made that still work: revoked. Returns how many.</summary>
    public async Task<int> RevokeLinksAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var userLinks = await db.ShareLinks.Where(l => l.CreatedBy == userId && !l.IsRevoked && (l.ExpiresAt == null || l.ExpiresAt > now)).ToListAsync(ct);
        foreach (var l in userLinks)
        {
            l.IsRevoked = true;
            await links.RevokeAsync(l, ct);
        }
        await db.SaveChangesAsync(ct);
        return userLinks.Count;
    }

    public Task<int> ActiveLinksAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return db.ShareLinks.CountAsync(l => l.CreatedBy == userId && !l.IsRevoked && (l.ExpiresAt == null || l.ExpiresAt > now), ct);
    }

    /// <summary>
    /// Sites and Spaces the person owns (the primary owner, or an Owner/Manager member) get the recipient as an owner; the primary owner
    /// becomes the recipient. Returns the Spaces changed (the caller runs the permission projection).
    /// </summary>
    public async Task<List<Guid>> TransferOwnershipAsync(User user, User recipient, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var owned = await OwnedSpacesAsync(user.Id, ct);
        foreach (var id in owned)
        {
            var ws = await db.Workspaces.FirstAsync(w => w.Id == id, ct);
            if (ws.OwnerId == user.Id)
            {
                ws.OwnerId = recipient.Id;
                await Lists.PersonalLists.ReleaseAsync(db, ws.Id, ct);
            }
            var member = await db.WorkspaceMembers.FirstOrDefaultAsync(m => m.WorkspaceId == id && m.UserId == recipient.Id, ct);
            if (member is null) db.WorkspaceMembers.Add(new WorkspaceMember { WorkspaceId = id, UserId = recipient.Id, MemberRole = WorkspaceMemberRole.Owner, AddedAt = now });
            else member.MemberRole = WorkspaceMemberRole.Owner;
        }
        await db.SaveChangesAsync(ct);
        return owned;
    }

    /// <summary>Sites and Spaces (not personal drives, not deleted) the person owns.</summary>
    public async Task<List<Guid>> OwnedSpacesAsync(Guid userId, CancellationToken ct) =>
        await db.Workspaces.AsNoTracking()
            .Where(w => w.Type != WorkspaceType.Personal && w.Type != WorkspaceType.Vault && w.Status != SpaceStatus.Deleted
                && (w.OwnerId == userId || db.WorkspaceMembers.Any(m => m.WorkspaceId == w.Id && m.UserId == userId && SiteOwners.Roles.Contains(m.MemberRole))))
            .Select(w => w.Id).ToListAsync(ct);

    /// <summary>
    /// The recipient manages the person's drive until <paramref name="until"/> (the root and every place below it with its own permissions),
    /// like an emergency access that expires by itself. Returns false when the person has no drive.
    /// </summary>
    public async Task<bool> GrantDriveAccessAsync(Guid adminId, User user, User recipient, DateTime until, CancellationToken ct)
    {
        var drive = await db.Workspaces.AsNoTracking().Where(w => w.OwnerId == user.Id && w.Type == WorkspaceType.Personal).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);
        if (drive is null) return false;
        var root = await db.Securables.FirstOrDefaultAsync(s => s.Id == drive, ct);
        if (root is null) return false;
        var scopes = new List<Guid> { root.Id };
        scopes.AddRange((await acl.UniqueScopesUnderAsync(root, ct)).Where(id => id != root.Id));
        foreach (var scope in scopes)
            await acl.GrantAsync(scope, PrincipalKind.User, recipient.Id, SystemLevels.ContentManager, until, adminId, ct, $"Bàn giao khi nghỉ việc: {user.FullName}");
        return true;
    }
}

/// <summary>Queues a BlueAdmin operation for the Worker (Hangfire), carrying the tenant.</summary>
public interface IAdminOperationQueue
{
    void Enqueue(Guid operationId);
}

/// <summary>One offboarding step of a BlueAdmin request: the step, the recipient (a person of the tenant), days of access.</summary>
public sealed record OffboardingStepRequest(string Id, Guid? Recipient, int? Days);

/// <summary>A step's outcome as the contract reports it: status and a message key with its arguments (translated when read).</summary>
public sealed record OffboardingStepResult(string Id, string Status, string MessageKey, Dictionary<string, string>? Args = null);

/// <summary>Runs the steps of an <see cref="AdminOperation"/> (offboarding): in the request or in the Worker for long steps.</summary>
public sealed record RunAdminOperationCommand(Guid OperationId) : IRequest<AdminOperation>;

public sealed class RunAdminOperationHandler(IAppDbContext db, OffboardingSteps steps, PermissionProjection projection, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<RunAdminOperationCommand, AdminOperation>
{
    public const string TransferFiles = "transferFiles", GrantDriveAccess = "grantDriveAccess", TransferOwnership = "transferSiteOwnership", RevokeLinks = "revokeSharingLinks";

    public async Task<AdminOperation> Handle(RunAdminOperationCommand cmd, CancellationToken ct)
    {
        var op = await db.AdminOperations.FirstOrDefaultAsync(o => o.Id == cmd.OperationId, ct) ?? throw new NotFoundException("Không tìm thấy thao tác.");
        if (op.Status != "RUNNING") return op;
        var requested = JsonSerializer.Deserialize<List<OffboardingStepRequest>>(op.RequestJson, Json) ?? [];
        var results = JsonSerializer.Deserialize<List<OffboardingStepResult>>(op.ResultsJson, Json) ?? [];
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == op.SubjectId, ct);
        var admin = await db.Users.AsNoTracking().Where(u => u.Id == op.RequestedBy).Select(u => u.Username).FirstOrDefaultAsync(ct);
        var touchedSpaces = new List<Guid>();
        var touchedUsers = new List<Guid> { op.SubjectId };

        for (var i = 0; i < requested.Count; i++)
        {
            var step = requested[i];
            if (results.Any(r => r.Id == step.Id && r.Status != "RUNNING")) continue; // done before a retry of the job
            OffboardingStepResult result;
            try
            {
                result = await RunAsync(op, step, user, admin, touchedSpaces, touchedUsers, ct);
            }
            catch (AppException e)
            {
                result = new OffboardingStepResult(step.Id, "FAILED", "drive.off.result.failed", new() { ["reason"] = e.Message });
            }
            results.RemoveAll(r => r.Id == step.Id);
            results.Add(result);
            op.ResultsJson = JsonSerializer.Serialize(results, Json);
            op.Progress = (i + 1) * 100 / Math.Max(1, requested.Count);
            op.UpdatedAt = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
        if (touchedSpaces.Count > 0 || touchedUsers.Count > 1)
            await projection.ProjectAsync(touchedSpaces.Distinct().ToList(), touchedUsers.Distinct().ToList(), ct);

        var failed = results.Count(r => r.Status == "FAILED");
        op.Status = failed == 0 ? "SUCCEEDED" : failed == results.Count ? "FAILED" : "PARTIAL";
        op.Progress = 100;
        op.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return op;
    }

    private async Task<OffboardingStepResult> RunAsync(AdminOperation op, OffboardingStepRequest step, User? user, string? admin, List<Guid> spaces, List<Guid> users,
        CancellationToken ct)
    {
        if (user is null) return new(step.Id, "FAILED", "drive.off.result.userGone");
        var recipient = step.Recipient is { } rid ? await db.Users.FirstOrDefaultAsync(u => u.Id == rid && u.IsActive && !u.IsGuest && !u.IsApp, ct) : null;
        if (step.Id != RevokeLinks && (recipient is null || recipient.Id == user.Id)) return new(step.Id, "FAILED", "drive.off.result.badRecipient");
        users.Add(recipient?.Id ?? user.Id);
        var audited = new { via = "blueadmin", operation = op.Id, step = step.Id, user = user.Id, recipient = recipient?.Id };
        switch (step.Id)
        {
            case TransferFiles:
                var move = await steps.MoveDriveAsync(op.RequestedBy, user, recipient!, ct);
                if (move.SourceId is null) return new(step.Id, "SKIPPED", "drive.off.result.noDrive");
                spaces.Add(move.SourceId.Value);
                spaces.Add(move.TargetId);
                await audit.LogAsync(new AuditEntry(AuditAction.OwnershipTransferred, ResourceName: $"Drive của {user.FullName}", Detail: audited, UserId: op.RequestedBy, Username: admin), ct);
                return new(step.Id, "SUCCEEDED", "drive.off.result.transferFiles", new() { ["count"] = move.Files.ToString(), ["name"] = recipient!.FullName, ["folder"] = move.FolderName ?? "" });
            case GrantDriveAccess:
                var days = Math.Clamp(step.Days ?? 30, 1, 365);
                var until = clock.GetUtcNow().UtcDateTime.AddDays(days);
                if (!await steps.GrantDriveAccessAsync(op.RequestedBy, user, recipient!, until, ct)) return new(step.Id, "SKIPPED", "drive.off.result.noDrive");
                await audit.LogAsync(new AuditEntry(AuditAction.PermissionGranted, ResourceName: $"Drive của {user.FullName}", Detail: new { audited.via, audited.operation, audited.step, audited.user, audited.recipient, until },
                    UserId: op.RequestedBy, Username: admin), ct);
                return new(step.Id, "SUCCEEDED", "drive.off.result.grantDriveAccess", new() { ["name"] = recipient!.FullName, ["days"] = days.ToString() });
            case TransferOwnership:
                var owned = await steps.TransferOwnershipAsync(user, recipient!, ct);
                if (owned.Count == 0) return new(step.Id, "SKIPPED", "drive.off.result.nothingOwned");
                spaces.AddRange(owned);
                await audit.LogAsync(new AuditEntry(AuditAction.PermissionChange, ResourceName: $"Site và Space của {user.FullName}", Detail: new { audited.via, audited.operation, action = "transfer_owner", audited.user, audited.recipient, spaces = owned },
                    UserId: op.RequestedBy, Username: admin), ct);
                return new(step.Id, "SUCCEEDED", "drive.off.result.transferSiteOwnership", new() { ["count"] = owned.Count.ToString(), ["name"] = recipient!.FullName });
            case RevokeLinks:
                var revoked = await steps.RevokeLinksAsync(user.Id, ct);
                if (revoked == 0) return new(step.Id, "SKIPPED", "drive.off.result.noLinks");
                await audit.LogAsync(new AuditEntry(AuditAction.LinkRevoked, ResourceName: $"Liên kết của {user.FullName}", Detail: new { audited.via, audited.operation, bulk = true, revoked },
                    UserId: op.RequestedBy, Username: admin), ct);
                return new(step.Id, "SUCCEEDED", "drive.off.result.revokeSharingLinks", new() { ["count"] = revoked.ToString() });
            default:
                return new(step.Id, "FAILED", "drive.off.result.failed");
        }
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}
