using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Office;
using Hangfire;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>Contract sections 4 (summary), 12 (links) and 13 (health).</summary>
public sealed class BlueAdminOverviewController(IAppDbContext db, ISettingsService settings, BlueAdminLinks links, TimeProvider clock) : BlueAdminControllerBase
{
    /// <summary>Section 12: the pages of BlueDrive / BlueSite the caller may open.</summary>
    [HttpGet("links")]
    public IActionResult Links()
    {
        var c = Caller;
        var items = new List<DeepLink>();
        if (c.DriveAdmin)
        {
            items.Add(Link("admin_center", "drive.link.adminCenter", links.Web("/admin/dashboard")));
            items.Add(new DeepLink("user_settings", "drive.link.userSettings", T("drive.link.userSettings"), UrlTemplate: links.Web("/admin/users?user={sub}")));
            items.Add(Link("security", "drive.link.security", links.Web("/admin/settings")));
            items.Add(Link("reports", "drive.link.reports", links.Web("/admin/storage-stats")));
        }
        if (c.SiteAdmin)
        {
            // A BlueSite-only administrator's admin centre is the SharePoint-like site administration.
            if (!c.DriveAdmin) items.Add(Link("admin_center", "drive.link.siteAdmin", links.Web("/sites/admin/sites")));
            items.Add(Link("site_admin", "drive.link.siteAdmin", links.Web("/sites/admin/sites")));
        }
        return Envelope(new { items });

        DeepLink Link(string key, string labelKey, string url) => new(key, labelKey, T(labelKey), Url: url);
    }

    /// <summary>Section 4: the home page card — storage, people, sites, and what needs attention.</summary>
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var (used, limit, people, sites, ownerless, anyone) = await CountsAsync(db, settings, now, ct);

        var metrics = new List<object>
        {
            Metric("storageUsed", "drive.summary.storageUsed", used, "bytes", limit),
            Metric("licensedUsers", "drive.summary.licensedUsers", people, "count"),
            Metric("sites", "drive.summary.sites", sites, "count"),
            Metric("anyoneLinks", "drive.summary.anyoneLinks", anyone, "count"),
        };
        var actions = new List<object>();
        if (limit is { } max)
        {
            var warnAt = await settings.GetAsync(SettingKeys.QuotaWarningPercent, 80, ct);
            var percent = used * 100.0 / max;
            if (percent >= warnAt)
                actions.Add(Action("DRIVE_TENANT_STORAGE_NEAR_LIMIT", percent >= 100 ? "CRITICAL" : "WARNING", "drive.action.storageNearLimit", 1,
                    links.Web("/admin/storage-stats"), new { type = "tenant", id = db.TenantId.ToString() }));
        }
        if (ownerless > 0)
            actions.Add(Action("DRIVE_SITE_WITHOUT_OWNER", "WARNING", "drive.action.siteWithoutOwner", ownerless, links.Web("/sites/admin/sites?status=ownerless"), null));
        if (anyone > 0)
            actions.Add(Action("DRIVE_ANYONE_LINKS_ACTIVE", "INFO", "drive.action.anyoneLinks", anyone, links.Web("/sites/admin/sites?tab=reports"), null));
        return Envelope(new { product = BlueAdminContract.Product, metrics, actions, generatedAt = now });

        object Metric(string key, string labelKey, long value, string unit, long? max = null) =>
            new { key, labelKey, label = T(labelKey), value, unit, limit = max };

        object Action(string code, string severity, string key, int count, string deepLink, object? target) =>
            new { code, severity, titleKey = key, title = T(key), descriptionKey = key + ".help", description = T(key + ".help"), count, deepLink, target };
    }

    /// <summary>Section 13: the state of BlueDrive's parts (service-wide, cached 30 seconds; no host names or addresses).</summary>
    [HttpGet("health")]
    public async Task<IActionResult> Health([FromServices] BlueAdminHealth health, CancellationToken ct)
    {
        var (checkedAt, states) = await health.GetAsync(ct);
        var components = states.Select(s => new
        {
            key = s.Key, labelKey = "drive.health." + s.Key, label = T("drive.health." + s.Key), status = s.Status,
            messageKey = s.MessageKey, message = s.MessageKey is null ? null : T(s.MessageKey), checkedAt,
        }).ToList();
        var worst = components.Select(c => c.status).OrderByDescending(Rank).FirstOrDefault() ?? "OPERATIONAL";
        return Envelope(new { status = worst, components, checkedAt });

        static int Rank(string s) => s switch { "INTERRUPTED" => 2, "DEGRADED" => 1, _ => 0 };
    }

    /// <summary>The figures of the summary card (also run at start-up by <c>StartupWarmup</c>, so the first call after a deploy is fast).</summary>
    public static async Task<(long Used, long? Limit, int People, int Sites, int Ownerless, int Anyone)> CountsAsync(IAppDbContext db,
        ISettingsService settings, DateTime now, CancellationToken ct)
    {
        var used = await db.Workspaces.SumAsync(w => (long?)w.UsedBytes, ct) ?? 0;
        var tenantGb = await settings.GetAsync(SettingKeys.QuotaTenantGb, 0.0, ct);
        long? limit = tenantGb > 0 ? (long)(tenantGb * WorkspaceGb) : null;
        var people = await db.Users.CountAsync(u => u.IsActive && !u.IsGuest && u.BlueIdDeletedAt == null
            && (u.Licenses.Contains(Application.Features.Identity.BlueIdIdentity.DriveLicense) || u.Licenses.Contains(Application.Features.Identity.BlueIdIdentity.SiteLicense)), ct);
        var sites = await db.Sites.CountAsync(s => s.DeletedAt == null && s.PersonalOwnerId == null, ct);
        var ownerless = await db.Sites.CountAsync(s => s.DeletedAt == null && s.PersonalOwnerId == null
            && !db.WorkspaceMembers.Any(m => m.WorkspaceId == s.SpaceId && SiteOwners.Roles.Contains(m.MemberRole) && m.User!.IsActive), ct);
        var anyone = await db.ShareLinks.CountAsync(l => l.Scope == ShareLinkScope.Anyone && !l.IsRevoked && (l.ExpiresAt == null || l.ExpiresAt > now), ct);
        return (used, limit, people, sites, ownerless, anyone);
    }

    private const long WorkspaceGb = 1024L * 1024 * 1024;

    private string T(string key) => BlueAdminText.Get(key, Lang);
}

