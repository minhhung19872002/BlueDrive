using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Localization;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BlueDrive.Application.Features.Access;

/// <summary>One reason a user holds rights on an item (spec 4.3 "Explain").</summary>
public sealed record PermissionSource([property: Localized] string Kind, [property: Localized] string Principal, PrincipalKind PrincipalKind, [property: Localized] string Level, AccessRight Rights, string Scope,
    AclSource Origin, DateTime? ExpiresAt);

public sealed record PermissionExplanation(AccessRight Effective, string ScopeName, bool Inherited, IReadOnlyList<PermissionSource> Sources,
    [property: Localized] IReadOnlyList<string> Restrictions);

/// <summary>
/// Permission engine of the new model (spec 4.3): rights = OR of the live ACL entries of the user's principals on the item's scope
/// (<see cref="Securable.AclScopeId"/>), the owner rule, then the restrictions (spec 3.4). The scope part is cached in memory per
/// (user, scope, membership version, ACL version) and per request; changing an ACL or a membership bumps its version.
/// Named apart from <see cref="IPermissionService"/>, which holds the role (RBAC) codes.
/// </summary>
public interface IItemPermissionService
{
    Task<AccessRight> GetEffectiveAsync(Guid userId, Guid itemId, CancellationToken ct = default);
    Task<bool> HasAsync(Guid userId, Guid itemId, AccessRight wanted, CancellationToken ct = default);
    /// <summary>404 when the user may not even see the item (its existence stays hidden), 403 when a right is missing.</summary>
    Task<AccessRight> DemandAsync(Guid userId, Guid itemId, AccessRight wanted, CancellationToken ct = default);
    Task<PermissionExplanation> ExplainAsync(Guid userId, Guid itemId, CancellationToken ct = default);
    /// <summary>Rights before the "locked Space" restriction, and whether the Space is locked (writes answer 423, not 403).</summary>
    Task<(AccessRight Rights, bool Locked)> GetWithLockAsync(Guid userId, Guid itemId, CancellationToken ct = default);
}

