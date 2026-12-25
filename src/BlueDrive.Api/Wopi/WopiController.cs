using System.Security.Claims;
using BlueDrive.Api.Controllers;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Access;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Application.Features.Office;
using BlueDrive.Application.Features.Storage;
using BlueDrive.Application.Security;
using BlueDrive.Application.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.Wopi;

/// <summary>Opening a file in BlueOffice (contract 3): the action URL and the access token the host page posts into the iframe.</summary>
/// <param name="Preferred">The organisation opens these types in BlueOffice instead of the built-in editor (<c>office.open_in_blueoffice</c>).</param>
/// <param name="Edit">The types it also edits; the others (OpenDocument, the old binary ones) it only shows.</param>
public sealed record WopiExtensionsDto(IReadOnlyList<string> Open, IReadOnlyList<string> Edit, IReadOnlyList<string> Create, bool Preferred = false);

public sealed record OfficeLaunchDto(string App, string Action, string ActionUrl, string AccessToken, long AccessTokenTtl);

/// <summary>The person's side: open a file in BlueOffice; and the keys BlueOffice checks the tokens with.</summary>
[Route("api/v1")]
public sealed class WopiLaunchController(WopiOptions options, WopiKeys keys, WopiTokens tokens, WopiDiscovery discovery, IAppDbContext db,
    IItemPermissionService engine, IAuditLogger audit, ICurrentUser me, WopiAccess access, ISettingsService settings, TimeProvider clock) : ApiControllerBase
{
    /// <summary>Contract 4: the public key of the WOPI access tokens (BlueOffice <c>Hosts:N:JwksUrl</c>).</summary>
    [HttpGet("wopi/jwks.json"), AllowAnonymous]
    public IActionResult Jwks() => options.Enabled ? Ok(keys.Jwks()) : NotFound();

    /// <summary>
    /// The extensions BlueOffice opens (any action) — the "Open in BlueOffice" button — and those it creates (<c>editnew</c>) — "New" makes a
    /// 0-byte file and opens it there. Empty when BlueOffice is off or unreachable.
    /// </summary>
    [HttpGet("wopi/extensions")]
    public async Task<WopiExtensionsDto> Extensions(CancellationToken ct)
    {
        if (!options.Enabled) return new WopiExtensionsDto([], [], []);
        try
        {
            var actions = (await discovery.GetAsync(ct)).Actions;
            return new WopiExtensionsDto(actions.Select(a => a.Extension).Distinct().Order().ToList(),
                actions.Where(a => a.Name == "edit").Select(a => a.Extension).Distinct().Order().ToList(),
                actions.Where(a => a.Name == "editnew").Select(a => a.Extension).Distinct().Order().ToList(),
                await settings.GetAsync(SettingKeys.OfficeOpenInBlueOffice, false, ct));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Xml.XmlException)
        {
            return new WopiExtensionsDto([], [], []);
        }
    }

    /// <summary>
    /// Open the file in BlueOffice: <c>edit</c> when the person may change it and BlueOffice edits that type, else <c>view</c>. 404 when BlueOffice
    /// is not configured or does not open this type.
    /// </summary>
    [HttpPost("files/{id:guid}/office")]
    public async Task<OfficeLaunchDto> Launch(Guid id, [FromQuery] string? action, CancellationToken ct)
    {
        if (!options.Enabled) throw new NotFoundException("BlueOffice chưa được cấu hình.") { Code = "office_not_configured" };
        var uid = me.RequireUserId();
        var rights = await engine.DemandAsync(uid, id, AccessRight.ViewItems, ct);
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && !f.IsDeleted, ct) ?? throw new NotFoundException("Không tìm thấy tệp.");
        // Spec 11.9: a watermarked file is not printed, copied or saved elsewhere; BlueOffice cannot keep its text from being copied.
        if (await access.WatermarkAsync(id, rights, ct)) throw new NotFoundException("Tệp này chỉ mở được bằng trình soạn có sẵn.") { Code = "office_not_supported" };
        await ScanGate.EnsureAsync(db, file, WopiFiles.Served(file, rights), uid, ct);
        var mayEdit = (await access.ForAsync(file, rights, uid, ct)).MayWrite;
        var wanted = action == "view" || !mayEdit ? "view" : "edit";
        // Contract 3: a 0-byte file opens as a blank document of its type (editnew), the first save writes it.
        WopiAction? chosen;
        try
        {
            chosen = (wanted == "edit" && file.SizeBytes == 0 ? await discovery.ActionAsync(file.Extension, "editnew", ct) : null)
                     ?? await discovery.ActionAsync(file.Extension, wanted, ct)
                     ?? (wanted == "edit" ? await discovery.ActionAsync(file.Extension, "view", ct) : null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Xml.XmlException)
        {
            throw new AppException("BlueOffice đang không phản hồi, vui lòng thử lại sau.", 503) { Code = "office_unavailable" };
        }
        if (chosen is null) throw new NotFoundException("BlueOffice không mở được loại tệp này.") { Code = "office_not_supported" };
        var name = await db.Users.Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? "";
        var tenant = User.FindFirstValue("tid") ?? throw new UnauthorizedException();
        var (token, expires) = tokens.Issue(uid, name, tenant, id);
        await RecentTracker.TouchAsync(db, uid, id, chosen.Name == "view" ? "view" : "edit", clock.GetUtcNow().UtcDateTime, ct);
        await audit.LogAsync(new AuditEntry(AuditAction.View, ResourceType.File, file.Id, file.Name, file.WorkspaceId, new { office = chosen.App, action = chosen.Name }), ct);
        var language = Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "vi-VN";
        return new OfficeLaunchDto(chosen.App, chosen.Name, ActionUrl(chosen.UrlSrc, $"{options.FilesBaseUrl}/{id}", language), token,
            new DateTimeOffset(expires).ToUnixTimeMilliseconds());
    }

    /// <summary>Contract 2: <c>&lt;ui=UI_LLCC&amp;&gt;</c> becomes the language, other placeholders go; WOPISrc is appended.</summary>
    public static string ActionUrl(string urlSrc, string wopiSrc, string language)
    {
        var url = System.Text.RegularExpressions.Regex.Replace(urlSrc, "<([a-zA-Z]+)=([A-Z_]+)&?>", m =>
            m.Groups[2].Value == "UI_LLCC" ? $"{m.Groups[1].Value}={language}&" : "");
        var separator = url.Contains('?') ? (url.EndsWith('?') || url.EndsWith('&') ? "" : "&") : "?";
        return url + separator + "WOPISrc=" + Uri.EscapeDataString(wopiSrc);
    }
}

