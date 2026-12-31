using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Settings;
using BlueDrive.Application.Settings;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>
/// Contract section 9: the organization's BlueDrive / BlueSite settings BlueAdmin shows and changes. Each field is a BlueDrive setting
/// (<see cref="SettingKeys"/>) that BlueDrive already obeys; writes go through <see cref="UpdateSettingsCommand"/> (validation, change log, audit)
/// like the settings page of BlueDrive's own admin centre.
/// </summary>
public sealed class BlueAdminSettingsController(ISettingsService settings, ISender mediator, BlueAdminLinks links) : BlueAdminControllerBase
{
    private const long Gb = 1024L * 1024 * 1024;

    /// <summary>A contract field over one setting: its contract value from the stored JSON, and back.</summary>
    private sealed record Spec(
        string Key, string Setting, string Type, string Section, bool SiteSetting, string[]? Tags,
        Func<JsonElement, object?> Read, Func<JsonElement, JsonElement?> Write, FieldConstraints? Constraints = null, string? Path = null);

    private static readonly (string Contract, string Stored)[] ExternalLevels =
        [("ONLY_ORG", "off"), ("EXISTING_GUESTS", "existing_guests"), ("NEW_AND_EXISTING_GUESTS", "new_and_existing_guests"), ("ANYONE", "anyone")];

    private static readonly (string Contract, string Stored)[] SiteCreation = [("EVERYONE", "everyone"), ("APPROVAL", "approval"), ("ADMINS", "admins")];

    private static readonly (string Contract, string Stored)[] LinkScopes = [("EXISTING", "existing"), ("ORGANIZATION", "organization"), ("ANYONE", "anyone")];

    private static readonly (string Contract, string Stored)[] LinkLevels = [("VIEW", "view"), ("EDIT", "edit")];

    /// <summary>The options of each enum field.</summary>
    private static readonly Dictionary<string, (string Contract, string Stored)[]> EnumOptions = new()
    {
        ["externalSharing"] = ExternalLevels, ["siteCreation"] = SiteCreation, ["defaultLinkScope"] = LinkScopes, ["defaultLinkLevel"] = LinkLevels,
    };