/// <param name="vault">Whether the person's vault is open in this request; none = always closed.</param>
/// <param name="devices">What the device of this request takes away; none = nothing.</param>
/// <param name="settings">Organisation settings read by a decision (<see cref="Application.Settings.SettingKeys.GuestCanShare"/>); none = their defaults.</param>
public sealed class ItemPermissionService(IAppDbContext db, IPermissionService rbac, IMemoryCache cache, TimeProvider clock, Labels labels,
    ISettingsService? settings = null, IVaultGate? vault = null, DevicePolicy? devices = null) : IItemPermissionService
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);
    /// <summary>
    /// 4–5 minutes: entries filled together (people signing in at the start of the day) must not all expire in the same second — 500
    /// users reloading at once made the pool open 158 connections in 3 seconds (k6, docs/bluesite-ke-hoach-phat-hanh.md).
    /// </summary>
    private static TimeSpan Spread() => CacheFor - TimeSpan.FromSeconds(Random.Shared.Next(60));
    /// <summary>
    /// How long a whole decision stays in memory (L0, keyed by user and item, stamped with <see cref="PermissionGeneration"/>): writes of
    /// this process end it at once; this bounds how long a change made by another process (the Worker) can take to be seen.
    /// </summary>
    private static readonly TimeSpan DecisionFor = TimeSpan.FromSeconds(10);
    private readonly Dictionary<(Guid, Guid), (AccessRight, bool)> _request = [];
    private readonly Dictionary<Guid, SpaceState> _spaces = [];
    /// <summary>In this request something the person has rights on was closed because of the device.</summary>
    private bool _blocked;

    /// <summary>The Space's state, once per request.</summary>
    private async Task<SpaceState> SpaceAsync(Guid? root, CancellationToken ct)
    {
        if (root is not { } id) return SpaceState.None;
        if (!_spaces.TryGetValue(id, out var state)) _spaces[id] = state = await SpaceState.LoadAsync(db, id, ct);
        return state;
    }

    public async Task<AccessRight> GetEffectiveAsync(Guid userId, Guid itemId, CancellationToken ct = default)
    {
        var (rights, locked) = await GetWithLockAsync(userId, itemId, ct);
        return locked ? rights & ~AccessRights.Writes : rights;
    }

    public async Task<(AccessRight Rights, bool Locked)> GetWithLockAsync(Guid userId, Guid itemId, CancellationToken ct = default)
    {
        if (_request.TryGetValue((userId, itemId), out var known)) return known;
        // L0: the same decision, made since the last write that could change it (and not past an entry's expiry).
        var generation = PermissionGeneration.Current;
        var now = clock.GetUtcNow().UtcDateTime;
        var decisionKey = ("perm-decision", userId, itemId);
        var decisions = db.Database.IsRelational();
        if (decisions && cache.TryGetValue(decisionKey, out (long Generation, (AccessRight, bool, UnmanagedDeviceAccess) Result, DateTime Until) d) && d.Generation == generation && now < d.Until)
            return _request[(userId, itemId)] = await OnThisDeviceAsync(userId, d.Result, ct);
        var until = now + DecisionFor;
        var node = await db.Securables.AsNoTracking().Where(s => s.Id == itemId && !s.IsDeleted)
            .Select(s => new { s.Id, s.Kind, s.AclScopeId, s.OwnerUserId, Root = s.SpaceId ?? s.PersonalDriveId, Space = s.SpaceId != null }).FirstOrDefaultAsync(ct);
        var result = (AccessRight.None, false);
        var site = UnmanagedDeviceAccess.Full;
        if (node is not null && await StillThereAsync(node.Kind, node.Id, ct))
        {
            var user = await UserAsync(userId, ct);
            if (user.CanViewDocs)
            {
                var (direct, membership, entriesUntil) = await ScopeRightsAsync(user, node.AclScopeId, node.Id == node.AclScopeId, ct);
                if (entriesUntil < until) until = entriesUntil;
                var state = await SpaceAsync(node.Root, ct);
                site = state.Devices;
                var rights = state.Apply(Restrictions.Apply(user, node.OwnerUserId == userId, direct, membership, await FileFactsAsync(node.Kind, node.Id, ct), locked: false), user.Principals);
                var label = node.Kind is SecurableKind.File or SecurableKind.Folder ? (await labels.ForAsync(node.Id, ct))?.Label : null;
                result = (Labels.Apply(label, node.Space, membership, rights, user.Guest && node.OwnerUserId != userId), state.Locked);
                if (state.Vault)
                {
                    // The answer depends on the session, not only on the person: never kept past this request. Nothing is shared from inside.
                    decisions = false;
                    var open = node.OwnerUserId == userId && vault is not null && await vault.IsOpenAsync(userId, ct);
                    result = open ? (result.Item1 & ~Restrictions.User.Sharing, result.Item2) : (AccessRight.None, false);
                }
            }
        }
        var decision = (result.Item1, result.Item2, site);
        if (decisions) cache.Set(decisionKey, (generation, decision, until), new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = DecisionFor });
        return _request[(userId, itemId)] = await OnThisDeviceAsync(userId, decision, ct);
    }

    /// <summary>The kept decision is the person's; the device (OD-086, SP-296) is this request's, so it comes last and is never kept.</summary>
    private async Task<(AccessRight, bool)> OnThisDeviceAsync(Guid userId, (AccessRight Rights, bool Locked, UnmanagedDeviceAccess Site) d, CancellationToken ct)
    {
        if (devices is null || d.Rights == AccessRight.None) return (d.Rights, d.Locked);
        var access = await devices.ForAsync(userId, d.Site, ct);
        if (access == UnmanagedDeviceAccess.Blocked) _blocked = true;
        return (DevicePolicy.Apply(access, d.Rights), d.Locked);
    }

    public async Task<bool> HasAsync(Guid userId, Guid itemId, AccessRight wanted, CancellationToken ct = default) =>
        (await GetEffectiveAsync(userId, itemId, ct)).Has(wanted);

    public async Task<AccessRight> DemandAsync(Guid userId, Guid itemId, AccessRight wanted, CancellationToken ct = default)
    {
        var rights = await GetEffectiveAsync(userId, itemId, ct);
        // Said openly: they do have rights here, on another device.
        if (rights == AccessRight.None && _blocked)
            throw new AppException("Site này chỉ mở được trên thiết bị của tổ chức. Nếu đây là thiết bị của tổ chức, hãy đăng xuất rồi đăng nhập lại.", 403) { Code = ErrorCodes.UnmanagedDevice };
        if (!rights.Has(AccessRight.ViewItems)) throw new NotFoundException("Không tìm thấy tư liệu hoặc bạn không có quyền truy cập.");
        if (!rights.Has(wanted)) throw new ForbiddenException("Bạn không có quyền thực hiện thao tác này trên tư liệu.");
        return rights;
    }

    public async Task<PermissionExplanation> ExplainAsync(Guid userId, Guid itemId, CancellationToken ct = default)
    {
        var node = await db.Securables.AsNoTracking().FirstOrDefaultAsync(s => s.Id == itemId && !s.IsDeleted, ct)
                   ?? throw new NotFoundException("Không tìm thấy tư liệu.");
        var scope = await db.Securables.AsNoTracking().FirstAsync(s => s.Id == node.AclScopeId, ct);
        var user = await UserAsync(userId, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var rows = await db.AclEntries.AsNoTracking()
            .Where(e => e.ScopeId == node.AclScopeId && user.Principals.Contains(e.PrincipalId) && (e.ExpiresAt == null || e.ExpiresAt > now)
                        && (e.AppliesToChildren || node.Id == node.AclScopeId))
            .Join(db.PermissionLevels, e => e.PermissionLevelId, l => l.Id, (e, l) => new { e, l.Name, l.Permissions })
            .ToListAsync(ct);
        var ids = rows.Select(r => r.e.PrincipalId).Distinct().ToList();
        var names = await db.Principals.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.DisplayName, ct);
        var sources = rows.Select(r => new PermissionSource(KindLabel(r.e.PrincipalKind, r.e.Source), names.GetValueOrDefault(r.e.PrincipalId, ""),
            r.e.PrincipalKind, r.Name, r.Permissions, scope.Name, r.e.Source, r.e.ExpiresAt)).ToList();
        if (node.OwnerUserId == userId)
            sources.Insert(0, new PermissionSource("Chủ sở hữu (Drive của tôi)", names.GetValueOrDefault(userId, ""), PrincipalKind.User, "Chủ sở hữu / Quản lý",
                AccessRights.All, scope.Name, AclSource.Direct, null));
        var restrictions = new List<string>();
        if (!user.CanViewDocs) restrictions.Add("Vai trò hệ thống không có quyền xem tư liệu.");
        var capped = AccessRights.All & ~user.RoleCap;
        if (user.CanViewDocs && capped != AccessRight.None)
            restrictions.Add("Vai trò hệ thống giới hạn quyền có được nhờ là thành viên Space/nhóm (không gồm: "
                             + string.Join(", ", AccessRights.Descriptions.Where(d => capped.Has(d.Key)).Select(d => d.Value.ToLowerInvariant()))
                             + "). Quyền được chia sẻ trực tiếp và Tài liệu của tôi không bị giới hạn.");
        var space = await SpaceState.LoadAsync(db, node.SpaceId ?? node.PersonalDriveId, ct);
        if (space.Deleted) restrictions.Add("Không gian đã bị xóa (đang trong thùng rác hệ thống): không ai truy cập được.");
        else if (space.ShutsOut(user.Principals)) restrictions.Add("Site giới hạn truy cập theo nhóm: chỉ thành viên các nhóm được phép vào được.");
        else if (space.Locked) restrictions.Add("Không gian đang bị khóa hoặc đã lưu trữ: chỉ còn quyền đọc.");
        if (space.Vault) restrictions.Add("Kho cá nhân: chỉ chủ sở hữu mở được, sau khi đăng nhập lại bằng hai bước; không chia sẻ được.");
        if (space.NoDownload) restrictions.Add("Không gian tắt tải xuống: chỉ người quản lý Space tải xuống, in, sao chép được.");
        if (devices is not null && await devices.ForAsync(userId, space.Devices, ct) is var device && device != UnmanagedDeviceAccess.Full)
            restrictions.Add(device == UnmanagedDeviceAccess.Blocked ? "Thiết bị đang dùng không phải của tổ chức: không truy cập được."
                : "Thiết bị đang dùng không phải của tổ chức: chỉ xem và sửa trên web, không tải xuống, in, sao chép.");
        var facts = await FileFactsAsync(node.Kind, node.Id, ct);
        if (node.Kind == SecurableKind.Page && facts is { Published: false }) restrictions.Add("Trang chưa xuất bản: chỉ người tạo, người sửa và người duyệt thấy.");
        else if (facts is { Approved: false }) restrictions.Add("Tệp chưa được duyệt: chỉ người tải lên, người sửa và người duyệt thấy.");
        if (node.Kind == SecurableKind.File && facts is { Published: false }) restrictions.Add("Tệp mới có bản nháp: chỉ người tạo, người sửa và người được xem bản nháp thấy.");
        if (facts?.Drafts is DraftVisibility.Readers) restrictions.Add("Thư viện cho mọi người đọc được thấy bản nháp.");
        else if (facts?.Drafts is DraftVisibility.Approvers) restrictions.Add("Thư viện chỉ cho người tạo và người duyệt thấy bản nháp.");
        if (facts?.CheckedOutBy is { } holder && holder != userId) restrictions.Add("Tệp đang được người khác check-out: chỉ đọc.");
        if (user.NoResharing && node.OwnerUserId != userId && facts?.CreatedBy != userId)
            restrictions.Add("Tổ chức không cho khách chia sẻ tiếp mục không do họ tạo: không chia sẻ, tạo liên kết hay quản lý quyền.");
        return new PermissionExplanation(await GetEffectiveAsync(userId, itemId, ct), scope.Name, scope.Id != node.Id, sources, restrictions);
    }

    private static string KindLabel(PrincipalKind kind, AclSource source) => (kind, source) switch
    {
        (_, AclSource.SpaceDefault) => "Thành viên Space",
        (PrincipalKind.User, AclSource.Inherited) => "Kế thừa (cấp trực tiếp ở thư mục trên)",
        (PrincipalKind.User, _) => "Trực tiếp",
        (PrincipalKind.Group, _) => "Qua nhóm",
        (PrincipalKind.OrgUnit, _) => "Qua đơn vị",
        (PrincipalKind.OrgUnitTree, _) => "Qua đơn vị (gồm đơn vị con)",
        (PrincipalKind.SpaceGroup, _) => "Qua nhóm của Space",
        (PrincipalKind.Everyone, _) => "Tất cả trong tổ chức",
        (PrincipalKind.Role, _) => "Qua vai trò",
        (PrincipalKind.Link, _) => "Qua liên kết",
        _ => "Khác",
    };

    // ------------------------------------------------------------------------------------------------ parts

    /// <summary>Role codes and flattened principals of a user (principals cached per membership version).</summary>
    private async Task<Restrictions.User> UserAsync(Guid userId, CancellationToken ct)
    {
        var version = await db.MembershipVersions.Where(v => v.UserId == userId).Select(v => (long?)v.Version).FirstOrDefaultAsync(ct) ?? 0;
        var codes = await rbac.GetPermissionsAsync(userId, ct); // cached by the RBAC service
        // Becoming (or no longer being) a guest projects the memberships again, so the version covers IsGuest too.
        var (principals, guest) = await cache.GetOrCreateAsync(("perm-user", userId, version), async e =>
        {
            e.AbsoluteExpirationRelativeToNow = Spread();
            var ids = await db.PrincipalMemberships.Where(m => m.UserId == userId).Select(m => m.PrincipalId).ToListAsync(ct);
            return (ids, await db.Users.AnyAsync(u => u.Id == userId && u.IsGuest, ct));
        });
        var noResharing = guest && settings is not null && !await settings.GetAsync(Application.Settings.SettingKeys.GuestCanShare, true, ct);
        return Restrictions.User.From(userId, codes, principals ?? [], noResharing, guest);
    }

    /// <summary>OR of the live entries on a scope, apart: direct grants, and Space membership (the part capped by the role).</summary>
    private async Task<(AccessRight Direct, AccessRight Membership, DateTime Until)> ScopeRightsAsync(Restrictions.User user, Guid scopeId, bool scopeNode, CancellationToken ct)
    {
        var aclVersion = await db.AclScopes.Where(s => s.ScopeId == scopeId).Select(s => (long?)s.AclVersion).FirstOrDefaultAsync(ct) ?? 0;
        var membershipVersion = await db.MembershipVersions.Where(v => v.UserId == user.UserId).Select(v => (long?)v.Version).FirstOrDefaultAsync(ct) ?? 0;
        var key = ("perm-scope", user.UserId, scopeId, scopeNode, membershipVersion, aclVersion);
        var now = clock.GetUtcNow().UtcDateTime;
        // The answer is valid until the first of its entries runs out (checked on the application's clock).
        if (cache.TryGetValue(key, out (AccessRight Direct, AccessRight Membership, DateTime Until) hit) && now < hit.Until) return hit;
        var live = await db.AclEntries.AsNoTracking()
            .Where(e => e.ScopeId == scopeId && user.Principals.Contains(e.PrincipalId) && (e.ExpiresAt == null || e.ExpiresAt > now) && (e.AppliesToChildren || scopeNode))
            .Join(db.PermissionLevels, e => e.PermissionLevelId, l => l.Id, (e, l) => new { e.Source, e.ExpiresAt, l.Permissions })
            .ToListAsync(ct);
        var result = (live.Where(e => e.Source != AclSource.SpaceDefault).Aggregate(AccessRight.None, (m, e) => m | e.Permissions),
            live.Where(e => e.Source == AclSource.SpaceDefault).Aggregate(AccessRight.None, (m, e) => m | e.Permissions));
        // An entry running out ends the cached answer with it.
        var until = live.Where(e => e.ExpiresAt is not null).Select(e => e.ExpiresAt!.Value).DefaultIfEmpty(now + CacheFor).Min();
        cache.Set(key, (result.Item1, result.Item2, until), new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Spread() });
        return (result.Item1, result.Item2, until);
    }

    /// <summary>
    /// The folder or file itself must exist and not be in the trash: bulk deletes and restores of a backup do not go through the change
    /// tracker, so the node alone is not trusted for that.
    /// </summary>
    private async Task<bool> StillThereAsync(SecurableKind kind, Guid id, CancellationToken ct) => kind switch
    {
        SecurableKind.File => await db.Files.AnyAsync(f => f.Id == id && !f.IsDeleted, ct),
        SecurableKind.Folder => await db.Folders.AnyAsync(f => f.Id == id && !f.IsDeleted, ct),
        SecurableKind.Space or SecurableKind.Drive => await db.Workspaces.AnyAsync(w => w.Id == id, ct),
        SecurableKind.Page => await db.Pages.AnyAsync(p => p.Id == id && p.DeletedAt == null, ct),
        SecurableKind.List => await db.Lists.AnyAsync(l => l.Id == id && l.DeletedAt == null, ct),
        SecurableKind.ListItem => await db.ListItems.AnyAsync(i => i.Id == id && i.DeletedAt == null, ct),
        _ => true,
    };

    private Task<Restrictions.FileFacts?> FileFactsAsync(SecurableKind kind, Guid id, CancellationToken ct) => Restrictions.FactsAsync(db, kind, id, ct);

}