/// <summary>
/// The WOPI files endpoint BlueOffice calls (contract 5): the access token in <c>?access_token=</c> and the proof headers on every call. The
/// person's rights are checked again on each call — 404 when they no longer see the file (BlueOffice closes their session), never 401
/// (that only means "token expired").
/// </summary>
[Route("api/v1/wopi/files/{id:guid}"), AllowAnonymous]
public sealed class WopiFilesController(WopiOptions options, WopiTokens tokens, WopiDiscovery discovery, IAppDbContext db, IItemPermissionService engine,
    IFileContentService content, ISender mediator, Microsoft.Extensions.Options.IOptions<BlueDrive.Infrastructure.Storage.StorageOptions> storage, TimeProvider clock,
    IVaultGate vault, WopiAccess access, IResourceAuthorizationService auth, BlueID.AspNetCore.IBlueIdRevocations revocations) : ControllerBase
{
    private const string LockHeader = "X-WOPI-Lock";
    /// <summary>The lock reported while people edit the file in ONLYOFFICE, which takes no WOPI lock.</summary>
    private const string OtherEditorLock = "onlyoffice";

    [HttpGet]
    public async Task<IActionResult> CheckFileInfo(Guid id, CancellationToken ct)
    {
        var (fail, ctx) = await EnterAsync(id, ct);
        if (fail is not null) return fail;
        var (file, rights, uid, locked) = ctx!.Value;
        var version = WopiFiles.Served(file, rights);
        var size = version is null ? 0 : await db.FileVersions.Where(v => v.Id == version).Select(v => v.SizeBytes).FirstAsync(ct);
        var name = await db.Users.Where(u => u.Id == uid).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? "";
        var web = options.WebBaseUrl;
        var may = await access.ForAsync(file, rights, uid, ct);
        var canWrite = may.MayWrite && !locked;
        // A label set while the file is open there: from now on no printing and no copies.
        var watermark = await access.WatermarkAsync(id, rights, ct);
        return Ok(new Dictionary<string, object?>
        {
            ["BaseFileName"] = file.Name,
            ["OwnerId"] = (file.CreatedBy ?? Guid.Empty).ToString(),
            ["Size"] = size,
            ["UserId"] = uid.ToString(),
            ["Version"] = (version ?? Guid.Empty).ToString(),
            ["UserFriendlyName"] = name,
            ["UserCanWrite"] = canWrite,
            ["ReadOnly"] = locked || may.OtherEditor,
            ["SupportsLocks"] = true,
            ["SupportsGetLock"] = true,
            ["SupportsUpdate"] = true,
            ["UserCanNotWriteRelative"] = watermark || !await MayAddAsync(file, uid, ct),
            ["SupportsRename"] = true,
            ["UserCanRename"] = WopiFiles.MayWrite(rights, file, uid) && !locked,
            ["DisableExport"] = watermark,
            ["DisablePrint"] = watermark || !rights.Has(AccessRight.Print),
            ["FileSharingUrl"] = $"{web}/files/{file.Id}",
            ["FileVersionUrl"] = $"{web}/files/{file.Id}?tab=versions",
            // WOPI PostMessage: the editor talks to the host page (BlueOfficePage) — Close, Share and Version history open BlueDrive's own.
            ["PostMessageOrigin"] = new Uri(web).GetLeftPart(UriPartial.Authority),
            ["ClosePostMessage"] = true,
            ["FileSharingPostMessage"] = true,
            ["FileVersionPostMessage"] = true,
            ["LastModifiedTime"] = (file.UpdatedAt ?? file.CreatedAt).ToString("o"),
        });
    }

    [HttpGet("contents")]
    public async Task<IActionResult> GetFile(Guid id, CancellationToken ct)
    {
        var (fail, ctx) = await EnterAsync(id, ct);
        if (fail is not null) return fail;
        var (file, rights, uid, _) = ctx!.Value;
        if (await ScanGate.BlockReasonAsync(db, file, WopiFiles.Served(file, rights), uid, ct) is not null)
        {
            if (file.ScanStatus == ScanStatus.Infected) return NotFound();
            Response.Headers.RetryAfter = "10";
            return StatusCode(503); // being checked for viruses: not lost access, which 404 would mean
        }
        if (WopiFiles.Served(file, rights) is not { } versionId) return File(Array.Empty<byte>(), "application/octet-stream");
        var version = await db.FileVersions.AsNoTracking().FirstAsync(v => v.Id == versionId, ct);
        Response.Headers["X-WOPI-ItemVersion"] = version.Id.ToString();
        return File(await content.OpenReadAsync(version, ct), file.MimeType);
    }

    // PUT_RELATIVE carries a document: the ceiling of PutFile.
    [HttpPost, RequestSizeLimit(512L * 1024 * 1024)]
    public async Task<IActionResult> Override(Guid id, CancellationToken ct)
    {
        var (fail, ctx) = await EnterAsync(id, ct);
        if (fail is not null) return fail;
        var (file, rights, uid, locked) = ctx!.Value;
        var requested = Request.Headers[LockHeader].ToString();
        var what = Request.Headers["X-WOPI-Override"].ToString();
        // Changing a lock is writing: a reader sees the lock (GET_LOCK) but may not take, refresh or release it.
        if (what is "LOCK" or "REFRESH_LOCK" or "UNLOCK" or "RENAME_FILE" && (!WopiFiles.MayWrite(rights, file, uid) || locked)) return StatusCode(403);
        switch (what)
        {
            case "LOCK" when Request.Headers.ContainsKey("X-WOPI-OldLock"):
                return await LockedAsync(id, current => current == Request.Headers["X-WOPI-OldLock"].ToString() ? requested : null, ct);
            case "LOCK":
                var other = access.InOtherEditor(id);
                return await LockedAsync(id, current => current is null && other ? null : current is null || current == requested ? requested : null, ct, free: other ? OtherEditorLock : "");
            case "GET_LOCK":
                return await LockedAsync(id, current => current ?? "", ct, report: true);
            case "REFRESH_LOCK":
                return await LockedAsync(id, current => current is not null && current == requested ? requested : null, ct);
            case "UNLOCK":
                return await LockedAsync(id, current => current is not null && current == requested ? "" : null, ct);
            case "RENAME_FILE":
                return await RenameAsync(file, requested, ct);
            case "PUT_RELATIVE":
                return await PutRelativeAsync(file, rights, uid, ct);
            default: // DELETE…: not offered.
                return StatusCode(501);
        }
    }

    // The same ceiling as the other upload endpoints (Kestrel's default is 30 MB); the upload rules still apply the file size limit.
    [HttpPost("contents"), RequestSizeLimit(512L * 1024 * 1024)]
    public async Task<IActionResult> PutFile(Guid id, CancellationToken ct)
    {
        var (fail, ctx) = await EnterAsync(id, ct);
        if (fail is not null) return fail;
        var (file, rights, uid, locked) = ctx!.Value;
        if (!WopiFiles.MayWrite(rights, file, uid) || locked) return StatusCode(403);
        var requested = Request.Headers[LockHeader].ToString();
        var current = await CurrentLockAsync(id, ct);
        // Contract 5: a lock that is not the caller's → 409; no lock → only a 0-byte file (editnew) may be written.
        if (current is not null ? current != requested : file.SizeBytes > 0) return Conflict(current ?? "");
        if (current is null && access.InOtherEditor(id)) return Conflict(OtherEditorLock);

        Directory.CreateDirectory(storage.Value.TempDirectory);
        var tmp = Path.Combine(storage.Value.TempDirectory, "wopi-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var fs = System.IO.File.Create(tmp)) await Request.Body.CopyToAsync(fs, ct);
            var length = new FileInfo(tmp).Length;
            var meta = new UploadMetadata(file.Name, file.WorkspaceId, file.FolderId, null, file.Id, null, null, null, null, "Lưu từ BlueOffice");
            try
            {
                await mediator.Send(new ValidateUploadCommand(meta, length), ct);
                var saved = await mediator.Send(new CompleteUploadCommand(tmp, meta), ct);
                Response.Headers["X-WOPI-ItemVersion"] = saved.VersionId.ToString();
                return Ok();
            }
            catch (AppException e) when (e.StatusCode == 413)
            {
                return StatusCode(413);
            }
            catch (AppException e) when (e.StatusCode is 409 or 412 or 423)
            {
                return Conflict(current ?? "");
            }
        }
        finally { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); }
    }

    /// <summary>
    /// Checks the proof and the token, then acts as the token's person for the rest of the request (rights, audit, tenant). The file must
    /// still be visible to them: 404 otherwise.
    /// </summary>
    private async Task<(IActionResult? Fail, (StoredFile File, AccessRight Rights, Guid User, bool Locked)? Ok)> EnterAsync(Guid id, CancellationToken ct)
    {
        if (!options.Enabled) return (NotFound(), null);
        var token = Request.Query["access_token"].ToString();
        var url = $"{options.FilesBaseUrl}/{id}{(Request.Path.Value?.EndsWith("/contents", StringComparison.Ordinal) == true ? "/contents" : "")}{Request.QueryString}";
        if (!await discovery.VerifyProofAsync(token, url, Request.Headers["X-WOPI-TimeStamp"], Request.Headers["X-WOPI-Proof"], Request.Headers["X-WOPI-ProofOld"], ct))
            return (StatusCode(500), null);
        if (await tokens.ReadAsync(token, id) is not { } who || !Guid.TryParse(who.FindFirst("sub")?.Value, out var uid)) return (Unauthorized(), null);
        HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", uid.ToString()), new Claim("tid", who.FindFirst("tid")?.Value ?? ""), new Claim("preferred_username", who.FindFirst("name")?.Value ?? "")],
            "wopi", "preferred_username", null));
        // Disabled, or signed out everywhere since the file was opened (password changed, sessions revoked, licence taken).
        if (!await db.Users.AnyAsync(u => u.Id == uid && u.IsActive, ct) || await revocations.CheckAsync(new ClaimsPrincipal(who), ct) is not null) return (NotFound(), null);
        vault.OpenForRequest(uid); // the token was given for this file while they could open it, and must be able to save it
        var (rights, locked) = await engine.GetWithLockAsync(uid, id, ct);
        if (!rights.Has(AccessRight.ViewItems)) return (NotFound(), null);
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && !f.IsDeleted, ct);
        return file is null ? (NotFound(), null) : (null, (file, rights, uid, locked));
    }

    private async Task<bool> MayAddAsync(StoredFile file, Guid uid, CancellationToken ct)
    {
        try { await auth.EnsureCanUploadAsync(uid, file.WorkspaceId, file.FolderId, ct); }
        catch (AppException) { return false; }
        return true;
    }

    /// <summary>
    /// PUT_RELATIVE: a new file next to this one — BlueOffice's conflict copy and "Save a copy". A suggested name is made free by BlueDrive;
    /// a name asked for exactly (X-WOPI-RelativeTarget) that is taken is refused with a free one, and never overwritten.
    /// </summary>
    private async Task<IActionResult> PutRelativeAsync(StoredFile file, AccessRight rights, Guid uid, CancellationToken ct)
    {
        if (await access.WatermarkAsync(file.Id, rights, ct) || !await MayAddAsync(file, uid, ct)) return StatusCode(501);
        var suggested = WopiUtf7.Decode(Request.Headers["X-WOPI-SuggestedTarget"].ToString()).Trim();
        var exact = WopiUtf7.Decode(Request.Headers["X-WOPI-RelativeTarget"].ToString()).Trim();
        if (suggested.Length == 0 == (exact.Length == 0)) return BadRequest(); // one of the two
        // Only an extension: this file's own name with it.
        var name = exact.Length > 0 ? exact : suggested.StartsWith('.') ? Path.GetFileNameWithoutExtension(file.Name) + suggested : suggested;

        Directory.CreateDirectory(storage.Value.TempDirectory);
        var tmp = Path.Combine(storage.Value.TempDirectory, "wopi-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var fs = System.IO.File.Create(tmp)) await Request.Body.CopyToAsync(fs, ct);
            var meta = new UploadMetadata(name, file.WorkspaceId, file.FolderId, null, null, null, null, null, null, "Lưu từ BlueOffice", FailOnConflict: exact.Length > 0);
            try
            {
                await mediator.Send(new ValidateUploadCommand(meta, new FileInfo(tmp).Length), ct);
                var saved = await mediator.Send(new CompleteUploadCommand(tmp, meta), ct);
                var created = await db.Files.AsNoTracking().Where(f => f.Id == saved.FileId).Select(f => f.Name).FirstAsync(ct);
                var (token, _) = tokens.Issue(uid, User.Identity?.Name ?? "", User.FindFirst("tid")?.Value ?? "", saved.FileId);
                return Ok(new Dictionary<string, string>
                {
                    ["Name"] = created,
                    ["Url"] = $"{options.FilesBaseUrl}/{saved.FileId}?access_token={Uri.EscapeDataString(token)}",
                    ["HostViewUrl"] = $"{options.WebBaseUrl}/files/{saved.FileId}/office?action=view",
                    ["HostEditUrl"] = $"{options.WebBaseUrl}/files/{saved.FileId}/office",
                });
            }
            catch (ConflictException)
            {
                Response.Headers["X-WOPI-ValidRelativeTarget"] = WopiUtf7.Encode($"{Path.GetFileNameWithoutExtension(name)} {clock.GetUtcNow():yyyyMMdd-HHmmss}{Path.GetExtension(name)}");
                return new ConflictResult();
            }
            catch (AppException e) when (e.StatusCode == 413) { return StatusCode(413); }
            catch (AppException e) when (e.StatusCode is 400 or 415) { return BadRequest(); }
        }
        finally { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); }
    }

    /// <summary>
    /// RENAME_FILE: the requested name is the stem (UTF-7); BlueDrive keeps the extension and, like any rename, makes the name unique in
    /// its folder, so the reply carries the stem it chose. A refused name → 400 with X-WOPI-InvalidFileNameError, shown to the person as
    /// is (in English: a header value must be ASCII).
    /// </summary>
    private async Task<IActionResult> RenameAsync(StoredFile file, string requestedLock, CancellationToken ct)
    {
        var current = await CurrentLockAsync(file.Id, ct);
        if (current is not null && current != requestedLock) return Conflict(current);
        var stem = WopiUtf7.Decode(Request.Headers["X-WOPI-RequestedName"].ToString()).Trim();
        if (stem.Length == 0) return InvalidName("Please enter a name.");
        try
        {
            await mediator.Send(new RenameFileCommand(file.Id, stem), ct);
        }
        catch (RequestValidationException)
        {
            return InvalidName("This name cannot be used: it is too long or has characters that are not allowed.");
        }
        catch (AppException e) when (e.StatusCode == 400)
        {
            return InvalidName("This name cannot be used: its extension is not allowed.");
        }
        var name = await db.Files.AsNoTracking().Where(f => f.Id == file.Id).Select(f => f.Name).FirstAsync(ct);
        return Ok(new Dictionary<string, string> { ["Name"] = Path.GetFileNameWithoutExtension(name) });
    }

    private BadRequestResult InvalidName(string message)
    {
        Response.Headers["X-WOPI-InvalidFileNameError"] = message;
        return new BadRequestResult();
    }

    private ConflictResult Conflict(string current)
    {
        Response.Headers[LockHeader] = current;
        return new ConflictResult();
    }

    private async Task<string?> CurrentLockAsync(Guid id, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.WopiLocks.AsNoTracking().Where(l => l.FileId == id && l.ExpiresAt > now).Select(l => l.Lock).FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// One lock change, serialised per file: <paramref name="decide"/> gets the current lock (null = none or expired) and returns the new
    /// one ("" = unlocked), or null for a conflict (409 with the current lock). <paramref name="report"/>: GET_LOCK, answers the lock.
    /// <paramref name="free"/>: the lock a conflict names when the file has none.
    /// </summary>
    private async Task<IActionResult> LockedAsync(Guid id, Func<string?, string?> decide, CancellationToken ct, bool report = false, string free = "")
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"bluedrive:wopi-lock:" + id}))", ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.WopiLocks.FirstOrDefaultAsync(l => l.FileId == id, ct);
        var current = row is not null && row.ExpiresAt > now ? row.Lock : null;
        var next = decide(current);
        if (report)
        {
            Response.Headers[LockHeader] = next ?? "";
            return Ok();
        }
        if (next is null) return Conflict(current ?? free);
        if (next.Length == 0)
        {
            if (row is not null) db.WopiLocks.Remove(row);
        }
        else
        {
            if (row is null) db.WopiLocks.Add(row = new WopiLock { FileId = id });
            row.Lock = next;
            row.ExpiresAt = now + WopiOptions.LockDuration;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok();
    }
}

