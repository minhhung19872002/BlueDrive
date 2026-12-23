using BlueDrive.Domain.Permissions;
using System.Text.Json.Nodes;
using System.Security.Cryptography.X509Certificates;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Features.M365;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// Moving content from Microsoft 365 (docs/chuyen-tu-microsoft365.md) against the in-memory Graph (<see cref="FakeGraph"/>): connections and their
/// secret, Sites.Selected access, the scan (inventory) with paging and throttling.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class M365MigrationTests(BlueIdApiFactory factory)
{
    private FakeGraph Graph => factory.Graph;

    private static async Task<JsonElement> Ok(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<string> Problem(HttpResponseMessage r, HttpStatusCode status)
    {
        var body = await r.Content.ReadAsStringAsync();
        r.StatusCode.Should().Be(status, body);
        return JsonDocument.Parse(body).RootElement.GetProperty("detail").GetString() ?? "";
    }

    private static Task<HttpResponseMessage> Connect(HttpClient admin, FakeGraph.Tenant t, string? secret = null) =>
        admin.PostAsJsonAsync("/api/v1/migrations/m365/connections", new { name = $"M365 {t.Host}", directoryId = t.DirectoryId, clientId = t.ClientId, secret = secret ?? t.Secret });

    [Fact]
    public async Task A_connection_keeps_its_secret_to_itself_and_reports_what_it_can_read()
    {
        var admin = await factory.AdminClientAsync();
        var t = Graph.AddTenant();
        (await Problem(await admin.PostAsJsonAsync("/api/v1/migrations/m365/connections", new { name = "x", directoryId = "contoso", clientId = t.ClientId, secret = "s" }),
            HttpStatusCode.BadRequest)).Should().Contain("Directory (tenant) ID");

        var wrong = await Ok(await Connect(admin, t, "not-the-secret"));
        var id = wrong.GetProperty("id").GetGuid();
        wrong.GetProperty("hasSecret").GetBoolean().Should().BeTrue();
        wrong.ToString().Should().NotContain("not-the-secret", "the secret never goes back to the browser");
        var failed = await Ok(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null));
        failed.GetProperty("check").GetProperty("signedIn").GetBoolean().Should().BeFalse();
        failed.GetProperty("check").GetProperty("signInError").GetString().Should().Be("AADSTS7000215: Invalid client secret provided.");

        // The stored secret is protected, not the plain text.
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<AppDbContext>().M365Connections.AsNoTracking().SingleAsync(c => c.Id == id)).ProtectedSecret
                .Should().NotContain("not-the-secret");

        var fixedUp = await Ok(await admin.PutAsJsonAsync($"/api/v1/migrations/m365/connections/{id}",
            new { name = "Contoso", directoryId = t.DirectoryId, clientId = t.ClientId, secret = t.Secret }));
        fixedUp.GetProperty("check").ValueKind.Should().Be(JsonValueKind.Null, "a new secret needs a new check");
        var check = (await Ok(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null))).GetProperty("check");
        check.GetProperty("signedIn").GetBoolean().Should().BeTrue();
        check.GetProperty("canReadUsers").GetBoolean().Should().BeTrue();
        check.GetProperty("canListSites").GetBoolean().Should().BeFalse("Sites.Selected only");
        Graph.UserAgents.Should().Contain(ua => ua.StartsWith("ISV|BlueStar|BlueDrive/"));

        // Updating without a secret keeps it; removing it leaves the connection.
        (await Ok(await admin.PutAsJsonAsync($"/api/v1/migrations/m365/connections/{id}", new { name = "Contoso 2", directoryId = t.DirectoryId, clientId = t.ClientId })))
            .GetProperty("hasSecret").GetBoolean().Should().BeTrue();
        (await Ok(await admin.DeleteAsync($"/api/v1/migrations/m365/connections/{id}/secret"))).GetProperty("hasSecret").GetBoolean().Should().BeFalse();
        (await Problem(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null), HttpStatusCode.BadRequest)).Should().Contain("client secret");
        (await admin.DeleteAsync($"/api/v1/migrations/m365/connections/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // BlueSite administrators only.
        var member = factory.BearerClient(FakeBlueId.Person.Member(["drive.standard", "site.standard"]));
        (await member.GetAsync("/api/v1/migrations/m365/connections")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_connection_can_sign_in_with_a_certificate_BlueDrive_makes_and_only_its_public_part_leaves()
    {
        var admin = await factory.AdminClientAsync();
        var t = Graph.AddTenant();
        var created = await Ok(await admin.PostAsJsonAsync("/api/v1/migrations/m365/connections", new { name = "Contoso, cert", directoryId = t.DirectoryId, clientId = t.ClientId }));
        var id = created.GetProperty("id").GetGuid();
        created.GetProperty("hasSecret").GetBoolean().Should().BeFalse();
        created.GetProperty("hasCertificate").GetBoolean().Should().BeFalse();
        (await Problem(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null), HttpStatusCode.BadRequest)).Should().Contain("chứng chỉ");
        (await admin.GetAsync($"/api/v1/migrations/m365/connections/{id}/certificate.cer")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Problem(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/certificate?months=36", null), HttpStatusCode.BadRequest)).Should().Contain("tháng");

        var withCert = await Ok(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/certificate?months=3", null));
        withCert.GetProperty("hasCertificate").GetBoolean().Should().BeTrue();
        var thumbprint = withCert.GetProperty("certificateThumbprint").GetString();
        withCert.GetProperty("certificateExpiresAt").GetDateTime().Should().BeCloseTo(DateTime.UtcNow.AddMonths(3), TimeSpan.FromDays(1));
        withCert.ToString().Should().NotContain("protectedCertificate");

        // The .cer is the public part only: what the administrator uploads in Entra → Certificates & secrets.
        var download = await admin.GetAsync($"/api/v1/migrations/m365/connections/{id}/certificate.cer");
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        download.Content.Headers.ContentType!.MediaType.Should().Be("application/pkix-cert");
        using var cer = X509CertificateLoader.LoadCertificate(await download.Content.ReadAsByteArrayAsync());
        cer.HasPrivateKey.Should().BeFalse();
        cer.Thumbprint.Should().Be(thumbprint);
        cer.GetNameInfo(X509NameType.SimpleName, false).Should().Be("BlueDrive migration - Contoso, cert");

        // Not on the application yet: Entra refuses the assertion.
        var refused = (await Ok(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null))).GetProperty("check");
        refused.GetProperty("signedIn").GetBoolean().Should().BeFalse();
        refused.GetProperty("signInError").GetString().Should().StartWith("AADSTS700027");

        t.Certificates.Add(cer);
        var check = (await Ok(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null))).GetProperty("check");
        check.GetProperty("signedIn").GetBoolean().Should().BeTrue();
        check.GetProperty("canReadUsers").GetBoolean().Should().BeTrue();

        // A new certificate replaces the old one: until it is uploaded too, sign-in fails.
        var renewed = await Ok(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/certificate", null));
        renewed.GetProperty("certificateThumbprint").GetString().Should().NotBe(thumbprint);
        renewed.GetProperty("check").ValueKind.Should().Be(JsonValueKind.Null, "a new credential needs a new check");
        (await Ok(await admin.PostAsync($"/api/v1/migrations/m365/connections/{id}/check", null))).GetProperty("check").GetProperty("signedIn").GetBoolean().Should().BeFalse();

        // Forgetting the credentials removes the certificate as well; the connection stays.
        var forgotten = await Ok(await admin.DeleteAsync($"/api/v1/migrations/m365/connections/{id}/secret"));
        forgotten.GetProperty("hasCertificate").GetBoolean().Should().BeFalse();
        forgotten.GetProperty("certificateThumbprint").ValueKind.Should().Be(JsonValueKind.Null);
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<AppDbContext>().M365Connections.AsNoTracking().SingleAsync(c => c.Id == id)).ProtectedCertificate.Should().BeNull();

        var member = factory.BearerClient(FakeBlueId.Person.Member(["drive.standard", "site.standard"]));
        (await member.PostAsync($"/api/v1/migrations/m365/connections/{id}/certificate", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await member.GetAsync($"/api/v1/migrations/m365/connections/{id}/certificate.cer")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_scan_counts_libraries_lists_pages_and_people_through_paging_and_throttling()
    {
        var admin = await factory.AdminClientAsync();
        var t = Graph.AddTenant();
        var site = t.AddSite("/sites/hr", "Nhân sự");
        t.AddSite("/sites/secret", "Không được cấp", granted: false);
        var docs = site.Drives[0];
        var policies = docs.Folder("Quy định");
        for (var i = 0; i < 7; i++) docs.File($"qd-{i}.docx", new byte[100 + i], policies);
        docs.File("ghi-chu.txt", new byte[50]);
        docs.Delete(docs.File("da-xoa.txt", new byte[10]));
        var archive = site.AddDrive("Lưu trữ");
        archive.File("2020.zip", new byte[1000]);
        var tasks = site.AddList("Công việc");
        for (var i = 0; i < 5; i++) tasks.AddItem(new System.Text.Json.Nodes.JsonObject { ["Title"] = $"Việc {i}" });
        site.AddList("Ẩn", hidden: true);
        site.AddList("Hệ thống", system: true);
        site.AddPage("Trang chủ");
        site.AddPage("Giới thiệu");
        site.AddPage("Tin mới", news: true);

        // One person of this BlueDrive tenant (matched by sign-in name), one who is not here.
        var (_, knownId, knownUpn) = await factory.CreateUserClientAsync("chi_xem");
        var known = t.AddUser(knownUpn);
        known.Drive.File("cv.pdf", new byte[300]);
        t.AddUser("nobody@contoso.test");

        var connection = (await Ok(await Connect(admin, t))).GetProperty("id").GetGuid();
        (await Problem(await admin.PostAsJsonAsync("/api/v1/migrations/m365", new { connectionId = connection, name = "Lượt 1", siteUrls = new[] { $"https://{t.Host}/sites/secret" } }),
            HttpStatusCode.BadRequest)).Should().Contain("chưa được cấp quyền");
        (await Problem(await admin.PostAsJsonAsync("/api/v1/migrations/m365", new { connectionId = connection, name = "Lượt 1", siteUrls = new[] { "https://example.com/sites/hr" } }),
            HttpStatusCode.BadRequest)).Should().Contain("SharePoint Online");
        // A page address is enough: the site is found from it.
        var created = await Ok(await admin.PostAsJsonAsync("/api/v1/migrations/m365", new
        {
            connectionId = connection, name = "Lượt 1", siteUrls = new[] { $"https://{t.Host}/sites/hr/SitePages/Home.aspx" }, oneDrives = new[] { knownUpn, "nobody@contoso.test" },
        }));
        var id = created.GetProperty("id").GetGuid();
        created.GetProperty("scope").GetProperty("sites")[0].GetProperty("name").GetString().Should().Be("Nhân sự");

        (await Ok(await admin.PostAsync($"/api/v1/migrations/m365/{id}/scan", null))).GetProperty("status").GetString().Should().Be("scanning");
        (await admin.PostAsync($"/api/v1/migrations/m365/{id}/scan", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        Graph.Throttle(1, retryAfterSeconds: 1);
        Graph.Throttle(1, retryAfterSeconds: null, status: 503);
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunM365ScanCommand(id));

        var m = await Ok(await admin.GetAsync($"/api/v1/migrations/m365/{id}"));
        m.GetProperty("status").GetString().Should().Be("scanned", m.GetProperty("error").ToString());
        var inv = m.GetProperty("inventory");
        inv.GetProperty("throttled").GetInt32().Should().Be(2);
        var s = inv.GetProperty("sites")[0];
        s.GetProperty("errors").GetArrayLength().Should().Be(0);
        var drives = s.GetProperty("drives").EnumerateArray().ToDictionary(d => d.GetProperty("name").GetString()!);
        drives["Documents"].GetProperty("files").GetInt32().Should().Be(8, "the deleted file is not counted");
        drives["Documents"].GetProperty("folders").GetInt32().Should().Be(1);
        drives["Documents"].GetProperty("bytes").GetInt64().Should().Be(Enumerable.Range(0, 7).Sum(i => 100 + i) + 50);
        drives["Lưu trữ"].GetProperty("files").GetInt32().Should().Be(1);
        s.GetProperty("lists").EnumerateArray().Select(l => (l.GetProperty("name").GetString(), l.GetProperty("items").GetInt32())).Should().Equal(("Công việc", 5));
        s.GetProperty("pages").GetInt32().Should().Be(2);
        s.GetProperty("news").GetInt32().Should().Be(1);

        var oneDrives = inv.GetProperty("oneDrives").EnumerateArray().ToDictionary(o => o.GetProperty("upn").GetString()!);
        oneDrives[knownUpn.ToLowerInvariant()].GetProperty("targetUserId").GetGuid().Should().Be(knownId);
        oneDrives[knownUpn.ToLowerInvariant()].GetProperty("files").GetInt32().Should().Be(1);
        oneDrives["nobody@contoso.test"].GetProperty("targetUserId").ValueKind.Should().Be(JsonValueKind.Null);
        var people = inv.GetProperty("people");
        people.GetProperty("total").GetInt32().Should().Be(2);
        people.GetProperty("matched").GetInt32().Should().Be(1);
        people.GetProperty("unmatched").EnumerateArray().Select(u => u.GetString()).Should().Equal("nobody@contoso.test");
    }

    private async Task<(HttpClient Admin, FakeGraph.Tenant Tenant, Guid Connection)> SetUpAsync()
    {
        var admin = await factory.AdminClientAsync();
        var t = Graph.AddTenant();
        return (admin, t, (await Ok(await Connect(admin, t))).GetProperty("id").GetGuid());
    }

    private async Task<Guid> MigrationAsync(HttpClient admin, Guid connection, string[] sites, string[]? oneDrives = null, int versions = 0, bool permissions = false) =>
        (await Ok(await admin.PostAsJsonAsync("/api/v1/migrations/m365", new
        {
            connectionId = connection, name = $"Lượt {Guid.NewGuid():N}"[..14], siteUrls = sites, oneDrives = oneDrives ?? [], options = new { versions, permissions },
        }))).GetProperty("id").GetGuid();

    /// <summary>Starts a run through the API and runs it here, in place of the Worker.</summary>
    private async Task<JsonElement> RunAsync(HttpClient admin, Guid id, bool dry = false)
    {
        (await Ok(await admin.PostAsync($"/api/v1/migrations/m365/{id}/{(dry ? "dry-run" : "run")}", null))).GetProperty("status").GetString()
            .Should().Be(dry ? "dry_running" : "running");
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunM365TransferCommand(id, dry));
        var m = await Ok(await admin.GetAsync($"/api/v1/migrations/m365/{id}"));
        m.GetProperty("status").GetString().Should().Be(dry ? "dry_run_done" : "completed", m.GetProperty("error").ToString());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var stats = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().M365Migrations.AsNoTracking().SingleAsync(x => x.Id == id)).StatsJson;
            return JsonDocument.Parse(stats).RootElement.GetProperty(dry ? "dryRun" : "lastRun").Clone();
        }
    }

    private static byte[] Bytes(int size, int seed)
    {
        var b = new byte[size];
        new Random(seed).NextBytes(b);
        return b;
    }

    [Fact]
    public async Task A_site_s_libraries_move_with_folders_versions_and_checked_content()
    {
        var (admin, t, connection) = await SetUpAsync();
        var site = t.AddSite("/sites/ke-toan", "Kế toán");
        var docs = site.Drives[0];
        var year = docs.Folder("2026");
        var q1 = docs.Folder("Quý 1", year);
        var big = docs.File("so-cai.xlsx", Bytes(300_000, 1), q1, new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc), "Lan Anh");
        docs.Change(big, Bytes(310_000, 2));
        docs.Change(big, Bytes(320_000, 3));
        docs.File("bao:cao?.txt", "nội dung"u8.ToArray(), year);
        var longName = new string('a', 240) + ".txt";
        docs.File(longName, "dài"u8.ToArray(), year);
        // Delta lists this file before its folder (moved into a folder made later).
        var early = docs.File("truoc.txt", "sớm"u8.ToArray());
        var later = docs.Folder("Làm sau");
        early.Parent = later;
        var bad = docs.File("hong.bin", Bytes(1000, 4), year);
        bad.WrongHash = true;
        var contracts = site.AddDrive("Hợp đồng");
        contracts.AddColumn("Partner", "text", displayName: "Đối tác");
        contracts.AddColumn("Value", "currency", displayName: "Giá trị");
        contracts.AddColumn("Kind", "choice", new JsonObject { ["choices"] = new JsonArray("Mua", "Bán") }, "Loại");
        contracts.AddColumn("Where", "geolocation", displayName: "Vị trí");
        var hd = contracts.File("hd-01.pdf", Bytes(5000, 5));
        hd.Fields["Title"] = "Hợp đồng mua máy";
        hd.Fields["_ExtendedDescription"] = "Bản ký ngày 1/3";
        hd.Fields["Partner"] = "ACME";
        hd.Fields["Value"] = 1500000;
        hd.Fields["Kind"] = "Mua";
        var id = await MigrationAsync(admin, connection, [$"https://{t.Host}/sites/ke-toan"], versions: 2);

        // The dry run changes nothing and says what will be renamed.
        var dry = await RunAsync(admin, id, dry: true);
        dry.GetProperty("totals").GetProperty("files").GetInt32().Should().Be(6);
        dry.GetProperty("notes").EnumerateArray().Select(n => n.GetString()).Should().Contain(n => n!.StartsWith("Sẽ tạo site \"Kế toán\" ở /sites/ke-toan"));
        dry.GetProperty("sources").EnumerateArray().SelectMany(x => x.GetProperty("problems").EnumerateArray()).Select(p => p.GetString())
            .Should().Contain("Sẽ đổi tên: /2026/bao:cao?.txt → bao_cao_.txt");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Sites.AnyAsync(x => x.UrlAlias == "ke-toan")).Should().BeFalse();
            (await db.M365Items.AnyAsync(i => i.MigrationId == id)).Should().BeFalse();
        }

        Graph.Throttle(2, retryAfterSeconds: 1);
        Graph.DropDownloads(1);
        Graph.ExpireDownloads(1);
        var run = await RunAsync(admin, id);
        var totals = run.GetProperty("totals");
        totals.GetProperty("files").GetInt32().Should().Be(6);
        totals.GetProperty("folders").GetInt32().Should().Be(3);
        totals.GetProperty("versions").GetInt32().Should().Be(2);
        totals.GetProperty("renamed").GetInt32().Should().Be(2);
        totals.GetProperty("hashMismatches").GetInt32().Should().Be(1);
        totals.GetProperty("rangeRetries").GetInt32().Should().BeGreaterThanOrEqualTo(2);
        totals.GetProperty("failed").GetInt32().Should().Be(0);
        run.GetProperty("throttled").GetInt32().Should().Be(2);
        run.GetProperty("sources").EnumerateArray().SelectMany(x => x.GetProperty("problems").EnumerateArray()).Select(p => p.GetString())
            .Should().Contain("Cột thư viện \"Vị trí\" không chuyển (vị trí địa lý).");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var content = scope.ServiceProvider.GetRequiredService<BlueDrive.Application.Abstractions.IFileContentService>();
            var target = await db.Sites.AsNoTracking().SingleAsync(x => x.UrlAlias == "ke-toan");
            var libraries = await db.Folders.AsNoTracking().Where(f => f.WorkspaceId == target.SpaceId && f.ParentId == null && f.IsLibrary).Select(f => f.Name).ToListAsync();
            libraries.Should().Contain("Hợp đồng").And.NotContain("Documents", "the default library goes to the site's default library");
            (await db.Folders.AsNoTracking().SingleAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "2026")).ParentId.Should().BeNull();
            var contract = await db.Folders.AsNoTracking().SingleAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "Hợp đồng" && f.IsLibrary);
            (await db.NavigationNodes.AsNoTracking().CountAsync(n => n.SiteId == target.Id && n.TargetKind == Domain.Enums.NavigationTargetKind.Library && n.TargetId == contract.Id))
                .Should().Be(1, "Graph cannot read the navigation: a link to each library moved");
            var file = await db.Files.AsNoTracking().Include(f => f.Versions).SingleAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "so-cai.xlsx");
            var folder = await db.Folders.AsNoTracking().SingleAsync(f => f.Id == file.FolderId);
            folder.Name.Should().Be("Quý 1");
            (await db.Folders.AsNoTracking().SingleAsync(f => f.Id == folder.ParentId)).Name.Should().Be("2026");
            var versions = file.Versions.OrderBy(v => v.VersionNo).ToList();
            versions.Should().HaveCount(3);
            versions[0].CreatedAt.Should().Be(new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc), "the oldest version keeps its date");
            versions[0].ChangeNote.Should().Contain("Lan Anh");
            file.UpdatedAt.Should().Be(versions[^1].CreatedAt, "the list shows the date of the source, not the day it was moved");
            await using (var stream = await content.OpenReadAsync(versions[^1]))
            {
                var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                ms.ToArray().Should().Equal(Bytes(320_000, 3), "the current content, assembled from ranges despite a dropped connection");
            }
            await using (var stream = await content.OpenReadAsync(versions[0]))
            {
                var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                ms.ToArray().Should().Equal(Bytes(300_000, 1));
            }
            (await db.Files.AsNoTracking().AnyAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "bao_cao_.txt")).Should().BeTrue();
            (await db.Files.AsNoTracking().Where(f => f.WorkspaceId == target.SpaceId && f.Name.StartsWith("aaaa")).Select(f => f.Name).SingleAsync())
                .Should().HaveLength(M365Names.MaxLength).And.EndWith(".txt");
            var moved = await db.Files.AsNoTracking().SingleAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "truoc.txt");
            (await db.Folders.AsNoTracking().SingleAsync(f => f.Id == moved.FolderId)).Name.Should().Be("Làm sau");
            (await db.M365Items.AsNoTracking().SingleAsync(i => i.MigrationId == id && i.Path == "/2026/hong.bin")).Status.Should().Be("hash_mismatch");
            var contractFile = await db.Files.AsNoTracking().SingleAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "hd-01.pdf");
            contractFile.Title.Should().Be("Hợp đồng mua máy");
            contractFile.Description.Should().Be("Bản ký ngày 1/3");
            var columns = await db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == contractFile.FolderId).ToDictionaryAsync(c => c.Name);
            columns.Keys.Should().BeEquivalentTo(["Đối tác", "Giá trị", "Loại"]);
            columns["Loại"].Choices.Should().Equal("Mua", "Bán");
            var values = await db.FileColumnValues.AsNoTracking().Where(v => v.FileId == contractFile.Id).ToDictionaryAsync(v => v.ColumnId);
            values[columns["Đối tác"].Id].TextValue.Should().Be("ACME");
            values[columns["Giá trị"].Id].NumberValue.Should().Be(1500000);
            values[columns["Loại"].Id].TextValue.Should().Be("Mua");
        }

        // The reconciliation report: counts by kind and status, the objects to look at, the full table as a spreadsheet.
        var report = await Ok(await admin.GetAsync($"/api/v1/migrations/m365/{id}/report"));
        report.GetProperty("lastRun").GetProperty("totals").GetProperty("files").GetInt32().Should().Be(6);
        report.GetProperty("dryRun").GetProperty("dryRun").GetBoolean().Should().BeTrue();
        report.GetProperty("counts").EnumerateArray().Where(c => c.GetProperty("kind").GetString() == "file").Sum(c => c.GetProperty("count").GetInt32()).Should().Be(6);
        var issues = report.GetProperty("issues").EnumerateArray().ToList();
        issues.Should().Contain(i => i.GetProperty("status").GetString() == "hash_mismatch" && i.GetProperty("path").GetString() == "/2026/hong.bin"
            && i.GetProperty("sourceHash").GetString() != i.GetProperty("targetHash").GetString());
        issues.Count(i => i.GetProperty("status").GetString() == "renamed").Should().Be(2);
        var export = await admin.GetAsync($"/api/v1/migrations/m365/{id}/report/export?format=xlsx");
        export.StatusCode.Should().Be(HttpStatusCode.OK);
        (await export.Content.ReadAsByteArrayAsync()).Take(2).Should().Equal((byte)'P', (byte)'K');
        var (member, _, _) = await factory.CreateUserClientAsync("chi_xem");
        (await member.GetAsync($"/api/v1/migrations/m365/{id}/report")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Again, unchanged at the source: nothing moves twice.
        var again = await RunAsync(admin, id);
        again.GetProperty("totals").GetProperty("files").GetInt32().Should().Be(0);
        again.GetProperty("totals").GetProperty("unchanged").GetInt32().Should().Be(0, "the delta pass from the saved link brings no change");

        // A delta pass brings the changes: a new version, a new file, a deletion kept and reported.
        docs.Change(big, Bytes(330_000, 6));
        docs.File("moi.txt", "mới"u8.ToArray(), q1);
        docs.Delete(early);
        var delta = (await RunAsync(admin, id)).GetProperty("totals");
        delta.GetProperty("updated").GetInt32().Should().Be(1);
        delta.GetProperty("files").GetInt32().Should().Be(1);
        delta.GetProperty("deletedAtSource").GetInt32().Should().Be(1);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var target = await db.Sites.AsNoTracking().SingleAsync(x => x.UrlAlias == "ke-toan");
            (await db.FileVersions.CountAsync(v => v.File!.WorkspaceId == target.SpaceId && v.File.Name == "so-cai.xlsx")).Should().Be(4);
            (await db.Files.AnyAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "truoc.txt" && !f.IsDeleted)).Should().BeTrue("deleted at the source, kept here");
        }

        // The saved position expired: a full pass again, without duplicates.
        docs.ExpiredBefore = int.MaxValue;
        var resync = (await RunAsync(admin, id)).GetProperty("totals");
        resync.GetProperty("files").GetInt32().Should().Be(0);
        resync.GetProperty("unchanged").GetInt32().Should().BeGreaterThan(0);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var target = await db.Sites.AsNoTracking().SingleAsync(x => x.UrlAlias == "ke-toan");
            (await db.Files.CountAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "so-cai.xlsx")).Should().Be(1);
        }
    }

    [Fact]
    public async Task Lists_move_with_typed_columns_people_lookups_in_any_order_and_reruns()
    {
        var (admin, t, connection) = await SetUpAsync();
        var (_, userId, upn) = await factory.CreateUserClientAsync("chi_xem");
        var site = t.AddSite("/sites/ban-hang", "Bán hàng");
        var people = site.AddList("User Information List", hidden: true);
        people.AddItem(new JsonObject { ["Title"] = "Người thử", ["EMail"] = upn });
        people.AddItem(new JsonObject { ["Title"] = "Người lạ", ["EMail"] = "ghost@contoso.test" });
        // Orders come first and look up customers, which come later.
        var orders = site.AddList("Đơn hàng");
        var customers = site.AddList("Khách hàng");
        customers.AddColumn("City", "text", displayName: "Thành phố");
        var acme = customers.AddItem(new JsonObject { ["Title"] = "ACME", ["City"] = "Hà Nội" });
        customers.AddItem(new JsonObject { ["Title"] = "Contoso", ["City"] = "Huế" });
        orders.AddColumn("Code", "text", displayName: "Mã", required: true, unique: true);
        orders.AddColumn("Amount", "number", displayName: "Số tiền");
        orders.AddColumn("Due", "dateTime", displayName: "Hạn");
        orders.AddColumn("Paid", "boolean", displayName: "Đã trả");
        orders.AddColumn("Owner", "personOrGroup", displayName: "Phụ trách");
        orders.AddColumn("Reviewers", "personOrGroup", new JsonObject { ["allowMultipleSelection"] = true }, "Người duyệt");
        orders.AddColumn("Tags", "choice", new JsonObject { ["displayAs"] = "checkBoxes", ["choices"] = new JsonArray("A", "B", "C") }, "Nhãn");
        orders.AddColumn("Site", "hyperlinkOrPicture", displayName: "Trang");
        orders.AddColumn("Customer", "lookup", new JsonObject { ["listId"] = customers.Id, ["columnName"] = "Title" }, "Khách");
        orders.AddColumn("Total", "calculated", new JsonObject { ["formula"] = "=[Amount]*2", ["outputType"] = "number" }, "Tổng");
        orders.AddColumn("Region", "term", displayName: "Vùng");
        orders.AddColumn("Where", "geolocation", displayName: "Vị trí");
        orders.AddColumn("Secret", "text", hidden: true);
        var first = orders.AddItem(new JsonObject
        {
            ["Title"] = "Đơn 1", ["Code"] = "D-1", ["Amount"] = 120.5, ["Due"] = "2026-03-01T00:00:00Z", ["Paid"] = true, ["OwnerLookupId"] = "1",
            ["Reviewers"] = new JsonArray(new JsonObject { ["LookupId"] = 1, ["LookupValue"] = "Người thử", ["Email"] = upn }),
            ["Tags"] = new JsonArray("A", "B"), ["Site"] = new JsonObject { ["Url"] = "https://example.test/a", ["Description"] = "A" },
            ["CustomerLookupId"] = acme["id"]!.GetValue<string>(), ["Total"] = 241, ["Region"] = new JsonObject { ["Label"] = "Miền Bắc", ["TermGuid"] = Guid.NewGuid().ToString() },
        }, new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc), upn);
        var second = orders.AddItem(new JsonObject { ["Title"] = "Đơn 2", ["Code"] = "D-2", ["OwnerLookupId"] = "2", ["Attachments"] = true });
        var id = await MigrationAsync(admin, connection, [$"https://{t.Host}/sites/ban-hang"]);

        var dry = await RunAsync(admin, id, dry: true);
        dry.GetProperty("totals").GetProperty("items").GetInt32().Should().Be(4);
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Sites.AnyAsync(x => x.UrlAlias == "ban-hang")).Should().BeFalse();

        var run = await RunAsync(admin, id);
        var totals = run.GetProperty("totals");
        totals.GetProperty("items").GetInt32().Should().Be(4);
        totals.GetProperty("attachments").GetInt32().Should().Be(1);
        totals.GetProperty("failed").GetInt32().Should().Be(0);
        var problems = run.GetProperty("sources").EnumerateArray().SelectMany(x => x.GetProperty("problems").EnumerateArray()).Select(p => p.GetString()!).ToList();
        problems.Should().Contain(p => p.Contains("Vị trí") && p.Contains("vị trí địa lý"));
        problems.Should().Contain(p => p.Contains("Tổng") && p.Contains("=[Amount]*2"));
        problems.Should().Contain(p => p.Contains("Phụ trách") && p.Contains("không ghép được"));
        problems.Should().Contain(p => p.Contains("tệp đính kèm"));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var target = await db.Sites.AsNoTracking().SingleAsync(x => x.UrlAlias == "ban-hang");
            var list = await db.Lists.AsNoTracking().SingleAsync(l => l.SiteId == target.Id && l.Title == "Đơn hàng");
            list.ItemCount.Should().Be(2);
            var columns = await db.LibraryColumns.AsNoTracking().Where(c => c.LibraryId == list.Id).ToDictionaryAsync(c => c.Name);
            columns.Keys.Should().NotContain(["Vị trí", "Secret", "Content Type", "ID", "Modified"]);
            columns["Mã"].Required.Should().BeTrue();
            columns["Mã"].Unique.Should().BeTrue();
            columns["Mã"].IsIndexed.Should().BeTrue();
            columns["Số tiền"].Type.Should().Be(Domain.Enums.ColumnType.Number);
            columns["Nhãn"].Type.Should().Be(Domain.Enums.ColumnType.MultiChoice);
            columns["Nhãn"].Choices.Should().Equal("A", "B", "C");
            columns["Người duyệt"].Multi.Should().BeTrue();
            columns["Khách"].Type.Should().Be(Domain.Enums.ColumnType.Lookup);
            var customerList = await db.Lists.AsNoTracking().SingleAsync(l => l.SiteId == target.Id && l.Title == "Khách hàng");
            columns["Khách"].LookupListId.Should().Be(customerList.Id);
            var item = (await db.ListItems.AsNoTracking().Where(i => i.ListId == list.Id).ToListAsync()).Single(i => i.Values.Contains("D-1"));
            item.CreatedAt.Should().Be(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc));
            item.CreatedBy.Should().Be(userId);
            var v = JsonDocument.Parse(item.Values).RootElement;
            v.GetProperty("title").GetString().Should().Be("Đơn 1");
            v.GetProperty(columns["Số tiền"].Key).GetDecimal().Should().Be(120.5m);
            v.GetProperty(columns["Đã trả"].Key).GetBoolean().Should().BeTrue();
            v.GetProperty(columns["Phụ trách"].Key).GetString().Should().Be(userId.ToString());
            v.GetProperty(columns["Người duyệt"].Key).EnumerateArray().Select(x => x.GetString()).Should().Equal(userId.ToString());
            v.GetProperty(columns["Nhãn"].Key).EnumerateArray().Select(x => x.GetString()).Should().Equal("A", "B");
            v.GetProperty(columns["Trang"].Key).GetString().Should().Be("https://example.test/a");
            v.GetProperty(columns["Tổng"].Key).GetDecimal().Should().Be(241);
            v.GetProperty(columns["Vùng"].Key).GetString().Should().Be("Miền Bắc");
            var acmeItem = (await db.ListItems.AsNoTracking().Where(i => i.ListId == customerList.Id).ToListAsync()).Single(i => i.Values.Contains("ACME"));
            v.GetProperty(columns["Khách"].Key).GetString().Should().Be(acmeItem.Id.ToString(), "a lookup to a list moved later");
            var view = await db.LibraryViews.AsNoTracking().SingleAsync(x => x.LibraryId == list.Id && x.IsDefault);
            view.Columns.Should().Contain(columns["Số tiền"].Key);
        }

        // Again: nothing changed. Then a change and a deletion at the source.
        var again = (await RunAsync(admin, id)).GetProperty("totals");
        again.GetProperty("items").GetInt32().Should().Be(0);
        again.GetProperty("unchanged").GetInt32().Should().Be(4);
        orders.Change(first, new JsonObject { ["Amount"] = 99 });
        orders.Items.Remove(second);
        var delta = (await RunAsync(admin, id)).GetProperty("totals");
        delta.GetProperty("updated").GetInt32().Should().Be(1);
        delta.GetProperty("deletedAtSource").GetInt32().Should().Be(1);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var siteId = (await db.Sites.AsNoTracking().SingleAsync(x => x.UrlAlias == "ban-hang")).Id;
            var list = await db.Lists.AsNoTracking().SingleAsync(l => l.Title == "Đơn hàng" && l.SiteId == siteId);
            var key = (await db.LibraryColumns.AsNoTracking().SingleAsync(c => c.LibraryId == list.Id && c.Name == "Số tiền")).Key;
            var item = (await db.ListItems.AsNoTracking().Where(i => i.ListId == list.Id).ToListAsync()).Single(i => i.Values.Contains("D-1"));
            var values = JsonDocument.Parse(item.Values).RootElement;
            values.GetProperty(key).GetDecimal().Should().Be(99);
            values.TryGetProperty((await db.LibraryColumns.AsNoTracking().SingleAsync(c => c.LibraryId == list.Id && c.Name == "Khách")).Key, out _).Should().BeTrue("an update keeps the lookup");
            (await db.ListItems.CountAsync(i => i.ListId == list.Id && i.DeletedAt == null)).Should().Be(2, "deleted at the source, kept here");
        }
    }

    [Fact]
    public async Task Pages_and_news_move_with_their_sections_and_the_home_page_is_filled()
    {
        var (admin, t, connection) = await SetUpAsync();
        var site = t.AddSite("/sites/truyen-thong", "Truyền thông");
        site.AddDrive("Documents");
        site.AddList("Sự kiện").AddItem(new JsonObject { ["Title"] = "Hội nghị" });
        JsonObject Text(string html) => new() { ["@odata.type"] = "#microsoft.graph.textWebPart", ["innerHtml"] = html };
        site.AddPage("Home", name: "Home.aspx", canvasLayout: new JsonObject
        {
            ["horizontalSections"] = new JsonArray(new JsonObject
            {
                ["layout"] = "oneColumn", ["emphasis"] = "soft", ["columns"] = new JsonArray(new JsonObject { ["webparts"] = new JsonArray(Text("<p>Chào mừng</p>")) }),
            }),
        });
        var about = site.AddPage("Giới thiệu", description: "Về chúng tôi", canvasLayout: new JsonObject
        {
            ["horizontalSections"] = new JsonArray(new JsonObject
            {
                ["layout"] = "twoColumns", ["emphasis"] = "none", ["columns"] = new JsonArray(
                    new JsonObject { ["webparts"] = new JsonArray(Text("<h2>Sứ mệnh</h2><p>Phục vụ <script>alert(1)</script>tốt</p>")) },
                    new JsonObject
                    {
                        ["webparts"] = new JsonArray(new JsonObject
                        {
                            ["@odata.type"] = "#microsoft.graph.standardWebPart", ["webPartType"] = "c70391ea-0b10-4ee9-b2b4-006d3fcad0cd",
                            ["data"] = new JsonObject
                            {
                                ["title"] = "Liên kết nhanh",
                                ["serverProcessedContent"] = new JsonObject
                                {
                                    ["searchablePlainTexts"] = new JsonArray(new JsonObject { ["key"] = "items[0].title", ["value"] = "Cổng thông tin" }),
                                    ["links"] = new JsonArray(new JsonObject { ["key"] = "items[0].url", ["value"] = "https://example.test/portal" }),
                                },
                            },
                        }),
                    }),
            }),
            ["verticalSection"] = new JsonObject { ["emphasis"] = "strong", ["webparts"] = new JsonArray(Text("<p>Bên lề</p>")) },
        });
        site.AddPage("Tin mới", news: true, published: false, canvasLayout: new JsonObject
        {
            ["horizontalSections"] = new JsonArray(new JsonObject { ["layout"] = "oneColumn", ["columns"] = new JsonArray(new JsonObject { ["webparts"] = new JsonArray(Text("<p>Nháp</p>")) }) }),
        });
        var id = await MigrationAsync(admin, connection, [$"https://{t.Host}/sites/truyen-thong"]);

        var dry = (await RunAsync(admin, id, dry: true)).GetProperty("totals");
        dry.GetProperty("pages").GetInt32().Should().Be(2);
        dry.GetProperty("news").GetInt32().Should().Be(1);

        var run = await RunAsync(admin, id);
        run.GetProperty("totals").GetProperty("failed").GetInt32().Should().Be(0);
        var problems = run.GetProperty("sources").EnumerateArray().SelectMany(x => x.GetProperty("problems").EnumerateArray()).Select(p => p.GetString()!).ToList();
        problems.Should().Contain("Trang \"Giới thiệu\": phần web \"Liên kết nhanh\" chuyển thành khối chữ.");
        problems.Should().Contain(p => p.Contains("Tin mới") && p.Contains("bản nháp"));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var target = await db.Sites.AsNoTracking().SingleAsync(x => x.UrlAlias == "truyen-thong");
            var home = await db.Pages.AsNoTracking().SingleAsync(p => p.Id == target.HomePageId);
            home.Content.Should().Contain("Chào mừng");
            home.Status.Should().Be(Domain.Enums.PageStatus.Published);
            var page = await db.Pages.AsNoTracking().SingleAsync(p => p.SiteId == target.Id && p.Title == "Giới thiệu");
            page.Status.Should().Be(Domain.Enums.PageStatus.Published);
            page.Description.Should().Be("Về chúng tôi");
            page.Content.Should().NotContain("<script").And.Contain("Sứ mệnh").And.Contain("https://example.test/portal");
            var content = JsonDocument.Parse(page.Content).RootElement.GetProperty("sections");
            content.GetArrayLength().Should().Be(2);
            content[0].GetProperty("layout").GetString().Should().Be("two");
            content[1].GetProperty("background").GetProperty("kind").GetString().Should().Be("strong");
            var news = await db.Pages.AsNoTracking().SingleAsync(p => p.SiteId == target.Id && p.Title == "Tin mới");
            news.IsNews.Should().BeTrue();
            news.Status.Should().Be(Domain.Enums.PageStatus.Draft);
            var list = await db.Lists.AsNoTracking().SingleAsync(l => l.SiteId == target.Id && l.Title == "Sự kiện");
            (await db.NavigationNodes.AsNoTracking().CountAsync(n => n.SiteId == target.Id && n.TargetKind == Domain.Enums.NavigationTargetKind.List && n.TargetId == list.Id)).Should().Be(1);
        }

        var again = (await RunAsync(admin, id)).GetProperty("totals");
        again.GetProperty("pages").GetInt32().Should().Be(0);
        about["eTag"] = "\"2\"";
        about["title"] = "Giới thiệu chung";
        var changed = (await RunAsync(admin, id)).GetProperty("totals");
        changed.GetProperty("updated").GetInt32().Should().Be(1);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var target = await db.Sites.AsNoTracking().SingleAsync(x => x.UrlAlias == "truyen-thong");
            (await db.Pages.AsNoTracking().CountAsync(p => p.SiteId == target.Id && p.Title.StartsWith("Giới thiệu"))).Should().Be(1);
            (await db.NavigationNodes.AsNoTracking().CountAsync(n => n.SiteId == target.Id && n.TargetKind == Domain.Enums.NavigationTargetKind.List)).Should().Be(1, "links are not added twice");
        }
    }

    [Fact]
    public async Task Unique_permissions_move_to_BlueID_people_groups_and_the_site_s_groups()
    {
        var (admin, t, connection) = await SetUpAsync();
        var (_, userId, upn) = await factory.CreateUserClientAsync("chi_xem");
        var board = $"Ban giám đốc {Guid.NewGuid():N}"[..24];
        var groupId = await factory.CreateGroupAsync(board, userId);
        var site = t.AddSite("/sites/phap-che", "Pháp chế");
        var docs = site.AddDrive("Documents");
        var owners = FakeGraph.Permission("owner", "siteGroup", "Pháp chế Owners");
        docs.Root.Permissions = [owners, FakeGraph.Permission("write", "siteGroup", "Pháp chế Members"), FakeGraph.Permission("read", "siteGroup", "Pháp chế Visitors")];
        var secret = docs.Folder("Mật");
        secret.Permissions =
        [
            owners, FakeGraph.Permission("read", "user", "Người thử", upn), FakeGraph.Permission("write", "group", board),
            FakeGraph.Permission("read", "user", "Người lạ", "ghost@contoso.test"), FakeGraph.SharingLink(),
        ];
        docs.File("hop-dong.pdf", Bytes(500, 9), secret);
        docs.Folder("Chung");
        var id = await MigrationAsync(admin, connection, [$"https://{t.Host}/sites/phap-che"], permissions: true);

        var dry = await RunAsync(admin, id, dry: true);
        dry.GetProperty("sources").EnumerateArray().SelectMany(x => x.GetProperty("problems").EnumerateArray()).Select(p => p.GetString()!)
            .Should().Contain(p => p.StartsWith("/Mật: sẽ có quyền riêng"));

        var run = await RunAsync(admin, id);
        var problems = run.GetProperty("sources").EnumerateArray().SelectMany(x => x.GetProperty("problems").EnumerateArray()).Select(p => p.GetString()!).ToList();
        problems.Should().Contain("/Mật: 1 liên kết chia sẻ không được chuyển.");
        problems.Should().Contain("/Mật: không ghép được Người lạ — không cấp quyền.");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var target = await db.Sites.AsNoTracking().SingleAsync(x => x.UrlAlias == "phap-che");
            var folder = await db.Folders.AsNoTracking().SingleAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "Mật");
            (await db.Securables.AsNoTracking().SingleAsync(n => n.Id == folder.Id)).HasUniqueAcl.Should().BeTrue();
            var entries = await db.AclEntries.AsNoTracking().Where(e => e.ScopeId == folder.Id).ToListAsync();
            entries.Should().Contain(e => e.PrincipalKind == Domain.Enums.PrincipalKind.User && e.PrincipalId == userId && e.PermissionLevelId == SystemLevels.Viewer);
            entries.Should().Contain(e => e.PrincipalKind == Domain.Enums.PrincipalKind.Group && e.PrincipalId == groupId && e.PermissionLevelId == SystemLevels.Editor);
            entries.Should().Contain(e => e.PrincipalKind == Domain.Enums.PrincipalKind.SpaceGroup && e.PermissionLevelId == SystemLevels.Owner);
            entries.Should().NotContain(e => e.PrincipalKind == Domain.Enums.PrincipalKind.SpaceGroup && e.PermissionLevelId == SystemLevels.Viewer, "Visitors are not on the secret folder");
            var file = await db.Files.AsNoTracking().SingleAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "hop-dong.pdf");
            (await db.Securables.AsNoTracking().SingleAsync(n => n.Id == file.Id)).HasUniqueAcl.Should().BeFalse("the file inherits from its folder");
            var common = await db.Folders.AsNoTracking().SingleAsync(f => f.WorkspaceId == target.SpaceId && f.Name == "Chung");
            (await db.Securables.AsNoTracking().SingleAsync(n => n.Id == common.Id)).HasUniqueAcl.Should().BeFalse();
        }

        // Without the fullcontrol role: the run goes on and says so once.
        var (_, t2, connection2) = await SetUpAsync();
        t2.CanReadPermissions = false;
        var other = t2.AddSite("/sites/phap-che-2", "Pháp chế 2").AddDrive("Documents");
        other.Folder("A");
        other.Folder("B");
        var id2 = await MigrationAsync(admin, connection2, [$"https://{t2.Host}/sites/phap-che-2"], permissions: true);
        var run2 = await RunAsync(admin, id2);
        run2.GetProperty("totals").GetProperty("folders").GetInt32().Should().Be(2);
        run2.GetProperty("sources").EnumerateArray().SelectMany(x => x.GetProperty("problems").EnumerateArray()).Count(p => p.GetString()!.Contains("fullcontrol")).Should().Be(1);
    }

    [Fact]
    public async Task A_OneDrive_goes_to_the_person_s_drive_and_unmatched_people_are_reported()
    {
        var (admin, t, connection) = await SetUpAsync();
        var (_, userId, upn) = await factory.CreateUserClientAsync("chi_xem");
        var owner = t.AddUser(upn);
        var folder = owner.Drive.Folder("Cá nhân");
        owner.Drive.File("ke-hoach.docx", Bytes(2000, 7), folder);
        t.AddUser("ghost@contoso.test").Drive.File("x.txt", [1]);
        var id = await MigrationAsync(admin, connection, [], [upn, "ghost@contoso.test"]);
        var run = await RunAsync(admin, id);
        run.GetProperty("totals").GetProperty("files").GetInt32().Should().Be(1);
        run.GetProperty("notes").EnumerateArray().Select(n => n.GetString()).Should().Contain(n => n!.Contains("ghost@contoso.test") && n.Contains("không ghép được"));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var drive = await db.Workspaces.AsNoTracking().SingleAsync(w => w.OwnerId == userId && w.Type == Domain.Enums.WorkspaceType.Personal);
        var file = await db.Files.AsNoTracking().SingleAsync(f => f.WorkspaceId == drive.Id && f.Name == "ke-hoach.docx");
        (await db.Folders.AsNoTracking().SingleAsync(f => f.Id == file.FolderId)).Name.Should().Be("Cá nhân");
    }

    [Fact]
    public async Task Without_people_or_OneDrive_rights_the_scan_says_so_instead_of_failing()
    {
        var admin = await factory.AdminClientAsync();
        var t = Graph.AddTenant();
        t.UserReadAll = false;
        t.FilesReadAll = false;
        t.AddSite("/sites/a", "A");
        t.AddUser("someone@contoso.test");
        var connection = (await Ok(await Connect(admin, t))).GetProperty("id").GetGuid();
        var id = (await Ok(await admin.PostAsJsonAsync("/api/v1/migrations/m365", new
        {
            connectionId = connection, name = "Lượt 2", siteUrls = new[] { $"https://{t.Host}/sites/a" }, oneDrives = new[] { "someone@contoso.test" },
        }))).GetProperty("id").GetGuid();
        await admin.PostAsync($"/api/v1/migrations/m365/{id}/scan", null);
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunM365ScanCommand(id));
        var inv = (await Ok(await admin.GetAsync($"/api/v1/migrations/m365/{id}"))).GetProperty("inventory");
        inv.GetProperty("people").GetProperty("error").GetString().Should().Contain("User.Read.All");
        inv.GetProperty("oneDrives")[0].GetProperty("error").GetString().Should().Contain("Files.Read.All");
    }
}