/// <summary>
/// Restrictions applied after the OR (spec 3.4), shared by the engine, the sync tree and the reference evaluator. Like Google Drive:
/// <list type="bullet">
/// <item>no "doc.view" → nothing;</item>
/// <item>"Tài liệu của tôi": its owner may do everything there, whatever their system role (only the quota limits them);</item>
/// <item>access given on the item itself (shared with the person, their group, unit or a whole Space) is what it says, whatever the role:
/// a "Chỉ xem" account shared "Chỉnh sửa" edits that document;</item>
/// <item>access that comes from being a member of a group or unit's Space is capped by the system role, right by right
/// (<see cref="User.RoleCap"/>): a "Chỉ xem" member only views and downloads the group's documents;</item>
/// <item>"Đóng góp" edits its own files; a file not approved yet is seen only by its uploader, editors and approvers; a locked Space keeps
/// reading only.</item>
/// </list>
/// </summary>
public static class Restrictions
{
    /// <param name="RoleCap">What Space membership may give this account, from its system role's functions.</param>
    /// <param name="NoResharing">A guest while the organisation turned off <c>guest.can_share</c>: no sharing on items they did not create.</param>
    public sealed record User(Guid UserId, bool CanViewDocs, AccessRight RoleCap, IReadOnlyList<Guid> Principals, bool NoResharing = false, bool Guest = false)
    {
        /// <summary>Every right that gives other people access: sharing, links, managing permissions.</summary>
        public const AccessRight Sharing = AccessRight.ShareInternal | AccessRight.ShareExternal | AccessRight.CreateLinks | AccessRight.ManagePermissions;

