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
/// <c>drive.readonly</c>). Google documents have no file of their own and are exported to Office types.
/// </summary>
internal sealed class GoogleReader(CloudHttp http, CloudCredential credential, CloudMigrationOptions options, TimeProvider clock) : ICloudReader
{
    private const string Scope = "https://www.googleapis.com/auth/drive.readonly", Prefix = "application/vnd.google-apps.";
    private const string Fields = "nextPageToken,files(id,name,mimeType,parents,size,md5Checksum,modifiedTime,createdTime,capabilities(canDownload))";

    private static readonly Dictionary<string, (string Mime, string Extension)> Exports = new()
    {
        ["document"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".docx"),
        ["spreadsheet"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ".xlsx"),
        ["presentation"] = ("application/vnd.openxmlformats-officedocument.presentationml.presentation", ".pptx"),
        ["drawing"] = ("image/png", ".png"),
    };

    public CloudHashKind Hash => CloudHashKind.Md5;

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
        var text = Part(new { alg = "RS256", typ = "JWT" }) + "." +
                   Part(new { iss = Str(key.RootElement, "client_email"), sub = person, scope = Scope, aud = options.GoogleTokenUrl, iat = now, exp = now + 3600 });
        using var rsa = RSA.Create();
        rsa.ImportFromPem(Str(key.RootElement, "private_key"));
        return text + "." + Convert.ToBase64String(rsa.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public async Task CheckAsync(CancellationToken ct) => await http.JsonAsync(() => GetAsync(credential.AdminEmail!, "/drives?pageSize=1", ct), ct);

    public async Task<IReadOnlyList<CloudSharedDrive>> SharedDrivesAsync(CancellationToken ct)
    {
        var found = new List<CloudSharedDrive>();
        string? next = null;
        do
        {
            var page = await http.JsonAsync(() => GetAsync(credential.AdminEmail!, $"/drives?pageSize=100&useDomainAdminAccess=true{Next(next)}", ct), ct);
            found.AddRange(Items(page, "drives").Select(d => new CloudSharedDrive(Str(d, "id"), Str(d, "name"))));
            next = Str(page, "nextPageToken");
        } while (next.Length > 0);
        return found;
    }

    private static string Next(string? token) => string.IsNullOrEmpty(token) ? "" : $"&pageToken={Uri.EscapeDataString(token)}";

    public async Task<CloudDrive?> PersonAsync(string email, CancellationToken ct)
    {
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
        var (person, root) = drive.Shared ? (credential.AdminEmail!, drive.Id) : (drive.Id, drive.Name);
        var where = drive.Shared
            ? $"corpora=drive&driveId={Uri.EscapeDataString(drive.Id)}&includeItemsFromAllDrives=true&supportsAllDrives=true&q={Uri.EscapeDataString("trashed = false")}"
            : $"corpora=user&q={Uri.EscapeDataString("trashed = false and 'me' in owners")}";
        string? next = null;
        do
        {
            var page = await http.JsonAsync(() => GetAsync(person, $"/files?{where}&spaces=drive&pageSize=1000&fields={Uri.EscapeDataString(Fields)}{Next(next)}", ct), ct);
            foreach (var f in Items(page, "files")) yield return Entry(f, root);
            next = Str(page, "nextPageToken");
        } while (next.Length > 0);
    }

    private static CloudEntry Entry(JsonElement f, string root)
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
        return new CloudEntry(Str(f, "id"), parent == root ? null : parent, name, kind == "folder",
            export is null && long.TryParse(Str(f, "size"), out var size) ? size : export is null ? 0 : null,
            md5.Length > 0 ? md5 : Str(f, "modifiedTime"), modified, Date(f, "createdTime"), md5.Length > 0 ? md5 : null, export, skip);
    }

    public async Task<Stream> OpenAsync(CloudDrive drive, CloudEntry file, long from, CancellationToken ct)
    {
        var person = drive.Shared ? credential.AdminEmail! : drive.Id;
        var id = Uri.EscapeDataString(file.Id);
        try
        {
            return await http.ContentAsync(() => GetAsync(person, file.ExportAs is { } mime ? $"/files/{id}/export?mimeType={Uri.EscapeDataString(mime)}" : $"/files/{id}?alt=media&supportsAllDrives=true", ct), from, ct);
        }
        catch (CloudStorageException e) when (e.Code == "exportSizeLimitExceeded")
        {
            throw new CloudStorageException(e.Status, e.Code, "Google chỉ cho xuất tài liệu dưới 10 MB: tải tệp này bằng tay.");
        }
    }

    public void Dispose() => http.Dispose();
}
