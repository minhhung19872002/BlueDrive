using BlueDrive.Application.Abstractions;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueDrive.Infrastructure.Jobs;

public sealed class HangfireUserEmailQueue(IBackgroundJobClient client, ISensitiveDataProtector pii) : IUserEmailQueue
{
    public void Enqueue(Guid userId, string subject, string htmlBody)
        => client.Create<UserEmailJob>(j => j.RunAsync(userId, subject, htmlBody, CancellationToken.None), new Hangfire.States.EnqueuedState());

    public void EnqueueOutside(string address, string subject, string htmlBody)
    {
        string to = pii.Protect(address)!, title = pii.Protect(subject)!, body = pii.Protect(htmlBody)!;
        client.Create<OutsideEmailJob>(j => j.RunAsync(to, title, body, CancellationToken.None), new Hangfire.States.EnqueuedState());
    }
}

/// <summary>Sends one queued email to an address outside the tenant; every argument is encrypted.</summary>
public sealed class OutsideEmailJob(ISensitiveDataProtector pii, IEmailSender email)
{
    [AutomaticRetry(Attempts = 4, DelaysInSeconds = [15, 60, 300, 900])]
    public Task RunAsync(string address, string subject, string htmlBody, CancellationToken ct) =>
        email.SendAsync(pii.Unprotect(address)!, pii.Unprotect(subject)!, pii.Unprotect(htmlBody)!, ct);
}

/// <summary>Sends one queued email (<see cref="IUserEmailQueue"/>) to a person of the job's tenant; nobody with an address, nothing sent.</summary>
public sealed class UserEmailJob(IAppDbContext db, ISensitiveDataProtector pii, IEmailSender email, ILogger<UserEmailJob> logger)
{
    [AutomaticRetry(Attempts = 5, DelaysInSeconds = [60, 300, 900, 3600, 3600])]
    public async Task RunAsync(Guid userId, string subject, string htmlBody, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId && u.IsActive).Select(u => new { u.Email }).FirstOrDefaultAsync(ct);
        var to = pii.Unprotect(user?.Email);
        if (string.IsNullOrWhiteSpace(to))
        {
            logger.LogInformation("Bỏ qua email \"{Subject}\": người dùng {UserId} không có địa chỉ email", subject, userId);
            return;
        }
        await email.SendAsync(to, subject, htmlBody, ct);
    }
}
