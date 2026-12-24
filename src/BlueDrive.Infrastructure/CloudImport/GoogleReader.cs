using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Features.CloudImport;
using static BlueDrive.Infrastructure.CloudImport.CloudHttp;

namespace BlueDrive.Infrastructure.CloudImport;

/// <summary>
/// Google Drive API v3, read only: a service account with domain-wide delegation reads each person's files in their name (scope
/// <c>drive.readonly</c>). Without an administrator there is no delegation: the service account reads as itself, and moves the folders people
/// shared with its address (a personal Google account has nothing else). Google documents have no file of their own and are exported to Office types.
/// </summary>
internal sealed class GoogleReader(CloudHttp http, CloudCredential credential, CloudMigrationOptions options, TimeProvider clock) : ICloudReader
{
    private const string Scope = "https://www.googleapis.com/auth/drive.readonly", Prefix = "application/vnd.google-apps.";
    private const string Fields = "nextPageToken,files(id,name,mimeType,parents,size,md5Checksum,modifiedTime,createdTime,capabilities(canDownload)," +
        "shared,hasAugmentedPermissions,inheritedPermissionsDisabled,permissions(type,role,view,emailAddress,displayName,deleted,expirationTime))";

    private static readonly Dictionary<string, (string Mime, string Extension)> Exports = new()
    {
        ["document"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".docx"),
        ["spreadsheet"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ".xlsx"),
        ["presentation"] = ("application/vnd.openxmlformats-officedocument.presentationml.presentation", ".pptx"),
        ["drawing"] = ("image/png", ".png"),
    };

    public CloudHashKind Hash => CloudHashKind.Md5;

    /// <summary>Empty: the service account itself.</summary>
    private string Admin => credential.AdminEmail ?? "";
    private bool Itself => Admin.Length == 0;

