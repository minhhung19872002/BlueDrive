using System.Text.RegularExpressions;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// Paths whose next segment is a bearer secret: anyone holding it opens the share link, the public list form or the signed
/// download. Request logs keep the route and replace the secret, so a log reader cannot replay it. deploy/nginx.conf
/// redacts the same prefixes in nginx's access log (<c>$bd_log_uri</c>); keep the two lists in step.
/// </summary>
public static partial class LogRedaction
{
    public const string Mask = "***";

    [GeneratedRegex(@"^(/s|/dav|/forms|/api/v1/public/s|/api/v1/content|/api/v1/list-forms|/api/v1/office/public-config)/[^/]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretSegment();

    public static string Path(string? path) =>
        string.IsNullOrEmpty(path) ? path ?? "" : SecretSegment().Replace(path, m => m.Groups[1].Value + "/" + Mask, 1);
}
