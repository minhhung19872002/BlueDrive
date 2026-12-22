using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Identity;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>Contract section 5: BlueDrive's card in BlueAdmin's page of one person, and whether their licence has taken effect.</summary>
public sealed class BlueAdminUsersController(IAppDbContext db, IAuditLogger audit, BlueAdminLinks links) : BlueAdminControllerBase
{
    /// <summary>Section 5.1.</summary>
    [HttpGet("users/{sub}/card")]
    public async Task<IActionResult> Card(string sub, CancellationToken ct)
    {
        var card = await CardAsync(await PersonAsync(sub, ct), ct);
        Response.Headers.ETag = card.Etag;
        return Envelope(card);
    }

    /// <summary>Section 5.2 with 3.4: <c>If-Match</c>, only editable keys, all or nothing, audited.</summary>
    [HttpPatch("users/{sub}/card")]
    public async Task<IActionResult> PatchCard(string sub, [FromBody] PatchRequest? body, CancellationToken ct)
    {
        Caller.DemandWrite();
        var user = await PersonAsync(sub, ct);
        var current = await CardAsync(user, ct);
        BlueAdminWrites.CheckIfMatch(Request, current.Etag);
        var values = body?.Values ?? [];
        var errors = BlueAdminWrites.Validate(values, current.Fields);
        long? quota = null;
        if (values.TryGetValue("quotaBytes", out var raw) && errors.Count == 0)
        {
            if (raw.ValueKind != JsonValueKind.Number || !raw.TryGetInt64(out var bytes) || bytes < 0) errors.Add(("field_invalid", "quotaBytes"));
            else quota = bytes;
        }
        if (errors.Count > 0) throw BlueAdminException.Validation(errors);

        if (quota is { } q && q != user.QuotaBytes)
        {
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.QuotaBytes, q), ct);
            await db.Workspaces.Where(w => w.Type == WorkspaceType.Personal && w.OwnerId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(w => w.QuotaBytes, q), ct);
            await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceId: user.Id, ResourceName: user.FullName,
                Detail: new { via = "blueadmin", field = "quotaBytes", from = user.QuotaBytes, to = q }), ct);
            user.QuotaBytes = q;
        }
        var card = await CardAsync(user, ct);
        Response.Headers.ETag = card.Etag;
        return Envelope(card);
    }

    /// <summary>Section 5.3: cheap state, polled after a licence change.</summary>
    [HttpGet("users/{sub}/provisioning")]
    public async Task<IActionResult> Provisioning(string sub, CancellationToken ct)
    {
        var user = await PersonAsync(sub, ct);
        var (state, since, detailKey) = await StateAsync(user, ct);
        return Envelope(new { state, since, detailKey, detail = detailKey is null ? null : BlueAdminText.Get(detailKey, Lang) });
    }

    public sealed record PatchRequest(Dictionary<string, JsonElement>? Values);

    public sealed record CardDto(
        string Product, string Etag, string TitleKey, string Title, object Status, IReadOnlyList<FieldGroup> Groups,
        IReadOnlyList<FieldDescriptor> Fields, IReadOnlyList<DeepLink> Links);

    /// <summary>The person by BlueID <c>sub</c> (users.id is the sub) in the caller's tenant; another tenant's person is not found (2.3).</summary>
    private async Task<User> PersonAsync(string sub, CancellationToken ct)
    {
        if (!BlueIdIds.TryParse(sub, out var id)) throw BlueAdminException.NotFound("user_not_found");
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && !u.IsGuest, ct)
            ?? throw BlueAdminException.NotFound("user_not_found");
    }

    private async Task<(string State, DateTime? Since, string? DetailKey)> StateAsync(User user, CancellationToken ct)
    {
        if (user.BlueIdDeletedAt is { } deleted) return ("DELETED", deleted, null);
        if (!user.IsActive) return ("DISABLED", user.UpdatedAt, null);
        var drive = user.Licenses.Contains(BlueIdIdentity.DriveLicense);
        if (!drive && !user.Licenses.Contains(BlueIdIdentity.SiteLicense)) return ("NOT_LICENSED", null, null);
        if (drive && !await db.Workspaces.AnyAsync(w => w.Type == WorkspaceType.Personal && w.OwnerId == user.Id, ct))
            // The personal drive is made the first time the person signs in or the directory round copies them.
            return ("PENDING", user.UpdatedAt ?? user.CreatedAt, "drive.prov.waitingForSignIn");
        return ("PROVISIONED", user.CreatedAt, null);
    }

    private async Task<CardDto> CardAsync(User user, CancellationToken ct)
    {
        var (state, _, _) = await StateAsync(user, ct);
        var personal = await db.Workspaces.AsNoTracking().Where(w => w.Type == WorkspaceType.Personal && w.OwnerId == user.Id)
            .Select(w => new { w.UsedBytes, w.QuotaBytes }).FirstOrDefaultAsync(ct);
        var files = await db.Files.CountAsync(f => f.CreatedBy == user.Id && !f.IsDeleted, ct);
        var sites = await db.Sites.AsNoTracking()
            .Where(s => s.DeletedAt == null && s.PersonalOwnerId == null && db.WorkspaceMembers.Any(m => m.WorkspaceId == s.SpaceId && m.UserId == user.Id && SiteOwners.Roles.Contains(m.MemberRole)))
            .Select(s => new { s.Id, s.UrlAlias, Title = db.Workspaces.Where(w => w.Id == s.SpaceId).Select(w => w.Name).FirstOrDefault() })
            .OrderBy(s => s.Title).Take(200).ToListAsync(ct);

        var canEdit = Caller.DriveAdmin && Caller.CanWrite && state is not ("DELETED" or "NOT_LICENSED");
        var quota = personal?.QuotaBytes ?? user.QuotaBytes;
        var fields = new List<FieldDescriptor>
        {
            Field("quotaBytes", "bytes", "drive.card.quota", quota, canEdit, "storage", "drive.card.quota.help",
                new FieldConstraints(Min: 0), links.Web("/admin/storage-stats")),
            Field("usedBytes", "bytes", "drive.card.used", personal?.UsedBytes ?? user.UsedBytes, false, "storage"),
            Field("files", "int", "drive.card.files", files, false, "storage"),
            Field("ownedSites", "list", "drive.card.ownedSites",
                sites.Select(s => new { id = s.Id.ToString(), label = s.Title ?? s.UrlAlias, detail = links.Web("/sites/" + s.UrlAlias) }).ToList(), false, "sites"),
        };
        var groups = new List<FieldGroup> { Group("storage", "drive.card.group.storage"), Group("sites", "drive.card.group.sites") };
        var cardLinks = new List<DeepLink>();
        if (Caller.DriveAdmin)
        {
            cardLinks.Add(new("drive_access", "drive.link.driveAccess", T("drive.link.driveAccess"), Url: links.Web("/admin/emergency-access")));
            cardLinks.Add(new("user_settings", "drive.link.userSettings", T("drive.link.userSettings"), Url: links.Web("/admin/users?user=" + user.Id)));
        }
        var status = new { state, labelKey = "drive.card.state." + state, label = T("drive.card.state." + state) };
        return new CardDto(BlueAdminContract.Product, Etag(quota), "drive.card.title", T("drive.card.title"), status, groups, fields, cardLinks);

        FieldDescriptor Field(string key, string type, string labelKey, object? value, bool editable, string group, string? help = null,
            FieldConstraints? constraints = null, string? deepLink = null) =>
            new(key, type, labelKey, T(labelKey), value, editable, help, help is null ? null : T(help), Group: group, Constraints: constraints, DeepLink: deepLink);

        FieldGroup Group(string key, string labelKey) => new(key, labelKey, T(labelKey));
    }

    /// <summary>The ETag covers what PATCH can change.</summary>
    private static string Etag(long quota) =>
        "\"" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("card:" + quota)))[..16] + "\"";

    private string T(string key) => BlueAdminText.Get(key, Lang);
}