        /// <summary>Reading, drafts, activity and comments come with seeing documents at all; each write needs its function.</summary>
        private const AccessRight Always = AccessRights.Read | AccessRight.ViewDrafts | AccessRight.ViewActivity | AccessRight.Comment | AccessRight.ViewPageAnalytics;

        public bool CanEditDocs => RoleCap.Has(AccessRight.EditItems);

        public static User From(Guid userId, IReadOnlySet<string> codes, IReadOnlyList<Guid> principals, bool noResharing = false, bool guest = false)
        {
            if (codes.Contains(Perm.DocAdmin)) return new User(userId, true, AccessRights.All, principals, noResharing, guest);
            var cap = Always;
            if (codes.Contains(Perm.DocUpload)) cap |= AccessRight.AddItems | AccessRight.CreateFolders;
            if (codes.Contains(Perm.DocEdit))
                cap |= AccessRight.EditItems | AccessRight.EditOwnItemsOnly | AccessRight.RenameMove | AccessRight.CheckOutOverride | AccessRight.RestoreVersions
                       | AccessRight.ManageLibrarySettings | AccessRight.ManageSpace | AccessRight.ManageRetention
                       // BlueSite: pages, lists and the site's design are content edits of the site.
                       | AccessRight.AddAndCustomizePages | AccessRight.ManageSiteDesign | AccessRight.ManageLists | AccessRight.ManageHub;
            if (codes.Contains(Perm.DocDelete)) cap |= AccessRight.DeleteItems;
            if (codes.Contains(Perm.DocShare)) cap |= AccessRight.ShareInternal | AccessRight.ShareExternal | AccessRight.CreateLinks | AccessRight.ManagePermissions;
            if (codes.Contains(Perm.DocApprove)) cap |= AccessRight.ApproveItems | AccessRight.ApprovePages;
            return new User(userId, codes.Contains(Perm.DocView), cap, principals, noResharing, guest);
        }
    }