/// <summary>
/// Absolute addresses of web pages, for deep links: BlueDrive's (<c>App:PublicBaseUrl</c>), and for BlueSite's screens the organisation's own
/// address when it has one. One per request; as a filter it reads that address before the action runs.
/// </summary>
public sealed class BlueAdminLinks(IConfiguration config, ISiteAddresses addresses, IAppDbContext db) : IAsyncActionFilter
{
    private readonly string _base = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
    private string? _sites;

    public string Web(string path) => (path.StartsWith("/sites/", StringComparison.Ordinal) ? _sites ?? _base : _base) + path;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        _sites = await addresses.UrlAsync(db.TenantId, context.HttpContext.RequestAborted);
        await next();
    }
}

/// <summary>
/// Probes of contract section 13: the files API (database), file storage (write and delete), online editing (ONLYOFFICE), BlueSite, desktop
/// sync and background processing (Hangfire workers). Each probe has 1.5 seconds; the result is cached 30 seconds so BlueAdmin's polling
/// costs nothing.
/// </summary>
public sealed class BlueAdminHealth(IServiceScopeFactory scopes, IMemoryCache cache, IHttpClientFactory http, IOptions<OnlyOfficeOptions> office, TimeProvider clock,
    ILogger<BlueAdminHealth> log)
{
    public sealed record State(string Key, string Status, string? MessageKey);

    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(1.5);

    public async Task<(DateTime CheckedAt, IReadOnlyList<State> States)> GetAsync(CancellationToken ct) =>
        (await cache.GetOrCreateAsync("bd-blueadmin-health", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
            var at = clock.GetUtcNow().UtcDateTime;
            var database = Probe("files", async t =>
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IAppDbContext>().Users.AsNoTracking().Select(u => u.Id).FirstOrDefaultAsync(t);
            });
            var storage = Probe("storage", async t =>
            {
                using var scope = scopes.CreateScope();
                var files = scope.ServiceProvider.GetRequiredService<IFileStorage>();
                var key = $".tmp/health-{Guid.NewGuid():N}";
                await files.WriteAsync(key, new MemoryStream("ok"u8.ToArray()), t);
                await files.DeleteAsync(key, t);
            });
            var editing = string.IsNullOrWhiteSpace(office.Value.InternalUrl)
                ? Task.FromResult<string?>("drive.health.notConfigured")
                : Probe("onlineEditing", async t =>
                {
                    var answer = await http.CreateClient("onlyoffice").GetStringAsync($"{office.Value.InternalUrl.TrimEnd('/')}/healthcheck", t);
                    if (answer.Trim() != "true") throw new InvalidOperationException("ONLYOFFICE is not healthy.");
                });
            var workers = Probe("backgroundJobs", t =>
            {
                using var scope = scopes.CreateScope();
                var servers = scope.ServiceProvider.GetRequiredService<JobStorage>().GetMonitoringApi().Servers();
                return servers.Count > 0 ? Task.CompletedTask : throw new InvalidOperationException("No worker.");
            });
            await Task.WhenAll(database, storage, editing, workers);

            var db = await database;
            var dbState = db is null ? "OPERATIONAL" : "INTERRUPTED";
            return (at, (IReadOnlyList<State>)
            [
                new("files", dbState, db),
                new("storage", (await storage) is null ? "OPERATIONAL" : "INTERRUPTED", await storage),
                new("onlineEditing", (await editing) is null ? "OPERATIONAL" : "DEGRADED", await editing),
                new("bluesite", dbState, db),
                new("desktopSync", dbState, db),
                new("backgroundJobs", (await workers) is null ? "OPERATIONAL" : "DEGRADED", await workers),
            ]);
        }))!;

    /// <summary>Null when the probe passed, else the message key of the failure (time-out or error; details stay in BlueDrive's logs).</summary>
    private async Task<string?> Probe(string component, Func<CancellationToken, Task> probe)
    {
        using var cts = new CancellationTokenSource(Budget);
        try
        {
            await probe(cts.Token);
            return null;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            log.LogWarning("BlueAdmin health: {Component} did not answer within {Budget}", component, Budget);
            return "drive.health.timeout";
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "BlueAdmin health: {Component} is failing", component);
            return "drive.health.failing";
        }
    }
}
