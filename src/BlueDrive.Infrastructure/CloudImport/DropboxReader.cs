using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BlueDrive.Application.Features.CloudImport;
using static BlueDrive.Infrastructure.CloudImport.CloudHttp;

namespace BlueDrive.Infrastructure.CloudImport;

/// <summary>Dropbox API v2 with a team app, read only (scopes files.metadata.read, files.content.read, sharing.read, members.read, team_data.member).</summary>
internal sealed class DropboxReader(CloudHttp http, CloudCredential credential, CloudMigrationOptions options) : ICloudReader
{
    /// <summary>Header-safe JSON: everything outside ASCII, and 0x7F, as \uXXXX.</summary>
    private static readonly JsonSerializerOptions HeaderJson = new() { Encoder = JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.BasicLatin) };
    private string? _admin;

    public CloudHashKind Hash => CloudHashKind.DropboxBlocks;

    private async Task<HttpRequestMessage> PostAsync(string url, CancellationToken ct)
    {
        var token = await http.TokenAsync("team", options.DropboxTokenUrl, () => new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = credential.RefreshToken!, ["client_id"] = credential.ClientId!, ["client_secret"] = credential.ClientSecret!,
        }, ct);
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private Task<JsonElement> CallAsync(string path, object body, CloudDrive? drive, CancellationToken ct) => http.JsonAsync(async () =>
    {
        var request = await PostAsync(options.DropboxApiUrl + path, ct);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        await AsAsync(request, drive, ct);
        return request;
    }, ct);

    /// <summary>In the name of the person, or of the administrator at the root of the team folder.</summary>
    private async Task AsAsync(HttpRequestMessage request, CloudDrive? drive, CancellationToken ct)
    {
        if (drive is null) return;
        if (!drive.Shared)
        {
            request.Headers.Add("Dropbox-API-Select-User", drive.Id);
            return;
        }
        request.Headers.Add("Dropbox-API-Select-Admin", _admin ??= await MemberAsync(credential.AdminEmail!, ct)
            ?? throw new CloudStorageException(404, "admin_not_found", $"Không có {credential.AdminEmail} trong nhóm Dropbox."));
        request.Headers.Add("Dropbox-API-Path-Root", JsonSerializer.Serialize(new Dictionary<string, string> { [".tag"] = "namespace_id", ["namespace_id"] = drive.Id }, HeaderJson));
    }

    private async Task<string?> MemberAsync(string email, CancellationToken ct)
    {
        var found = await CallAsync("/team/members/get_info_v2", new { members = new[] { new Dictionary<string, string> { [".tag"] = "email", ["email"] = email } } }, null, ct);
        var info = Items(found, "members_info").FirstOrDefault();
        return Str(info, ".tag") == "member_info" && info.TryGetProperty("profile", out var p) && Str(p, "team_member_id") is { Length: > 0 } id ? id : null;
    }

    public async Task CheckAsync(CancellationToken ct)
    {
        if (await MemberAsync(credential.AdminEmail!, ct) is null) throw new CloudStorageException(404, "admin_not_found", $"Không có {credential.AdminEmail} trong nhóm Dropbox.");
    }

    public async Task<IReadOnlyList<CloudSharedDrive>> SharedDrivesAsync(CancellationToken ct)
    {
        var found = new Dictionary<string, CloudSharedDrive>();
        var page = await CallAsync("/team/namespaces/list", new { }, null, ct);
        while (true)
        {
            foreach (var n in Items(page, "namespaces"))
                if (n.TryGetProperty("namespace_type", out var type) && Str(type, ".tag") == "team_folder") found[Str(n, "namespace_id")] = new CloudSharedDrive(Str(n, "namespace_id"), Str(n, "name"));
            if (!More(page)) return [.. found.Values];
            page = await CallAsync("/team/namespaces/list/continue", new { cursor = Str(page, "cursor") }, null, ct);
        }
    }

    private static bool More(JsonElement page) => page.TryGetProperty("has_more", out var m) && m.ValueKind == JsonValueKind.True;

    public async Task<CloudDrive?> PersonAsync(string email, CancellationToken ct) => await MemberAsync(email, ct) is { } id ? new CloudDrive(id, false, email) : null;

    public async IAsyncEnumerable<CloudEntry> ListAsync(CloudDrive drive, [EnumeratorCancellation] CancellationToken ct)
    {
        // Entries name their parent by path only, and a folder comes before what is in it.
        var folders = new Dictionary<string, string>();
        var page = await CallAsync("/files/list_folder", new { path = "", recursive = true, include_non_downloadable_files = true, include_has_explicit_shared_members = true }, drive, ct);
        while (true)
        {
            foreach (var e in Items(page, "entries"))
            {
                var tag = Str(e, ".tag");
                if (tag is not ("file" or "folder")) continue;
                var path = Str(e, "path_lower");
                var parent = folders.GetValueOrDefault(path[..Math.Max(0, path.LastIndexOf('/'))]);
                var id = Str(e, "id");
                if (tag == "folder")
                {
                    folders[path] = id;
                    var shared = e.TryGetProperty("sharing_info", out var s) ? Str(s, "shared_folder_id") : "";
                    yield return new CloudEntry(id, parent, Str(e, "name"), true, null, "", null, null, null, SharedFolderId: shared.Length > 0 ? shared : null, AskSharing: shared.Length > 0);
                    continue;
                }
                var download = !e.TryGetProperty("is_downloadable", out var d) || d.ValueKind != JsonValueKind.False;
                var hash = Str(e, "content_hash");
                yield return new CloudEntry(id, parent, Str(e, "name"), false, e.TryGetProperty("size", out var z) && z.TryGetInt64(out var size) ? size : 0, hash.Length > 0 ? hash : Str(e, "rev"),
                    Date(e, "client_modified"), null, hash.Length > 0 ? hash : null, Skip: download ? null : "Dropbox không cho tải loại tệp này (tài liệu trực tuyến).",
                    AskSharing: e.TryGetProperty("has_explicit_shared_members", out var m) && m.ValueKind == JsonValueKind.True);
            }
            if (!More(page)) yield break;
            page = await CallAsync("/files/list_folder/continue", new { cursor = Str(page, "cursor") }, drive, ct);
        }
    }

    public Task<Stream> OpenAsync(CloudDrive drive, CloudEntry file, long from, CancellationToken ct) => http.ContentAsync(async () =>
    {
        var request = await PostAsync(options.DropboxContentUrl + "/files/download", ct);
        request.Headers.Add("Dropbox-API-Arg", JsonSerializer.Serialize(new { path = file.Version is { } rev ? $"rev:{rev}" : file.Id }, HeaderJson));
        await AsAsync(request, drive, ct);
        return request;
    }, from, ct);

    public async Task<CloudSharing> SharingAsync(CloudDrive drive, CloudEntry entry, CancellationToken ct)
    {
        var folder = entry.SharedFolderId;
        var route = folder is null ? "/sharing/list_file_members" : "/sharing/list_folder_members";
        var grants = new List<CloudGrant>();
        var page = await CallAsync(route, folder is null ? new { file = entry.Id, include_inherited = false, limit = 300 } : new { shared_folder_id = folder, limit = 1000 }, drive, ct);
        while (true)
        {
            foreach (var kind in new[] { "users", "groups", "invitees" })
                foreach (var m in Items(page, kind))
                {
                    if (m.TryGetProperty("is_inherited", out var inherited) && inherited.ValueKind == JsonValueKind.True || !m.TryGetProperty("access_type", out var access)) continue;
                    CloudRole? role = Str(access, ".tag") switch { "owner" or "editor" => CloudRole.Edit, "viewer" or "viewer_no_comment" => CloudRole.View, _ => null };
                    if (role is not { } r) continue;
                    if (kind == "groups") grants.Add(new CloudGrant("", Str(m.GetProperty("group"), "group_name"), true, r));
                    else if (kind == "users") grants.Add(new CloudGrant(Str(m.GetProperty("user"), "email"), Str(m.GetProperty("user"), "display_name"), false, r));
                    else if (m.TryGetProperty("invitee", out var to) && Str(to, "email") is { Length: > 0 } email) grants.Add(new CloudGrant(email, "", false, r));
                }
            if (Str(page, "cursor") is not { Length: > 0 } cursor) break;
            page = await CallAsync(route + "/continue", new { cursor }, drive, ct);
        }
        if (folder is null) return new CloudSharing(grants, false);
        var about = await CallAsync("/sharing/get_folder_metadata", new { shared_folder_id = folder }, drive, ct);
        return new CloudSharing(grants, false, about.TryGetProperty("access_inheritance", out var i) && Str(i, ".tag") == "no_inherit");
    }

    public async Task<IReadOnlyList<CloudVersion>> VersionsAsync(CloudDrive drive, CloudEntry file, int max, CancellationToken ct)
    {
        var found = await CallAsync("/files/list_revisions", new { path = file.Id, mode = "id", limit = Math.Min(100, max + 1) }, drive, ct);
        return [.. Items(found, "entries").OrderByDescending(r => Date(r, "server_modified")).Skip(1).Take(max).Select(r => new CloudVersion(Str(r, "rev"), Date(r, "client_modified"),
            r.TryGetProperty("size", out var z) && z.TryGetInt64(out var size) ? size : null, Str(r, "content_hash") is { Length: > 0 } hash ? hash : null))];
    }

    public void Dispose() => http.Dispose();
}
