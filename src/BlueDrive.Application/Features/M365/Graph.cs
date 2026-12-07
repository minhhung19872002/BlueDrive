using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace BlueDrive.Application.Features.M365;

/// <summary>
/// One sign-in of the customer's Entra application to Microsoft Graph: its credentials, the access token while it lasts, and what the calls met
/// (throttling). One per job run or check; never shared between tenants.
/// </summary>
public sealed class M365Session(string directoryId, string clientId, string? secret, X509Certificate2? certificate = null)
{
    public string DirectoryId { get; } = directoryId;
    public string ClientId { get; } = clientId;
    internal string? Secret { get; } = secret;
    /// <summary>When set, the token request carries a client assertion signed with this certificate's private key instead of a secret.</summary>
    public X509Certificate2? Certificate { get; } = certificate;
    public string? AccessToken { get; set; }
    public DateTimeOffset TokenExpiresAt { get; set; }
    private int _throttled;
    /// <summary>429/503 answers waited out.</summary>
    public int Throttled => _throttled;
    public void CountThrottle() => Interlocked.Increment(ref _throttled);
    public string? SecretForTokenRequest => Secret;
}

/// <summary>A Graph error: HTTP status and Graph's <c>error.code</c> (e.g. <c>accessDenied</c>, <c>itemNotFound</c>, <c>resyncRequired</c>).</summary>
public sealed class M365GraphException(int status, string code, string message, string? location = null) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    /// <summary>For 410 resync: the link that lists everything again.</summary>
    public string? Location { get; } = location;
    public bool IsForbidden => Status is 401 or 403;
    public bool IsNotFound => Status == 404;
}

/// <summary>
/// Microsoft Graph v1.0, read only (docs/chuyen-tu-microsoft365.md): client-credentials sign-in, waiting out 429/503 (<c>Retry-After</c>), paging.
/// Paths are relative to the Graph root (<c>/sites/…</c>) or absolute Graph links (<c>@odata.nextLink</c>).
/// </summary>
public interface IM365Graph
{
    /// <summary>Signs in (or reuses the token); throws <see cref="M365GraphException"/> with code <c>auth_failed</c>.</summary>
    Task SignInAsync(M365Session session, CancellationToken ct);

    Task<JsonElement> GetAsync(M365Session session, string pathOrUrl, CancellationToken ct);

    /// <summary>Every page of a collection: each page's root (with <c>value</c>, <c>@odata.nextLink</c>, <c>@odata.deltaLink</c>).</summary>
    IAsyncEnumerable<JsonElement> PagesAsync(M365Session session, string pathOrUrl, CancellationToken ct);

    /// <summary>The short-lived pre-authenticated URL a <c>…/content</c> path redirects to.</summary>
    Task<Uri> DownloadUrlAsync(M365Session session, string contentPath, CancellationToken ct);

    /// <summary>Bytes asked per range when downloading a file (10 MiB unless configured).</summary>
    int ChunkBytes { get; }

    /// <summary>Bytes <paramref name="from"/>..<paramref name="to"/> (inclusive) of a download URL (no token: the URL carries its own).</summary>
    Task<Stream> DownloadRangeAsync(M365Session session, Uri url, long from, long to, CancellationToken ct);
}
