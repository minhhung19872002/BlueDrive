using System.Reflection;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Workspaces;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Infrastructure.Persistence.Seed;

/// <summary>Idempotent seed of permissions, system roles, catalogs, root organization and the default admin.</summary>
public sealed class ReferenceDataSeeder(
    AppDbContext db, DbContextOptions<AppDbContext> options, IPasswordService passwords, ISettingsService settings, ISensitiveDataProtector pii,
    IPermissionService permissionService, IConfiguration config, ILogger<ReferenceDataSeeder> logger) : IDataSeeder
{
    public int Order => 0;

    public async Task SeedAsync(CancellationToken ct = default)
    {
        // The platform: the default tenant's row, the catalogue of functions, the release history.
        await SeedDefaultTenantAsync(ct);
        await SeedPermissionsAsync(ct);
        await SeedChangeLogAsync(ct);
        // The tenant of this start (the default one, or the BlueID tenant served until step B8c), as before…
        await TenantReferenceData.SeedAsync(db, _newPermissions, ct);
        await SeedCatalogsAsync(ct);
        var root = await SeedRootOrganizationAsync(ct);
        await SeedAdminAsync(root, ct);
        await MarkStartTenantProvisionedAsync(ct);
        // …and every other provisioned tenant: a release's new functions reach their system roles too (step B8b).
        var others = await db.Tenants.AsNoTracking()
            .Where(t => t.ProvisionedAt != null && t.Status != TenantStatus.Deleted && t.Id != db.CurrentTenantId).Select(t => t.Id).ToListAsync(ct);
        foreach (var tenant in others)
        {
            await using var tenantDb = new AppDbContext(options, new FixedTenant(tenant));
            await TenantReferenceData.SeedAsync(tenantDb, _newPermissions, ct);
        }
        permissionService.Invalidate();
    }

    /// <summary>The tenant of the built-in sign-in, which also owns every row stored before tenants existed (docs/chuyen-sang-blueid.md 3.7).</summary>
    private async Task SeedDefaultTenantAsync(CancellationToken ct)
    {
        if (await db.Tenants.AnyAsync(t => t.Id == Tenancy.DefaultTenantId, ct)) return;
        db.Tenants.Add(new Tenant { Id = Tenancy.DefaultTenantId, Name = "", Status = TenantStatus.Active, StoragePrefix = "", CreatedAt = DateTime.UtcNow, ProvisionedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The start-up tenant has its data now (step B8c: events of a tenant are handled once it is provisioned).</summary>
    private async Task MarkStartTenantProvisionedAsync(CancellationToken ct)
    {
        var id = db.CurrentTenantId;
        var row = await db.Tenants.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (row is null) db.Tenants.Add(row = new Tenant { Id = id, Name = "", Status = TenantStatus.Active, StoragePrefix = MultiTenancy.TenantStore.PrefixOf(id), CreatedAt = DateTime.UtcNow });
        row.ProvisionedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Permission codes created by this start (a new release): system roles get them when their defaults have them.</summary>
    private readonly HashSet<string> _newPermissions = [];

    private async Task SeedPermissionsAsync(CancellationToken ct)
    {
        var existing = await db.Permissions.ToDictionaryAsync(p => p.Code, ct);
        var firstRun = existing.Count == 0;
        foreach (var def in Perm.All)
        {
            if (!existing.TryGetValue(def.Code, out var p))
            {
                db.Permissions.Add(p = new Permission { Code = def.Code });
                if (!firstRun) _newPermissions.Add(def.Code);
            }
            p.Module = def.Function;
            p.ModuleName = def.FunctionName;
            p.Action = def.Action;
            p.Name = def.Name;
            p.SortOrder = def.SortOrder;
        }
        var obsolete = existing.Keys.Except(Perm.All.Select(d => d.Code)).ToList();
        if (obsolete.Count > 0)
        {
            await db.RolePermissions.Where(rp => obsolete.Contains(rp.PermissionCode)).ExecuteDeleteAsync(ct);
            db.Permissions.RemoveRange(existing.Where(kv => obsolete.Contains(kv.Key)).Select(kv => kv.Value));
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedCatalogsAsync(CancellationToken ct)
    {
        (string Code, string Name, string[] Items)[] catalogs =
        [
            ("loai_san_pham", "Loại sản phẩm truyền thông", ["Hình ảnh", "Video", "Âm thanh", "Tài liệu", "Infographic", "Ấn phẩm điện tử"]),
            ("chu_de", "Chủ đề", ["Dân số và phát triển", "Kế hoạch hóa gia đình", "Chăm sóc sức khỏe sinh sản", "Mất cân bằng giới tính khi sinh", "Già hóa dân số", "Nâng cao chất lượng dân số"]),
            ("chien_dich", "Chiến dịch truyền thông", ["Ngày Dân số Việt Nam 26/12", "Ngày Dân số Thế giới 11/7", "Tháng hành động quốc gia về dân số"]),
            ("doi_tuong", "Đối tượng truyền thông", ["Vị thành niên, thanh niên", "Cặp vợ chồng trong độ tuổi sinh đẻ", "Người cao tuổi", "Cán bộ dân số"]),
            ("nguon", "Nguồn tư liệu", ["Tự sản xuất", "Đơn vị phối hợp", "Sưu tầm"]),
            ("nam", "Năm phát hành", [.. Enumerable.Range(DateTime.UtcNow.Year - 5, 7).Select(y => y.ToString())]),
        ];
        var order = 0;
        foreach (var (code, name, items) in catalogs)
        {
            order++;
            if (await db.Catalogs.AnyAsync(c => c.Code == code, ct)) continue;
            var cat = new Catalog { Code = code, Name = name, IsSystem = code == "loai_san_pham", SortOrder = order };
            for (var i = 0; i < items.Length; i++)
                cat.Items.Add(new CatalogItem { CatalogId = cat.Id, Code = Application.Common.TextUtil.Unaccent(items[i]).Replace(' ', '_').Replace("/", "_").Replace(",", ""), Name = items[i], SortOrder = i + 1 });
            db.Catalogs.Add(cat);
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<Organization> SeedRootOrganizationAsync(CancellationToken ct)
    {
        var root = await db.Organizations.FirstOrDefaultAsync(o => o.ParentId == null && o.Code == "TTTT", ct);
        if (root is not null) return root;
        root = new Organization
        {
            Code = "TTTT",
            Name = config["App:OrganizationName"] ?? "Trung tâm Thông tin, Chuyển đổi số và Dịch vụ dân số",
            Type = OrganizationType.DonVi,
            SortOrder = 1,
        };
        root.Path = $"/{root.Id}/";
        db.Organizations.Add(root);
        (string Code, string Name)[] departments =
        [
            ("TTTT-HCTH", "Phòng Hành chính - Tổng hợp"),
            ("TTTT-TT", "Phòng Truyền thông"),
            ("TTTT-CDS", "Phòng Chuyển đổi số"),
            ("TTTT-DV", "Phòng Dịch vụ dân số"),
        ];
        for (var i = 0; i < departments.Length; i++)
        {
            var d = new Organization { Code = departments[i].Code, Name = departments[i].Name, Type = OrganizationType.PhongBan, ParentId = root.Id, SortOrder = i + 1 };
            d.Path = $"{root.Path}{d.Id}/";
            db.Organizations.Add(d);
        }
        await db.SaveChangesAsync(ct);
        return root;
    }

    private async Task SeedAdminAsync(Organization root, CancellationToken ct)
    {
        if (await db.Users.AnyAsync(u => u.Username == "admin", ct)) return;
        var password = config["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Thiếu Seed:AdminPassword (ADMIN_PASSWORD trong .env) để tạo tài khoản quản trị mặc định.");
        var email = config["Seed:AdminEmail"];
        var admin = new User
        {
            Username = "admin",
            FullName = "Quản trị hệ thống",
            OrganizationId = root.Id,
            Position = "Quản trị viên",
            Email = pii.Protect(email),
            EmailHash = pii.Hash(email),
        };
        await passwords.SetPasswordAsync(admin, password, mustChange: true, ct);
        db.Users.Add(admin);
        var adminRole = await db.Roles.FirstAsync(r => r.Code == Perm.Roles.Admin, ct);
        db.UserRoles.Add(new UserRole { UserId = admin.Id, RoleId = adminRole.Id });
        await WorkspaceProvisioning.EnsurePersonalWorkspaceAsync(db, settings, admin, ct);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Đã tạo tài khoản quản trị mặc định 'admin' (bắt buộc đổi mật khẩu khi đăng nhập lần đầu)");
    }

    private async Task SeedChangeLogAsync(CancellationToken ct)
    {
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0";
        if (await db.ChangeLogs.AnyAsync(c => c.Version == version && c.ChangeType == "deploy", ct)) return;
        db.ChangeLogs.Add(new ChangeLog
        {
            Version = version,
            ChangeType = "deploy",
            Description = (await db.ChangeLogs.AnyAsync(ct)) ? "Nâng cấp phiên bản hệ thống" : "Cài đặt lần đầu hệ thống BlueDrive",
            AppliedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }
}
