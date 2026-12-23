using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Localization;
using System.Security.Cryptography;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Auth;
using BlueDrive.Application.Features.Workspaces;
using BlueDrive.Application.Reporting;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Users;

public sealed record RefDto(Guid Id, string Name);

public sealed record UserDto(Guid Id, string Username, string FullName, string? Email, string? Phone, Guid? OrganizationId, string? OrganizationName,
    string? Position, bool IsActive, DateTime? LastLoginAt, long QuotaBytes, long UsedBytes,
    IReadOnlyList<RefDto> Roles, IReadOnlyList<RefDto> Groups, DateTime CreatedAt)
{
    /// <summary>BlueSite: the manager in the directory (org chart).</summary>
    public Guid? ManagerId { get; init; }

    public string Status => IsActive ? "active" : "inactive";
}

public sealed record UserLookupDto(Guid Id, string Username, string FullName, string? OrganizationName, Guid? AvatarFileId);

public static class UserStatusNames
{
    public static string Of(UserDto u) => u.Status switch { "inactive" => "Ngừng hoạt động", _ => "Hoạt động" };
}

// ---------- Queries ----------
/// <param name="UserId">One person (the deep link BlueAdmin opens, <c>/admin/users?user={sub}</c>).</param>
public sealed record ListUsersQuery(Guid? OrganizationId, bool IncludeSubOrganizations, Guid? RoleId, Guid? GroupId, string? Status, Guid? UserId = null)
    : PageQuery, IRequest<PagedResult<UserDto>>;

public static class UserQueries
{
    public static async Task<IQueryable<User>> FilterAsync(IAppDbContext db, ListUsersQuery q, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking().Where(u => !u.IsApp); // BlueID applications (B6) are not people
        if (q.OrganizationId.HasValue)
        {
            if (q.IncludeSubOrganizations)
            {
                var path = await db.Organizations.Where(o => o.Id == q.OrganizationId).Select(o => o.Path).FirstOrDefaultAsync(ct) ?? "/none/";
                query = query.Where(u => u.Organization != null && u.Organization.Path.StartsWith(path));
            }
            else query = query.Where(u => u.OrganizationId == q.OrganizationId);
        }
        if (q.UserId.HasValue) query = query.Where(u => u.Id == q.UserId);
        if (q.RoleId.HasValue) query = query.Where(u => u.UserRoles.Any(r => r.RoleId == q.RoleId));
        if (q.GroupId.HasValue) query = query.Where(u => u.GroupMemberships.Any(g => g.GroupId == q.GroupId));
        query = q.Status switch
        {
            "active" => query.Where(u => u.IsActive),
            "inactive" => query.Where(u => !u.IsActive),
            _ => query,
        };
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var term = TextUtil.Unaccent(q.Q.Trim());
            query = query.Where(u => u.Username.Contains(term) || DbFn.Unaccent(u.FullName).Contains(term) || (u.Position != null && DbFn.Unaccent(u.Position).Contains(term)));
        }
        return q.Sort switch
        {
            "username" => query.OrderBy(u => u.Username),
            "-username" => query.OrderByDescending(u => u.Username),
            "-lastLoginAt" => query.OrderByDescending(u => u.LastLoginAt),
            "-usedBytes" => query.OrderByDescending(u => u.UsedBytes),
            "-createdAt" => query.OrderByDescending(u => u.CreatedAt),
            _ => query.OrderBy(u => u.FullName),
        };
    }

    public static IQueryable<UserDto> Project(IQueryable<User> q) => q.Select(u => new UserDto(u.Id, u.Username, u.FullName, u.Email, u.Phone,
        u.OrganizationId, u.Organization != null ? u.Organization.Name : null, u.Position, u.IsActive, u.LastLoginAt, u.QuotaBytes, u.UsedBytes,
        u.UserRoles.Select(r => new RefDto(r.RoleId, r.Role!.Name)).ToList(),
        u.GroupMemberships.Select(g => new RefDto(g.GroupId, g.Group!.Name)).ToList(), u.CreatedAt) { ManagerId = u.ManagerId });

    public static UserDto Decrypt(UserDto u, ISensitiveDataProtector pii) => u with { Email = pii.Unprotect(u.Email), Phone = pii.Unprotect(u.Phone) };
}

public sealed class ListUsersHandler(IAppDbContext db, ISensitiveDataProtector pii) : IRequestHandler<ListUsersQuery, PagedResult<UserDto>>
{
    public async Task<PagedResult<UserDto>> Handle(ListUsersQuery q, CancellationToken ct)
    {
        var page = await UserQueries.Project(await UserQueries.FilterAsync(db, q, ct)).ToPagedAsync(q, ct);
        return page with { Items = page.Items.Select(u => UserQueries.Decrypt(u, pii)).ToList() };
    }
}

public sealed record GetUserQuery(Guid Id) : IRequest<UserDto>;

