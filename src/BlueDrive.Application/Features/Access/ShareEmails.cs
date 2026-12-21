using System.Net;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Access;

/// <summary>
/// OneDrive's "X shared a file with you" email (OD-077) for people of the organisation (guests get the invitation of
/// <see cref="GuestService"/>). Sent through the Worker (<see cref="IUserEmailQueue"/>), in English — the product's default language,
/// as the server does not know which language each recipient chose in the app.
/// </summary>
public sealed class ShareEmails(IAppDbContext db, IUserEmailQueue queue, IConfiguration config)
{
    public async Task SharedAsync(IReadOnlyCollection<Guid> recipients, string sharer, string itemName, bool isFolder, string levelCode, string levelName, string next, string? message, CancellationToken ct)
    {
        if (recipients.Count == 0) return;
        // Built-in levels in English; a level the organisation made keeps its own name.
        var level = levelCode switch
        {
            "owner" => "owner",
            "content_manager" => "can manage content",
            "hierarchy_manager" => "can manage structure",
            "editor" => "can edit",
            "contributor" => "can contribute",
            "reviewer" => "can review",
            "commenter" => "can comment",
            "viewer" => "can view",
            "view_only" => "can view, no download",
            "approver" => "can approve",
            _ => levelName,
        };
        var link = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/') + next;
        var what = isFolder ? "folder" : "file";
        var subject = $"{sharer} shared the {what} \"{itemName}\" with you";
        var body = $"""
            <p>Hello,</p>
            <p><b>{WebUtility.HtmlEncode(sharer)}</b> shared the {what} <b>{WebUtility.HtmlEncode(itemName)}</b> with you on BlueDrive
            ({WebUtility.HtmlEncode(level)}).</p>
            {(string.IsNullOrWhiteSpace(message) ? "" : $"<blockquote>{WebUtility.HtmlEncode(message)}</blockquote>")}
            <p><a href="{link}">Open</a></p>
            <p style="color:#888;font-size:12px">You get this email because someone shared an item with you in BlueDrive.</p>
            """;
        // Who turned this email off in "Thông báo" (OD-171) still gets the in-app notification.
        var ids = recipients.ToList();
        var wanted = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && !u.EmailOptOuts.Contains(EmailKinds.Share)).Select(u => u.Id).ToListAsync(ct);
        foreach (var r in wanted) queue.Enqueue(r, subject, body);
    }
}
