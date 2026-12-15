using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Settings;

/// <summary>Kinds of email a person may turn off (<see cref="Domain.Entities.User.EmailOptOuts"/>).</summary>
public static class EmailKinds
{
    /// <summary>Someone shared a file or folder with me (OD-077).</summary>
    public const string Share = "share";

    /// <summary>Many files were deleted from my files (OD-178).</summary>
    public const string MassDelete = "mass_delete";

    public static readonly IReadOnlyList<string> All = [Share, MassDelete];
}

/// <summary>OneDrive's notification settings (OD-171): which emails the signed-in person gets.</summary>
public sealed record NotificationPreferencesDto(bool EmailOnShare, bool EmailOnMassDelete);

public sealed record GetNotificationPreferencesQuery : IRequest<NotificationPreferencesDto>;

public sealed record SaveNotificationPreferencesCommand(bool EmailOnShare, bool EmailOnMassDelete = true) : IRequest<NotificationPreferencesDto>;

public sealed class NotificationPreferencesHandlers(IAppDbContext db, ICurrentUser me)
    : IRequestHandler<GetNotificationPreferencesQuery, NotificationPreferencesDto>, IRequestHandler<SaveNotificationPreferencesCommand, NotificationPreferencesDto>
{
    public async Task<NotificationPreferencesDto> Handle(GetNotificationPreferencesQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var off = await db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.EmailOptOuts).FirstAsync(ct);
        return new NotificationPreferencesDto(!off.Contains(EmailKinds.Share), !off.Contains(EmailKinds.MassDelete));
    }

    public async Task<NotificationPreferencesDto> Handle(SaveNotificationPreferencesCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var user = await db.Users.FirstAsync(u => u.Id == uid, ct);
        var off = user.EmailOptOuts.Where(k => k != EmailKinds.Share && k != EmailKinds.MassDelete).ToList();
        if (!cmd.EmailOnShare) off.Add(EmailKinds.Share);
        if (!cmd.EmailOnMassDelete) off.Add(EmailKinds.MassDelete);
        user.EmailOptOuts = off;
        await db.SaveChangesAsync(ct);
        return new NotificationPreferencesDto(cmd.EmailOnShare, cmd.EmailOnMassDelete);
    }
}