    private async Task<HttpRequestMessage> GetAsync(string person, string path, CancellationToken ct)
    {
        var token = await http.TokenAsync(person, options.GoogleTokenUrl, () => new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = Assertion(person),
        }, ct);
        var request = new HttpRequestMessage(HttpMethod.Get, options.GoogleDriveUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private string Assertion(string person)
    {
        using var key = JsonDocument.Parse(credential.ServiceAccountJson!);
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        static string Part(object o) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(o)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var claims = new Dictionary<string, object> { ["iss"] = Str(key.RootElement, "client_email"), ["scope"] = Scope, ["aud"] = options.GoogleTokenUrl, ["iat"] = now, ["exp"] = now + 3600 };
        if (person.Length > 0) claims["sub"] = person;
        var text = Part(new { alg = "RS256", typ = "JWT" }) + "." + Part(claims);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(Str(key.RootElement, "private_key"));
        return text + "." + Convert.ToBase64String(rsa.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public async Task CheckAsync(CancellationToken ct) => await http.JsonAsync(() => GetAsync(Admin, Itself ? "/files?pageSize=1&fields=files(id)" : "/drives?pageSize=1", ct), ct);

    public async Task<IReadOnlyList<CloudSharedDrive>> SharedDrivesAsync(CancellationToken ct)
    {
        var found = new List<CloudSharedDrive>();
        string? next = null;
        if (Itself)
        {
            await foreach (var f in FilesAsync($"sharedWithMe = true and mimeType = '{Prefix}folder' and trashed = false", ct)) found.Add(new CloudSharedDrive(Str(f, "id"), Str(f, "name")));
            return found;
        }
        do
        {
            var page = await http.JsonAsync(() => GetAsync(Admin, $"/drives?pageSize=100&useDomainAdminAccess=true{Next(next)}", ct), ct);
            found.AddRange(Items(page, "drives").Select(d => new CloudSharedDrive(Str(d, "id"), Str(d, "name"))));
            next = Str(page, "nextPageToken");
        } while (next.Length > 0);
        return found;
    }

    private static string Next(string? token) => string.IsNullOrEmpty(token) ? "" : $"&pageToken={Uri.EscapeDataString(token)}";

    /// <summary>What the service account itself sees.</summary>
    private async IAsyncEnumerable<JsonElement> FilesAsync(string where, [EnumeratorCancellation] CancellationToken ct)
    {
        string? next = null;
        do
        {
            var page = await http.JsonAsync(() => GetAsync("", $"/files?corpora=user&q={Uri.EscapeDataString(where)}&spaces=drive&pageSize=1000&fields={Uri.EscapeDataString(Fields)}{Next(next)}", ct), ct);
            foreach (var f in Items(page, "files")) yield return f;
            next = Str(page, "nextPageToken");
        } while (next.Length > 0);
    }

    public async Task<CloudDrive?> PersonAsync(string email, CancellationToken ct)
    {
        if (Itself) return null;
        try
        {
            var root = await http.JsonAsync(() => GetAsync(email, "/files/root?fields=id", ct), ct);
            return new CloudDrive(email, false, Str(root, "id"));
        }
        // Google answers invalid_grant ("Invalid email or User ID") for an address it does not have.
        catch (CloudStorageException e) when (e.Code == "invalid_grant") { return null; }
    }

    public async IAsyncEnumerable<CloudEntry> ListAsync(CloudDrive drive, [EnumeratorCancellation] CancellationToken ct)
    {
        if (Itself)
        {
            // Google lists what is inside a shared folder only when asked folder by folder.
            var folders = new Queue<string>([drive.Id]);
            var seen = new HashSet<string> { drive.Id };
            while (folders.TryDequeue(out var folder))
                await foreach (var f in FilesAsync($"'{folder}' in parents and trashed = false", ct))
                {
                    var entry = Entry(f, drive.Id, true) with { Sharing = null, AskSharing = false };
                    if (!seen.Add(entry.Id)) continue;
                    if (entry.IsFolder) folders.Enqueue(entry.Id);
                    yield return entry;
                }
            yield break;
        }
        var (person, root) = drive.Shared ? (Admin, drive.Id) : (drive.Id, drive.Name);
        var where = drive.Shared
            ? $"corpora=drive&driveId={Uri.EscapeDataString(drive.Id)}&includeItemsFromAllDrives=true&supportsAllDrives=true&q={Uri.EscapeDataString("trashed = false")}"
            : $"corpora=user&q={Uri.EscapeDataString("trashed = false and 'me' in owners")}";
        string? next = null;
        do
        {
            var page = await http.JsonAsync(() => GetAsync(person, $"/files?{where}&spaces=drive&pageSize=1000&fields={Uri.EscapeDataString(Fields)}{Next(next)}", ct), ct);
            foreach (var f in Items(page, "files")) yield return Entry(f, root, drive.Shared);
            next = Str(page, "nextPageToken");
        } while (next.Length > 0);
    }

    private static bool True(JsonElement e, string property) => e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.True;

    private static CloudEntry Entry(JsonElement f, string root, bool inDrive)
    {
        var parent = Items(f, "parents").Select(p => p.GetString()).FirstOrDefault();
        var mime = Str(f, "mimeType");
        var name = Str(f, "name");
        var modified = Date(f, "modifiedTime");
        var kind = mime.StartsWith(Prefix, StringComparison.Ordinal) ? mime[Prefix.Length..] : null;
        string? export = null, skip = null;
        if (kind is not null and not "folder")
        {
            if (Exports.TryGetValue(kind, out var office))
            {
                export = office.Mime;
                if (!name.EndsWith(office.Extension, StringComparison.OrdinalIgnoreCase)) name += office.Extension;
            }
            else skip = kind == "shortcut" ? "lối tắt của Google Drive." : $"Google không cho tải loại này (Google {kind}).";
        }
        if (skip is null && kind != "folder" && f.TryGetProperty("capabilities", out var can) && can.TryGetProperty("canDownload", out var d) && d.ValueKind == JsonValueKind.False)
            skip = "chủ sở hữu chặn tải xuống.";
        var md5 = Str(f, "md5Checksum");
        // Google lists the permissions of a person's own files with them; those of a shared drive have to be asked for.
        var alone = True(f, "inheritedPermissionsDisabled");
        var sharing = inDrive ? alone ? new CloudSharing([], false, true) : null : alone || True(f, "shared") ? Sharing(Items(f, "permissions"), alone) : null;
        return new CloudEntry(Str(f, "id"), parent == root ? null : parent, name, kind == "folder",
            export is null && long.TryParse(Str(f, "size"), out var size) ? size : export is null ? 0 : null,
            md5.Length > 0 ? md5 : Str(f, "modifiedTime"), modified, Date(f, "createdTime"), md5.Length > 0 ? md5 : null, export, skip,
            Sharing: sharing, AskSharing: inDrive && (alone || True(f, "hasAugmentedPermissions")));
    }

    private static CloudSharing Sharing(IEnumerable<JsonElement> permissions, bool alone)
    {
        var grants = new List<CloudGrant>();
        var links = false;
        foreach (var p in permissions)
        {
            // "view": sees only that it is there, or a published copy.
            if (True(p, "deleted") || Str(p, "view").Length > 0) continue;
            var type = Str(p, "type");
            if (type is "anyone" or "domain") links = true;
            if (type is not ("user" or "group")) continue;
            var roles = new List<string> { Str(p, "role") };
            if (p.TryGetProperty("permissionDetails", out var details) && details.ValueKind == JsonValueKind.Array)
                // In a shared drive: only what was given here, not what comes from the drive or a folder above.
                roles = [.. details.EnumerateArray().Where(d => !True(d, "inherited")).Select(d => Str(d, "role"))];
            var role = roles.Select(r => r switch
            {
                "owner" or "organizer" or "fileOrganizer" or "writer" => CloudRole.Edit, "commenter" => CloudRole.Comment, "reader" => CloudRole.View, _ => (CloudRole?)null,
            }).Max();
            if (role is { } r) grants.Add(new CloudGrant(Str(p, "emailAddress"), Str(p, "displayName"), type == "group", r, Date(p, "expirationTime")));
        }
        return new CloudSharing(grants, links, alone);
    }

    public async Task<CloudSharing> SharingAsync(CloudDrive drive, CloudEntry entry, CancellationToken ct)
    {
        var fields = Uri.EscapeDataString("nextPageToken,permissions(type,role,view,emailAddress,displayName,deleted,expirationTime,permissionDetails(role,inherited))");
        var id = Uri.EscapeDataString(entry.Id);
        var all = new List<JsonElement>();
        string? next = null;
        do
        {
            var page = await http.JsonAsync(() => GetAsync(Admin, $"/files/{id}/permissions?supportsAllDrives=true&pageSize=100&fields={fields}{Next(next)}", ct), ct);
            all.AddRange(Items(page, "permissions"));
            next = Str(page, "nextPageToken");
        } while (next.Length > 0);
        return Sharing(all, entry.Sharing?.Alone == true);
    }

    /// <summary>Google lets only the versions marked "Keep forever" be downloaded, and none of its own documents.</summary>
    public async Task<IReadOnlyList<CloudVersion>> VersionsAsync(CloudDrive drive, CloudEntry file, int max, CancellationToken ct)
    {
        // Somebody who may only view a file does not see its versions.
        if (file.ExportAs is not null || Itself) return [];
        var person = drive.Shared ? Admin : drive.Id;
        var all = new List<JsonElement>();
        string? next = null;
        do
        {
            var page = await http.JsonAsync(() => GetAsync(person, $"/files/{Uri.EscapeDataString(file.Id)}/revisions?pageSize=1000&fields={Uri.EscapeDataString("nextPageToken,revisions(id,modifiedTime,size,md5Checksum,keepForever)")}{Next(next)}", ct), ct);
            all.AddRange(Items(page, "revisions"));
            next = Str(page, "nextPageToken");
        } while (next.Length > 0);
        return [.. all.OrderByDescending(r => Date(r, "modifiedTime")).Skip(1).Where(r => True(r, "keepForever")).Take(max)
            .Select(r => new CloudVersion(Str(r, "id"), Date(r, "modifiedTime"), long.TryParse(Str(r, "size"), out var size) ? size : null, Str(r, "md5Checksum") is { Length: > 0 } md5 ? md5 : null))];
    }

    public async Task<Stream> OpenAsync(CloudDrive drive, CloudEntry file, long from, CancellationToken ct)
    {
        var person = drive.Shared ? Admin : drive.Id;
        var id = Uri.EscapeDataString(file.Id);
        try
        {
            return await http.ContentAsync(() => GetAsync(person, file.ExportAs is { } mime ? $"/files/{id}/export?mimeType={Uri.EscapeDataString(mime)}"
                : file.Version is { } version ? $"/files/{id}/revisions/{Uri.EscapeDataString(version)}?alt=media" : $"/files/{id}?alt=media&supportsAllDrives=true", ct), from, ct);
        }
        catch (CloudStorageException e) when (e.Code == "exportSizeLimitExceeded")
        {
            throw new CloudStorageException(e.Status, e.Code, "Google chỉ cho xuất tài liệu dưới 10 MB: tải tệp này bằng tay.");
        }
    }

    public void Dispose() => http.Dispose();
}
