using System.Text.RegularExpressions;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Sharing;
using BlueDrive.Application.Features.Storage;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// Requests without a person (docs/chuyen-sang-blueid.md 3.7, step B8c-2) run in the tenant of the object they name: a public link, a file
/// ONLYOFFICE calls back about, a web part frame, a signed content ticket. The object is looked up across tenants by its global code or id
/// (the tenant filter lifted on purpose), and its tenant becomes the request's (<see cref="ITenantSwitch"/>); every later read is the tenant's
/// own as usual. An unknown object leaves the request in the configured tenant, where it is not found either.
/// </summary>
public static partial class AnonymousTenantResolution
{
    [GeneratedRegex(@"^/api/v1/(?:public/s|office/public-config)/(?<token>[^/]+)", RegexOptions.CultureInvariant)]
    private static partial Regex PublicLink();

    [GeneratedRegex(@"^/api/office/callback/(?<id>[0-9a-fA-F-]{36})(?:/|$)", RegexOptions.CultureInvariant)]
    private static partial Regex OfficeCallback();

    [GeneratedRegex(@"^/api/v1/webparts/(?<id>[0-9a-fA-F-]{36})/frame(?:/|$)", RegexOptions.CultureInvariant)]
    private static partial Regex WebPartFrame();

    [GeneratedRegex(@"^/api/v1/content/(?<token>[^/]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Content();

    /// <summary>After authentication: only BlueID installations serve several tenants.</summary>
    public static void UseAnonymousTenantResolution(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        if (ctx.User.Identity?.IsAuthenticated != true)
        {
            var named = await TenantOfAsync(ctx);
            // At an organisation's BlueSite address: that organisation, and nothing of another one's.
            var site = ctx.SiteHost().Kind == SiteHostKind.Site ? ctx.SiteHost().TenantId : null;
            if (site is not null && named is not null && named != site)
            {
                await SiteHosts.RefuseAsync(ctx, 404, "Không tìm thấy trang.");
                return;
            }
            if ((named ?? site) is { } tenant) ctx.RequestServices.GetRequiredService<ITenantSwitch>().Use(tenant);
        }
        await next();
    });

    /// <summary>The tenant of the object the path names, or null when the path names none or the object is unknown.</summary>
    public static async Task<Guid?> TenantOfAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        var db = ctx.RequestServices.GetRequiredService<IAppDbContext>();
        var ct = ctx.RequestAborted;
        if (PublicLink().Match(path) is { Success: true } link)
        {
            var hash = PublicLinks.Hash(Uri.UnescapeDataString(link.Groups["token"].Value));
            return await db.ShareLinks.IgnoreQueryFilters([Tenancy.QueryFilter]).Where(l => l.TokenHash == hash)
                .Select(l => (Guid?)EF.Property<Guid>(l, "TenantId")).FirstOrDefaultAsync(ct);
        }
        if (OfficeCallback().Match(path) is { Success: true } callback && Guid.TryParse(callback.Groups["id"].Value, out var fileId))
            return await FileTenantAsync(db, fileId, ct);
        if (WebPartFrame().Match(path) is { Success: true } frame && Guid.TryParse(frame.Groups["id"].Value, out var webPartId))
            return await db.CustomWebParts.IgnoreQueryFilters([Tenancy.QueryFilter]).Where(p => p.Id == webPartId).Select(p => (Guid?)p.TenantId).FirstOrDefaultAsync(ct);
        if (Content().Match(path) is { Success: true } content
            && ctx.RequestServices.GetRequiredService<IContentTicketService>().Read(Uri.UnescapeDataString(content.Groups["token"].Value)) is { } ticket)
        {
            // A signed ticket of a file, or of the items of a zip (all of one tenant: they were checked together when it was issued).
            if (ticket.FileId is { } ticketFile) return await FileTenantAsync(db, ticketFile, ct);
            if (ticket.Items is [var first, ..])
                return first.Type == "folder"
                    ? await db.Folders.IgnoreQueryFilters([Tenancy.QueryFilter]).Where(f => f.Id == first.Id).Select(f => (Guid?)EF.Property<Guid>(f, "TenantId")).FirstOrDefaultAsync(ct)
                    : await FileTenantAsync(db, first.Id, ct);
        }
        return null;
    }

    private static Task<Guid?> FileTenantAsync(IAppDbContext db, Guid fileId, CancellationToken ct) =>
        db.Files.IgnoreQueryFilters([Tenancy.QueryFilter]).Where(f => f.Id == fileId).Select(f => (Guid?)EF.Property<Guid>(f, "TenantId")).FirstOrDefaultAsync(ct);
}
