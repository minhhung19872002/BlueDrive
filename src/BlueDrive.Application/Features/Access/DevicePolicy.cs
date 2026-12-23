using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;

namespace BlueDrive.Application.Features.Access;

/// <summary>What the device of this request takes away (OD-086, SP-296). Depends on the session, so it is applied after every cached decision.</summary>
public sealed class DevicePolicy(ICurrentUser me, ISettingsService settings)
{
    private UnmanagedDeviceAccess? _organization;

    public static UnmanagedDeviceAccess Parse(string? value) => value switch
    {
        "web_only" => UnmanagedDeviceAccess.WebOnly,
        "blocked" => UnmanagedDeviceAccess.Blocked,
        _ => UnmanagedDeviceAccess.Full,
    };

    /// <summary>The organisation's rule for the device of this request: "full" on its own devices.</summary>
    public async Task<UnmanagedDeviceAccess> OrganizationAsync(CancellationToken ct) => !me.OnUnmanagedDevice ? UnmanagedDeviceAccess.Full
        : _organization ??= Parse(await settings.GetAsync(SettingKeys.AccessUnmanagedDevices, "full", ct));

    /// <summary>The rule for something of a Space (<paramref name="site"/>: its site's own); only for the person making the request.</summary>
    public async Task<UnmanagedDeviceAccess> ForAsync(Guid userId, UnmanagedDeviceAccess site, CancellationToken ct)
    {
        if (!me.OnUnmanagedDevice || me.UserId != userId) return UnmanagedDeviceAccess.Full;
        var organization = await OrganizationAsync(ct);
        return organization > site ? organization : site;
    }

    public static AccessRight Apply(UnmanagedDeviceAccess access, AccessRight rights) => access switch
    {
        UnmanagedDeviceAccess.Blocked => AccessRight.None,
        UnmanagedDeviceAccess.WebOnly => rights & ~(AccessRight.Download | AccessRight.Print | AccessRight.CopyContent),
        _ => rights,
    };

    /// <summary>
    /// Why this administrator may not set the rule now: where BlueID does not check devices every device would be a foreign one, and "blocked"
    /// from such a device would shut them out at once.
    /// </summary>
    public static string? Refusal(ICurrentUser me, UnmanagedDeviceAccess wanted) => wanted switch
    {
        UnmanagedDeviceAccess.Full => null,
        _ when me.ManagedDevice is null => "BlueID chưa kiểm tra thiết bị của tổ chức. Hãy bật kiểm tra thiết bị ở BlueID, đăng nhập lại rồi thử lại.",
        UnmanagedDeviceAccess.Blocked when me.ManagedDevice == false => "Bạn đang dùng thiết bị không phải của tổ chức: đặt mức chặn từ đây sẽ tự khoá mình.",
        _ => null,
    };
}
