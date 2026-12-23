using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Access;

/// <summary>
/// Security trimming in SQL (spec 4.4): which items a user may see, expressed as a sub-query on <c>securables</c> × <c>scope_grants</c>
/// so listings, search, dashboards and sync filter before paging. Same rules as <see cref="IItemPermissionService"/>: the owner rule,
/// rights of the user's principals on the item's scope, the role's "doc.view", and files not approved yet visible only to their uploader
/// and to people who may edit, approve or see drafts there.
/// </summary>
public sealed class AccessFilter(IAppDbContext db, IPermissionService rbac, IVaultGate vault, ICurrentUser me)
{
    /// <param name="ClosedVault">Their own Personal Vault while it is closed in this session (OD-013).</param>
    /// <param name="Closed">Spaces of sites nobody, or not this person, may enter (<see cref="SpaceState.ClosedSitesAsync"/>).</param>
    public sealed record Viewer(Guid UserId, bool CanViewDocs, IReadOnlyList<Guid> Principals, IReadOnlyList<Guid> Closed, OutsideLabels? Outside = null,
        Guid? ClosedVault = null);

    /// <summary>For a guest only: the labels in use, and those among them that keep people outside the organisation out.</summary>
    public sealed record OutsideLabels(IReadOnlyList<Guid> Active, IReadOnlyList<Guid> Blocking);

    private readonly Dictionary<Guid, Viewer> _viewers = [];

    public async Task<Viewer> ForAsync(Guid userId, CancellationToken ct)
    {
        if (_viewers.TryGetValue(userId, out var known)) return known;
        var codes = await rbac.GetPermissionsAsync(userId, ct);
        var principals = await db.PrincipalMemberships.Where(m => m.UserId == userId).Select(m => m.PrincipalId).ToListAsync(ct);
        return _viewers[userId] = new Viewer(userId, codes.Contains(Perm.DocView) || codes.Contains(Perm.DocAdmin), principals,
            await SpaceState.ClosedSitesAsync(db, principals, ct, me.OnUnmanagedDevice && me.UserId == userId), await OutsideAsync(userId, ct), await vault.ClosedAsync(userId, ct));
    }

