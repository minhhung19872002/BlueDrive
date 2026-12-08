using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Entities;
using FluentValidation;
using MediatR;

namespace BlueDrive.Application.Features.Feedback;

/// <summary>Feedback sent from inside the app (BlueAdmin contract 11.1). The sender is kept only with <paramref name="ContactAllowed"/>.</summary>
public sealed record SubmitFeedbackCommand(string Kind, int? Rating, string Text, string Area, string Platform, string? AppVersion, bool ContactAllowed)
    : IRequest<Guid>;

public sealed class SubmitFeedbackValidator : AbstractValidator<SubmitFeedbackCommand>
{
    public SubmitFeedbackValidator()
    {
        RuleFor(x => x.Kind).Must(k => ProductFeedbackAreas.Kinds.Contains(k)).WithMessage("Loại góp ý không hợp lệ.");
        RuleFor(x => x.Rating).InclusiveBetween(1, 5).When(x => x.Rating is not null).WithMessage("Điểm phải từ 1 đến 5.");
        RuleFor(x => x.Text).NotEmpty().WithMessage("Hãy viết nội dung góp ý.")
            .MaximumLength(ProductFeedbackAreas.MaxText).WithMessage($"Góp ý tối đa {ProductFeedbackAreas.MaxText} ký tự.");
        RuleFor(x => x.Area).Must(a => ProductFeedbackAreas.All.Contains(a)).WithMessage("Phần góp ý không hợp lệ.");
        RuleFor(x => x.Platform).Must(p => ProductFeedbackAreas.Platforms.Contains(p)).WithMessage("Nền tảng không hợp lệ.");
        RuleFor(x => x.AppVersion).MaximumLength(40);
    }
}

public sealed class FeedbackHandlers(IAppDbContext db, ICurrentUser me, TimeProvider clock) : IRequestHandler<SubmitFeedbackCommand, Guid>
{
    public async Task<Guid> Handle(SubmitFeedbackCommand c, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var row = new ProductFeedback
        {
            SubmittedAt = clock.GetUtcNow().UtcDateTime,
            Kind = c.Kind,
            Rating = c.Rating,
            Text = c.Text.Trim(),
            Area = c.Area,
            Platform = c.Platform,
            AppVersion = string.IsNullOrWhiteSpace(c.AppVersion) ? null : c.AppVersion.Trim(),
            ContactAllowed = c.ContactAllowed,
            UserId = c.ContactAllowed ? uid : null,
        };
        db.ProductFeedback.Add(row);
        await db.SaveChangesAsync(ct);
        return row.Id;
    }
}
