using System.Net;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Settings;

/// <param name="Platform">A platform setting (SettingKeys.PlatformOnly), the same for every tenant.</param>
/// <param name="Editable">Whether this request may change it: a platform setting only in the platform tenant (step B8e).</param>
public sealed record SettingDto(string Key, string Group, string Label, string Type, JsonElement Value, JsonElement Default, bool Platform = false, bool Editable = true);

public sealed record ListSettingsQuery : IRequest<IReadOnlyList<SettingDto>>;

public sealed class ListSettingsHandler(ISettingsService settings, ITenantContext tenant, PlatformTenant platform) : IRequestHandler<ListSettingsQuery, IReadOnlyList<SettingDto>>
{
    public async Task<IReadOnlyList<SettingDto>> Handle(ListSettingsQuery q, CancellationToken ct)
    {
        var stored = await settings.GetAllAsync(ct);
        var operatorHere = platform.IsCurrent(tenant);
        return SettingKeys.All.Select(d =>
        {
            var def = JsonSerializer.SerializeToElement(d.Default);
            var val = stored.TryGetValue(d.Key, out var json) ? JsonDocument.Parse(json).RootElement.Clone() : def;
            var isPlatform = SettingKeys.PlatformOnly.Contains(d.Key);
            return new SettingDto(d.Key, d.Group, d.Label, d.Type, val, def, isPlatform, !isPlatform || operatorHere);
        }).ToList();
    }
}

/// <summary>Public, non-sensitive branding values (app name, organization, logo) for the login screen and header.</summary>
public sealed record GetBrandingQuery : IRequest<Dictionary<string, string>>;

public sealed class GetBrandingHandler(ISettingsService settings) : IRequestHandler<GetBrandingQuery, Dictionary<string, string>>
{
    public async Task<Dictionary<string, string>> Handle(GetBrandingQuery q, CancellationToken ct) => new()
    {
        ["appName"] = await settings.GetAsync(SettingKeys.BrandingAppName, "BlueDrive", ct),
        ["orgName"] = await settings.GetAsync(SettingKeys.BrandingOrgName, "", ct),
        ["logoUrl"] = await settings.GetAsync(SettingKeys.BrandingLogoUrl, "", ct),
        ["governingBody"] = await settings.GetAsync(SettingKeys.ReportGoverningBody, "CỤC DÂN SỐ - BỘ Y TẾ", ct),
        ["showNationalHeader"] = (await settings.GetAsync(SettingKeys.ReportShowNationalHeader, true, ct)) ? "true" : "false",
        ["sessionIdleMinutes"] = (await settings.GetAsync(SettingKeys.SessionIdleMinutes, 30, ct)).ToString(),
    };
}

public sealed record SettingChange(string Key, string Label, string From, string To);

public sealed record UpdateSettingsCommand(Dictionary<string, JsonElement> Values) : IRequest<int>;

