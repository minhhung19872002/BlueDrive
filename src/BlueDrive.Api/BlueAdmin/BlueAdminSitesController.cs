using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>
/// P-DRIVE-12: the tenant's shared spaces (BlueSite sites) for BlueAdmin's "Resources › Sites" page — list, read, create, change (name, quota,
/// external sharing, owners) and delete (soft: restorable from BlueSite's admin centre). Every write goes through the command BlueSite's own
/// admin centre uses (validation, rules, audit row in BlueDrive).
/// </summary>
public sealed class BlueAdminSitesController(IAppDbContext db, ISender mediator, BlueAdminLinks links) : BlueAdminControllerBase
{
    private const long Gb = 1024L * 1024 * 1024;

    private static readonly (string Contract, ExternalSharing Stored)[] Sharing =
    [
        ("ONLY_ORG", ExternalSharing.Off), ("EXISTING_GUESTS", ExternalSharing.ExistingGuests),
        ("NEW_AND_EXISTING_GUESTS", ExternalSharing.NewAndExistingGuests), ("ANYONE", ExternalSharing.Anyone),
    ];

    public sealed record SiteItem(
        string Id, string Name, string Url, IReadOnlyList<string> Owners, long StorageUsedBytes, long StorageQuotaBytes, string? ExternalSharing,
        string EffectiveExternalSharing, DateTime CreatedAt, DateTime? LastActivityAt, string Etag, DateTime? DeletedAt = null);

    /// <summary>Changes; a key left out stays as it is. <c>externalSharing: null</c> goes back to the organization's level.</summary>
    private sealed record PatchSite(string? Name, long? StorageQuotaBytes, JsonElement? ExternalSharing, IReadOnlyList<string>? Owners);

