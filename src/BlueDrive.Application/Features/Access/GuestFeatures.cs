using System.Net;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Access;

/// <summary>
/// Guests from outside (spec 2, 5.4) are BlueID guests of the tenant (<c>acct = guest</c>): the tenant's administrator invites them at BlueID,
/// which also ends them (review, expiry) — BlueDrive receives them through the directory sync like everyone else (step B9). Sharing by email
/// finds the person or guest with that address; guests see only what is shared with them directly and cannot look up people.
/// </summary>
public sealed class GuestService(IAppDbContext db, ISettingsService settings, SharingPolicy policy, ISensitiveDataProtector pii, IEmailSender email,
    IConfiguration config)
{
    public static string Normalize(string email) => email.Trim().ToLowerInvariant();

    /// <summary>The user an email stands for when sharing: a person or a guest of the tenant (BlueID's directory) with that email.</summary>
    public async Task<(Guid UserId, bool IsGuest)> ResolveAsync(string rawEmail, Guid itemId, CancellationToken ct)
    {
        var address = Normalize(rawEmail);
        if (!System.Net.Mail.MailAddress.TryCreate(address, out _) || !address.Contains('@')) throw new AppException($"Email \"{rawEmail}\" không hợp lệ.");
        var hash = pii.Hash(address);
        var known = await db.Users.FirstOrDefaultAsync(u => u.EmailHash == hash, ct)
            ?? throw new AppException($"{address} chưa có trong danh bạ của tổ chức. Người ngoài tổ chức cần được mời làm khách ở BlueID trước.");
        if (!known.IsActive) throw new AppException($"Tài khoản của {address} đã bị vô hiệu hóa.");
        if (!known.IsGuest) return (known.Id, false);
        await EnsureEnabledAsync(ct);
        await EnsureDomainAsync(address, ct);
        var p = await policy.EffectiveAsync(itemId, ct);
        if (p.External < ExternalSharing.ExistingGuests)
            throw new ForbiddenException($"Chính sách chia sẻ ({p.ExternalSource}: {SharingPolicy.Label(p.External)}) không cho phép chia sẻ cho khách.");
        return (known.Id, true);
    }

    /// <summary>The addresses nobody in the tenant's directory has: people outside, reached by an invited link (OD-067).</summary>
    public async Task<List<string>> UnknownAsync(IReadOnlyCollection<string> addresses, CancellationToken ct)
    {
        foreach (var a in addresses)
            if (!System.Net.Mail.MailAddress.TryCreate(a, out var parsed) || parsed.Address != a) throw new AppException($"Email \"{a}\" không hợp lệ.");
        var byHash = addresses.ToDictionary(a => pii.Hash(a)!, a => a);
        var hashes = byHash.Keys.ToList();
        var known = await db.Users.Where(u => u.EmailHash != null && hashes.Contains(u.EmailHash)).Select(u => u.EmailHash!).ToListAsync(ct);
        return [.. byHash.Where(x => !known.Contains(x.Key)).Select(x => x.Value)];
    }

    public async Task EnsureEnabledAsync(CancellationToken ct)
    {
        if (!await settings.GetAsync(SettingKeys.GuestEnabled, true, ct)) throw new ForbiddenException("Quản trị hệ thống chưa cho phép chia sẻ cho khách bên ngoài.");
    }

    public async Task EnsureDomainAsync(string address, CancellationToken ct)
    {
        var domain = address[(address.IndexOf('@') + 1)..];
        var allowed = await settings.GetAsync(SettingKeys.GuestAllowedDomains, Array.Empty<string>(), ct);
        var blocked = await settings.GetAsync(SettingKeys.GuestBlockedDomains, Array.Empty<string>(), ct);
        bool Matches(string d) => domain == d.Trim().TrimStart('@').ToLowerInvariant() || domain.EndsWith("." + d.Trim().TrimStart('@').ToLowerInvariant());
        if ((allowed.Length > 0 && !allowed.Any(Matches)) || blocked.Any(Matches))
            throw new ForbiddenException($"Không được chia sẻ cho khách có email thuộc tên miền {domain}.");
    }

    /// <summary>The "shared with you" email to a guest: the link opens BlueDrive, where they sign in through BlueID.</summary>
    public async Task SendInvitationAsync(Guid guestId, string sharer, string itemName, string next, string? message, CancellationToken ct)
    {
        var to = pii.Unprotect(await db.Users.Where(u => u.Id == guestId).Select(u => u.Email).FirstAsync(ct));
        if (string.IsNullOrWhiteSpace(to)) return;
        var link = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/') + next;
        if (!Localization.RequestLanguage.Vietnamese)
        {
            await email.SendAsync(to, $"[BlueDrive] {sharer} shared \"{itemName}\" with you",
                $"""
                <p>Hello,</p>
                <p><b>{WebUtility.HtmlEncode(sharer)}</b> shared <b>{WebUtility.HtmlEncode(itemName)}</b> with you on BlueDrive.</p>
                {(string.IsNullOrWhiteSpace(message) ? "" : $"<p><i>{WebUtility.HtmlEncode(message)}</i></p>")}
                <p><a href="{link}">Open</a> — sign in with your BlueID guest account.</p>
                """, ct);
            return;
        }
        await email.SendAsync(to, $"[BlueDrive] {sharer} đã chia sẻ \"{itemName}\" với bạn",
            $"""
            <p>Xin chào,</p>
            <p><b>{WebUtility.HtmlEncode(sharer)}</b> đã chia sẻ <b>{WebUtility.HtmlEncode(itemName)}</b> với bạn trên BlueDrive.</p>
            {(string.IsNullOrWhiteSpace(message) ? "" : $"<p><i>{WebUtility.HtmlEncode(message)}</i></p>")}
            <p><a href="{link}">Mở tư liệu</a> — bạn đăng nhập bằng tài khoản khách BlueID của mình.</p>
            """, ct);
    }
}

// ---------- Administration ("Khách bên ngoài") ----------

public sealed record GuestDto(Guid Id, string Email, string Name, DateTime? LastLoginAt, bool IsActive, int SharedItems);

/// <summary>The tenant's guests and how much is shared with each (inviting, reviewing and removing them happen at BlueID).</summary>
public sealed record ListGuestsQuery(string? Q) : IRequest<IReadOnlyList<GuestDto>>;

public sealed class GuestAdminHandlers(IAppDbContext db, ISensitiveDataProtector pii) : IRequestHandler<ListGuestsQuery, IReadOnlyList<GuestDto>>
{
    public async Task<IReadOnlyList<GuestDto>> Handle(ListGuestsQuery q, CancellationToken ct)
    {
        var rows = await db.Users.AsNoTracking().Where(u => u.IsGuest).OrderBy(u => u.FullName).Take(1000).ToListAsync(ct);
        var ids = rows.Select(u => u.Id).ToList();
        var counts = await db.AclEntries.AsNoTracking().Where(e => ids.Contains(e.PrincipalId)).GroupBy(e => e.PrincipalId).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var list = rows.Select(u => new GuestDto(u.Id, pii.Unprotect(u.Email) ?? "", u.FullName, u.LastLoginAt, u.IsActive, counts.GetValueOrDefault(u.Id))).ToList();
        if (!string.IsNullOrWhiteSpace(q.Q))
            list = list.Where(g => g.Email.Contains(q.Q.Trim(), StringComparison.OrdinalIgnoreCase) || g.Name.Contains(q.Q.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        return list;
    }
}
