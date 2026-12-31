using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Feedback;

/// <summary>
/// May the survey be shown to the caller now (BlueAdmin contract 10.5)? A yes counts as asked: they are not asked again for 90 days,
/// whatever they do with it. Also notes when the person was first seen, survey on or off.
/// </summary>
public sealed record AskNpsCommand : IRequest<bool>;

/// <summary>The answer. A comment travels as ordinary feedback without the sender (contract 11.1).</summary>
public sealed record AnswerNpsCommand(int Score, string? Area, string? Comment) : IRequest;

public sealed class AnswerNpsValidator : AbstractValidator<AnswerNpsCommand>
{
    public AnswerNpsValidator()
    {
        RuleFor(x => x.Score).InclusiveBetween(0, 10).WithMessage("Điểm phải từ 0 đến 10.");
        RuleFor(x => x.Area).Must(a => a is null || ProductFeedbackAreas.All.Contains(a)).WithMessage("Phần góp ý không hợp lệ.");
        RuleFor(x => x.Comment).MaximumLength(ProductFeedbackAreas.MaxText).WithMessage($"Góp ý tối đa {ProductFeedbackAreas.MaxText} ký tự.");
    }
}

public sealed class NpsHandlers(IAppDbContext db, ICurrentUser me, ISettingsService settings, TimeProvider clock)
    : IRequestHandler<AskNpsCommand, bool>, IRequestHandler<AnswerNpsCommand>
{
    public async Task<bool> Handle(AskNpsCommand c, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var today = Today();
        // Guests are not this organisation's people: they are neither asked nor noted.
        if (await db.Users.AnyAsync(u => u.Id == uid && u.IsGuest, ct)) return false;
        if (!await db.NpsPeople.AnyAsync(p => p.UserId == uid, ct))
        {
            var person = new NpsPerson { UserId = uid, FirstSeenOn = today };
            db.NpsPeople.Add(person);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (db.ChangeTracker.Entries<NpsPerson>().Any(e => e.Entity == person && e.State == EntityState.Added))
            {
                // Another tab of the same person was first.
                db.ChangeTracker.Clear();
            }
            return false;
        }
        if (!await settings.GetAsync(SettingKeys.FeedbackNpsSurvey, true, ct)) return false;
        // One statement, so that of two tabs asking at once only one shows it.
        var started = today.AddDays(-NpsPerson.FirstDays);
        var before = today.AddDays(-NpsPerson.DaysBetween);
        return await db.NpsPeople.Where(p => p.UserId == uid && p.FirstSeenOn <= started && (p.AskedOn == null || p.AskedOn <= before))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.AskedOn, today).SetProperty(p => p.Answered, false), ct) == 1;
    }

    public async Task Handle(AnswerNpsCommand c, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var today = Today();
        var since = today.AddDays(-NpsPerson.DaysToAnswer);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.NpsPeople.Where(p => p.UserId == uid && p.AskedOn >= since && !p.Answered)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Answered, true), ct) != 1)
            throw new ConflictException("Câu hỏi khảo sát này đã được trả lời hoặc đã hết hạn.");
        db.NpsAnswers.Add(new NpsAnswer { AnsweredOn = today, Score = c.Score, Area = c.Area });
        if (!string.IsNullOrWhiteSpace(c.Comment))
            db.ProductFeedback.Add(new ProductFeedback
            {
                SubmittedAt = clock.GetUtcNow().UtcDateTime,
                Kind = c.Score >= 9 ? "praise" : c.Score >= 7 ? "suggestion" : "problem",
                Text = c.Comment.Trim(),
                Area = c.Area ?? "other",
                Platform = "web",
            });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
}