    /// <summary>The body read by hand: model binding turns a JSON <c>null</c> into "left out", and null means something for external sharing.</summary>
    private static PatchSite Read(JsonElement raw, List<(string Code, string Field)> errors)
    {
        if (raw.ValueKind != JsonValueKind.Object) { errors.Add(("field_invalid", "body")); return new PatchSite(null, null, null, null); }
        string? name = null;
        long? quota = null;
        JsonElement? sharing = null;
        List<string>? owners = null;
        foreach (var p in raw.EnumerateObject())
        {
            switch (p.Name)
            {
                case "name" when p.Value.ValueKind == JsonValueKind.String: name = p.Value.GetString(); break;
                case "storageQuotaBytes" when p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out var q): quota = q; break;
                case "externalSharing": sharing = p.Value.Clone(); break;
                case "owners" when p.Value.ValueKind == JsonValueKind.Array && p.Value.EnumerateArray().All(o => o.ValueKind == JsonValueKind.String):
                    owners = p.Value.EnumerateArray().Select(o => o.GetString()!).ToList(); break;
                case "name" or "storageQuotaBytes" or "owners": errors.Add(("field_invalid", p.Name)); break;
                default: errors.Add(("field_unknown", p.Name)); break;
            }
        }
        return new PatchSite(name, quota, sharing, owners);
    }

    public sealed record CreateSite(string? Name, IReadOnlyList<string>? Owners);

    /// <param name="status"><c>active</c> (default) or <c>deleted</c>: sites in BlueSite's trash, restorable until purged (proposal 1 of
    /// docs/doi-chieu-sharepoint-admin.md; each item then carries <c>deletedAt</c>).</param>
    [HttpGet("sites")]
    public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] string? cursor, [FromQuery] int? top, [FromQuery] string? status,
        CancellationToken ct)
    {
        var take = Math.Clamp(top ?? 50, 1, 200);
        var page = 1;
        if (!string.IsNullOrEmpty(cursor) && (!int.TryParse(cursor, out page) || page < 2)) throw BlueAdminException.BadRequest("cursor_invalid");
        var state = (status ?? "active").Trim().ToLowerInvariant();
        if (state is not ("active" or "deleted")) throw BlueAdminException.Validation([("field_invalid", "status")]);
        var rows = await mediator.Send(new AdminSitesQuery(Q: string.IsNullOrWhiteSpace(search) ? null : search.Trim(), Status: state, Page: page, PageSize: take), ct);
        var items = await ItemsAsync(rows.Items, ct);
        var next = (long)page * take < rows.Total ? (page + 1).ToString() : null;
        return Envelope(new { items, nextCursor = next });
    }

    [HttpGet("sites/{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var item = await ItemAsync(id, ct);
        Response.Headers.ETag = item.Etag;
        return Envelope(item);
    }

    /// <summary>Contract 3.4: <c>If-Match</c>, all or nothing (every value is checked before anything is written).</summary>
    [HttpPatch("sites/{id:guid}")]
    public async Task<IActionResult> Patch(Guid id, [FromBody] JsonElement raw, CancellationToken ct)
    {
        DemandWrite();
        var current = await ItemAsync(id, ct);
        BlueAdminWrites.CheckIfMatch(Request, current.Etag);
        var errors = new List<(string Code, string Field)>();
        var body = Read(raw, errors);
        var name = body.Name?.Trim();
        if (body.Name is not null && name!.Length is 0 or > 255) errors.Add(("field_invalid", "name"));
        if (body.StorageQuotaBytes is { } q && q is < Gb / 10 or > 100_000 * Gb) errors.Add(("field_invalid", "storageQuotaBytes"));
        // Left out: no change; null: the organization's level; a value: the site's own (as strict or stricter than the organization's).
        var changeSharing = body.ExternalSharing is not null;
        ExternalSharing? sharing = null;
        string? sharingKey = null;
        if (body.ExternalSharing is { ValueKind: JsonValueKind.String } v
            && Sharing.FirstOrDefault(s => s.Contract == v.GetString()) is { Contract: not null } match)
        {
            sharing = match.Stored;
            sharingKey = match.Contract;
        }
        else if (body.ExternalSharing is { ValueKind: not JsonValueKind.Null }) errors.Add(("field_invalid", "externalSharing"));
        var owners = body.Owners is null ? null : Subs(body.Owners, errors);
        if (errors.Count > 0) throw BlueAdminException.Validation(errors);

        if (name is not null && name != current.Name) await mediator.Send(new RenameSiteCommand(id, name), ct);
        if (body.StorageQuotaBytes is { } bytes && bytes != current.StorageQuotaBytes) await mediator.Send(new SetSiteQuotaCommand(id, bytes / (double)Gb), ct);
        if (changeSharing && sharingKey != current.ExternalSharing) await mediator.Send(new SetSiteSharingCommand(id, sharing), ct);
        if (owners is not null && !owners.Select(o => o.ToString()).SequenceEqual(current.Owners)) await mediator.Send(new SetSiteOwnersCommand(id, owners[0], owners), ct);

        var item = await ItemAsync(id, ct);
        Response.Headers.ETag = item.Etag;
        return Envelope(item);
    }

    /// <summary>A team site (private) named <c>name</c>, at an address made from the name; <c>owners[0]</c> is the primary owner.</summary>
    [HttpPost("sites")]
    public async Task<IActionResult> Create([FromBody] CreateSite? body, CancellationToken ct)
    {
        DemandWrite();
        var errors = new List<(string Code, string Field)>();
        var name = body?.Name?.Trim() ?? "";
        if (name.Length is 0 or > 255) errors.Add(("field_required", "name"));
        var owners = Subs(body?.Owners ?? [], errors);
        if (errors.Count > 0) throw BlueAdminException.Validation(errors);

        var alias = await FreeAliasAsync(SiteAliases.Suggest(name), ct);
        var created = await mediator.Send(new CreateSiteCommand(SiteType.Team, name, alias, null, SitePrivacy.Private, null,
            Language: Lang.StartsWith("vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en", OwnerIds: owners), ct);
        if (created.SiteId is not { } id) throw new BlueAdminException(409, "conflict", "error.validation_failed");
        // The caller created it; the owners are exactly the ones asked for.
        await mediator.Send(new SetSiteOwnersCommand(id, owners[0], owners), ct);
        var item = await ItemAsync(id, ct);
        Response.Headers.ETag = item.Etag;
        Response.Headers.Location = $"{BlueAdminContract.Prefix}/sites/{id}";
        return Envelope(item, StatusCodes.Status201Created);
    }

    /// <summary>Soft delete: the site goes to BlueSite's deleted sites, restorable there until purged.</summary>
    [HttpDelete("sites/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        DemandWrite();
        await ItemAsync(id, ct);
        await mediator.Send(new DeleteSiteCommand(id), ct);
        return Envelope(new { id = id.ToString(), deleted = true });
    }

    /// <summary>Brings a deleted site back from BlueSite's trash (as "Restore" in its admin centre), with its owners, content and address.</summary>
    [HttpPost("sites/{id:guid}/restore")]
    public async Task<IActionResult> Restore(Guid id, CancellationToken ct)
    {
        DemandWrite();
        if (!await db.Sites.IgnoreQueryFilters().AnyAsync(s => s.Id == id && s.TenantId == db.TenantId && s.DeletedAt != null, ct))
            throw BlueAdminException.NotFound("site_not_found");
        await mediator.Send(new RestoreSiteCommand(id), ct);
        var item = await ItemAsync(id, ct);
        Response.Headers.ETag = item.Etag;
        return Envelope(item);
    }

    private void DemandWrite()
    {
        Caller.DemandWrite();
        if (!Caller.SiteAdmin && !Caller.DriveAdmin) throw BlueAdminException.Forbidden();
    }

    /// <summary>BlueID <c>sub</c>s of active internal people of the tenant, in order, at least one.</summary>
    private List<Guid> Subs(IReadOnlyList<string> subs, List<(string Code, string Field)> errors)
    {
        var ids = new List<Guid>();
        foreach (var sub in subs.Distinct())
        {
            if (!BlueIdIds.TryParse(sub, out var id)) { errors.Add(("field_invalid", "owners")); return []; }
            ids.Add(id);
        }
        if (ids.Count == 0) errors.Add(("field_required", "owners"));
        else if (db.Users.Count(u => ids.Contains(u.Id) && u.IsActive && !u.IsGuest) != ids.Count) errors.Add(("user_not_found", "owners"));
        return ids;
    }

    private async Task<string> FreeAliasAsync(string suggested, CancellationToken ct)
    {
        var start = suggested.Length > 0 ? suggested : "site";
        var taken = await db.Sites.IgnoreQueryFilters().Where(s => s.TenantId == db.TenantId && s.UrlAlias.StartsWith(start)).Select(s => s.UrlAlias).ToListAsync(ct);
        var alias = start;
        for (var i = 2; taken.Contains(alias); i++) alias = $"{start}-{i}";
        return alias;
    }

    private async Task<SiteItem> ItemAsync(Guid id, CancellationToken ct)
    {
        var alias = await db.Sites.AsNoTracking().Where(s => s.Id == id).Select(s => s.UrlAlias).FirstOrDefaultAsync(ct)
            ?? throw BlueAdminException.NotFound("site_not_found");
        var rows = await mediator.Send(new AdminSitesQuery(Q: alias, PageSize: 200), ct);
        var row = rows.Items.FirstOrDefault(r => r.Id == id) ?? throw BlueAdminException.NotFound("site_not_found");
        return (await ItemsAsync([row], ct))[0];
    }

    private async Task<List<SiteItem>> ItemsAsync(IReadOnlyList<AdminSiteRow> rows, CancellationToken ct)
    {
        var spaces = rows.Select(r => r.SpaceId).ToList();
        // The primary owner first, as BlueSite's admin centre lists them.
        var owners = (await db.WorkspaceMembers.AsNoTracking()
                .Where(m => spaces.Contains(m.WorkspaceId) && SiteOwners.Roles.Contains(m.MemberRole) && m.User!.IsActive)
                .Select(m => new { m.WorkspaceId, m.UserId, m.MemberRole }).ToListAsync(ct))
            .GroupBy(m => m.WorkspaceId)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.MemberRole).ThenBy(m => m.UserId).Select(m => m.UserId.ToString()).ToList());
        var own = await db.Workspaces.AsNoTracking().Where(w => spaces.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.ExternalSharing, ct);
        return rows.Select(r =>
        {
            var o = owners.GetValueOrDefault(r.SpaceId) ?? [];
            var effective = Sharing.First(s => s.Stored == r.ExternalSharing).Contract;
            var sharing = own.GetValueOrDefault(r.SpaceId) is { } level ? Sharing.First(s => s.Stored == level).Contract : null;
            var etag = "\"" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(new { r.Title, r.QuotaBytes, sharing, o })))).Substring(0, 16) + "\"";
            return new SiteItem(r.Id.ToString(), r.Title, links.Web("/sites/" + r.Alias), o, r.UsedBytes, r.QuotaBytes, sharing, effective, r.CreatedAt,
                r.LastActivityAt, etag, r.DeletedAt);
        }).ToList();
    }
}
