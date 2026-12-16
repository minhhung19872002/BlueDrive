using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Pages;

// SharePoint's automatic news digest (SP-149): instead of choosing news and sending by hand (S-504), a site sends its digest daily or
// weekly at 08:00 Vietnam time with the news published since the last digest. Recipients are fixed people and groups, as in S-504;
// each gets only the news they can open, and nothing goes out when there is no news.

/// <summary>A recipient, so the form shows names and not ids.</summary>
public sealed record DigestRecipientDto(Guid Id, string Username, string FullName, string? OrganizationName, Guid? AvatarFileId);

public sealed record NewsDigestScheduleDto(bool Enabled, string Frequency, int DayOfWeek, string Subject, string? Intro, IReadOnlyList<Guid> UserIds,
    IReadOnlyList<Guid> GroupIds, DateTime? LastSentAt, DateTime? NextRunAt, IReadOnlyList<DigestRecipientDto> Users);

public sealed record GetNewsDigestScheduleQuery(Guid SiteId) : IRequest<NewsDigestScheduleDto?>;

public sealed record SaveNewsDigestScheduleCommand(Guid SiteId, bool Enabled, string Frequency, int DayOfWeek, string Subject, string? Intro,
    IReadOnlyList<Guid>? UserIds, IReadOnlyList<Guid>? GroupIds) : IRequest<NewsDigestScheduleDto>;

/// <summary>Sends the digests that are due (job "news-digests", hourly); returns how many digests went out.</summary>
public sealed record RunNewsDigestSchedulesCommand : IRequest<int>;

internal sealed record DigestRecipients(List<Guid> UserIds, List<Guid> GroupIds);

public static class NewsDigestTiming
{
    /// <summary>Vietnam has no daylight saving: 08:00 there is 01:00 UTC.</summary>
    private static readonly TimeSpan SendAtUtc = TimeSpan.FromHours(1);

    /// <summary>The first 08:00 (Vietnam) after <paramref name="now"/>, on the chosen weekday for a weekly digest.</summary>
    public static DateTime NextRun(DateTime now, string frequency, int dayOfWeek)
    {
        var next = now.Date + SendAtUtc;
        if (next <= now) next = next.AddDays(1);
        if (frequency == "weekly")
            while ((int)next.DayOfWeek != dayOfWeek) next = next.AddDays(1);
        return DateTime.SpecifyKind(next, DateTimeKind.Utc);
    }
}