    /// <param name="CheckedOutBy">Spec 3.4: a file checked out by someone else is read only (but for who may override a check-out).</param>
    /// <param name="Published">Spec 1.4: a file with only drafts (minor versions) is seen by its author and by who may edit, approve or see drafts.</param>
    /// <param name="ReadOwnOnly">A list set to "người dùng chỉ đọc mục của mình": other people's items need ManageLists (spec 6.4.6, like SharePoint's item-level permissions).</param>
    /// <param name="EditOwnOnly">A list set to "chỉ sửa mục của mình".</param>
    /// <param name="PrivateDraft">A BlueSite page created as a private draft and not published yet: its author only (S-201).</param>
    /// <param name="Drafts">A file: who its library lets see drafts and files waiting for approval (SP-170); the rights then carry
    /// <see cref="AccessRight.ViewDrafts"/> exactly when the person sees them. Null for pages and list items.</param>
    public sealed record FileFacts(Guid? CreatedBy, bool Approved, Guid? CheckedOutBy = null, bool Published = true, bool ReadOwnOnly = false, bool EditOwnOnly = false,
        bool PrivateDraft = false, DraftVisibility? Drafts = null);

    /// <summary>
    /// Facts of a file — and of a BlueSite page, under the same rule: a page never published (or unpublished) is seen only by its author and
    /// by who may edit, approve or see drafts. Shared by the engine and the reference evaluator.
    /// </summary>
    public static async Task<FileFacts?> FactsAsync(IAppDbContext db, SecurableKind kind, Guid id, CancellationToken ct) => kind switch
    {
        SecurableKind.File => await FileFactsAsync(db, id, ct),
        SecurableKind.Page => await db.Pages.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new FileFacts(p.CreatedBy, true, null, p.PublishedVersionId != null, false, false, p.IsPrivateDraft && p.PublishedVersionId == null))
            .FirstOrDefaultAsync(ct),
        SecurableKind.ListItem => await ListItemFactsAsync(db, id, ct),
        _ => null,
    };

    private static async Task<FileFacts?> FileFactsAsync(IAppDbContext db, Guid id, CancellationToken ct)
    {
        var f = await db.Files.AsNoTracking().Where(f => f.Id == id)
            .Select(f => new
            {
                f.CreatedBy, Approved = f.ApprovalStatus == ApprovalStatus.Approved, f.CheckedOutBy, Published = f.PublishedVersionId != null, f.WorkspaceId, f.FolderId,
                // Most workspaces keep the default ("who can edit"): then the library need not be looked up.
                Other = db.LibrarySettings.Any(l => l.WorkspaceId == f.WorkspaceId && l.DraftVisibility != DraftVisibility.Editors),
            }).FirstOrDefaultAsync(ct);
        if (f is null) return null;
        var drafts = f.Other ? (await Libraries.Libraries.ForAsync(db, f.WorkspaceId, f.FolderId, ct)).DraftVisibility : DraftVisibility.Editors;
        return new FileFacts(f.CreatedBy, f.Approved, f.CheckedOutBy, f.Published, Drafts: drafts);
    }

    /// <summary>
    /// SharePoint "Draft item security" (SP-170): any reader, who can edit (and who may approve or see drafts), or only who may approve —
    /// besides the author and the owner of a personal drive's item.
    /// </summary>
    public static bool SeesDrafts(DraftVisibility who, AccessRight rights) => who switch
    {
        DraftVisibility.Readers => rights.Has(AccessRight.ViewItems),
        DraftVisibility.Approvers => rights.Has(AccessRight.ApproveItems),
        _ => rights.Has(AccessRight.EditItems) || rights.Has(AccessRight.ApproveItems) || rights.Has(AccessRight.ViewDrafts),
    };

    private static async Task<FileFacts?> ListItemFactsAsync(IAppDbContext db, Guid id, CancellationToken ct)
    {
        var row = await db.ListItems.AsNoTracking().Where(i => i.Id == id).Join(db.Lists, i => i.ListId, l => l.Id, (i, l) => new { i.CreatedBy, i.ApprovalStatus, l.Settings })
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;
        var (readOwn, editOwn) = Lists.ListSettings.OwnOnly(row.Settings);
        return new FileFacts(row.CreatedBy, row.ApprovalStatus == ItemApprovalStatus.Approved, null, true, readOwn, editOwn);
    }

    public static AccessRight Apply(User user, bool owner, AccessRight direct, AccessRight membership, FileFacts? file, bool locked)
    {
        if (!user.CanViewDocs) return AccessRight.None;
        var rights = direct | (membership & user.RoleCap);
        if (owner) rights |= AccessRights.All;
        // SharePoint "Allow guests to share items they don't own" turned off: what the guest created stays theirs to share.
        if (user.NoResharing && !owner && file?.CreatedBy != user.UserId) rights &= ~User.Sharing;
        if (file is not null)
        {
            if (rights.Has(AccessRight.EditOwnItemsOnly) && file.CreatedBy == user.UserId)
                rights |= AccessRight.EditItems | AccessRight.DeleteItems | AccessRight.RenameMove;
            var seesDrafts = file.CreatedBy == user.UserId || owner || SeesDrafts(file.Drafts ?? DraftVisibility.Editors, rights);
            if (file.Drafts is not null && rights.Has(AccessRight.ViewItems))
                rights = seesDrafts ? rights | AccessRight.ViewDrafts : rights & ~AccessRight.ViewDrafts;
            if ((!file.Approved || !file.Published) && !seesDrafts) return AccessRight.None;
            // A private draft: no right of the site reaches it, only its author (and the owner of a personal drive's node).
            if (file.PrivateDraft && file.CreatedBy != user.UserId && !owner) return AccessRight.None;
            var mine = file.CreatedBy == user.UserId;
            if (file.ReadOwnOnly && !mine && !owner && !rights.Has(AccessRight.ManageLists)) return AccessRight.None;
            if (file.EditOwnOnly && !mine && !owner && !rights.Has(AccessRight.ManageLists))
                rights &= ~(AccessRight.EditItems | AccessRight.DeleteItems | AccessRight.RenameMove);
            if (file.CheckedOutBy is { } holder && holder != user.UserId && !rights.Has(AccessRight.CheckOutOverride))
                rights &= ~(AccessRight.EditItems | AccessRight.DeleteItems | AccessRight.RenameMove | AccessRight.EditOwnItemsOnly);
        }
        return locked ? rights & ~AccessRights.Writes : rights;
    }
}