    private async Task<OutsideLabels?> OutsideAsync(Guid userId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsGuest, ct)) return null;
        var labels = await db.SensitivityLabels.Where(l => l.IsActive).Select(l => new { l.Id, l.BlockExternal }).ToListAsync(ct);
        return labels.Any(l => l.BlockExternal) ? new OutsideLabels([.. labels.Select(l => l.Id)], [.. labels.Where(l => l.BlockExternal).Select(l => l.Id)]) : null;
    }

    /// <summary>Without the files and folders whose label (their own, the nearest folder's, the Space's default: <see cref="Labels"/>) blocks outsiders.</summary>
    private IQueryable<Securable> WhereOpenToGuests(IQueryable<Securable> q, Guid guest, OutsideLabels labels)
    {
        var (active, blocking) = (labels.Active, labels.Blocking);
        var folders = db.Folders.Where(p => p.LabelId != null && active.Contains(p.LabelId.Value));
        var spaces = db.Workspaces.Where(w => w.DefaultLabelId != null && active.Contains(w.DefaultLabelId.Value));
        var files = db.Files.Where(f => blocking.Contains((f.LabelId != null && active.Contains(f.LabelId.Value) ? f.LabelId
            : folders.Where(p => p.WorkspaceId == f.WorkspaceId && f.Folder!.Path.StartsWith(p.Path)).OrderByDescending(p => p.Path.Length).Select(p => p.LabelId).FirstOrDefault()
              ?? spaces.Where(w => w.Id == f.WorkspaceId).Select(w => w.DefaultLabelId).FirstOrDefault()) ?? Guid.Empty));
        var closed = db.Folders.Where(f => blocking.Contains((folders.Where(p => p.WorkspaceId == f.WorkspaceId && f.Path.StartsWith(p.Path)).OrderByDescending(p => p.Path.Length)
            .Select(p => p.LabelId).FirstOrDefault() ?? spaces.Where(w => w.Id == f.WorkspaceId).Select(w => w.DefaultLabelId).FirstOrDefault()) ?? Guid.Empty));
        return q.Where(s => s.OwnerUserId == guest || (!files.Any(f => f.Id == s.Id) && !closed.Any(f => f.Id == s.Id)));
    }

    /// <summary>Scopes where one of the user's principals holds any of <paramref name="rights"/>.</summary>
    public IQueryable<Guid> Scopes(Viewer v, AccessRight rights) =>
        db.ScopeGrants.Where(g => v.Principals.Contains(g.PrincipalId) && (g.Permissions & rights) != 0).Select(g => g.ScopeId);

    /// <summary>Ids of every item (Space, drive, folder, file) the user may see in a list.</summary>
    public IQueryable<Guid> Visible(Viewer v) => WhereVisible(db.Securables, v).Select(s => s.Id);

    /// <summary>
    /// The nodes of <paramref name="q"/> the user may see: the rule of <see cref="Visible"/> applied to the rows themselves, without a
    /// self-join, so the index behind <paramref name="q"/>'s own filter keeps the read small (a few Space roots, not every visible node).
    /// </summary>
    public IQueryable<Securable> WhereVisible(IQueryable<Securable> q, Viewer v)
    {
        if (!v.CanViewDocs) return q.Where(_ => false);
        var scopes = Scopes(v, AccessRight.ViewItems);
        var selfOnly = SelfOnly(v, AccessRight.ViewItems);
        var deleted = db.Workspaces.Where(w => w.Status == SpaceStatus.Deleted).Select(w => w.Id);
        if (v.Closed.Count > 0) q = q.Where(s => s.SpaceId == null || !v.Closed.Contains(s.SpaceId.Value));
        if (v.ClosedVault is { } closedVault) q = q.Where(s => s.PersonalDriveId == null || s.PersonalDriveId != closedVault);
        if (v.Outside is { } labels) q = WhereOpenToGuests(q, v.UserId, labels);
        return q.Where(s => !s.IsDeleted && !deleted.Contains(s.SpaceId ?? s.PersonalDriveId ?? Guid.Empty)
                            && (s.OwnerUserId == v.UserId || scopes.Contains(s.AclScopeId) || selfOnly.Contains(s.Id)));
    }

    /// <summary>
    /// The Spaces among <paramref name="spaceIds"/> holding a node with its own ACL that the user may see (something shared from inside).
    /// Same rule as <see cref="WhereVisible"/>, read from the user's side in two steps: first the scopes granted to their principals and
    /// their "this item only" entries (a few rows, through <c>ix_scope_grants_principal_id_scope_id</c>), then the uniquely-permissioned
    /// nodes with those ids. One statement let the planner start from the 50,000 uniquely-permissioned nodes of 5 million list items
    /// (an array parameter has no row estimate): 430 ms, and 500 users at once saturated the database.
    /// </summary>
    public async Task<List<Guid>> SpacesSharedWithAsync(Viewer v, IReadOnlyCollection<Guid> spaceIds, CancellationToken ct)
    {
        if (v.Closed.Count > 0) spaceIds = [.. spaceIds.Except(v.Closed)];
        if (!v.CanViewDocs || spaceIds.Count == 0) return [];
        var granted = await Scopes(v, AccessRight.ViewItems).Distinct().ToListAsync(ct);
        var self = await SelfOnly(v, AccessRight.ViewItems).Distinct().ToListAsync(ct);
        var deleted = db.Workspaces.Where(w => w.Status == SpaceStatus.Deleted).Select(w => w.Id);
        var nodes = db.Securables.Where(s => s.HasUniqueAcl && !s.IsDeleted && s.SpaceId != null && spaceIds.Contains(s.SpaceId.Value) && !deleted.Contains(s.SpaceId.Value));
        var found = new HashSet<Guid>();
        if (granted.Count > 0) found.UnionWith(await nodes.Where(s => granted.Contains(s.AclScopeId)).Select(s => s.SpaceId!.Value).Distinct().ToListAsync(ct));
        if (self.Count > 0) found.UnionWith(await nodes.Where(s => self.Contains(s.Id)).Select(s => s.SpaceId!.Value).Distinct().ToListAsync(ct));
        found.UnionWith(await nodes.Where(s => s.OwnerUserId == v.UserId).Select(s => s.SpaceId!.Value).Distinct().ToListAsync(ct));
        return [.. found];
    }

    /// <summary>Nodes granted "chỉ mục này" (not in scope_grants, which hold what the nodes below inherit).</summary>
    private IQueryable<Guid> SelfOnly(Viewer v, AccessRight rights)
    {
        var now = DateTime.UtcNow;
        return db.AclEntries.Where(e => !e.AppliesToChildren && v.Principals.Contains(e.PrincipalId) && (e.ExpiresAt == null || e.ExpiresAt > now))
            .Join(db.PermissionLevels, e => e.PermissionLevelId, l => l.Id, (e, l) => new { e.ScopeId, l.Permissions })
            .Where(x => (x.Permissions & rights) != 0).Select(x => x.ScopeId);
    }

    public IQueryable<Folder> Folders(IQueryable<Folder> q, Viewer v)
    {
        var visible = Visible(v);
        return q.Where(f => visible.Contains(f.Id));
    }

    public IQueryable<StoredFile> Files(IQueryable<StoredFile> q, Viewer v)
    {
        var visible = Visible(v);
        var reviewing = Scopes(v, AccessRight.EditItems | AccessRight.ApproveItems | AccessRight.ViewDrafts);
        var reviewingSelf = SelfOnly(v, AccessRight.EditItems | AccessRight.ApproveItems | AccessRight.ViewDrafts);
        var reviewable = db.Securables.Where(s => s.OwnerUserId == v.UserId || reviewing.Contains(s.AclScopeId) || reviewingSelf.Contains(s.Id)).Select(s => s.Id);
        // SP-170: a library may show drafts to every reader, or only to who may approve.
        var approving = Scopes(v, AccessRight.ApproveItems);
        var approvingSelf = SelfOnly(v, AccessRight.ApproveItems);
        var approvers = db.Securables.Where(s => s.OwnerUserId == v.UserId || approving.Contains(s.AclScopeId) || approvingSelf.Contains(s.Id)).Select(s => s.Id);
        var readersSee = FilesOfLibraries(DraftVisibility.Readers);
        var approversOnly = FilesOfLibraries(DraftVisibility.Approvers);
        return q.Where(f => visible.Contains(f.Id)
                            && ((f.ApprovalStatus == ApprovalStatus.Approved && f.PublishedVersionId != null) || f.CreatedBy == v.UserId || readersSee.Contains(f.Id)
                                || (approversOnly.Contains(f.Id) ? approvers.Contains(f.Id) : reviewable.Contains(f.Id))));
    }

    /// <summary>Files of the libraries whose drafts <paramref name="who"/> see: in a library folder of theirs, or in a default library's place.</summary>
    private IQueryable<Guid> FilesOfLibraries(DraftVisibility who)
    {
        var settings = db.LibrarySettings.Where(l => l.DraftVisibility == who);
        var tops = db.Folders.Where(t => t.IsLibrary);
        return db.Files.Where(f => f.FolderId != null && tops.Any(t => settings.Any(l => l.Id == t.Id) && db.Folders.Any(x => x.Id == f.FolderId && x.Path.StartsWith(t.Path)))
                                   || (settings.Any(l => l.IsDefault && l.WorkspaceId == f.WorkspaceId)
                                       && !(f.FolderId != null && tops.Any(t => t.WorkspaceId == f.WorkspaceId && db.Folders.Any(x => x.Id == f.FolderId && x.Path.StartsWith(t.Path))))))
            .Select(f => f.Id);
    }

    /// <summary>Workspaces (Spaces, drives) the user may open, or that hold something shared with them.</summary>
    public IQueryable<Guid> Workspaces(Viewer v)
    {
        var visible = Visible(v);
        return db.Securables.Where(s => visible.Contains(s.Id)).Select(s => s.SpaceId ?? s.PersonalDriveId ?? Guid.Empty).Distinct();
    }

    /// <summary>Workspaces whose root the user may see (member, owner, grant on the Space itself).</summary>
    public IQueryable<Guid> Roots(Viewer v)
    {
        var visible = Visible(v);
        return db.Securables.Where(s => (s.Kind == SecurableKind.Space || s.Kind == SecurableKind.Drive) && visible.Contains(s.Id)).Select(s => s.Id);
    }
}
