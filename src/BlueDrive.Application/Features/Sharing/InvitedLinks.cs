using System.Net;
using System.Security.Cryptography;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Sharing;

/// <summary>
/// Links for people outside the organisation, by email (OD-067, OneDrive "Specific people" with a verification code): whoever opens one names
/// a listed address and proves it with a code sent there. No account is made; BlueID guests stay the way to work together for longer.
/// </summary>
public sealed class LinkInvites(IAppDbContext db, ISensitiveDataProtector pii, ISettingsService settings, SharingPolicy policy, GuestService guests, IUserEmailQueue email,
    IConfiguration config, TimeProvider clock)
{
    public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(15), Between = TimeSpan.FromMinutes(1);
    public const int MaxAttempts = 5;

    /// <summary>What the policy still allows, also asked each time a link is opened: turning guests off closes the links already sent.</summary>
    public async Task<bool> AllowedAsync(Guid itemId, CancellationToken ct) =>
        await settings.GetAsync(SettingKeys.GuestEnabled, true, ct) && (await policy.EffectiveAsync(itemId, ct)).External >= ExternalSharing.NewAndExistingGuests;

    /// <summary>May this person send the item to these addresses; returns when the link ends at the latest.</summary>
    public async Task<DateTime?> CheckAsync(Guid uid, Guid itemId, IEnumerable<string> addresses, DateTime? expiresAt, CancellationToken ct)
    {
        await policy.EnsureMayShareOutsideAsync(uid, ct);
        await guests.EnsureEnabledAsync(ct);
        foreach (var a in addresses) await guests.EnsureDomainAsync(a, ct);
        var p = await policy.EffectiveAsync(itemId, ct);
        if (p.External < ExternalSharing.NewAndExistingGuests)
            throw new ForbiddenException($"Chính sách chia sẻ ({p.ExternalSource}: {SharingPolicy.Label(p.External)}) không cho phép chia sẻ cho người ngoài tổ chức.");
        return await policy.GuestExpiryAsync(expiresAt, ct);
    }

    public async Task<List<string>> AddressesAsync(Guid linkId, CancellationToken ct) =>
        [.. (await db.ShareLinkInvites.AsNoTracking().Where(i => i.LinkId == linkId).OrderBy(i => i.AddedAt).Select(i => i.Email).ToListAsync(ct)).Select(e => pii.Unprotect(e) ?? "")];

    /// <summary>Makes the link's list exactly these addresses; who is taken off can't open it any more, also in a page already open.</summary>
    public async Task SetAsync(ShareLink link, IReadOnlyCollection<string> addresses, CancellationToken ct)
    {
        var wanted = addresses.ToDictionary(a => pii.Hash(a)!, a => a);
        var hashes = wanted.Keys.ToList();
        await db.ShareLinkInvites.Where(i => i.LinkId == link.Id && !hashes.Contains(i.EmailHash)).ExecuteDeleteAsync(ct);
        var there = await db.ShareLinkInvites.Where(i => i.LinkId == link.Id).Select(i => i.EmailHash).ToListAsync(ct);
        foreach (var (hash, address) in wanted.Where(w => !there.Contains(w.Key)))
            db.ShareLinkInvites.Add(new ShareLinkInvite { LinkId = link.Id, EmailHash = hash, Email = pii.Protect(address)!, AddedAt = clock.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>In the language the person sharing uses BlueDrive in.</summary>
    public void MailInvitation(string to, string sharer, string itemName, string url, string? message)
    {
        if (!Localization.RequestLanguage.Vietnamese)
        {
            email.EnqueueOutside(to, $"[BlueDrive] {sharer} shared \"{itemName}\" with you",
                $"""
                <p>Hello,</p>
                <p><b>{WebUtility.HtmlEncode(sharer)}</b> shared <b>{WebUtility.HtmlEncode(itemName)}</b> with you on BlueDrive.</p>
                {(string.IsNullOrWhiteSpace(message) ? "" : $"<p><i>{WebUtility.HtmlEncode(message)}</i></p>")}
                <p><a href="{url}">Open</a> — the link works only with this email address: BlueDrive sends a verification code here when you open it.</p>
                """);
            return;
        }
        email.EnqueueOutside(to, $"[BlueDrive] {sharer} đã chia sẻ \"{itemName}\" với bạn",
            $"""
            <p>Xin chào,</p>
            <p><b>{WebUtility.HtmlEncode(sharer)}</b> đã chia sẻ <b>{WebUtility.HtmlEncode(itemName)}</b> với bạn trên BlueDrive.</p>
            {(string.IsNullOrWhiteSpace(message) ? "" : $"<p><i>{WebUtility.HtmlEncode(message)}</i></p>")}
            <p><a href="{url}">Mở tư liệu</a> — liên kết chỉ dùng được với địa chỉ email này: BlueDrive gửi mã xác minh tới đây khi bạn mở.</p>
            """);
    }

    /// <summary>Sends a new code when the address is on the list; says nothing otherwise, so the page can't be used to find out who is.</summary>
    public async Task SendCodeAsync(ShareLink link, string address, CancellationToken ct)
    {
        if (!await AllowedAsync(link.ResourceId, ct)) return;
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = pii.Hash(GuestService.Normalize(address));
        var invite = await db.ShareLinkInvites.AsNoTracking().FirstOrDefaultAsync(i => i.LinkId == link.Id && i.EmailHash == hash, ct);
        if (invite is null) return;
        var code = RandomNumberGenerator.GetInt32(100_000_000).ToString("D8");
        var before = now - Between;
        // One code a minute, also when the button is pressed twice at once.
        if (await db.ShareLinkInvites.Where(i => i.Id == invite.Id && (i.CodeSentAt == null || i.CodeSentAt < before))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.CodeHash, CodeHash(invite.Id, code)).SetProperty(i => i.CodeSentAt, now).SetProperty(i => i.Attempts, 0), ct) == 0) return;
        var name = await db.Securables.AsNoTracking().Where(s => s.Id == link.ResourceId).Select(s => s.Name).FirstOrDefaultAsync(ct) ?? "";
        // Queued: a mail server's delay (or failure) would tell a listed address from another one.
        if (!Localization.RequestLanguage.Vietnamese)
        {
            email.EnqueueOutside(pii.Unprotect(invite.Email)!, $"[BlueDrive] Verification code: {code}",
                $"""
                <p>The code to open <b>{WebUtility.HtmlEncode(name)}</b> on BlueDrive:</p>
                <p style="font-size:24px;letter-spacing:4px"><b>{code}</b></p>
                <p>The code works once, within {(int)CodeLife.TotalMinutes} minutes. If you did not ask for it, ignore this email.</p>
                """);
            return;
        }
        email.EnqueueOutside(pii.Unprotect(invite.Email)!, $"[BlueDrive] Mã xác minh: {code}",
            $"""
            <p>Mã để mở <b>{WebUtility.HtmlEncode(name)}</b> trên BlueDrive:</p>
            <p style="font-size:24px;letter-spacing:4px"><b>{code}</b></p>
            <p>Mã dùng một lần, trong {(int)CodeLife.TotalMinutes} phút. Nếu bạn không yêu cầu mã này, hãy bỏ qua email.</p>
            """);
    }

    /// <summary>The invitation the code proves; each code counts its wrong tries and works once.</summary>
    public async Task<Guid> VerifyAsync(ShareLink link, string? address, string? code, CancellationToken ct)
    {
        if (!await AllowedAsync(link.ResourceId, ct)) throw new ForbiddenException("Tổ chức không còn cho phép chia sẻ tư liệu này ra ngoài.");
        var hash = pii.Hash(GuestService.Normalize(address ?? ""));
        var since = clock.GetUtcNow().UtcDateTime - CodeLife;
        var invite = await db.ShareLinkInvites.AsNoTracking().Where(i => i.LinkId == link.Id && i.EmailHash == hash).Select(i => (Guid?)i.Id).FirstOrDefaultAsync(ct);
        var wrong = new AppException("Mã không đúng hoặc đã hết hạn. Hãy kiểm tra lại hoặc lấy mã mới.");
        if (invite is not { } id) throw wrong;
        // The try is counted before the code is compared: many at once don't get more than their number.
        if (await db.ShareLinkInvites.Where(i => i.Id == id && i.CodeHash != null && i.CodeSentAt > since && i.Attempts < MaxAttempts)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Attempts, i => i.Attempts + 1), ct) == 0) throw wrong;
        var given = CodeHash(id, (code ?? "").Trim());
        if (await db.ShareLinkInvites.Where(i => i.Id == id && i.CodeHash == given)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.CodeHash, (string?)null).SetProperty(i => i.VerifiedAt, clock.GetUtcNow().UtcDateTime), ct) == 0) throw wrong;
        return id;
    }

    private string CodeHash(Guid invite, string code) => pii.Hash($"{invite:N}:{code}")!;
}

