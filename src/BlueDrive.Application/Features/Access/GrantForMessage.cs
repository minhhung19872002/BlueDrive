using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Permissions;
using FluentValidation;
using MediatR;

namespace BlueDrive.Application.Features.Access;

/// <summary>
/// Another product (BlueMail, D3) sends a message with a link to an item and asks that each recipient can open it: <c>view</c> (Chỉ xem) or
/// <c>edit</c> (Chỉnh sửa). Nothing is notified or emailed by BlueDrive — the message is the invitation. Each recipient gets an outcome:
/// <c>granted</c> (a permission was given), <c>link_only</c> (they could already open it at that level: nothing changed) or <c>refused</c>
/// (unknown address, guest not allowed, policy), with the reason. The sender must be allowed to share the item at that level (403 otherwise).
/// </summary>
public sealed record GrantForMessageCommand(Guid ItemId, IReadOnlyList<string> Recipients, string Role) : IRequest<GrantForMessageResult>;

public sealed record GrantForMessageResult(IReadOnlyList<GrantOutcome> Results);

public sealed record GrantOutcome(string Email, string Outcome, string? Reason = null);

public sealed class GrantForMessageValidator : AbstractValidator<GrantForMessageCommand>
{
    public GrantForMessageValidator()
    {
        RuleFor(x => x.Recipients).NotEmpty().WithMessage("Vui lòng nhập người nhận.");
        RuleFor(x => x.Recipients.Count).LessThanOrEqualTo(50).WithMessage("Tối đa 50 người nhận mỗi lần.");
        RuleFor(x => x.Role).Must(r => r is "view" or "edit").WithMessage("Giá trị role phải là view hoặc edit.");
    }
}

public sealed class GrantForMessageHandler(IAppDbContext db, ICurrentUser me, IItemPermissionService engine, IPermissionService rbac, GuestService guests, ISender mediator)
    : IRequestHandler<GrantForMessageCommand, GrantForMessageResult>
{
    public async Task<GrantForMessageResult> Handle(GrantForMessageCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var levelId = cmd.Role == "edit" ? SystemLevels.Editor : SystemLevels.Viewer;
        var (_, level) = await GrantRules.CheckAsync(db, engine, rbac, uid, cmd.ItemId, levelId, ct);
        var wanted = level.Permissions;
        var results = new List<GrantOutcome>();
        foreach (var email in cmd.Recipients.Select(GuestService.Normalize).Distinct())
        {
            try
            {
                var (person, _) = await guests.ResolveAsync(email, cmd.ItemId, ct);
                if (person == uid || (await engine.GetEffectiveAsync(person, cmd.ItemId, ct) & wanted) == wanted)
                {
                    results.Add(new GrantOutcome(email, "link_only"));
                    continue;
                }
                await mediator.Send(new GrantItemPermissionCommand(cmd.ItemId, [], levelId, null, Notify: false, Emails: [email], SkipGuestInvitation: true), ct);
                results.Add(new GrantOutcome(email, "granted"));
            }
            catch (AppException e)
            {
                results.Add(new GrantOutcome(email, "refused", e.Message));
            }
        }
        return new GrantForMessageResult(results);
    }
}
