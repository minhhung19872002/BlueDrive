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

    /// <summary>Someone edited a file of mine (OD-170).</summary>
    public const string SharedEdit = "shared_edit";

    public static readonly IReadOnlyList<string> All = [Share, MassDelete, SharedEdit];
}

/// <summary>OneDrive's notification settings (OD-171): which emails the signed-in person gets.</summary>
public sealed record NotificationPreferencesDto(bool EmailOnShare, bool EmailOnMassDelete, bool EmailOnSharedEdit, bool DailyDigest = false);

public sealed record GetNotificationPreferencesQuery : IRequest<NotificationPreferencesDto>;

public sealed record SaveNotificationPreferencesCommand(bool EmailOnShare, bool EmailOnMassDelete = true, bool EmailOnSharedEdit = true, bool? DailyDigest = null)
    : IRequest<NotificationPreferencesDto>;

public sealed class NotificationPreferencesHandlers(IAppDbContext db, ICurrentUser me)
    : IRequestHandler<GetNotificationPreferencesQuery, NotificationPreferencesDto>, IRequestHandler<SaveNotificationPreferencesCommand, NotificationPreferencesDto>
{
    public async Task<NotificationPreferencesDto> Handle(GetNotificationPreferencesQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var u = await db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => new { u.EmailOptOuts, u.EmailDailyDigest }).FirstAsync(ct);
        var off = u.EmailOptOuts;
        return new NotificationPreferencesDto(!off.Contains(EmailKinds.Share), !off.Contains(EmailKinds.MassDelete), !off.Contains(EmailKinds.SharedEdit), u.EmailDailyDigest);
    }

    public async Task<NotificationPreferencesDto> Handle(SaveNotificationPreferencesCommand cmd, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var user = await db.Users.FirstAsync(u => u.Id == uid, ct);
        var off = user.EmailOptOuts.Where(k => !EmailKinds.All.Contains(k)).ToList();
        if (!cmd.EmailOnShare) off.Add(EmailKinds.Share);
        if (!cmd.EmailOnMassDelete) off.Add(EmailKinds.MassDelete);
        if (!cmd.EmailOnSharedEdit) off.Add(EmailKinds.SharedEdit);
        user.EmailOptOuts = off;
        if (cmd.DailyDigest is { } digest) user.EmailDailyDigest = digest; // older clients do not send it
        await db.SaveChangesAsync(ct);
        return new NotificationPreferencesDto(cmd.EmailOnShare, cmd.EmailOnMassDelete, cmd.EmailOnSharedEdit, user.EmailDailyDigest);
    }
}
