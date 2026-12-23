using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using BlueDrive.Application.Features.CloudImport;
using static BlueDrive.Infrastructure.CloudImport.CloudHttp;

namespace BlueDrive.Infrastructure.CloudImport;

/// <summary>Box API 2.0 with a server application (client credentials) reading in each person's name (<c>As-User</c>).</summary>
internal sealed class BoxReader(CloudHttp http, CloudCredential credential, CloudMigrationOptions options) : ICloudReader
{
    private const string Fields = "id,type,name,size,sha1,etag,content_created_at,content_modified_at,owned_by,has_collaborations,shared_link";

    public CloudHashKind Hash => CloudHashKind.Sha1;

    private async Task<HttpRequestMessage> GetAsync(string path, string? person, CancellationToken ct)
    {
        var token = await http.TokenAsync("enterprise", options.BoxTokenUrl, () => new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials", ["client_id"] = credential.ClientId!, ["client_secret"] = credential.ClientSecret!,
            ["box_subject_type"] = "enterprise", ["box_subject_id"] = credential.EnterpriseId!,
        }, ct);
        var request = new HttpRequestMessage(HttpMethod.Get, options.BoxApiUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (person is not null) request.Headers.Add("As-User", person);
        return request;
    }

    public async Task CheckAsync(CancellationToken ct) => await http.JsonAsync(() => GetAsync("/users?limit=1", null, ct), ct);

    /// <summary>Everything in Box belongs to somebody: there is no shared drive.</summary>
    public Task<IReadOnlyList<CloudSharedDrive>> SharedDrivesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<CloudSharedDrive>>([]);

    public async Task<CloudDrive?> PersonAsync(string email, CancellationToken ct)
    {
        // The filter matches the start of the name or address.
        var found = await http.JsonAsync(() => GetAsync($"/users?filter_term={Uri.EscapeDataString(email)}&limit=1000&fields=id,login", null, ct), ct);
        var user = Items(found, "entries").FirstOrDefault(u => string.Equals(Str(u, "login"), email, StringComparison.OrdinalIgnoreCase));
        return Str(user, "id") is { Length: > 0 } id ? new CloudDrive(id, false, email) : null;
    }

    public async IAsyncEnumerable<CloudEntry> ListAsync(CloudDrive drive, [EnumeratorCancellation] CancellationToken ct)
    {
        var waiting = new Queue<string>(["0"]);
        while (waiting.TryDequeue(out var folder))
        {
            string? marker = null;
            do
            {
                var page = await http.JsonAsync(() => GetAsync($"/folders/{folder}/items?usemarker=true&limit=1000&fields={Fields}{(string.IsNullOrEmpty(marker) ? "" : $"&marker={Uri.EscapeDataString(marker)}")}", drive.Id, ct), ct);
                foreach (var e in Items(page, "entries"))
                {
                    var id = Str(e, "id");
                    var type = Str(e, "type");
                    var others = e.TryGetProperty("owned_by", out var owner) && Str(owner, "id") is { Length: > 0 } by && by != drive.Id ? Str(owner, "login") : null;
                    var skip = others is not null ? $"của {others}, chuyển cùng người đó." : type == "web_link" ? "liên kết web."
                        : Str(e, "name").EndsWith(".boxnote", StringComparison.OrdinalIgnoreCase) ? "Box Notes chỉ mở được trong Box." : null;
                    if (type == "folder" && skip is null) waiting.Enqueue(id);
                    var sha1 = Str(e, "sha1");
                    // A folder and a file may have the same number.
                    yield return new CloudEntry($"{type}:{id}", folder == "0" ? null : $"folder:{folder}", Str(e, "name"), type == "folder",
                        e.TryGetProperty("size", out var z) && z.TryGetInt64(out var size) ? size : 0, sha1.Length > 0 ? sha1 : Str(e, "etag"),
                        Date(e, "content_modified_at"), Date(e, "content_created_at"), sha1.Length > 0 ? sha1 : null, Skip: skip,
                        Sharing: e.TryGetProperty("shared_link", out var link) && link.ValueKind == JsonValueKind.Object ? new CloudSharing([], true) : null,
                        AskSharing: e.TryGetProperty("has_collaborations", out var c) && c.ValueKind == JsonValueKind.True);
                }
                marker = Str(page, "next_marker");
            } while (marker.Length > 0);
        }
    }

    public Task<Stream> OpenAsync(CloudDrive drive, CloudEntry file, long from, CancellationToken ct) =>
        http.ContentAsync(() => GetAsync($"/files/{file.Id["file:".Length..]}/content{(file.Version is { } v ? $"?version={v}" : "")}", drive.Id, ct), from, ct);

    /// <summary>Access in Box always goes on to everything below; whoever is invited to a folder may be listed again on what is in it.</summary>
    public async Task<CloudSharing> SharingAsync(CloudDrive drive, CloudEntry entry, CancellationToken ct)
    {
        var (type, id) = entry.IsFolder ? ("folders", entry.Id["folder:".Length..]) : ("files", entry.Id["file:".Length..]);
        var grants = new List<CloudGrant>();
        string? marker = null;
        do
        {
            var page = await http.JsonAsync(() => GetAsync($"/{type}/{id}/collaborations?limit=1000{(string.IsNullOrEmpty(marker) ? "" : $"&marker={Uri.EscapeDataString(marker)}")}", drive.Id, ct), ct);
            foreach (var c in Items(page, "entries"))
            {
                if (Str(c, "status") == "rejected") continue;
                // "uploader" sees nothing, and none of the uploading roles may change what is there.
                CloudRole? role = Str(c, "role") switch
                {
                    "owner" or "co-owner" or "editor" => CloudRole.Edit, "viewer" or "viewer uploader" => CloudRole.View, "previewer" or "previewer uploader" => CloudRole.Preview, _ => null,
                };
                if (role is not { } r) continue;
                var who = c.TryGetProperty("accessible_by", out var by) ? by : default;
                var group = Str(who, "type") == "group";
                var email = Str(who, "login") is { Length: > 0 } login ? login : Str(c, "invite_email");
                grants.Add(new CloudGrant(group ? "" : email, Str(who, "name"), group, r, Date(c, "expires_at")));
            }
            marker = Str(page, "next_marker");
        } while (marker.Length > 0);
        return new CloudSharing(grants, entry.Sharing?.Links == true);
    }

    public async Task<IReadOnlyList<CloudVersion>> VersionsAsync(CloudDrive drive, CloudEntry file, int max, CancellationToken ct)
    {
        var found = await http.JsonAsync(() => GetAsync($"/files/{file.Id["file:".Length..]}/versions?limit=1000&fields=id,sha1,size,modified_at,created_at,trashed_at", drive.Id, ct), ct);
        return [.. Items(found, "entries").Where(v => Str(v, "trashed_at").Length == 0).OrderByDescending(v => Date(v, "created_at")).Take(max).Select(v => new CloudVersion(Str(v, "id"),
            Date(v, "modified_at") ?? Date(v, "created_at"), v.TryGetProperty("size", out var z) && z.TryGetInt64(out var size) ? size : null, Str(v, "sha1") is { Length: > 0 } sha1 ? sha1 : null))];
    }

    public void Dispose() => http.Dispose();
}
