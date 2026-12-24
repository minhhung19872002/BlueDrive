using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using BlueDrive.Api.Controllers;
using BlueDrive.Api.Wopi;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Sharing;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace BlueDrive.Api.WebDav;

/// <summary>The desktop programs of Microsoft Office and their URI schemes (OD-130, "Open in desktop app").</summary>
public static class OfficeApps
{
    private static readonly Dictionary<string, string> Schemes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["doc"] = "ms-word", ["docx"] = "ms-word", ["docm"] = "ms-word", ["dotx"] = "ms-word", ["rtf"] = "ms-word", ["odt"] = "ms-word",
        ["xls"] = "ms-excel", ["xlsx"] = "ms-excel", ["xlsm"] = "ms-excel", ["xlsb"] = "ms-excel", ["xltx"] = "ms-excel", ["ods"] = "ms-excel", ["csv"] = "ms-excel",
        ["ppt"] = "ms-powerpoint", ["pptx"] = "ms-powerpoint", ["pptm"] = "ms-powerpoint", ["ppsx"] = "ms-powerpoint", ["potx"] = "ms-powerpoint", ["odp"] = "ms-powerpoint",
    };

    public static string? SchemeOf(string? extension) => Schemes.GetValueOrDefault(extension?.TrimStart('.') ?? "");

    /// <summary>Office refuses addresses much longer than this.</summary>
    private const int MaxUrl = 250;

    /// <summary>
    /// The file's name as the last part of the address, which the program shows as the title: without the characters Office reads
    /// specially, and without accents, then shorter, when the encoded address would be too long.
    /// </summary>
    public static string UrlName(string fileName, int room)
    {
        var extension = Path.GetExtension(fileName);
        var stem = Regex.Replace(Path.GetFileNameWithoutExtension(fileName), "[%#?&+\"'<>|:*/\\\\~;]", "_").Trim(' ', '.');
        bool Fits(string s) => Uri.EscapeDataString(s + extension).Length <= room;
        if (!Fits(stem)) stem = string.Concat(stem.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).Replace('đ', 'd').Replace('Đ', 'D');
        while (stem.Length > 1 && !Fits(stem)) stem = stem[..^(char.IsLowSurrogate(stem[^1]) ? 2 : 1)];
        return (stem.Length == 0 ? "document" : stem) + extension;
    }

    public static string Url(string webBase, string token, string fileName, out string name)
    {
        var start = $"{webBase}/dav/{token}/";
        name = UrlName(fileName, Math.Max(20, MaxUrl - start.Length));
        return start + Uri.EscapeDataString(name);
    }
}

/// <summary>Opening a file in Word, Excel or PowerPoint on the computer.</summary>
/// <param name="Uri">What the browser hands to the program (<c>ms-word:ofe|u|https://…</c>).</param>
/// <param name="CanEdit">False: it opens read-only.</param>
public sealed record DesktopLinkDto(string Uri, bool CanEdit, DateTime ExpiresAt);

[Route("api/v1/files/{id:guid}/desktop-link")]
public sealed class DesktopLinksController(WopiOptions options, IAppDbContext db, IItemPermissionService engine, IAuditLogger audit, ICurrentUser me, TimeProvider clock,
    Libraries libraries, Labels labels, IVaultGate vault) : ApiControllerBase
{
    /// <summary>
    /// A private address of the file for a desktop program: it works for this person and this file only, with the rights they have at each
    /// request, and stops when it was not used for 12 hours. The file goes to the computer, so the right to download it is needed.
    /// </summary>
    [HttpPost]
    public async Task<DesktopLinkDto> Create(Guid id, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var rights = await engine.DemandAsync(uid, id, AccessRight.ViewItems, ct);
        if (vault.Used) throw new AppException("Tệp trong Kho cá nhân chỉ mở được trong trình duyệt.");
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && !f.IsDeleted, ct) ?? throw new NotFoundException("Không tìm thấy tệp.");
        if (OfficeApps.SchemeOf(file.Extension) is not { } scheme) throw new AppException($"Không có ứng dụng Office nào trên máy mở được tệp .{file.Extension}.");
        if (!rights.Has(AccessRight.Download) || (await labels.ForAsync(id, ct))?.Label.Watermark == true)
            throw new ForbiddenException("Bạn chỉ được xem tệp này trong trình duyệt.");
        await ScanGate.EnsureAsync(db, file, Libraries.VersionFor(file, rights), uid, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        await db.DesktopLinks.Where(l => l.UserId == uid && l.ExpiresAt < now).ExecuteDeleteAsync(ct);
        var token = Base64UrlEncoder.Encode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        var url = OfficeApps.Url(options.WebBaseUrl, token, file.Name, out var name);
        var canEdit = await DesktopFiles.MayWriteAsync(libraries, rights, file, uid, ct);
        var link = new DesktopLink { UserId = uid, FileId = id, TokenHash = PublicLinks.Hash(token), Name = name, CreatedAt = now, ExpiresAt = now + DesktopFiles.Unused };
        db.DesktopLinks.Add(link);
        await db.SaveChangesAsync(ct);
        await RecentTracker.TouchAsync(db, uid, id, canEdit ? "edit" : "view", now, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.Download, ResourceType.File, file.Id, file.Name, file.WorkspaceId, new { desktopApp = scheme, edit = canEdit }), ct);
        return new DesktopLinkDto($"{scheme}:{(canEdit ? "ofe" : "ofv")}|u|{url}", canEdit, link.ExpiresAt);
    }
}