public sealed class GetUserHandler(IAppDbContext db, ISensitiveDataProtector pii) : IRequestHandler<GetUserQuery, UserDto>
{
    public async Task<UserDto> Handle(GetUserQuery q, CancellationToken ct)
        => UserQueries.Decrypt(await UserQueries.Project(db.Users.AsNoTracking().Where(u => u.Id == q.Id)).FirstOrDefaultAsync(ct)
                               ?? throw new NotFoundException("Không tìm thấy người dùng."), pii);
}

/// <summary>Lightweight directory search for pickers (share dialog, @mentions). Available to every signed-in user.</summary>
public sealed record LookupUsersQuery(string? Q, Guid? OrganizationId, int Take = 20) : IRequest<IReadOnlyList<UserLookupDto>>;

public sealed class LookupUsersHandler(IAppDbContext db, ICurrentUser me) : IRequestHandler<LookupUsersQuery, IReadOnlyList<UserLookupDto>>
{
    public async Task<IReadOnlyList<UserLookupDto>> Handle(LookupUsersQuery q, CancellationToken ct)
    {
        if (me.UserId is { } caller && await db.Users.AnyAsync(u => u.Id == caller && u.IsGuest, ct))
            throw new ForbiddenException("Tài khoản khách không tra cứu được người dùng.");
        var query = db.Users.AsNoTracking().Where(u => u.IsActive && !u.IsGuest && !u.IsApp);
        if (q.OrganizationId.HasValue) query = query.Where(u => u.OrganizationId == q.OrganizationId);
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var term = TextUtil.Unaccent(q.Q.Trim());
            query = query.Where(u => u.Username.Contains(term) || DbFn.Unaccent(u.FullName).Contains(term));
        }
        return await query.OrderBy(u => u.FullName).Take(Math.Clamp(q.Take, 1, 50))
            .Select(u => new UserLookupDto(u.Id, u.Username, u.FullName, u.Organization != null ? u.Organization.Name : null, u.AvatarFileId)).ToListAsync(ct);
    }
}

// ---------- Export (#6) ----------
public sealed record ExportUsersQuery(ListUsersQuery Filter, string Format, string ExportedBy) : IRequest<ExportedFile>;

public sealed class ExportUsersHandler(IAppDbContext db, ITableExporter exporter, ISensitiveDataProtector pii, IAuditLogger audit) : IRequestHandler<ExportUsersQuery, ExportedFile>
{
    public async Task<ExportedFile> Handle(ExportUsersQuery q, CancellationToken ct)
    {
        var rows = (await UserQueries.Project(await UserQueries.FilterAsync(db, q.Filter, ct)).Take(50_000).ToListAsync(ct)).Select(u => UserQueries.Decrypt(u, pii)).ToList();
        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(q.Filter.Q)) filters.Add(LabelText.Localize($"Từ khóa \"{q.Filter.Q}\""));
        if (q.Filter.OrganizationId.HasValue) filters.Add(LabelText.Localize($"Đơn vị: {await db.Organizations.Where(o => o.Id == q.Filter.OrganizationId).Select(o => o.Name).FirstOrDefaultAsync(ct)}"));
        if (q.Filter.RoleId.HasValue) filters.Add(LabelText.Localize($"Vai trò: {await db.Roles.Where(o => o.Id == q.Filter.RoleId).Select(o => o.Name).FirstOrDefaultAsync(ct)}"));
        if (q.Filter.GroupId.HasValue) filters.Add(LabelText.Localize($"Nhóm: {await db.UserGroups.Where(o => o.Id == q.Filter.GroupId).Select(o => o.Name).FirstOrDefaultAsync(ct)}"));
        if (!string.IsNullOrEmpty(q.Filter.Status)) filters.Add(LabelText.Localize($"Trạng thái: {q.Filter.Status switch { "inactive" => "Ngừng hoạt động", _ => "Hoạt động" }}"));
        var file = await exporter.ExportAsync(new TableExport("Danh sách người dùng",
            [new("Tên đăng nhập", 1.4f), new("Họ và tên", 2), new("Email", 2), new("Điện thoại", 1.2f), new("Đơn vị", 2.2f), new("Chức vụ", 1.4f),
             new("Vai trò", 1.8f), new("Dung lượng (đã dùng/cấp)", 1.6f), new("Trạng thái", 1.1f, Labels: true), new("Đăng nhập gần nhất", 1.4f)],
            rows.Select(u => (IReadOnlyList<string?>)[u.Username, u.FullName, u.Email, u.Phone, u.OrganizationName, u.Position,
                string.Join(", ", u.Roles.Select(r => r.Name)), $"{TextUtil.FormatBytes(u.UsedBytes)} / {TextUtil.FormatBytes(u.QuotaBytes)}",
                UserStatusNames.Of(u), u.LastLoginAt is { } l ? l.AddHours(7).ToString("dd/MM/yyyy HH:mm") : ""]).ToList(),
            filters.Count > 0 ? string.Join("; ", filters) : null, q.ExportedBy), q.Format, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Export, ResourceName: file.FileName, Detail: new { report = "users", rows = rows.Count }), ct);
        return file;
    }
}

// ---------- Create / update (#4, #5) ----------
// ---------- Lock / unlock / reset password / delete ----------