/// <summary>The write rules of contract section 3.4, shared by the card and the settings.</summary>
public static class BlueAdminWrites
{
    public static void CheckIfMatch(HttpRequest request, string etag)
    {
        var ifMatch = request.Headers.IfMatch.ToString();
        if (ifMatch.Length == 0) throw new BlueAdminException(412, "if_match_required", "error.if_match_required");
        if (ifMatch.Trim() != etag && ifMatch.Trim() != "W/" + etag) throw new BlueAdminException(412, "etag_mismatch", "error.etag_mismatch");
    }

    /// <summary>Unknown and read-only keys, and required values left empty; the caller adds the type checks of its own keys.</summary>
    public static List<(string Code, string Field)> Validate(IReadOnlyDictionary<string, JsonElement> values, IEnumerable<FieldDescriptor> fields)
    {
        var byKey = fields.ToDictionary(f => f.Key, StringComparer.Ordinal);
        var errors = new List<(string, string)>();
        foreach (var (key, value) in values)
        {
            if (!byKey.TryGetValue(key, out var field)) errors.Add(("field_unknown", key));
            else if (!field.Editable) errors.Add(("field_read_only", key));
            else if (field.Required == true && (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                     || (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()))))
                errors.Add(("field_required", key));
        }
        return errors;
    }
}
