using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using BlueDrive.Application.Features.CloudImport;
using static BlueDrive.Infrastructure.CloudImport.CloudHttp;

namespace BlueDrive.Infrastructure.CloudImport;

/// <summary>Box API 2.0 with a server application (client credentials) reading in each person's name (<c>As-User</c>).</summary>
internal sealed class BoxReader(CloudHttp http, CloudCredential credential, CloudMigrationOptions options) : ICloudReader
{
    private const string Fields = "id,type,name,size,sha1,etag,content_created_at,content_modified_at,owned_by";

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
                        Date(e, "content_modified_at"), Date(e, "content_created_at"), sha1.Length > 0 ? sha1 : null, Skip: skip);
                }
                marker = Str(page, "next_marker");
            } while (marker.Length > 0);
        }
    }

    public Task<Stream> OpenAsync(CloudDrive drive, CloudEntry file, long from, CancellationToken ct) =>
        http.ContentAsync(() => GetAsync($"/files/{file.Id["file:".Length..]}/content", drive.Id, ct), from, ct);

    public void Dispose() => http.Dispose();
}
