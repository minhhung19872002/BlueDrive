using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Retention;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NpgsqlTypes;

namespace BlueDrive.Infrastructure.Operations;

/// <summary>Files an eDiscovery case reaches: no security trimming — the callers require <c>ediscovery.admin</c> and log every use.</summary>
public sealed class CaseSearch(AppDbContext db) : ICaseSearch
{
    public IQueryable<StoredFile> Matching(CaseQuery c)
    {
        var q = db.Files.AsNoTracking();
        if (!c.IncludeDeleted) q = q.Where(f => !f.IsDeleted);
        if (c.WorkspaceIds.Count > 0) q = q.Where(f => c.WorkspaceIds.Contains(f.WorkspaceId));
        if (c.UserIds.Count > 0)
            q = q.Where(f => (f.CreatedBy != null && c.UserIds.Contains(f.CreatedBy.Value)) || ((f.Workspace!.Type == WorkspaceType.Personal || f.Workspace.Type == WorkspaceType.Vault) && c.UserIds.Contains(f.Workspace.OwnerId)));
        if (c.Extensions.Count > 0) q = q.Where(f => c.Extensions.Contains(f.Extension));
        // Days in Vietnam time, like the search of the app.
        if (c.From is { } from) { var start = Utc(from); q = q.Where(f => (f.UpdatedAt ?? f.CreatedAt) >= start); }
        if (c.To is { } to) { var end = Utc(to).AddDays(1); q = q.Where(f => (f.UpdatedAt ?? f.CreatedAt) < end); }
        if (CaseQuery.TsQuery(c.Keywords) is { } ts)
        {
            // Two branches, each on its own index (see FileSearchService).
            var byDetails = db.Files.Where(f => EF.Property<NpgsqlTsVector>(f, "SearchVector").Matches(EF.Functions.ToTsQuery("simple", ts))).Select(f => f.Id);
            var byText = db.FileTexts.Where(t => EF.Property<NpgsqlTsVector>(t, "ContentVector").Matches(EF.Functions.ToTsQuery("simple", ts))).Select(t => t.FileId);
            var hits = byDetails.Union(byText);
            q = q.Where(f => hits.Contains(f.Id));
        }
        return q;
    }

    private static DateTime Utc(DateTime day) => DateTime.SpecifyKind(day.Date.AddHours(-7), DateTimeKind.Utc);

    public Task<int> CountAsync(CaseQuery query, CancellationToken ct) => Matching(query).CountAsync(ct);

    public async Task<CaseResultsDto> SearchAsync(CaseQuery query, int page, int pageSize, CancellationToken ct)
    {
        var q = Matching(query);
        var totals = await q.GroupBy(_ => 1).Select(g => new { Count = g.Count(), Bytes = g.Sum(f => f.SizeBytes) }).FirstOrDefaultAsync(ct);
        var ids = await q.OrderByDescending(f => f.UpdatedAt ?? f.CreatedAt).ThenBy(f => f.Id).Skip((page - 1) * pageSize).Take(pageSize).Select(f => f.Id).ToListAsync(ct);
        var rows = await RowsAsync(ids, ct);
        return new CaseResultsDto(rows.Select(r => new CaseHitDto(r.Id, r.Name, r.Path, r.Workspace, r.Owner, r.ModifiedBy, r.Size, r.CreatedAt, r.ModifiedAt, r.Location)).ToList(),
            totals?.Count ?? 0, totals?.Bytes ?? 0, page, pageSize);
    }

    public sealed record Row(Guid Id, string Name, string Path, string Workspace, string? Owner, string? ModifiedBy, long Size, DateTime CreatedAt, DateTime ModifiedAt, string Location, bool Infected);