/// <summary>The visitor asks for a code; the answer is the same whether or not the address is on the list.</summary>
public sealed record SendLinkCodeCommand(string Token, string Email) : IRequest<Unit>;

public sealed class SendLinkCodeHandler(IAppDbContext db, LinkInvites invites, TimeProvider clock) : IRequestHandler<SendLinkCodeCommand, Unit>
{
    public async Task<Unit> Handle(SendLinkCodeCommand cmd, CancellationToken ct)
    {
        var link = await PublicLinks.LoadActiveAsync(db, cmd.Token, clock.GetUtcNow().UtcDateTime, ct);
        if (link.Scope == ShareLinkScope.Invited) await invites.SendCodeAsync(link, cmd.Email ?? "", ct);
        return Unit.Value;
    }
}

/// <summary>Takes one address off an invited link; with nobody left the link is revoked.</summary>
public sealed record RemoveLinkInviteCommand(Guid LinkId, string Email) : IRequest<Unit>;

public sealed class RemoveLinkInviteHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, ISensitiveDataProtector pii, IAuditLogger audit,
    ISender mediator) : IRequestHandler<RemoveLinkInviteCommand, Unit>
{
    public async Task<Unit> Handle(RemoveLinkInviteCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var link = await db.ShareLinks.AsNoTracking().FirstOrDefaultAsync(l => l.Id == cmd.LinkId && l.Scope == ShareLinkScope.Invited, ct)
            ?? throw new NotFoundException("Không tìm thấy liên kết chia sẻ.");
        if (link.CreatedBy != uid) await auth.EnsureAsync(uid, link.ResourceType, link.ResourceId, AccessLevel.Manage, ct);
        var hash = pii.Hash(GuestService.Normalize(cmd.Email ?? ""));
        if (await db.ShareLinkInvites.Where(i => i.LinkId == link.Id && i.EmailHash == hash).ExecuteDeleteAsync(ct) == 0) return Unit.Value;
        if (!await db.ShareLinkInvites.AnyAsync(i => i.LinkId == link.Id, ct)) await mediator.Send(new RevokeShareLinkCommand(link.Id), ct);
        else await audit.LogAsync(new AuditEntry(AuditAction.PermissionRevoked, link.ResourceType, link.ResourceId, null, null, new { shareLink = link.Id, invite = true }), ct);
        return Unit.Value;
    }
}
