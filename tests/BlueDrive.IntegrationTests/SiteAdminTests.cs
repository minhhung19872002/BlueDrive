using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>BlueSite Phase 9: admin center (spec 7; S-1001 … S-1007).</summary>
[Collection(ApiCollection.Name)]
public class SiteAdminTests(ApiFactory factory)
{
    private static async Task<JsonElement> RowAsync(HttpClient admin, string alias, string status = "active")
    {
        var page = await (await admin.GetAsync($"/api/v1/sites/admin/sites?query={alias}&status={status}")).ReadJsonAsync();
        return page.GetProperty("items").EnumerateArray().Single(r => r.GetProperty("alias").GetString() == alias);
    }

    [Fact]
    public async Task Active_sites_list_filters_exports_and_changes_owners_quota_and_sharing()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, otherId, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Quản trị thử");
        var siteId = site.GetProperty("id").GetGuid();
        var alias = site.GetProperty("alias").GetString()!;

        (await owner.GetAsync("/api/v1/sites/admin/sites")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var row = await RowAsync(admin, alias);
        row.GetProperty("title").GetString().Should().Be("Quản trị thử");
        row.GetProperty("owners").EnumerateArray().Should().NotBeEmpty();
        (await (await admin.GetAsync($"/api/v1/sites/admin/sites?query={Uri.EscapeDataString("quan tri thu")}")).ReadJsonAsync())
            .GetProperty("items").EnumerateArray().Should().Contain(r => r.GetProperty("id").GetGuid() == siteId, "search ignores accents");
        var export = await admin.GetAsync($"/api/v1/sites/admin/sites/export?query={alias}&format=xlsx");
        export.StatusCode.Should().Be(HttpStatusCode.OK);
        (await export.Content.ReadAsByteArrayAsync()).Length.Should().BeGreaterThan(100);

        // New owners: the former owner stays as an editor.
        (await owner.PutAsJsonAsync($"/api/v1/sites/admin/sites/{siteId}/owners", new { primaryOwnerId = otherId })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PutAsJsonAsync($"/api/v1/sites/admin/sites/{siteId}/owners", new { primaryOwnerId = otherId, ownerIds = Array.Empty<Guid>() })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var members = await db.WorkspaceMembers.Where(m => m.WorkspaceId == site.GetProperty("spaceId").GetGuid()).ToListAsync();
            members.Single(m => m.UserId == otherId).MemberRole.Should().Be(Domain.Enums.WorkspaceMemberRole.Owner);
            members.Single(m => m.UserId == ownerId).MemberRole.Should().Be(Domain.Enums.WorkspaceMemberRole.Editor);
        }

        (await admin.PutAsJsonAsync($"/api/v1/sites/admin/sites/{siteId}/quota", new { quotaGb = 12.5 })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await RowAsync(admin, alias)).GetProperty("quotaBytes").GetInt64().Should().Be((long)(12.5 * 1024 * 1024 * 1024));
        (await admin.PutAsJsonAsync($"/api/v1/sites/admin/sites/{siteId}/sharing", new { external = "existing_guests" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await RowAsync(admin, alias)).GetProperty("externalSharing").GetString().Should().Be("existing_guests");

        // Every action is in the audit log of the site's Space.
        var audit = await (await admin.PostAsJsonAsync("/api/v1/audit-logs/search", new { workspaceId = site.GetProperty("spaceId").GetGuid() })).ReadJsonAsync();
        audit.GetProperty("items").EnumerateArray().Select(a => a.GetProperty("detail").GetString() ?? "").Should().Contain(d => d.Contains("set_owners"));
    }

    [Fact]
    public async Task Lifecycle_reports_ownerless_and_inactive_sites_and_access_reviews_reach_the_owners()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var site = await SiteTests.CreateSiteAsync(owner, "Vòng đời thử");
        var siteId = site.GetProperty("id").GetGuid();
        var alias = site.GetProperty("alias").GetString()!;
        var spaceId = site.GetProperty("spaceId").GetGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Inactive for a year, and the owner has left.
            await db.Sites.Where(s => s.Id == siteId).ExecuteUpdateAsync(u => u.SetProperty(s => s.LastActivityAt, DateTime.UtcNow.AddYears(-1)));
            await db.Users.Where(u => u.Id == ownerId).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false));
        }
        (await RowAsync(admin, alias, "ownerless")).GetProperty("owners").EnumerateArray().Should().BeEmpty();
        await RowAsync(admin, alias, "inactive");
        using (var scope = factory.Services.CreateScope())
        {
            var result = await scope.ServiceProvider.GetRequiredService<SiteLifecycle>().RunAsync(CancellationToken.None);
            result.Ownerless.Should().BeGreaterThan(0);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var s = await db.Sites.SingleAsync(x => x.Id == siteId);
            s.OwnerlessNotifiedAt.Should().NotBeNull();
            s.InactiveNotifiedAt.Should().NotBeNull();
            await db.Users.Where(u => u.Id == ownerId).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, true));
        }

        // Access review: owners get the list, confirm once.
        (await admin.PostAsJsonAsync("/api/v1/sites/admin/access-reviews", new { siteIds = new[] { siteId }, dueDays = 7 })).IsSuccessStatusCode.Should().BeTrue();
        var access = await (await owner.GetAsync($"/api/v1/sites/{siteId}/access")).ReadJsonAsync();
        access.GetProperty("entries").EnumerateArray().Should().NotBeEmpty();
        var mine = await (await owner.GetAsync("/api/v1/sites/access-reviews/mine")).ReadJsonAsync();
        var review = mine.EnumerateArray().Single(r => r.GetProperty("siteId").GetGuid() == siteId);
        review.GetProperty("status").GetString().Should().Be("pending");
        var (outsider, _, _) = await factory.CreateUserClientAsync("chi_xem");
        (await outsider.GetAsync($"/api/v1/sites/{siteId}/access")).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        var id = review.GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync($"/api/v1/sites/access-reviews/{id}/confirm", new { note = "Đã xem" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.PostAsJsonAsync($"/api/v1/sites/access-reviews/{id}/confirm", new { note = "lần hai" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        using (var scope = factory.Services.CreateScope())
            (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications.CountAsync(n => n.UserId == ownerId && n.Type == "site_access_review")).Should().Be(1);

        foreach (var kind in new[] { "external", "anyone_links", "unique_permissions", "labels" })
            (await admin.GetAsync($"/api/v1/sites/admin/reports/{kind}")).StatusCode.Should().Be(HttpStatusCode.OK, kind);
        (await admin.GetAsync("/api/v1/sites/admin/reports/nope")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _ = spaceId;
    }

    [Fact]
    public async Task Governance_reports_count_anyone_links_and_unique_permissions_and_asset_libraries_are_trimmed()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, _, _) = await factory.CreateUserClientAsync("chi_xem");
        var site = await SiteTests.CreateSiteAsync(owner, "Báo cáo thử", privacy: "public");
        var siteId = site.GetProperty("id").GetGuid();
        var spaceId = site.GetProperty("spaceId").GetGuid();
        var file = (await StorageTests.UploadAsync(owner, spaceId, null, "logo.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await owner.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = file, scope = "anyone", levelId = levels["viewer"], allowDownload = true, expiresAt = DateTime.UtcNow.AddDays(5) }))
            .IsSuccessStatusCode.Should().BeTrue();
        var links = await (await admin.GetAsync("/api/v1/sites/admin/reports/anyone_links?take=1000")).ReadJsonAsync();
        links.EnumerateArray().Should().Contain(r => r.GetProperty("itemId").GetGuid() == file && r.GetProperty("siteId").GetGuid() == siteId);
        (await owner.PostAsync($"/api/v1/items/{file}/inheritance?copy=false", null)).IsSuccessStatusCode.Should().BeTrue();
        var unique = await (await admin.GetAsync("/api/v1/sites/admin/reports/unique_permissions?take=1000")).ReadJsonAsync();
        unique.EnumerateArray().Should().Contain(r => r.GetProperty("siteId").GetGuid() == siteId && r.GetProperty("count").GetInt64() >= 1);

        // Asset library: the site's default library offered to everyone who may read it.
        var library = (await (await owner.GetAsync($"/api/v1/sites/{siteId}/contents")).ReadJsonAsync()).GetProperty("libraries").EnumerateArray()
            .First(l => l.GetProperty("name").GetString() == "Tài liệu").GetProperty("id").GetGuid();
        (await owner.PostAsJsonAsync("/api/v1/sites/admin/asset-libraries", new { siteId, libraryId = library, kind = "images", name = "Ảnh" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var added = (await (await admin.PostAsJsonAsync("/api/v1/sites/admin/asset-libraries", new { siteId, libraryId = library, kind = "images", name = "Ảnh thương hiệu" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync("/api/v1/sites/admin/asset-libraries", new { siteId, libraryId = library, kind = "images", name = "x" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var assets = await (await owner.GetAsync("/api/v1/org-assets?kind=images")).ReadJsonAsync();
        assets.EnumerateArray().Should().Contain(a => a.GetProperty("id").GetGuid() == file);
        // The file has its own permissions now (not copied: the reader is not in them): it is not offered to the reader.
        (await (await reader.GetAsync("/api/v1/org-assets?kind=images")).ReadJsonAsync()).EnumerateArray().Should().NotContain(a => a.GetProperty("id").GetGuid() == file);
        (await admin.DeleteAsync($"/api/v1/sites/admin/asset-libraries/{added}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await owner.GetAsync("/api/v1/org-assets?kind=images")).ReadJsonAsync()).EnumerateArray().Should().NotContain(a => a.GetProperty("id").GetGuid() == file);
    }

    /// <summary>SP-025: a site takes a font package or fonts of the organisation; a joined site shows its hub's fonts.</summary>
    [Fact]
    public async Task A_site_takes_a_font_package_or_fonts_of_the_organisation()
    {
        await SiteTests.EnableSitesAsync(factory);
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (reader, _, _) = await factory.CreateUserClientAsync("chi_xem");
        var brand = await SiteTests.CreateSiteAsync(owner, "Thương hiệu", privacy: "public");
        var brandId = brand.GetProperty("id").GetGuid();
        var space = brand.GetProperty("spaceId").GetGuid();
        byte[] bytes = [.. "wOF2"u8, .. new byte[60]];
        var font = (await StorageTests.UploadAsync(owner, space, null, "brand.woff2", bytes)).GetProperty("fileId").GetGuid();
        var picture = (await StorageTests.UploadAsync(owner, space, null, "logo.png", StorageTests.Png)).GetProperty("fileId").GetGuid();

        async Task<HttpResponseMessage> Look(Guid siteId, object? fonts)
        {
            var now = await (await owner.GetAsync($"/api/v1/sites/{siteId}")).ReadJsonAsync();
            return await owner.PutAsJsonAsync($"/api/v1/sites/{siteId}/look",
                new { themeId = now.GetProperty("theme").GetProperty("id").GetGuid(), header = now.GetProperty("header"), footer = now.GetProperty("footer"), fonts });
        }
        async Task<System.Text.Json.JsonElement> Fonts(HttpClient who, Guid siteId) => (await (await who.GetAsync($"/api/v1/sites/{siteId}")).ReadJsonAsync()).GetProperty("fonts");

        (await Fonts(reader, brandId)).GetProperty("package").GetString().Should().Be("default");
        (await Look(brandId, new { package = "comic" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Look(brandId, new { package = "serif", headingFileId = font })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the library is not a font library of the organisation yet");

        var library = (await (await owner.GetAsync($"/api/v1/sites/{brandId}/contents")).ReadJsonAsync()).GetProperty("libraries").EnumerateArray()
            .First(l => l.GetProperty("name").GetString() == "Tài liệu").GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync("/api/v1/sites/admin/asset-libraries", new { siteId = brandId, libraryId = library, kind = "fonts", name = "Phông" })).IsSuccessStatusCode.Should().BeTrue();
        var offered = (await (await owner.GetAsync("/api/v1/org-assets?kind=fonts")).ReadJsonAsync()).EnumerateArray().Select(a => a.GetProperty("id").GetGuid()).ToList();
        offered.Should().Contain(font).And.NotContain(picture);
        (await Look(brandId, new { package = "serif", headingFileId = picture })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Look(brandId, new { package = "serif", headingFileId = font })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var shown = await Fonts(reader, brandId);
        shown.GetProperty("package").GetString().Should().Be("serif");
        var file = await reader.GetAsync(shown.GetProperty("headingUrl").GetString());
        file.Content.Headers.ContentType!.MediaType.Should().Be("font/woff2");
        (await file.Content.ReadAsByteArrayAsync()).Should().Equal(bytes);

        // Saving the look without fonts (older clients) keeps them.
        (await Look(brandId, null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Fonts(reader, brandId)).GetProperty("headingFileId").GetGuid().Should().Be(font);

        // A site that joins the hub shows the hub's fonts.
        (await admin.PutAsJsonAsync($"/api/v1/sites/{brandId}/hub-registration", new { on = true })).IsSuccessStatusCode.Should().BeTrue();
        var team = (await SiteTests.CreateSiteAsync(owner, "Nhóm phông", privacy: "public")).GetProperty("id").GetGuid();
        (await Fonts(owner, team)).GetProperty("package").GetString().Should().Be("default");
        (await owner.PutAsJsonAsync($"/api/v1/sites/{team}/hub", new { hubId = brandId })).IsSuccessStatusCode.Should().BeTrue();
        (await Fonts(owner, team)).GetProperty("package").GetString().Should().Be("serif");

        // Who may not open the font file gets the package's font only.
        (await owner.PostAsync($"/api/v1/items/{font}/inheritance?copy=false", null)).IsSuccessStatusCode.Should().BeTrue();
        (await Fonts(reader, brandId)).GetProperty("headingUrl").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
    }
}