public sealed class NewsDigestScheduleHandlers(IAppDbContext db, SiteAccess sites, IItemPermissionService engine, IEmailSender email, ISensitiveDataProtector pii,
    IConfiguration config, IAuditLogger audit, TimeProvider clock)
    : IRequestHandler<GetNewsDigestScheduleQuery, NewsDigestScheduleDto?>, IRequestHandler<SaveNewsDigestScheduleCommand, NewsDigestScheduleDto>,
      IRequestHandler<RunNewsDigestSchedulesCommand, int>
{
    /// <summary>A first digest covers at most this far back, so turning it on does not mail months of news.</summary>
    private static readonly TimeSpan FirstWindow = TimeSpan.FromDays(7);
    private const int MaxNews = 30;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static DigestRecipients Read(string json) =>
        JsonSerializer.Deserialize<DigestRecipients>(json, Json) is { } r ? new DigestRecipients(r.UserIds ?? [], r.GroupIds ?? []) : new DigestRecipients([], []);

    private async Task<NewsDigestScheduleDto> ToDtoAsync(NewsDigestSchedule s, CancellationToken ct)
    {
        var r = Read(s.Recipients);
        var users = await db.Users.AsNoTracking().Where(u => r.UserIds.Contains(u.Id))
            .Select(u => new DigestRecipientDto(u.Id, u.Username, u.FullName, u.Organization != null ? u.Organization.Name : null, u.AvatarFileId)).ToListAsync(ct);
        return new NewsDigestScheduleDto(s.Enabled, s.Frequency, s.DayOfWeek, s.Subject, s.Intro, r.UserIds, r.GroupIds, s.LastSentAt, s.Enabled ? s.NextRunAt : null, users);
    }

    private async Task<Site> DemandAsync(Guid siteId, CancellationToken ct)
    {
        var (site, _) = await sites.LoadAsync(siteId, ct);
        await sites.DemandWriteAsync(site, AccessRight.AddAndCustomizePages, "Bạn không có quyền đặt lịch gửi thư tóm tắt tin của site này.", ct);
        return site;
    }

    public async Task<NewsDigestScheduleDto?> Handle(GetNewsDigestScheduleQuery q, CancellationToken ct)
    {
        await DemandAsync(q.SiteId, ct);
        var s = await db.NewsDigestSchedules.AsNoTracking().FirstOrDefaultAsync(x => x.SiteId == q.SiteId, ct);
        return s is null ? null : await ToDtoAsync(s, ct);
    }

    public async Task<NewsDigestScheduleDto> Handle(SaveNewsDigestScheduleCommand cmd, CancellationToken ct)
    {
        var site = await DemandAsync(cmd.SiteId, ct);
        if (cmd.Frequency is not ("daily" or "weekly")) throw new AppException("Tần suất gửi phải là hằng ngày hoặc hằng tuần.");
        if (cmd.DayOfWeek is < 0 or > 6) throw new AppException("Ngày gửi trong tuần không hợp lệ.");
        var subject = cmd.Subject?.Trim() ?? "";
        if (subject.Length is 0 or > 255) throw new AppException("Tiêu đề thư từ 1 đến 255 ký tự.");
        if ((cmd.Intro?.Length ?? 0) > 4000) throw new AppException("Lời dẫn tối đa 4000 ký tự.");
        var users = (cmd.UserIds ?? []).Distinct().ToList();
        var groups = (cmd.GroupIds ?? []).Distinct().ToList();
        // Turning it on needs recipients (and no more than a digest sent by hand may have).
        if (cmd.Enabled) await NewsDigestMail.RecipientsAsync(db, users, groups, ct);

        var s = await db.NewsDigestSchedules.FirstOrDefaultAsync(x => x.SiteId == site.Id, ct);
        if (s is null)
        {
            s = new NewsDigestSchedule { SiteId = site.Id, TenantId = site.TenantId };
            db.NewsDigestSchedules.Add(s);
        }
        s.Enabled = cmd.Enabled;
        s.Frequency = cmd.Frequency;
        s.DayOfWeek = cmd.DayOfWeek;
        s.Subject = subject;
        s.Intro = string.IsNullOrWhiteSpace(cmd.Intro) ? null : cmd.Intro;
        s.Recipients = JsonSerializer.Serialize(new DigestRecipients(users, groups), Json);
        s.NextRunAt = NewsDigestTiming.NextRun(Now, s.Frequency, s.DayOfWeek);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.Site, site.Id, site.UrlAlias, site.SpaceId,
            new { digestSchedule = s.Enabled, s.Frequency, s.DayOfWeek, recipients = users.Count, groups = groups.Count }), ct);
        return await ToDtoAsync(s, ct);
    }

    public async Task<int> Handle(RunNewsDigestSchedulesCommand cmd, CancellationToken ct)
    {
        var now = Now;
        var due = await db.NewsDigestSchedules.Where(x => x.Enabled && x.NextRunAt <= now).OrderBy(x => x.NextRunAt).Take(100).ToListAsync(ct);
        var sentDigests = 0;
        foreach (var s in due)
        {
            var site = await db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.Id == s.SiteId && x.DeletedAt == null, ct);
            var since = s.LastSentAt ?? now - FirstWindow;
            // The schedule moves on whatever happens below, so a failing digest is not retried every hour.
            s.NextRunAt = NewsDigestTiming.NextRun(now, s.Frequency, s.DayOfWeek);
            if (site is null)
            {
                s.Enabled = false;
                await db.SaveChangesAsync(ct);
                continue;
            }
            var pages = await db.Pages.AsNoTracking()
                .Where(p => p.SiteId == site.Id && p.IsNews && p.DeletedAt == null && p.PublishedVersionId != null && p.PublishedAt > since && p.PublishedAt <= now)
                .OrderByDescending(p => p.PublishedAt).Take(MaxNews).ToListAsync(ct);
            if (pages.Count == 0)
            {
                await db.SaveChangesAsync(ct);
                continue;
            }
            var r = Read(s.Recipients);
            int sent;
            try
            {
                sent = await NewsDigestMail.SendAsync(db, engine, email, pii, config, site, s.Subject, s.Intro, pages, r.UserIds, r.GroupIds, ct);
            }
            catch (AppException)
            {
                // Recipients left (people removed from the groups): nothing to send; the owner sees it in the schedule.
                await db.SaveChangesAsync(ct);
                continue;
            }
            s.LastSentAt = now;
            db.NewsDigests.Add(new NewsDigest
            {
                SiteId = site.Id, Subject = s.Subject, Intro = s.Intro, PageIds = JsonSerializer.Serialize(pages.Select(p => p.Id)),
                Recipients = s.Recipients, SentAt = now, SentCount = sent, TenantId = site.TenantId,
            });
            await db.SaveChangesAsync(ct);
            await audit.LogAsync(new AuditEntry(AuditAction.Share, ResourceType.Site, site.Id, s.Subject, site.SpaceId,
                new { digest = true, automatic = true, news = pages.Count, sent }), ct);
            sentDigests++;
        }
        return sentDigests;
    }
}