public static class DesktopFiles
{
    /// <summary>A link stops when it was not used for this long…</summary>
    public static readonly TimeSpan Unused = TimeSpan.FromHours(12);
    /// <summary>…and in any case after this long: the address stays in the program's list of recent files.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromDays(3);

    public static async Task<bool> MayWriteAsync(Libraries libraries, AccessRight rights, StoredFile file, Guid uid, CancellationToken ct)
    {
        // Someone who does not see drafts reads the published version: saving it would throw the draft away.
        if (!WopiFiles.MayWrite(rights, file, uid) || Libraries.VersionFor(file, rights) != file.CurrentVersionId) return false;
        try { await libraries.EnsureMayChangeContentAsync(file, uid, ct); }
        catch (AppException) { return false; }
        return true;
    }
}

/// <summary>
/// Requests of the desktop programs carry no sign-in: the private address names the person. From here on the request is theirs — tenant,
/// rights, audit, allowed networks.
/// </summary>
public static partial class DesktopLinkAuthentication
{
    public const string Item = "desktop-link";

    [GeneratedRegex(@"^/dav/(?<token>[A-Za-z0-9_-]{32})(?:/|$)", RegexOptions.CultureInvariant)]
    private static partial Regex LinkPath();

    public static void UseDesktopLinks(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/dav"))
        {
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity());
            if (LinkPath().Match(ctx.Request.Path.Value ?? "") is { Success: true } match) await SignInAsync(ctx, PublicLinks.Hash(match.Groups["token"].Value));
        }
        await next();
    });

    private static async Task SignInAsync(HttpContext ctx, string hash)
    {
        var services = ctx.RequestServices;
        var db = services.GetRequiredService<IAppDbContext>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var found = await db.DesktopLinks.IgnoreQueryFilters([Tenancy.QueryFilter]).AsNoTracking().Where(l => l.TokenHash == hash && l.ExpiresAt > now)
            .Select(l => new { Link = l, Tenant = EF.Property<Guid>(l, "TenantId") }).FirstOrDefaultAsync(ctx.RequestAborted);
        if (found is null) return;
        services.GetRequiredService<ITenantSwitch>().Use(found.Tenant);
        var user = await db.Users.AsNoTracking().Where(u => u.Id == found.Link.UserId && u.IsActive).Select(u => new { u.Username }).FirstOrDefaultAsync(ctx.RequestAborted);
        if (user is null) return;
        // Signed out everywhere since the link was made (password changed, sessions revoked, licence taken), or the tenant suspended.
        var made = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", found.Link.UserId.ToString()), new Claim("tid", found.Tenant.ToString()),
            new Claim("iat", new DateTimeOffset(DateTime.SpecifyKind(found.Link.CreatedAt, DateTimeKind.Utc)).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture))]));
        if (await services.GetRequiredService<BlueID.AspNetCore.IBlueIdRevocations>().CheckAsync(made, ctx.RequestAborted) is not null) return;
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", found.Link.UserId.ToString()), new Claim("preferred_username", user.Username)], "desktop-link", "preferred_username", null));
        ctx.Items[Item] = found.Link;
        var until = now + DesktopFiles.Unused;
        var end = found.Link.CreatedAt + DesktopFiles.Longest;
        if (until > end) until = end;
        if (until - found.Link.ExpiresAt > TimeSpan.FromMinutes(10))
            await db.DesktopLinks.Where(l => l.Id == found.Link.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.ExpiresAt, until), ctx.RequestAborted);
    }
}