    /// <summary>Details of a batch of files, in the order of <paramref name="ids"/>.</summary>
    public async Task<List<Row>> RowsAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var files = await db.Files.AsNoTracking().Where(f => ids.Contains(f.Id)).Select(f => new
        {
            f.Id, f.Name, FolderPath = f.Folder != null ? f.Folder.Path : null, Ws = f.Workspace!.Name, f.Workspace.Type, f.Workspace.OwnerId, f.CreatedBy, UpdatedBy = f.UpdatedBy ?? f.CreatedBy,
            f.SizeBytes, f.CreatedAt, ModifiedAt = f.UpdatedAt ?? f.CreatedAt, f.IsDeleted, f.PreservedAt, f.ScanStatus,
        }).ToDictionaryAsync(f => f.Id, ct);
        var folderIds = files.Values.SelectMany(f => RetentionService.FolderIds(f.FolderPath)).Distinct().ToList();
        var folders = await db.Folders.AsNoTracking().Where(f => folderIds.Contains(f.Id)).Select(f => new { f.Id, f.Name }).ToDictionaryAsync(f => f.Id, f => f.Name, ct);
        var people = files.Values.SelectMany(f => new[] { f.CreatedBy, f.UpdatedBy, f.OwnerId }).OfType<Guid>().Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).Select(u => new { u.Id, u.FullName, u.Username }).ToDictionaryAsync(u => u.Id, ct);
        string? Who(Guid? id) => id is { } i && users.TryGetValue(i, out var u) ? $"{u.FullName} ({u.Username})" : null;
        return ids.Where(files.ContainsKey).Select(id =>
        {
            var f = files[id];
            var space = f.Type.IsPrivate() && users.TryGetValue(f.OwnerId, out var o) ? $"{f.Ws} - {o.Username}" : f.Ws;
            return new Row(f.Id, f.Name, string.Join('/', RetentionService.FolderIds(f.FolderPath).Select(x => folders.GetValueOrDefault(x, "…"))), space, Who(f.CreatedBy), Who(f.UpdatedBy),
                f.SizeBytes, f.CreatedAt, f.ModifiedAt, f.PreservedAt is not null ? "preserved" : f.IsDeleted ? "trash" : "live", f.ScanStatus == ScanStatus.Infected);
        }).ToList();
    }
}

/// <summary>
/// ZIP of an eDiscovery case: files/ (as they are now, by space and folder), versions/ (when asked), manifest.csv (one row per file, with the
/// SHA-256 of what is in the package) and report.txt (who searched for what, when, and the SHA-256 of the manifest).
/// </summary>
public sealed class CaseExporter(AppDbContext db, IFileContentService content, IOptions<BackupOptions> options, TimeProvider clock) : ICaseExporter
{
    private const int BatchSize = 200;

    public async Task<(string Key, string FileName, long Size)> ExportAsync(ReportJob job, Func<int, Task> progress, CancellationToken ct)
    {
        var p = JsonSerializer.Deserialize<CaseExportParameters>(job.ParametersJson, EdiscoveryHandlers.Json) ?? throw new InvalidOperationException("No case in the job");
        var root = Path.GetFullPath(Path.Combine(options.Value.Root, "exports"));
        Directory.CreateDirectory(root);
        var key = $"{job.Id:N}.zip";
        var path = Path.Combine(root, key);
        var search = new CaseSearch(db);
        var ids = await search.Matching(p.Query).OrderBy(f => f.Id).Select(f => f.Id).Take(CaseExport.MaxFiles).ToListAsync(ct);
        var requester = await db.Users.AsNoTracking().Where(u => u.Id == job.RequestedBy).Select(u => u.FullName + " (" + u.Username + ")").FirstOrDefaultAsync(ct);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var (exported, skipped, bytes) = (0, 0, 0L);
        // The manifest is written beside the package: one entry of a ZIP can be open at a time.
        var manifestPath = path + ".csv";
        try
        {
            await using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8))
            {
                await using (var manifest = new StreamWriter(manifestPath, false, new UTF8Encoding(true)))
                {
                    await RowAsync(manifest, ["file_id", "package_path", "status", "version", "current", "name", "location", "folder", "state", "size_bytes", "sha256", "created_utc", "created_by", "modified_utc", "modified_by"]);
                    var done = 0;
                    foreach (var batch in ids.Chunk(BatchSize))
                    {
                        var rows = await search.RowsAsync(batch, ct);
                        var current = await db.Files.AsNoTracking().Where(f => batch.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.CurrentVersionId, ct);
                        var versions = (await db.FileVersions.AsNoTracking().Where(v => batch.Contains(v.FileId)).ToListAsync(ct)).ToLookup(v => v.FileId);
                        foreach (var r in rows)
                        {
                            var chosen = versions[r.Id].Where(v => p.IncludeVersions || v.Id == current.GetValueOrDefault(r.Id)).OrderByDescending(v => v.VersionNo).ToList();
                            if (chosen.Count == 0) { skipped++; await LineAsync(manifest, r, "", "no_content", null, false, ""); }
                            foreach (var v in chosen)
                            {
                                var isCurrent = v.Id == current.GetValueOrDefault(r.Id);
                                if (r.Infected) { skipped++; await LineAsync(manifest, r, "", "malware_not_exported", v, isCurrent, ""); continue; }
                                var entry = isCurrent ? Unique(used, $"files/{DataExporter.Safe(r.Workspace)}/{string.Join('/', r.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(DataExporter.Safe))}", r.Name)
                                    : $"versions/{r.Id}/v{v.VersionNo}-{DataExporter.Safe(r.Name)}";
                                string hash;
                                try
                                {
                                    await using var source = await Readable(() => content.OpenReadAsync(v, ct));
                                    hash = await CopyAsync(zip, entry, source, isCurrent ? r.ModifiedAt : v.CreatedAt, ct);
                                }
                                catch (UnreadableException)
                                {
                                    skipped++;
                                    await LineAsync(manifest, r, "", "unreadable", v, isCurrent, "");
                                    continue;
                                }
                                exported++;
                                bytes += v.SizeBytes;
                                await LineAsync(manifest, r, entry, "exported", v, isCurrent, hash);
                            }
                        }
                        done += batch.Length;
                        await progress(10 + 85 * done / ids.Count);
                    }
                }
                string manifestHash;
                await using (var m = File.OpenRead(manifestPath)) manifestHash = await CopyAsync(zip, "manifest.csv", m, clock.GetUtcNow().UtcDateTime, ct);
                await using var report = new StreamWriter(zip.CreateEntry("report.txt").Open(), new UTF8Encoding(true));
                await report.WriteAsync($"""
                    BlueDrive eDiscovery export
                    Case: {p.CaseName} ({p.CaseId})
                    Requested by: {requester}
                    Requested (UTC): {job.CreatedAt:o}
                    Finished (UTC): {clock.GetUtcNow().UtcDateTime:o}

                    Files matching: {ids.Count}
                    Items exported: {exported} ({bytes} bytes)
                    Items not exported: {skipped} (see "status" in manifest.csv)
                    Older versions: {(p.IncludeVersions ? "included" : "not included")}
                    SHA-256 of manifest.csv: {manifestHash}

                    Conditions:
                    {JsonSerializer.Serialize(p.Query, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })}
                    """);
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        finally
        {
            File.Delete(manifestPath);
        }
        return (key, $"ediscovery-{DataExporter.Safe(p.CaseName)}-{clock.GetUtcNow().UtcDateTime.AddHours(7):yyyyMMdd-HHmm}.zip", new FileInfo(path).Length);
    }

