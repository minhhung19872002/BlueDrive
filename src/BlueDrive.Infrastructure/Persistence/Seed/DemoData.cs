using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Identity;
using BlueDrive.Application.Features.Sites;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Features.Workspaces;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Reporting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using QuestPDF.Fluent;
using SkiaSharp;

namespace BlueDrive.Infrastructure.Persistence.Seed;

/// <summary>
/// Demo data of a BlueID tenant for trial operation (<c>Seed:Demo=true</c>, step B9d): made once per tenant, after a directory round has
/// brought its people. It uses the tenant's own people licensed for BlueDrive (<c>drive.standard</c>, ordered by user name, at most five):
/// two Spaces with sample files of every kind (image, video, audio, Word, Excel, PowerPoint, PDF, text), files in two personal drives and a
/// BlueSite communication site. People, their roles and licences stay BlueID's: nothing here signs anyone in.
/// </summary>
public sealed class DemoData(
    AppDbContext db, IConfiguration config, ISettingsService settings, IFileContentService content, IFileTypeInspector types, IOfficeEditorProvider office,
    IBackgroundJobs jobs, SiteProvisioner sites, ILogger<DemoData> logger)
{
    public const string CampaignSpace = "Chiến dịch Ngày Dân số Việt Nam 26/12", SharedSpace = "Phòng Truyền thông - Tư liệu chung", SiteAlias = "tin-tuc-dan-so";

    /// <summary>Fewer licensed people than this: the directory has not brought them yet — the next round tries again.</summary>
    public const int MinPeople = 3;

    /// <returns>true when the data was made now.</returns>
    public async Task<bool> SeedAsync(CancellationToken ct = default)
    {
        if (!config.GetValue("Seed:Demo", false)) return false;
        var made = !await db.Workspaces.AnyAsync(w => w.Name == CampaignSpace, ct);
        if (!made && await sites.TakenAsync(SiteAlias, null, ct)) return false;
        var people = await db.Users
            .Where(u => u.FromBlueId && u.IsActive && !u.IsGuest && !u.IsApp && u.Licenses.Contains(BlueIdIdentity.DriveLicense))
            .OrderBy(u => u.Username).Take(5).ToListAsync(ct);
        if (people.Count < MinPeople) return false;
        User P(int i) => people[i % people.Count];
        if (made) await FilesAsync(people, ct);

        // BlueSite: a communication site of the organisation (licensed separately; the people above hold site.standard at BlueID dev).
        // Outside the files' transaction: a site that failed is made on the next round, the Spaces staying as they are.
        if (!await sites.TakenAsync(SiteAlias, null, ct))
            await sites.CreateAsync(new SiteProvisioner.Input(SiteType.Communication, "Tin tức Dân số", SiteAlias, "Tin tức, sự kiện và tài nguyên truyền thông dân số",
                SitePrivacy.Public, null, "vi", "Asia/Ho_Chi_Minh", null, P(0).Id, [P(2).Id], [.. people.Skip(1).Select(u => u.Id)], null), ct);
        logger.LogInformation("Đã nạp dữ liệu mẫu cho tenant: {Count} người BlueID, 2 Space, tệp mẫu, site {Alias}", people.Count, SiteAlias);
        return true;
    }

    /// <summary>Spaces, folders and files in one transaction (a failure leaves nothing half made, so the next round tries again); the
    /// files' processing jobs are queued once it is committed, so that no job looks for a file that is not there yet.</summary>
    private async Task FilesAsync(List<User> people, CancellationToken ct)
    {
        User P(int i) => people[i % people.Count];
        var queued = new List<(Guid File, Guid Version)>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var u in people) await WorkspaceProvisioning.EnsurePersonalWorkspaceAsync(db, settings, u, ct);
        await db.SaveChangesAsync(ct);

        var now = DateTime.UtcNow;
        var unit = await db.Organizations.Where(o => o.FromBlueId && o.IsActive).OrderBy(o => o.Name).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(ct);
        var org = new Workspace { Name = SharedSpace, Description = "Tư liệu truyền thông dùng chung của phòng", Type = WorkspaceType.Organization,
            OrganizationId = unit, OwnerId = P(2).Id, QuotaBytes = 50 * WorkspaceProvisioning.Gb };
        var campaign = new Workspace { Name = CampaignSpace, Description = "Ấn phẩm, video, hình ảnh của chiến dịch", Type = WorkspaceType.Group,
            OwnerId = P(0).Id, QuotaBytes = 50 * WorkspaceProvisioning.Gb };
        Members(org, now, (P(2), WorkspaceMemberRole.Owner), (P(0), WorkspaceMemberRole.Editor), (P(1), WorkspaceMemberRole.Uploader), (P(3), WorkspaceMemberRole.Viewer));
        Members(campaign, now, (P(0), WorkspaceMemberRole.Owner), (P(1), WorkspaceMemberRole.Editor), (P(4), WorkspaceMemberRole.Editor), (P(2), WorkspaceMemberRole.Approver));
        db.Workspaces.AddRange(org, campaign);
        await db.SaveChangesAsync(ct);

        // The old tender's catalogues live in the default tenant only (TenantProvisioner): a tenant met through BlueID has none, or its own.
        Task<Guid[]> Item(string code) => db.CatalogItems.Where(i => i.Catalog!.Code == code).OrderBy(i => i.SortOrder).Select(i => i.Id).Take(1).ToArrayAsync(ct);
        Guid[] topic = await Item("chu_de"), camp = await Item("chien_dich");
        var images = Folder(campaign, null, "Hình ảnh");
        var videos = Folder(campaign, null, "Video - Âm thanh");
        var docs = Folder(org, null, "Văn bản, kế hoạch");
        var publications = Folder(org, null, "Ấn phẩm điện tử");
        await db.SaveChangesAsync(ct);

        await AddAsync(queued, campaign, images, "Áp phích Ngày Dân số Việt Nam.jpg", Poster("NGÀY DÂN SỐ VIỆT NAM 26/12", new SKColor(11, 83, 148)), P(0), [.. camp, .. topic], ["áp phích", "dân số"], ct);
        await AddAsync(queued, campaign, images, "Infographic Già hóa dân số.png", Poster("GIÀ HÓA DÂN SỐ", new SKColor(0, 128, 96), SKEncodedImageFormat.Png), P(4), topic, ["infographic"], ct);
        await AddAsync(queued, campaign, videos, "Video tuyên truyền mẫu.mp4", Resource("video-mau.mp4"), P(1), camp, ["video"], ct);
        await AddAsync(queued, campaign, videos, "Spot phát thanh mẫu.mp3", Resource("am-thanh-mau.mp3"), P(1), camp, ["âm thanh"], ct);
        await AddAsync(queued, org, docs, "Kế hoạch truyền thông dân số năm 2026.docx", office.BlankTemplate("docx")!, P(2), topic, ["kế hoạch"], ct);
        await AddAsync(queued, org, docs, "Bảng theo dõi sản phẩm truyền thông.xlsx", office.BlankTemplate("xlsx")!, P(0), [], ["thống kê"], ct);
        await AddAsync(queued, org, docs, "Bài trình bày tập huấn.pptx", office.BlankTemplate("pptx")!, P(0), topic, ["tập huấn"], ct);
        await AddAsync(queued, org, publications, "Bản tin Dân số và Phát triển.pdf", Pdf(), P(2), topic, ["bản tin", "ấn phẩm"], ct);
        await AddAsync(queued, org, docs, "Ghi chú họp giao ban.txt", "Ghi chú họp giao ban tuần: rà soát tiến độ sản phẩm truyền thông về dân số.\n"u8.ToArray(), P(0), [], [], ct);
        foreach (var u in people.Take(2))
        {
            var personal = await db.Workspaces.FirstAsync(w => w.OwnerId == u.Id && w.Type == WorkspaceType.Personal, ct);
            await AddAsync(queued, personal, null, $"Ảnh hoạt động - {u.FullName}.jpg", Poster(u.FullName.ToUpperInvariant(), new SKColor(120, 60, 160)), u, [], ["cá nhân"], ct);
        }
        await tx.CommitAsync(ct);
        foreach (var (file, version) in queued) jobs.EnqueueFileProcessing(file, version);

    }

    private static void Members(Workspace ws, DateTime now, params (User User, WorkspaceMemberRole Role)[] members)
    {
        // With fewer than five people the same person comes back: the first role given stays.
        foreach (var (user, role) in members)
            if (ws.Members.All(m => m.UserId != user.Id))
                ws.Members.Add(new WorkspaceMember { WorkspaceId = ws.Id, UserId = user.Id, MemberRole = role, AddedAt = now });
    }

    private Folder Folder(Workspace ws, Folder? parent, string name)
    {
        var f = new Folder { WorkspaceId = ws.Id, ParentId = parent?.Id, Name = name };
        f.Path = StorageNames.FolderPath(parent, f.Id);
        db.Folders.Add(f);
        return f;
    }

    private async Task AddAsync(List<(Guid, Guid)> queued, Workspace ws, Folder? folder, string name, byte[] bytes, User owner, Guid[] catalogItems, string[] tags, CancellationToken ct)
    {
        StoredContent stored;
        await using (var ms = new MemoryStream(bytes)) stored = await content.SaveAsync(ms, "files", ct);
        var info = types.FromName(name);
        var file = new StoredFile
        {
            WorkspaceId = ws.Id, FolderId = folder?.Id, Name = name, Extension = info.Extension, MimeType = info.MimeType, MediaType = info.MediaType,
            SizeBytes = stored.SizeBytes, ChecksumSha256 = stored.Sha256, Tags = [.. tags], ApprovalStatus = ApprovalStatus.Approved, CreatedBy = owner.Id,
            UploaderOrganizationId = owner.OrganizationId, Title = Path.GetFileNameWithoutExtension(name),
        };
        var v = new FileVersion { FileId = file.Id, VersionNo = 1, Major = 1, Minor = 0, IsPublished = true, StorageKey = stored.StorageKey, SizeBytes = stored.SizeBytes, Checksum = stored.Sha256,
            CreatedBy = owner.Id, CreatedAt = DateTime.UtcNow, ChangeNote = "Dữ liệu mẫu", IsEncrypted = stored.IsEncrypted, WrappedKey = stored.WrappedKey };
        file.CurrentVersionId = v.Id;
        file.PublishedVersionId = v.Id;
        file.Versions.Add(v);
        foreach (var c in catalogItems) file.CatalogItems.Add(new FileCatalogItem { FileId = file.Id, CatalogItemId = c });
        db.Files.Add(file);
        ws.UsedBytes += stored.SizeBytes;
        if (ws.Type == WorkspaceType.Personal) owner.UsedBytes += stored.SizeBytes;
        await db.SaveChangesAsync(ct);
        queued.Add((file.Id, v.Id));
    }

    private static byte[] Poster(string text, SKColor color, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var bmp = new SKBitmap(1280, 720);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(color);
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            PdfFonts.EnsureRegistered();
            using var stream = typeof(PdfFonts).Assembly.GetManifestResourceStream(typeof(PdfFonts).Assembly.GetManifestResourceNames().First(n => n.EndsWith("BeVietnamPro-Bold.ttf")));
            using var typeface = SKTypeface.FromStream(stream);
            using var font = new SKFont(typeface, 64);
            canvas.DrawText(text, 640, 380, SKTextAlign.Center, font, paint);
            using var small = new SKFont(typeface, 28);
            canvas.DrawText("Cục Dân số - Bộ Y tế", 640, 450, SKTextAlign.Center, small, paint);
        }
        using var image = SKImage.FromBitmap(bmp);
        return image.Encode(format, 85).ToArray();
    }

    private static byte[] Pdf()
    {
        PdfFonts.EnsureRegistered();
        return Document.Create(d => d.Page(p =>
        {
            p.Margin(40);
            p.DefaultTextStyle(t => t.FontFamily(TableExporter.FontFamily).FontSize(12));
            p.Header().Text("BẢN TIN DÂN SỐ VÀ PHÁT TRIỂN").Bold().FontSize(20).FontColor("#0b5394");
            p.Content().PaddingTop(20).Column(c =>
            {
                c.Item().Text("Số đặc biệt chào mừng Ngày Dân số Việt Nam 26/12.").Italic();
                c.Item().PaddingTop(10).Text("Công tác dân số chuyển trọng tâm từ kế hoạch hóa gia đình sang dân số và phát triển: duy trì mức sinh thay thế, giảm mất cân bằng giới tính khi sinh, thích ứng với già hóa dân số và nâng cao chất lượng dân số.");
            });
            p.Footer().AlignCenter().Text("Tài liệu mẫu - BlueDrive");
        })).GeneratePdf();
    }

    private static byte[] Resource(string name)
    {
        var asm = typeof(DemoData).Assembly;
        using var s = asm.GetManifestResourceStream(asm.GetManifestResourceNames().First(n => n.EndsWith(name)))!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}