    private static readonly Spec[] Specs =
    [
        new("externalSharing", SettingKeys.ShareExternal, "enum", "sharing", false, ["security"], v => Map(ExternalLevels, v, toContract: true),
            v => MapBack(ExternalLevels, v), Path: "/admin/settings"),
        new("anyoneLinkMaxDays", SettingKeys.ShareAnyoneLinkMaxDays, "int", "sharing", false, ["security"], Int, v => NonNegative(v, 3650),
            new FieldConstraints(Min: 0, Max: 3650), "/admin/settings"),
        new("defaultLinkScope", SettingKeys.ShareDefaultLinkScope, "enum", "sharing", false, ["security"], v => Map(LinkScopes, v, toContract: true),
            v => MapBack(LinkScopes, v), Path: "/admin/settings"),
        new("defaultLinkLevel", SettingKeys.ShareDefaultLinkLevel, "enum", "sharing", false, ["security"], v => Map(LinkLevels, v, toContract: true),
            v => MapBack(LinkLevels, v), Path: "/admin/settings"),
        new("linkAllowEdit", SettingKeys.ShareLinkAllowEdit, "bool", "sharing", false, ["security"], Bool, BoolBack, Path: "/admin/settings"),
        new("guestsEnabled", SettingKeys.GuestEnabled, "bool", "sharing", false, ["security"], Bool, BoolBack, Path: "/admin/guests"),
        new("guestAllowedDomains", SettingKeys.GuestAllowedDomains, "text", "sharing", false, ["security"], Lines, LinesBack,
            new FieldConstraints(MaxLength: 4000), "/admin/settings"),
        new("guestBlockedDomains", SettingKeys.GuestBlockedDomains, "text", "sharing", false, ["security"], Lines, LinesBack,
            new FieldConstraints(MaxLength: 4000), "/admin/settings"),
        new("guestAccessExpireDays", SettingKeys.GuestAccessExpireDays, "int", "sharing", false, ["security"], Int, v => NonNegative(v, 3650),
            new FieldConstraints(Min: 0, Max: 3650), "/admin/settings"),
        new("guestsCanShare", SettingKeys.GuestCanShare, "bool", "sharing", false, ["security"], Bool, BoolBack, Path: "/admin/settings"),
        new("defaultQuotaBytes", SettingKeys.QuotaPersonalDefaultGb, "bytes", "storage", false, null,
            v => v.ValueKind == JsonValueKind.Number ? (long)(v.GetDouble() * Gb) : null,
            v => v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var b) && b >= 0 ? JsonSerializer.SerializeToElement(b / (double)Gb) : null,
            new FieldConstraints(Min: 0), "/admin/settings"),
        new("siteCreation", SettingKeys.SitesCreation, "enum", "site", true, null, v => Map(SiteCreation, v, toContract: true), v => MapBack(SiteCreation, v),
            Path: "/sites/admin/sites"),
        new("siteDefaultQuotaBytes", SettingKeys.SitesDefaultQuotaGb, "bytes", "site", true, null,
            v => v.ValueKind == JsonValueKind.Number ? (long)(v.GetDouble() * Gb) : null,
            v => v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var b) && b > 0 ? JsonSerializer.SerializeToElement(b / (double)Gb) : null,
            new FieldConstraints(Min: 1), "/sites/admin/sites"),
        new("npsSurvey", SettingKeys.FeedbackNpsSurvey, "bool", "feedback", false, null, Bool, BoolBack, Path: "/admin/settings"),
        new("organizationName", SettingKeys.BrandingOrgName, "string", "branding", false, ["branding"], Text, v => TextBack(v, 200),
            new FieldConstraints(MaxLength: 200), "/admin/settings"),
        new("logoUrl", SettingKeys.BrandingLogoUrl, "url", "branding", false, ["branding"], v => Text(v) is { Length: > 0 } s ? s : null, UrlBack,
            new FieldConstraints(MaxLength: 2000), "/admin/settings"),
    ];

    [HttpGet("settings")]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var doc = await DocumentAsync(ct);
        Response.Headers.ETag = doc.Etag;
        return Envelope(doc);
    }

    /// <summary>Section 3.4: <c>If-Match</c>, editable keys only, all or nothing, a new document back.</summary>
    [HttpPatch("settings")]
    public async Task<IActionResult> Patch([FromBody] BlueAdminUsersController.PatchRequest? body, CancellationToken ct)
    {
        Caller.DemandWrite();
        var current = await DocumentAsync(ct);
        BlueAdminWrites.CheckIfMatch(Request, current.Etag);
        var values = body?.Values ?? [];
        var errors = BlueAdminWrites.Validate(values, current.Fields);
        var stored = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (errors.Count == 0)
            foreach (var (key, value) in values)
            {
                var spec = Specs.Single(s => s.Key == key);
                if (spec.Write(value) is { } json) stored[spec.Setting] = json;
                else errors.Add(("field_invalid", key));
            }
        if (errors.Count > 0) throw BlueAdminException.Validation(errors);
        try
        {
            if (stored.Count > 0) await mediator.Send(new UpdateSettingsCommand(stored), ct);
        }
        catch (RequestValidationException e)
        {
            throw BlueAdminException.Validation((e.Errors?.Keys ?? []).Select(k => ("field_invalid", Specs.First(s => s.Setting == k).Key)));
        }
        var doc = await DocumentAsync(ct);
        Response.Headers.ETag = doc.Etag;
        return Envelope(doc);
    }

    public sealed record SettingsDto(string Product, string Etag, IReadOnlyList<FieldGroup> Sections, IReadOnlyList<FieldDescriptor> Fields, IReadOnlyList<DeepLink> Links);

    private async Task<SettingsDto> DocumentAsync(CancellationToken ct)
    {
        var stored = await settings.GetAllAsync(ct);
        var c = Caller;
        var fields = Specs.Select(s =>
        {
            var def = SettingKeys.Find(s.Setting)!;
            using var json = JsonDocument.Parse(stored.GetValueOrDefault(s.Setting) ?? JsonSerializer.Serialize(def.Default));
            var editable = c.CanWrite && (c.DriveAdmin || (s.SiteSetting && c.SiteAdmin));
            var label = "drive.set." + s.Key;
            var constraints = s.Type == "enum"
                ? new FieldConstraints(Options: EnumOptions[s.Key]
                    .Select(o => new FieldOption(o.Contract, $"{label}.{o.Contract}", T($"{label}.{o.Contract}"))).ToList())
                : s.Constraints;
            return new FieldDescriptor(s.Key, s.Type, label, T(label), s.Read(json.RootElement.Clone()), editable, label + ".help", T(label + ".help"),
                Required: s.Write(Null) is null ? true : null, Group: s.Section, Constraints: constraints, DeepLink: s.Path is null ? null : links.Web(s.Path), Tags: s.Tags);
        }).ToList();
        var sections = new[] { "sharing", "storage", "site", "feedback", "branding" }.Select(k => new FieldGroup(k, "drive.set.section." + k, T("drive.set.section." + k))).ToList();
        var docLinks = new List<DeepLink>();
        if (c.DriveAdmin) docLinks.Add(new("admin_center", "drive.link.adminCenter", T("drive.link.adminCenter"), Url: links.Web("/admin/settings")));
        if (c.SiteAdmin) docLinks.Add(new("site_admin", "drive.link.siteAdmin", T("drive.link.siteAdmin"), Url: links.Web("/sites/admin/sites")));
        var etag = "\"" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(fields.Select(f => new { f.Key, f.Value }))))).Substring(0, 16) + "\"";
        return new SettingsDto(BlueAdminContract.Product, etag, sections, fields, docLinks);
    }

    private string T(string key) => BlueAdminText.Get(key, Lang);

    /// <summary>A field that refuses <c>null</c> says so (contract 3.3 <c>required</c>), or BlueAdmin offers to clear it.</summary>
    private static readonly JsonElement Null = JsonSerializer.SerializeToElement<object?>(null);

    private static object? Map((string Contract, string Stored)[] levels, JsonElement v, bool toContract) =>
        v.ValueKind == JsonValueKind.String && toContract ? levels.FirstOrDefault(l => l.Stored == v.GetString()).Contract : null;

    private static JsonElement? MapBack((string Contract, string Stored)[] levels, JsonElement v) =>
        v.ValueKind == JsonValueKind.String && levels.FirstOrDefault(l => l.Contract == v.GetString()) is { Stored: { } s } ? JsonSerializer.SerializeToElement(s) : null;

    private static object? Int(JsonElement v) => v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : null;

    private static JsonElement? NonNegative(JsonElement v, long max) =>
        v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n >= 0 && n <= max ? JsonSerializer.SerializeToElement(n) : null;

    private static object? Bool(JsonElement v) => v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };

    private static JsonElement? BoolBack(JsonElement v) => v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.Clone() : null;

    private static string? Text(JsonElement v) => v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static JsonElement? TextBack(JsonElement v, int max) =>
        v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } s && s.Length <= max ? JsonSerializer.SerializeToElement(s) : null;

    /// <summary>A list of domains as contract type <c>text</c>: one per line.</summary>
    private static object? Lines(JsonElement v) =>
        v.ValueKind == JsonValueKind.Array ? string.Join("\n", v.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString())) : null;

    /// <summary>Lines (or commas) back to the stored list; each must look like a domain (letters, digits, dots, hyphens).</summary>
    private static JsonElement? LinesBack(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Null) return JsonSerializer.SerializeToElement(Array.Empty<string>());
        if (v.ValueKind != JsonValueKind.String || v.GetString()!.Length > 4000) return null;
        var domains = v.GetString()!.Split(['\n', '\r', ',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim().TrimStart('@').ToLowerInvariant()).Distinct().ToList();
        return domains.All(d => System.Text.RegularExpressions.Regex.IsMatch(d, @"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$"))
            ? JsonSerializer.SerializeToElement(domains)
            : null;
    }

    /// <summary>An https address (contract 3.3 type <c>url</c>), or null to go back to no logo.</summary>
    private static JsonElement? UrlBack(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Null) return JsonSerializer.SerializeToElement("");
        return v.ValueKind == JsonValueKind.String && v.GetString()!.Length <= 2000
            && Uri.TryCreate(v.GetString(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
            ? JsonSerializer.SerializeToElement(v.GetString())
            : null;
    }
}
