using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Infrastructure.Persistence.Seed;

/// <summary>
/// The reference data every tenant has (step B8b): system roles with their functions, the names of the built-in permission levels, the
/// default sensitivity labels. Run on the context of the tenant — at start for every provisioned tenant (a release's new functions reach
/// every tenant's system roles), and once when a tenant is first met (<see cref="MultiTenancy.TenantProvisioner"/>). Idempotent.
/// </summary>
public static class TenantReferenceData
{
    public static async Task SeedAsync(AppDbContext db, IReadOnlySet<string> newPermissions, CancellationToken ct)
    {
        await SeedRolesAsync(db, newPermissions, ct);
        await SeedPermissionLevelNamesAsync(db, ct);
        await SeedLabelsAsync(db, ct);
    }

    /// <summary>System roles seeded under another name before: renamed on servers that still use the old one.</summary>
    private static readonly Dictionary<string, string> RenamedFrom = new() { [Perm.Roles.Editor] = "Biên tập/Tải lên" };

    public static async Task SeedRolesAsync(AppDbContext db, IReadOnlySet<string> newPermissions, CancellationToken ct)
    {
        (string Code, string Name, string Desc)[] roles =
        [
            (Perm.Roles.Admin, "Quản trị hệ thống", "Toàn quyền quản trị hệ thống"),
            (Perm.Roles.Editor, "Chỉnh sửa", "Tải lên, chỉnh sửa, xóa, chia sẻ tư liệu dùng chung của nhóm/đơn vị"),
            (Perm.Roles.Approver, "Phê duyệt", "Phê duyệt tư liệu trước khi công bố"),
            (Perm.Roles.Viewer, "Chỉ xem", "Chỉ xem, tải xuống tư liệu dùng chung của nhóm/đơn vị (Tài liệu của tôi và tư liệu được chia sẻ trực tiếp theo mức đã cấp)"),
            (Perm.Roles.Guest, "Khách bên ngoài", "Khách được mời qua email; chỉ làm việc trên tư liệu được chia sẻ trực tiếp"),
            (Perm.Roles.SiteAdmin, "Quản trị site", "Quản trị BlueSite (trung tâm quản trị site), không có quyền quản trị phần còn lại"),
            (Perm.Roles.AppReader, "Ứng dụng — đọc mọi site", "Ứng dụng BlueID có vai trò Site.Read.All: đọc mọi site qua API công khai BlueSite"),
            (Perm.Roles.AppWriter, "Ứng dụng — ghi mọi site", "Ứng dụng BlueID có vai trò Site.ReadWrite.All / Lists.ReadWrite.All: đọc và ghi mục danh sách của mọi site"),
        ];
        foreach (var (code, name, desc) in roles)
        {
            var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Code == code, ct);
            if (role is null)
            {
                role = new Role { Code = code, Name = name, Description = desc, IsSystem = true };
                db.Roles.Add(role);
                foreach (var p in Perm.DefaultRolePermissions[code]) role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionCode = p });
            }
            else if (RenamedFrom.TryGetValue(code, out var old) && role.Name == old)
            {
                // A role still named as it was seeded before gets the current name (a name an administrator chose is kept).
                role.Name = name;
                role.Description = desc;
            }
            // A permission new in this release goes to the system roles whose defaults hold it (once: removing it later is kept).
            foreach (var p in Perm.DefaultRolePermissions[code].Where(newPermissions.Contains).Except(role.Permissions.Select(x => x.PermissionCode)))
                role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionCode = p });
            if (code == Perm.Roles.Admin)
            {
                // The administrator role always holds every permission (new permissions included).
                var missing = Perm.All.Select(p => p.Code).Except(role.Permissions.Select(p => p.PermissionCode));
                foreach (var p in missing) role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionCode = p });
            }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Names and descriptions of the built-in permission levels follow the code on every start (e.g. "Người xem" became "Chỉ xem"); a level
    /// an administrator customized keeps their version. Levels not created yet are made by the permission model itself.
    /// </summary>
    public static async Task SeedPermissionLevelNamesAsync(AppDbContext db, CancellationToken ct)
    {
        var rows = await db.PermissionLevels.Where(l => l.IsSystem && !l.IsCustomized).ToListAsync(ct);
        foreach (var row in rows)
        {
            var def = Domain.Permissions.SystemLevels.All.FirstOrDefault(l => l.Id == row.Id);
            if (def is null) continue;
            row.Name = def.Name;
            row.Description = def.Description;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Default sensitivity labels (spec 7.1). BlueDrive is not for state secrets: no "Mật" / "Tối mật" / "Tuyệt mật".</summary>
    public static async Task SeedLabelsAsync(AppDbContext db, CancellationToken ct)
    {
        if (await db.SensitivityLabels.AnyAsync(ct)) return;
        const string note = " Không dùng cho thông tin bí mật nhà nước (hệ thống không lưu trữ thông tin mật).";
        db.SensitivityLabels.AddRange(
            new SensitivityLabel { Name = "Công khai", Color = "#52c41a", Priority = 0, Description = "Được phép công bố rộng rãi." + note },
            new SensitivityLabel { Name = "Nội bộ", Color = "#1677ff", Priority = 10, BlockAnyoneLinks = true, Description = "Dùng trong đơn vị; không tạo liên kết cho bất kỳ ai." + note },
            new SensitivityLabel
            {
                Name = "Hạn chế", Color = "#fa541c", Priority = 20, BlockExternal = true, BlockAnyoneLinks = true, ViewOnlyOutsideSpace = true, Watermark = true, BlockSync = true,
                Description = "Chỉ những người cần biết; không chia sẻ ra ngoài, người ngoài Space chỉ xem, có hình mờ, không đồng bộ xuống máy." + note,
            });
        await db.SaveChangesAsync(ct);
    }
}