public sealed class UpdateSettingsHandler(IAppDbContext db, ISettingsService settings, ICurrentUser me, IAuditLogger audit, TimeProvider clock,
    ITenantContext tenant, PlatformTenant platform)
    : IRequestHandler<UpdateSettingsCommand, int>
{
    public async Task<int> Handle(UpdateSettingsCommand cmd, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var current = await settings.GetAllAsync(ct);
        var changes = new List<SettingChange>();
        foreach (var (key, value) in cmd.Values)
        {
            var def = SettingKeys.Find(key);
            if (def is null) { errors[key] = ["Khóa cấu hình không tồn tại."]; continue; }
            // A platform setting is the same for every tenant: only the platform's operators change it (step B8e).
            if (SettingKeys.PlatformOnly.Contains(key) && !platform.IsCurrent(tenant)) { errors[key] = ["Cấu hình của nền tảng: chỉ người vận hành nền tảng sửa được."]; continue; }
            var error = Validate(def, value);
            if (error is not null) { errors[key] = [error]; continue; }
            // Whoever sets the networks must be in one of them, or saving would shut them out at once.
            if (key == SettingKeys.AccessAllowedNetworks && value.GetArrayLength() > 0
                && !NetworkRanges.Contains(value.EnumerateArray().Select(r => r.GetString()!), IPAddress.TryParse(me.Ip, out var own) ? own : null))
            {
                errors[key] = [$"Danh sách phải gồm địa chỉ bạn đang dùng ({me.Ip}), nếu không bạn sẽ tự khoá mình."];
                continue;
            }
            if (key == SettingKeys.AccessUnmanagedDevices && Access.DevicePolicy.Refusal(me, Access.DevicePolicy.Parse(value.GetString())) is { } refusal
                && current.GetValueOrDefault(key) != value.GetRawText())
            {
                errors[key] = [refusal];
                continue;
            }
            var json = value.GetRawText();
            var old = current.GetValueOrDefault(key) ?? JsonSerializer.Serialize(def.Default);
            if (old == json) continue;
            await settings.SetAsync(key, value, ct);
            changes.Add(new SettingChange(key, def.Label, old, json));
        }
        if (errors.Count > 0) throw new RequestValidationException(errors);
        if (changes.Count == 0) return 0;
        db.ChangeLogs.Add(new ChangeLog
        {
            Version = typeof(UpdateSettingsHandler).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
            ChangeType = "config",
            Description = "Thay đổi cấu hình: " + string.Join("; ", changes.Select(c => c.Label)),
            AppliedBy = me.UserId,
            AppliedAt = clock.GetUtcNow().UtcDateTime,
        });
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceName: "Cấu hình hệ thống", Detail: new { changes }), ct);
        return changes.Count;
    }

    private static bool IsHttpsOrEmpty(string s) =>
        s.Length == 0 || (s.Length <= 2000 && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps);

    private static string? Validate(SettingKeys.Definition def, JsonElement v) => def.Type switch
    {
        "number" when v.ValueKind != JsonValueKind.Number || v.GetDouble() < 0 => "Giá trị phải là số không âm.",
        "boolean" when v.ValueKind is not (JsonValueKind.True or JsonValueKind.False) => "Giá trị phải là Có/Không.",
        "tags" when v.ValueKind != JsonValueKind.Array => "Giá trị phải là danh sách.",
        "networks" when v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > 200
            || v.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.String || !NetworkRanges.TryParse(r.GetString(), out _, out _))
            => "Mỗi mục phải là địa chỉ IP hoặc dải CIDR, ví dụ 203.0.113.0/24 (tối đa 200 mục).",
        "cron" when v.ValueKind != JsonValueKind.String || !CronUtil.IsValid(v.GetString()) => "Biểu thức lịch (cron) không hợp lệ, ví dụ: 0 2 * * * (2 giờ sáng hằng ngày).",
        "text" when v.ValueKind != JsonValueKind.String => "Giá trị phải là chuỗi.",
        "https_url" when v.ValueKind != JsonValueKind.String || !IsHttpsOrEmpty(v.GetString()!) => "Giá trị phải là địa chỉ https (hoặc để trống).",
        "external" when v.ValueKind != JsonValueKind.String || v.GetString() is not ("off" or "existing_guests" or "new_and_existing_guests" or "anyone")
            => "Mức chia sẻ ra ngoài không hợp lệ.",
        "link_scope" when v.ValueKind != JsonValueKind.String || v.GetString() is not ("existing" or "organization" or "anyone")
            => "Kiểu liên kết mặc định phải là existing, organization hoặc anyone.",
        "link_level" when v.ValueKind != JsonValueKind.String || v.GetString() is not ("view" or "edit")
            => "Quyền mặc định của liên kết phải là view hoặc edit.",
        "unmanaged_devices" when v.ValueKind != JsonValueKind.String || v.GetString() is not ("full" or "web_only" or "blocked")
            => "Mức truy cập phải là full, web_only hoặc blocked.",
        "site_creation" when v.ValueKind != JsonValueKind.String || v.GetString() is not ("everyone" or "approval" or "admins")
            => "Chính sách tạo site phải là everyone, approval hoặc admins.",
        _ => null,
    };
}

