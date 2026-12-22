using System.Text.RegularExpressions;
using System.Xml.Linq;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Office;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.WebDav;

/// <summary>
/// OD-130: the little of WebDAV (RFC 4918, class 2) that Word, Excel and PowerPoint use to open a file from an address, hold a lock on it
/// and save it back. One private address holds one file (<see cref="DesktopLinksController"/>); there is no browsing, creating or deleting.
/// Rights are checked again on every request. An address that no longer works answers 404, never 401: that would ask for a password.
/// </summary>
[Route("dav/{token}"), AllowAnonymous, ApiExplorerSettings(IgnoreApi = true)]
public sealed partial class WebDavController(IAppDbContext db, IItemPermissionService engine, Libraries libraries, IFileContentService content, ISender mediator,
    OfficeEditingTracker editing, Microsoft.Extensions.Options.IOptions<BlueDrive.Infrastructure.Storage.StorageOptions> storage, TimeProvider clock) : ControllerBase
{
    private static readonly XNamespace D = "DAV:";
    private const string Methods = "OPTIONS, GET, HEAD, PUT, PROPFIND, LOCK, UNLOCK";
    /// <summary>The program renews its lock well before this; after a crash or a lost connection the file is free again this soon.</summary>
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(10);

    [GeneratedRegex("opaquelocktoken:([0-9a-fA-F-]{36})", RegexOptions.CultureInvariant)]
    private static partial Regex LockToken();

    private sealed record Opened(DesktopLink Link, StoredFile File, AccessRight Rights, Guid User, FileVersion Version, bool MayWrite);

    [AcceptVerbs("OPTIONS"), Route(""), Route("{name}")]
    public IActionResult Options()
    {
        Response.Headers["DAV"] = "1, 2";
        Response.Headers["MS-Author-Via"] = "DAV";
        Response.Headers.Allow = Methods;
        return Ok();
    }

    [AcceptVerbs("GET", "HEAD"), Route("{name}")]
    public async Task<IActionResult> Get(string name, CancellationToken ct)
    {
        if (await OpenAsync(name, ct) is not { } o) return NotFound();
        if (await ScanGate.BlockReasonAsync(db, o.File, o.Version.Id, o.User, ct) is not null) return StatusCode(423);
        Response.Headers.CacheControl = "private, no-cache";
        if (HttpMethods.IsHead(Request.Method))
        {
            Response.Headers.ETag = Tag(o.Version.Id);
            Response.Headers.LastModified = o.Version.CreatedAt.ToString("R");
            Response.ContentLength = o.Version.SizeBytes;
            Response.ContentType = o.File.MimeType;
            return new EmptyResult();
        }
        // What the program has now: it may only save over this version.
        await db.DesktopLinks.Where(l => l.Id == o.Link.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.VersionId, o.Version.Id), ct);
        // Answers 304 when the program has this version (If-None-Match). "Enable editing" in Protected View asks again that way, and Word
        // takes a second full answer for another file: it would open in Protected View once more, without end.
        return File(await content.OpenReadAsync(o.Version, ct), o.File.MimeType, new DateTimeOffset(DateTime.SpecifyKind(o.Version.CreatedAt, DateTimeKind.Utc)),
            new Microsoft.Net.Http.Headers.EntityTagHeaderValue(Tag(o.Version.Id)));
    }

    [AcceptVerbs("PROPFIND"), Route(""), Route("{name}")]
    public async Task<IActionResult> Find(string? name, CancellationToken ct)
    {
        if (await OpenAsync(name, ct) is not { } o) return NotFound();
        var folder = $"/dav/{RouteData.Values["token"]}/";
        var answers = new List<XElement>();
        if (name is null)
            answers.Add(Answer(folder, new XElement(D + "resourcetype", new XElement(D + "collection")), new XElement(D + "displayname", "BlueDrive")));
        if (name is not null || Request.Headers["Depth"].ToString() != "0")
        {
            var current = await CurrentLockAsync(o.File.Id, ct);
            answers.Add(Answer(folder + Uri.EscapeDataString(o.Link.Name),
                new XElement(D + "displayname", o.Link.Name),
                new XElement(D + "resourcetype"),
                new XElement(D + "getcontentlength", o.Version.SizeBytes),
                new XElement(D + "getcontenttype", o.File.MimeType),
                new XElement(D + "getetag", Tag(o.Version.Id)),
                new XElement(D + "getlastmodified", o.Version.CreatedAt.ToString("R")),
                new XElement(D + "creationdate", o.File.CreatedAt.ToString("yyyy-MM-ddTHH:mm:ssZ")),
                new XElement(D + "supportedlock", new XElement(D + "lockentry",
                    new XElement(D + "lockscope", new XElement(D + "exclusive")), new XElement(D + "locktype", new XElement(D + "write")))),
                new XElement(D + "lockdiscovery", current is null ? null : await ActiveLockAsync(o.File.Id, current, folder, ct))));
        }
        return Xml(207, new XElement(D + "multistatus", new XAttribute(XNamespace.Xmlns + "D", D.NamespaceName), answers));

        static XElement Answer(string href, params XElement[] properties) => new(D + "response", new XElement(D + "href", href),
            new XElement(D + "propstat", new XElement(D + "prop", properties.Cast<object>().ToArray()), new XElement(D + "status", "HTTP/1.1 200 OK")));
    }

    /// <summary>Takes the file's lock, or renews it when the request names the lock it holds (<c>If</c>).</summary>
    [AcceptVerbs("LOCK"), Route("{name}")]
    public async Task<IActionResult> Lock(string name, CancellationToken ct)
    {
        if (await OpenAsync(name, ct) is not { } o) return NotFound();
        if (!o.MayWrite) return StatusCode(403);
        var folder = $"/dav/{RouteData.Values["token"]}/";
        var held = HeldLock(Request.Headers["If"]);
        // Someone types in the web editor: both would save whole documents over each other.
        if (held is null && editing.Current().ContainsKey(o.File.Id)) return StatusCode(423);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"bluedrive:wopi-lock:" + o.File.Id}))", ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.WopiLocks.FirstOrDefaultAsync(l => l.FileId == o.File.Id, ct);
        if (row is not null && row.ExpiresAt > now && (held is null || row.Lock != DesktopLocks.Value(held.Value, o.User)))
            return Xml(423, new XElement(D + "prop", new XElement(D + "lockdiscovery", await ActiveLockAsync(o.File.Id, row, folder, ct))));
        var id = held ?? Guid.NewGuid();
        if (row is null) db.WopiLocks.Add(row = new WopiLock { FileId = o.File.Id });
        row.Lock = DesktopLocks.Value(id, o.User);
        row.ExpiresAt = now + LockTime;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (held is null) Response.Headers["Lock-Token"] = $"<opaquelocktoken:{id}>";
        return Xml(200, new XElement(D + "prop", new XAttribute(XNamespace.Xmlns + "D", D.NamespaceName),
            new XElement(D + "lockdiscovery", await ActiveLockAsync(o.File.Id, row, folder, ct))));
    }

    [AcceptVerbs("UNLOCK"), Route("{name}")]
    public async Task<IActionResult> Unlock(string name, CancellationToken ct)
    {
        if (await OpenAsync(name, ct) is not { } o) return NotFound();
        if (HeldLock(Request.Headers["Lock-Token"]) is not { } id) return BadRequest();
        var mine = DesktopLocks.Value(id, o.User);
        var gone = await db.WopiLocks.Where(l => l.FileId == o.File.Id && l.Lock == mine).ExecuteDeleteAsync(ct);
        return gone > 0 ? NoContent() : Conflict();
    }

    // The same ceiling as the other upload endpoints; the upload rules still apply the organisation's file size limit.
    [HttpPut("{name}"), RequestSizeLimit(512L * 1024 * 1024)]
    public async Task<IActionResult> Put(string name, CancellationToken ct)
    {
        if (await OpenAsync(name, ct) is not { } o) return NotFound();
        if (!o.MayWrite) return StatusCode(403);
        var current = await CurrentLockAsync(o.File.Id, ct);
        if (current is not null && (HeldLock(Request.Headers["If"]) is not { } held || current.Lock != DesktopLocks.Value(held, o.User))) return StatusCode(423);
        // Changed elsewhere since the program read it (a new version uploaded, or edited after the lock ran out): not overwritten.
        if (o.Link.VersionId is { } read && read != o.File.CurrentVersionId) return StatusCode(412);

        Directory.CreateDirectory(storage.Value.TempDirectory);
        var tmp = Path.Combine(storage.Value.TempDirectory, "dav-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var fs = System.IO.File.Create(tmp)) await Request.Body.CopyToAsync(fs, ct);
            var length = new FileInfo(tmp).Length;
            // Some programs announce a save with an empty body first; an empty version is never what the person saved.
            if (length == 0) return NoContent();
            var meta = new UploadMetadata(o.File.Name, o.File.WorkspaceId, o.File.FolderId, null, o.File.Id, null, null, null, null, "Lưu từ ứng dụng trên máy");
            await mediator.Send(new ValidateUploadCommand(meta, length), ct);
            var saved = await mediator.Send(new CompleteUploadCommand(tmp, meta), ct);
            await db.DesktopLinks.Where(l => l.Id == o.Link.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.VersionId, saved.VersionId), ct);
            Response.Headers.ETag = Tag(saved.VersionId);
            return NoContent();
        }
        catch (AppException e)
        {
            return StatusCode(e.StatusCode);
        }
        finally { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); }
    }

    /// <summary>The file behind the address with the person's rights now; null when the address, the file or their right to download is gone.</summary>
    private async Task<Opened?> OpenAsync(string? name, CancellationToken ct)
    {
        if (HttpContext.Items[DesktopLinkAuthentication.Item] is not DesktopLink link) return null;
        if (name is not null && !string.Equals(name, link.Name, StringComparison.OrdinalIgnoreCase)) return null;
        var (rights, locked) = await engine.GetWithLockAsync(link.UserId, link.FileId, ct);
        if (!rights.Has(AccessRight.ViewItems | AccessRight.Download)) return null;
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == link.FileId && !f.IsDeleted, ct);
        if (file is null || Libraries.VersionFor(file, rights) is not { } versionId) return null;
        var version = await db.FileVersions.AsNoTracking().FirstAsync(v => v.Id == versionId, ct);
        return new Opened(link, file, rights, link.UserId, version, !locked && await DesktopFiles.MayWriteAsync(libraries, rights, file, link.UserId, ct));
    }

    private async Task<WopiLock?> CurrentLockAsync(Guid fileId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.WopiLocks.AsNoTracking().FirstOrDefaultAsync(l => l.FileId == fileId && l.ExpiresAt > now, ct);
    }

    /// <summary>The lock as the program shows it: "locked for editing by …".</summary>
    private async Task<XElement> ActiveLockAsync(Guid fileId, WopiLock row, string folder, CancellationToken ct)
    {
        var desktop = DesktopLocks.Read(row.Lock);
        var owner = desktop is { } d ? await db.Users.AsNoTracking().Where(u => u.Id == d.User).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
        var seconds = Math.Max(0, (long)(row.ExpiresAt - clock.GetUtcNow().UtcDateTime).TotalSeconds);
        // The token only to its holder: with it anyone could save.
        var mine = desktop is { } l && l.User == ((DesktopLink)HttpContext.Items[DesktopLinkAuthentication.Item]!).UserId ? l.Lock : (Guid?)null;
        return new XElement(D + "activelock",
            new XElement(D + "locktype", new XElement(D + "write")), new XElement(D + "lockscope", new XElement(D + "exclusive")), new XElement(D + "depth", "0"),
            new XElement(D + "owner", owner ?? "BlueOffice"), new XElement(D + "timeout", $"Second-{seconds}"),
            mine is null ? null : new XElement(D + "locktoken", new XElement(D + "href", $"opaquelocktoken:{mine}")),
            new XElement(D + "lockroot", new XElement(D + "href", folder)));
    }

    private static Guid? HeldLock(string? header) => LockToken().Match(header ?? "") is { Success: true } m && Guid.TryParse(m.Groups[1].Value, out var id) ? id : null;

    private static string Tag(Guid version) => $"\"{version:N}\"";

    private ContentResult Xml(int status, XElement root) => new()
    {
        StatusCode = status, ContentType = "application/xml; charset=utf-8", Content = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" + root.ToString(SaveOptions.DisableFormatting),
    };
}