    private sealed class UnreadableException(Exception inner) : Exception(inner.Message, inner);

    /// <summary>One damaged or missing file is a line of the manifest; a failure to write (a full disk) must stop the export instead.</summary>
    private static async Task<T> Readable<T>(Func<Task<T>> read)
    {
        try { return await read(); }
        catch (Exception e) when (e is not OperationCanceledException) { throw new UnreadableException(e); }
    }

    private static string Unique(HashSet<string> used, string dir, string name)
    {
        var safe = DataExporter.Safe(name);
        dir = dir.TrimEnd('/');
        var path = $"{dir}/{safe}";
        for (var i = 1; !used.Add(path); i++) path = $"{dir}/{Path.GetFileNameWithoutExtension(safe)} ({i}){Path.GetExtension(safe)}";
        return path;
    }

    /// <summary>Copies into the package and returns the SHA-256 of the bytes written.</summary>
    private static async Task<string> CopyAsync(ZipArchive zip, string name, Stream source, DateTime modified, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        entry.LastWriteTime = new DateTimeOffset(DateTime.SpecifyKind(modified, DateTimeKind.Utc)).ToOffset(TimeSpan.FromHours(7));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var target = entry.Open();
        var buffer = new byte[1 << 16];
        for (int n; (n = await Readable(() => source.ReadAsync(buffer, ct).AsTask())) > 0;)
        {
            hash.AppendData(buffer, 0, n);
            await target.WriteAsync(buffer.AsMemory(0, n), ct);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static Task LineAsync(StreamWriter w, CaseSearch.Row r, string entry, string status, FileVersion? v, bool current, string hash) => RowAsync(w,
        [r.Id.ToString(), entry, status, v?.VersionNo.ToString(CultureInfo.InvariantCulture) ?? "", current ? "yes" : "no", r.Name, r.Workspace, r.Path, r.Location,
            (v?.SizeBytes ?? r.Size).ToString(CultureInfo.InvariantCulture), hash, r.CreatedAt.ToString("o"), r.Owner ?? "", r.ModifiedAt.ToString("o"), r.ModifiedBy ?? ""]);

    /// <summary>Names come from other people: one that starts like a formula is not run by the spreadsheet that opens the manifest.</summary>
    private static Task RowAsync(StreamWriter w, string[] cells) =>
        w.WriteLineAsync(string.Join(',', cells.Select(c => DataExporter.CsvCell(c.Length > 0 && "=+-@\t\r".Contains(c[0]) ? "'" + c : c))));
}