public static class CronUtil
{
    public static bool IsValid(string? expr)
    {
        if (string.IsNullOrWhiteSpace(expr)) return false;
        var parts = expr.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 5 && parts.All(p => System.Text.RegularExpressions.Regex.IsMatch(p, @"^[\d*/,\-]+$"));
    }
}

// ---------- Notifications ----------
public sealed record NotificationDto(Guid Id, string Type, string Title, string? Body, string? Link, bool IsRead, DateTime CreatedAt);

public sealed record ListNotificationsQuery(bool UnreadOnly = false) : PageQuery, IRequest<PagedResult<NotificationDto>>;

public sealed class ListNotificationsHandler(IAppDbContext db, ICurrentUser me) : IRequestHandler<ListNotificationsQuery, PagedResult<NotificationDto>>
{
    public async Task<PagedResult<NotificationDto>> Handle(ListNotificationsQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var page = await db.Notifications.AsNoTracking().Where(n => n.UserId == uid && (!q.UnreadOnly || !n.IsRead)).OrderByDescending(n => n.CreatedAt)
            .Select(n => new NotificationDto(n.Id, n.Type, n.Title, n.Body, n.Link, n.IsRead, n.CreatedAt)).ToPagedAsync(q, ct);
        return page with
        {
            Items = page.Items.Select(n =>
            {
                var (title, body) = Localization.NotificationText.Localize(n.Type, n.Title, n.Body);
                return n with { Title = title, Body = body };
            }).ToList(),
        };
    }
}

public sealed record UnreadNotificationCountQuery : IRequest<int>;

public sealed class UnreadNotificationCountHandler(IAppDbContext db, ICurrentUser me) : IRequestHandler<UnreadNotificationCountQuery, int>
{
    public Task<int> Handle(UnreadNotificationCountQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        return db.Notifications.CountAsync(n => n.UserId == uid && !n.IsRead, ct);
    }
}

public sealed record MarkNotificationsReadCommand(IReadOnlyList<Guid>? Ids) : IRequest<int>;

public sealed class MarkNotificationsReadHandler(IAppDbContext db, ICurrentUser me) : IRequestHandler<MarkNotificationsReadCommand, int>
{
    public Task<int> Handle(MarkNotificationsReadCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var q = db.Notifications.Where(n => n.UserId == uid && !n.IsRead);
        if (cmd.Ids is { Count: > 0 }) q = q.Where(n => cmd.Ids.Contains(n.Id));
        return q.ExecuteUpdateAsync(u => u.SetProperty(n => n.IsRead, true), ct);
    }
}

public sealed record UpdateProfileCommand(string FullName, string? Email, string? Phone, string? Position) : IRequest<Unit>;

public sealed class UpdateProfileHandler(IAppDbContext db, ICurrentUser me, ISensitiveDataProtector pii, IAuditLogger audit) : IRequestHandler<UpdateProfileCommand, Unit>
{
    public async Task<Unit> Handle(UpdateProfileCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.FullName)) throw new RequestValidationException(new Dictionary<string, string[]> { ["fullName"] = ["Vui lòng nhập họ và tên."] });
        if (!string.IsNullOrWhiteSpace(cmd.Email) && !System.Net.Mail.MailAddress.TryCreate(cmd.Email, out _))
            throw new RequestValidationException(new Dictionary<string, string[]> { ["email"] = ["Email không đúng định dạng."] });
        var user = await db.Users.FirstAsync(u => u.Id == me.RequireUserId(), ct);
        var hash = pii.Hash(cmd.Email);
        if (hash is not null && await db.Users.AnyAsync(u => u.EmailHash == hash && u.Id != user.Id, ct))
            throw new RequestValidationException(new Dictionary<string, string[]> { ["email"] = ["Email đã được sử dụng cho tài khoản khác."] });
        user.FullName = cmd.FullName.Trim();
        user.Email = pii.Protect(cmd.Email);
        user.EmailHash = hash;
        user.Phone = pii.Protect(cmd.Phone);
        user.Position = cmd.Position?.Trim();
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Edit, ResourceName: $"Hồ sơ cá nhân {user.Username}", Detail: new { entity = "profile" }), ct);
        return Unit.Value;
    }
}
