using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Application.Features.Monitoring;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>Service quality items 3.5 (backup), 4.2 (data hand-over), 5.1 (support/SLA), 5.2 (change log, status).</summary>
[Collection(ApiCollection.Name)]
public class OperationsTests(ApiFactory factory)
{
    [Fact]
    public async Task Support_ticket_lifecycle_with_sla()
    {
        var admin = await factory.AdminClientAsync();
        var (user, userId, _) = await factory.CreateUserClientAsync("chi_xem");
        var t = await (await user.PostAsJsonAsync("/api/v1/tickets", new { title = "Không mở được video", content = "Video tập huấn báo lỗi", priority = "khan_cap" })).ReadJsonAsync();
        var id = t.GetProperty("id").GetGuid();
        t.GetProperty("code").GetString().Should().StartWith("HT-");
        (t.GetProperty("dueAt").GetDateTime() - t.GetProperty("receivedAt").GetDateTime()).TotalHours.Should().BeApproximately(4, 0.01);

        // A reporter only sees their own tickets; the admin sees all.
        var (other, _, _) = await factory.CreateUserClientAsync("chi_xem");
        (await other.GetAsync($"/api/v1/tickets/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var all = await (await admin.PostAsJsonAsync("/api/v1/tickets/search", new { })).ReadJsonAsync();
        all.GetProperty("items").EnumerateArray().Should().Contain(x => x.GetProperty("id").GetGuid() == id);

        var adminId = (await (await admin.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("id").GetGuid();
        var assigned = await (await admin.PutAsJsonAsync($"/api/v1/tickets/{id}", new { assigneeId = adminId, status = "dang_xu_ly", note = "Đã tiếp nhận" })).ReadJsonAsync();
        assigned.GetProperty("assigneeName").GetString().Should().NotBeNullOrEmpty();
        var resolved = await (await admin.PutAsJsonAsync($"/api/v1/tickets/{id}", new { status = "da_xu_ly", resolution = "Đã chuyển mã video" })).ReadJsonAsync();
        resolved.GetProperty("isOverdue").GetBoolean().Should().BeFalse();
        resolved.GetProperty("events").GetArrayLength().Should().Be(3);
        (await (await user.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray().Should().Contain(n => n.GetProperty("type").GetString() == "ticket");

        var sla = await (await admin.GetAsync("/api/v1/tickets/sla")).ReadJsonAsync();
        sla.GetProperty("resolved").GetInt32().Should().BeGreaterThan(0);
        var export = await admin.PostAsJsonAsync("/api/v1/tickets/sla/export?format=pdf", new { });
        export.StatusCode.Should().Be(HttpStatusCode.OK);
        userId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Change_log_and_system_status()
    {
        var admin = await factory.AdminClientAsync();
        await (await admin.PostAsJsonAsync("/api/v1/change-logs", new { version = "1.0.1", changeType = "fix", description = "Sửa lỗi hiển thị" })).ReadJsonAsync();
        // Asked for by type: every setting another test changes is an entry too, and they fill the first page.
        foreach (var type in new[] { "deploy", "fix" })
        {
            var logs = await (await admin.GetAsync($"/api/v1/change-logs?changeType={type}")).ReadJsonAsync();
            logs.GetProperty("items").EnumerateArray().Select(l => l.GetProperty("changeType").GetString()).Should().NotBeEmpty().And.OnlyContain(t => t == type);
        }

        var status = await (await admin.GetAsync("/api/v1/system/status")).ReadJsonAsync();
        var checks = status.GetProperty("checks").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("status").GetString());
        checks["Cơ sở dữ liệu PostgreSQL"].Should().Be("Healthy");
        checks["Kho lưu trữ tệp"].Should().Be("Healthy");

        // BlueID: fine right after a round, a warning once the rounds fail (nobody noticed for weeks in December 2026).
        async Task<(string? Status, string? Detail)> BlueIdAsync()
        {
            var c = (await (await admin.GetAsync("/api/v1/system/status")).ReadJsonAsync()).GetProperty("checks").EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Đồng bộ với BlueID");
            return (c.GetProperty("status").GetString(), c.GetProperty("detail").GetString());
        }
        await factory.Services.GetRequiredService<BlueDrive.Api.Infrastructure.BlueIdDirectorySync>().RunOnceAsync(default);
        (await BlueIdAsync()).Status.Should().Be("Healthy");
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>().BlueIdDeltaTokens
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UpdatedAt, DateTime.UtcNow.AddHours(-5).AddMinutes(-1)));
        (await BlueIdAsync()).Should().Be(("Unhealthy", "Danh bạ của tổ chức không đồng bộ được từ 5 giờ trước"));
        status.GetProperty("diskFreeBytes").GetInt64().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Full_data_export_package_contains_files_and_metadata()
    {
        var admin = await factory.AdminClientAsync();
        var (c, _, username) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        await StorageTests.UploadAsync(c, ws, null, "ban-giao.png", StorageTests.Png, "Tư liệu 2026/ban-giao.png");

        var job = await (await admin.PostAsJsonAsync("/api/v1/data-export", new { includeVersions = true, includeAuditLogs = true })).ReadJsonAsync();
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunReportJobCommand(job.GetProperty("id").GetGuid()));
        var url = (await (await admin.GetAsync($"/api/v1/reports/{job.GetProperty("id").GetGuid()}/download-url")).ReadJsonAsync()).GetProperty("url").GetString()!;
        var bytes = await factory.CreateClient().GetByteArrayAsync(url);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        names.Should().Contain(["metadata.json", "metadata.csv", "audit-logs.csv", "README.md"]);
        var entry = zip.GetEntry($"files/Ca nhan - {username}/Tư liệu 2026/ban-giao.png");
        entry.Should().NotBeNull();
        using (var s = entry!.Open())
        using (var ms = new MemoryStream())
        {
            s.CopyTo(ms);
            ms.ToArray().Should().Equal(StorageTests.Png, "files are exported decrypted");
        }
        using var meta = JsonDocument.Parse(zip.GetEntry("metadata.json")!.Open());
        meta.RootElement.GetProperty("files").EnumerateArray().Should().Contain(f => f.GetProperty("exportPath").GetString()!.EndsWith("ban-giao.png"));
        (await c.PostAsJsonAsync("/api/v1/data-export", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// The two boxes of the export do what they say (they were saved under other names than the exporter read), and two packages made in the
    /// same minute stay apart (they had one file name: the second replaced the first, whichever organisation asked for it).
    /// </summary>
    [Fact]
    public async Task Each_data_export_follows_its_own_options_and_keeps_its_own_package()
    {
        var admin = await factory.AdminClientAsync();
        var (c, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var file = (await StorageTests.UploadAsync(c, ws, null, "hai-ban.txt", "ban dau"u8.ToArray())).GetProperty("fileId").GetGuid();
        await StorageTests.UploadAsync(c, ws, null, "hai-ban.txt", "ban sau"u8.ToArray(), target: file);

        async Task<Guid> ExportAsync(bool versions, bool logs)
        {
            var id = (await (await admin.PostAsJsonAsync("/api/v1/data-export", new { includeVersions = versions, includeAuditLogs = logs })).ReadJsonAsync()).GetProperty("id").GetGuid();
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunReportJobCommand(id));
            return id;
        }
        async Task<List<string>> NamesAsync(Guid id)
        {
            var url = (await (await admin.GetAsync($"/api/v1/reports/{id}/download-url")).ReadJsonAsync()).GetProperty("url").GetString()!;
            using var zip = new ZipArchive(new MemoryStream(await factory.CreateClient().GetByteArrayAsync(url)));
            return zip.Entries.Select(e => e.FullName).ToList();
        }

        var full = await ExportAsync(versions: true, logs: true);
        var plain = await ExportAsync(versions: false, logs: false);
        var (first, second) = (await NamesAsync(full), await NamesAsync(plain));
        first.Should().Contain([$"versions/{file}/v1-hai-ban.txt", "audit-logs.csv"]);
        second.Should().Contain("metadata.json").And.NotContain("audit-logs.csv").And.NotContain(n => n.StartsWith("versions/"));
    }

    /// <summary>
    /// OD-182 — an eDiscovery case: finds what is in anyone's files (the deleted ones too), holds the person, hands over the files with a
    /// manifest whose checksums match, and lets the holds go when it closes. Nobody without the function sees any of it.
    /// </summary>
    [Fact]
    public async Task An_eDiscovery_case_finds_holds_and_exports_the_files_of_a_person()
    {
        var admin = await factory.AdminClientAsync();
        var (c, userId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(c);
        var word = "vuviec" + Guid.NewGuid().ToString("N")[..8];
        async Task<Guid> UploadAsync(string name, string text, Guid? target = null) =>
            (await StorageTests.UploadAsync(c, ws, null, name, System.Text.Encoding.UTF8.GetBytes(text), target: target)).GetProperty("fileId").GetGuid();
        var kept = await UploadAsync($"Hợp đồng {word}.txt", "ban dau");
        await UploadAsync($"Hợp đồng {word}.txt", "ban sau", kept);
        var trashed = await UploadAsync($"=Phụ lục {word}.txt", "phu luc");
        await UploadAsync("khac.txt", "khong lien quan");
        (await c.PostAsJsonAsync("/api/v1/items/delete", new { items = new[] { new { type = "file", id = trashed } } })).IsSuccessStatusCode.Should().BeTrue();

        (await c.GetAsync("/api/v1/admin/ediscovery/cases")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        const string cases = "/api/v1/admin/ediscovery/cases";
        var id = (await (await admin.PostAsJsonAsync(cases, new { name = $"Vụ {word}" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        (await admin.GetAsync($"{cases}/{id}/results")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "no condition would be everything");

        async Task<List<(string Name, string Location)>> SearchAsync(object query)
        {
            (await admin.PutAsJsonAsync($"{cases}/{id}", new { name = $"Vụ {word}", query })).StatusCode.Should().Be(HttpStatusCode.NoContent);
            return (await (await admin.GetAsync($"{cases}/{id}/results")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
                .Select(i => (i.GetProperty("name").GetString()!, i.GetProperty("location").GetString()!)).Order().ToList();
        }
        (await SearchAsync(new { keywords = $"hop dong {word}" })).Should().Equal(($"Hợp đồng {word}.txt", "live"));
        (await SearchAsync(new { keywords = $"hop dong {word}\nphụ lục {word[..^2]}*", includeDeleted = false })).Should().Equal(($"Hợp đồng {word}.txt", "live"));
        (await SearchAsync(new { userIds = new[] { userId }, to = DateTime.UtcNow.AddDays(-3) })).Should().BeEmpty();
        (await SearchAsync(new { userIds = new[] { userId } })).Should().HaveCount(3);
        (await SearchAsync(new { keywords = $"hop dong {word}\nphụ lục {word[..^2]}*", userIds = new[] { userId } })).Should().BeEquivalentTo([($"Hợp đồng {word}.txt", "live"), ($"=Phụ lục {word}.txt", "trash")]);

        (await (await admin.PostAsync($"{cases}/{id}/hold", null)).ReadJsonAsync()).GetProperty("placed").GetInt32().Should().Be(1);
        (await (await admin.PostAsync($"{cases}/{id}/hold", null)).ReadJsonAsync()).GetProperty("placed").GetInt32().Should().Be(0, "already held for this case");

        var job = (await (await admin.PostAsJsonAsync($"{cases}/{id}/exports", new { includeVersions = true })).ReadJsonAsync()).GetProperty("id").GetGuid();
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunReportJobCommand(job));
        var url = (await (await admin.GetAsync($"/api/v1/reports/{job}/download-url")).ReadJsonAsync()).GetProperty("url").GetString()!;
        using (var zip = new ZipArchive(new MemoryStream(await factory.CreateClient().GetByteArrayAsync(url))))
        {
            string Read(string name) => new StreamReader(zip.GetEntry(name)!.Open()).ReadToEnd();
            string Hash(string name) { using var s = zip.GetEntry(name)!.Open(); return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(s)); }
            var current = zip.Entries.Single(e => e.FullName.StartsWith("files/") && e.Name == $"Hợp đồng {word}.txt").FullName;
            Read(current).Should().Be("ban sau");
            Read($"versions/{kept}/v1-Hợp đồng {word}.txt").Should().Be("ban dau");
            zip.Entries.Should().HaveCount(5, "two files, one older version, the manifest and the report");
            var manifest = Read("manifest.csv");
            manifest.Should().Contain(Hash(current)).And.Contain($",'=Phụ lục {word}.txt,", "a name is not run as a formula");
            Read("report.txt").Should().Contain("Files matching: 2").And.Contain(Hash("manifest.csv"));
        }

        var detail = await (await admin.GetAsync($"{cases}/{id}")).ReadJsonAsync();
        detail.GetProperty("holds").EnumerateArray().Single().GetProperty("releasedAt").ValueKind.Should().Be(JsonValueKind.Null);
        detail.GetProperty("users").EnumerateArray().Single().GetProperty("id").GetGuid().Should().Be(userId);
        detail.GetProperty("exports").EnumerateArray().Single().GetProperty("mine").GetBoolean().Should().BeTrue();

        (await admin.PostAsync($"{cases}/{id}/close", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.GetAsync($"{cases}/{id}/results")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await (await admin.GetAsync($"{cases}/{id}")).ReadJsonAsync()).GetProperty("holds").EnumerateArray().Single().GetProperty("releasedAt").ValueKind.Should().Be(JsonValueKind.String);

        // A week later the package is gone from the server.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
            await db.ReportJobs.Where(j => j.Id == job).ExecuteUpdateAsync(s => s.SetProperty(j => j.FinishedAt, DateTime.UtcNow.AddDays(-8)));
            (await scope.ServiceProvider.GetRequiredService<ISender>().Send(new BlueDrive.Application.Features.Operations.PurgeExportPackagesCommand())).Should().BeGreaterThan(0);
        }
        (await (await admin.GetAsync($"/api/v1/reports/{job}")).ReadJsonAsync()).GetProperty("status").GetString().Should().Be("expired");
        (await admin.GetAsync($"/api/v1/reports/{job}/download-url")).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Backup_schedule_and_manual_backup_queue()
    {
        var admin = await factory.AdminClientAsync();
        (await admin.PutAsJsonAsync("/api/v1/backups/schedule", new { cron = "30 3 * * *", retentionCount = 10, fullDayOfWeek = 0, toS3 = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var schedule = await (await admin.GetAsync("/api/v1/backups/schedule")).ReadJsonAsync();
        schedule.GetProperty("cron").GetString().Should().Be("30 3 * * *");
        schedule.GetProperty("nextRunAt").ValueKind.Should().Be(JsonValueKind.String);
        (await admin.PutAsJsonAsync("/api/v1/backups/schedule", new { cron = "sai", retentionCount = 10, fullDayOfWeek = 0, toS3 = false })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var started = await (await admin.PostAsync("/api/v1/backups?full=true", null)).ReadJsonAsync();
        started.GetProperty("status").GetString().Should().Be("queued");
        (await admin.PostAsync("/api/v1/backups", null)).StatusCode.Should().Be(HttpStatusCode.Conflict, "only one backup at a time");
        var list = await (await admin.GetAsync("/api/v1/backups")).ReadJsonAsync();
        list.GetProperty("items").EnumerateArray().Should().Contain(b => b.GetProperty("id").GetGuid() == started.GetProperty("id").GetGuid());
    }

    /// <summary>
    /// Review B6: a backup left queued or running by a Worker that stopped a day ago no longer blocks every later backup — it is marked
    /// failed and a new one starts; a live one still keeps the scheduled turn from running beside it.
    /// </summary>
    [Fact]
    public async Task An_abandoned_backup_does_not_block_the_next_one()
    {
        var admin = await factory.AdminClientAsync();
        Guid stale;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
            // Whatever an earlier test left queued is over too.
            await db.BackupJobs.Where(b => b.Status == BlueDrive.Domain.Enums.JobStatus.Queued || b.Status == BlueDrive.Domain.Enums.JobStatus.Running)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, BlueDrive.Domain.Enums.JobStatus.Failed));
            var job = new BlueDrive.Domain.Entities.BackupJob
            {
                Type = BlueDrive.Domain.Enums.BackupType.Scheduled, Status = BlueDrive.Domain.Enums.JobStatus.Running, Mode = "full",
                CreatedAt = DateTime.UtcNow.AddDays(-2), StartedAt = DateTime.UtcNow.AddDays(-2),
            };
            db.BackupJobs.Add(job);
            await db.SaveChangesAsync();
            stale = job.Id;
        }

        var started = await admin.PostAsync("/api/v1/backups", null);
        started.IsSuccessStatusCode.Should().BeTrue();
        var fresh = (await started.ReadJsonAsync()).GetProperty("id").GetGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
            var old = await db.BackupJobs.AsNoTracking().SingleAsync(b => b.Id == stale);
            old.Status.Should().Be(BlueDrive.Domain.Enums.JobStatus.Failed);
            old.Error.Should().Contain("gián đoạn");
            // The new one is live: the scheduled turn steps aside instead of running a second backup.
            var before = await db.BackupJobs.CountAsync();
            await scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Operations.BackupJobRunner>().RunScheduledAsync(CancellationToken.None);
            (await db.BackupJobs.CountAsync()).Should().Be(before);
            await db.BackupJobs.Where(b => b.Id == fresh).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, BlueDrive.Domain.Enums.JobStatus.Failed));
        }
    }

    [Fact]
    public async Task Demo_data_of_a_BlueID_tenant_uses_its_licensed_people_and_makes_files_of_every_kind_and_a_site()
    {
        // People of the tenant licensed for BlueDrive (as the directory or a first sign-in brings them).
        for (var i = 0; i < 3; i++) await factory.CreateUserClientAsync("bien_tap");
        using var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        sp.GetRequiredService<Application.Abstractions.ITenantSwitch>().Use(Guid.Parse(FakeBlueId.TenantA));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Seed:Demo"] = "true" }).Build();
        var demo = ActivatorUtilities.CreateInstance<BlueDrive.Infrastructure.Persistence.Seed.DemoData>(sp, config);
        (await demo.SeedAsync()).Should().BeTrue();
        (await demo.SeedAsync()).Should().BeFalse("once per tenant");

        var db = sp.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
        var kinds = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            System.Linq.Queryable.Distinct(System.Linq.Queryable.Select(db.Files, f => f.MediaType)));
        kinds.Should().Contain([Domain.Enums.MediaType.Image, Domain.Enums.MediaType.Video, Domain.Enums.MediaType.Audio, Domain.Enums.MediaType.Document,
            Domain.Enums.MediaType.Spreadsheet, Domain.Enums.MediaType.Presentation, Domain.Enums.MediaType.Pdf]);
        var space = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.Include(db.Workspaces, w => w.Members),
            w => w.Name == BlueDrive.Infrastructure.Persistence.Seed.DemoData.CampaignSpace);
        space.Members.Should().HaveCountGreaterThanOrEqualTo(3, "the tenant's people are its members");
        (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Sites, s => s.UrlAlias == BlueDrive.Infrastructure.Persistence.Seed.DemoData.SiteAlias))
            .Should().BeTrue();

        // Another tenant without licensed people gets nothing yet (the next directory round tries again).
        using var other = factory.Services.CreateScope();
        other.ServiceProvider.GetRequiredService<Application.Abstractions.ITenantSwitch>().Use(Guid.NewGuid());
        (await ActivatorUtilities.CreateInstance<BlueDrive.Infrastructure.Persistence.Seed.DemoData>(other.ServiceProvider, config).SeedAsync()).Should().BeFalse();
    }

    /// <summary>B10: a tenant met through BlueID has none of the old tender's catalogues — its demo data is made all the same, and a
    /// failure part way leaves nothing behind for the next round to stumble on.</summary>
    [Fact]
    public async Task Demo_data_of_a_tenant_without_catalogues_is_made_whole()
    {
        // A scope of a new tenant, switched before anything in it is made (the context takes its tenant when made).
        await using var scope = factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var tenant = Guid.NewGuid();
        sp.GetRequiredService<Application.Abstractions.ITenantSwitch>().Use(tenant);
        var db = sp.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
        await ActivatorUtilities.CreateInstance<BlueDrive.Infrastructure.MultiTenancy.TenantProvisioner>(sp).EnsureAsync(default);
        for (var i = 0; i < 3; i++)
            db.Users.Add(new Domain.Entities.User { Username = $"demo{i}-{tenant:N}@b10.test", FullName = $"Người mẫu {i}", FromBlueId = true, Licenses = ["drive.standard", "site.standard"] });
        await db.SaveChangesAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Seed:Demo"] = "true" }).Build();
        (await ActivatorUtilities.CreateInstance<BlueDrive.Infrastructure.Persistence.Seed.DemoData>(sp, config).SeedAsync()).Should().BeTrue();

        var ctx = db;
        (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(ctx.Catalogs)).Should().BeFalse();
        (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(ctx.Files)).Should().BeGreaterThanOrEqualTo(9);
        (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(ctx.Sites, s => s.UrlAlias == BlueDrive.Infrastructure.Persistence.Seed.DemoData.SiteAlias))
            .Should().BeTrue();
        (await ActivatorUtilities.CreateInstance<BlueDrive.Infrastructure.Persistence.Seed.DemoData>(sp, config).SeedAsync()).Should().BeFalse("once per tenant");
    }
}
