using System.IO.Compression;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Storage;

public sealed record ArchiveEntryDto(string Path, bool IsFolder, long SizeBytes, long CompressedBytes, DateTime? ModifiedAt);

public sealed record ArchiveListingDto(IReadOnlyList<ArchiveEntryDto> Entries, int Total, bool Truncated);

/// <summary>
/// OD-126: what a .zip holds, shown in the viewer like OneDrive does. Needs the same right as viewing the file inline; only the
/// archive's central directory is read (the content stream is seekable), so a large archive costs a few ranged reads.
/// </summary>
public sealed record GetArchiveEntriesQuery(Guid FileId) : IRequest<ArchiveListingDto>;

public sealed class GetArchiveEntriesHandler(IAppDbContext db, ICurrentUser me, IResourceAuthorizationService auth, IFileContentService content,
    Access.IItemPermissionService engine, IAuditLogger audit)
    : IRequestHandler<GetArchiveEntriesQuery, ArchiveListingDto>
{
    /// <summary>Entries returned at most; the total is still counted.</summary>
    public const int MaxEntries = 2000;

    public async Task<ArchiveListingDto> Handle(GetArchiveEntriesQuery q, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        await auth.EnsureAsync(uid, ResourceType.File, q.FileId, AccessLevel.View, ct);
        var f = await db.Files.AsNoTracking().FirstAsync(x => x.Id == q.FileId, ct);
        if (!string.Equals(f.Extension.TrimStart('.'), "zip", StringComparison.OrdinalIgnoreCase))
            throw new AppException("Chỉ xem được nội dung của tệp .zip.");
        var rights = await engine.GetEffectiveAsync(uid, f.Id, ct);
        var versionId = Libraries.Libraries.VersionFor(f, rights) ?? throw new NotFoundException("Không tìm thấy tài liệu.");
        await ScanGate.EnsureAsync(db, f, versionId, uid, ct);
        var v = await db.FileVersions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == versionId && x.FileId == f.Id, ct)
            ?? throw new NotFoundException("Không tìm thấy phiên bản.");

        await using var stream = await content.OpenReadAsync(v, ct);
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var entries = zip.Entries;
            var list = entries
                .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
                .Take(MaxEntries)
                .Select(e => new ArchiveEntryDto(e.FullName, e.FullName.EndsWith('/'), e.Length, e.CompressedLength,
                    e.LastWriteTime.Year > 1980 ? e.LastWriteTime.UtcDateTime : null))
                .ToList();
            await audit.LogAsync(new AuditEntry(AuditAction.View, ResourceType.File, f.Id, f.Name, f.WorkspaceId, new { version = v.VersionNo, archive = true }), ct);
            return new ArchiveListingDto(list, entries.Count, entries.Count > MaxEntries);
        }
        catch (InvalidDataException)
        {
            throw new AppException("Không đọc được nội dung tệp nén (tệp hỏng hoặc không phải ZIP).");
        }
    }
}
