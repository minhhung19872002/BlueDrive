using System.Text.RegularExpressions;

namespace BlueDrive.Application.Abstractions;

/// <summary>What a host name is to BlueDrive.</summary>
public enum SiteHostKind
{
    /// <summary>BlueDrive's own address (or BlueSite has no address of its own).</summary>
    Drive,
    /// <summary>BlueSite's common address, without an organisation: people sign in here and go on to their organisation's.</summary>
    Root,
    /// <summary>The BlueSite of one organisation.</summary>
    Site,
    /// <summary>A name its organisation no longer uses.</summary>
    Moved,
    /// <summary>Below the common address, but no organisation's.</summary>
    Unknown,
}

/// <param name="TenantId">The organisation of <see cref="SiteHostKind.Site"/> and <see cref="SiteHostKind.Moved"/>.</param>
/// <param name="Url">Its current address, without a trailing slash.</param>
public sealed record SiteHost(SiteHostKind Kind, Guid? TenantId = null, string? Url = null)
{
    public static readonly SiteHost Drive = new(SiteHostKind.Drive), Unknown = new(SiteHostKind.Unknown);
}

/// <summary>
/// BlueSite's own addresses: <c>Sites:BaseUrl</c> (say https://bluesite.example.com) and one host below it per organisation. Without the
/// setting, or for an organisation without a name, sites stay at BlueDrive's address under /sites.
/// </summary>
public interface ISiteAddresses
{
    /// <summary>The common address; null: switched off.</summary>
    Uri? Root { get; }

    ValueTask<SiteHost> ResolveAsync(string host, CancellationToken ct);

    /// <summary>The organisation's address without a trailing slash; null when it has none (or addresses are switched off).</summary>
    ValueTask<string?> UrlAsync(Guid tenantId, CancellationToken ct);

    ValueTask<string?> NameAsync(Guid tenantId, CancellationToken ct);

    /// <summary>
    /// Follows BlueID (contract 13.53): the organisation's name now and the ones it had, which keep leading to it. A name that does not work
    /// as an address (<see cref="SiteNames"/>) counts as none. Nothing to do when both are known already.
    /// </summary>
    /// <returns>false: nothing changed, the name belongs or belonged to another organisation.</returns>
    Task<bool> FollowAsync(Guid tenantId, string? name, IEnumerable<string> former, CancellationToken ct);
}

/// <summary>Which names work in BlueSite's addresses. BlueID gives an organisation its name; one that is not valid here counts as none.</summary>
public static partial class SiteNames
{
    /// <summary>Names that would pass for the product's own addresses.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "www", "api", "app", "apps", "admin", "administrator", "root", "system", "id", "login", "signin", "sso", "auth", "account", "accounts", "portal",
        "mail", "smtp", "imap", "ftp", "dns", "ns1", "ns2", "static", "assets", "cdn", "status", "support", "help", "security", "billing", "internal",
        "drive", "site", "sites", "office", "chat", "bluedrive", "bluesite", "blueid", "bluemail", "blueoffice", "blueadmin", "bluechat", "localhost",
    };

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]*[a-z0-9])$", RegexOptions.CultureInvariant)]
    private static partial Regex Allowed();

    /// <summary>"xn--…" would show as other letters in the browser.</summary>
    public static bool IsValid(string name) => name.Length is >= 3 and <= 50 && Allowed().IsMatch(name) && !name.Contains("--") && !Reserved.Contains(name);
}