/// <summary>What BlueOffice may do with a file, on the same terms as the built-in editor (<see cref="GetOfficeConfigHandler"/>).</summary>
public sealed class WopiAccess(IAppDbContext db, Libraries libraries, Labels labels, QuotaService quota, OfficeEditingTracker editing)
{
    /// <summary>People edit it in ONLYOFFICE now: it saves without asking for a lock, so BlueOffice only reads meanwhile.</summary>
    public bool InOtherEditor(Guid fileId) => editing.Current().ContainsKey(fileId);

    /// <summary>
    /// MayWrite: the person's rights, the check-out and approval rules of the library, room in the space, and nobody in another editor
    /// (unless BlueOffice already holds the lock, then it goes on).
    /// </summary>
    public async Task<(bool MayWrite, bool OtherEditor)> ForAsync(StoredFile file, AccessRight rights, Guid uid, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var held = await db.WopiLocks.AsNoTracking().Where(l => l.FileId == file.Id && l.ExpiresAt > now).Select(l => l.Lock).FirstOrDefaultAsync(ct);
        var other = held is null ? InOtherEditor(file.Id) : DesktopLocks.Read(held) is not null;
        return (!other && await WebDav.DesktopFiles.MayWriteAsync(libraries, rights, file, uid, ct) && !await quota.IsFullAsync(file.WorkspaceId, ct), other);
    }

    /// <summary>Spec 11.9: who may only look, or a label asking for it.</summary>
    public async Task<bool> WatermarkAsync(Guid fileId, AccessRight rights, CancellationToken ct) =>
        !rights.Has(AccessRight.Download) || (await labels.ForAsync(fileId, ct))?.Label.Watermark == true;
}

public static class WopiFiles
{
    /// <summary>The version this person reads: the current one, or the published one for people who may not see drafts.</summary>
    public static Guid? Served(StoredFile file, AccessRight rights) =>
        rights.Has(AccessRight.ViewDrafts) || file.PublishedVersionId is null ? file.CurrentVersionId : file.PublishedVersionId;

    /// <summary>The person may change the file's content: edit rights (or their own file with "own items only"), not checked out by another.</summary>
    public static bool MayWrite(AccessRight rights, StoredFile file, Guid uid) =>
        (rights.Has(AccessRight.EditItems) || (rights.Has(AccessRight.EditOwnItemsOnly) && file.CreatedBy == uid))
        && (file.CheckedOutBy is null || file.CheckedOutBy == uid);
}
