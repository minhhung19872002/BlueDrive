using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BlueDrive.Sync.Core;

namespace BlueDrive.Sync.Client;

/// <summary>
/// BlueDrive API calls behind the Explorer context menu (Sync-Phase 7): web link, sharing (people / groups / links), version history.
/// Uses the device's authenticated client; errors become the same exceptions as <see cref="HttpRemoteStore"/>.
/// </summary>
public sealed class BlueDriveApi(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) } };

    public sealed record WebUrl(string Url);
    public sealed record ShareLink(Guid Id, string Url, bool AllowDownload, DateTime? ExpiresAt, bool RequireLogin);
    public sealed record UserLookup(Guid Id, string Username, string FullName, string? OrganizationName);
    public sealed record Group(Guid Id, string Name);
    public sealed record Paged<T>(List<T> Items, int Total);
    public sealed record Share(Guid Id, string SharedWithType, Guid SharedWithId, string SharedWithName, string AccessLevel, DateTime CreatedAt,
        Guid? InheritedFromId, string? InheritedFromName);
    public sealed record Version(Guid Id, int VersionNo, long SizeBytes, string? ChangeNote, string? CreatedByName, DateTime CreatedAt, bool IsCurrent);

    public sealed record EditorLink(string Url, string BrowserUrl, bool CanEdit);
    public sealed record EditingFile(Guid FileId, string Name, IReadOnlyList<string> Editors);

    /// <summary>Documents being co-edited now (ONLYOFFICE) that the user can see, with who is editing.</summary>
    public async Task<IReadOnlyList<EditingFile>> EditingAsync(CancellationToken ct = default) => await GetAsync<List<EditingFile>>("api/v1/sync/editing", ct);

    public sealed record Notification(Guid Id, string Type, string Title, string? Body, string? Link, bool IsRead, DateTime CreatedAt);

    /// <summary>The user's latest unread notifications (the web's bell): "X đã chia sẻ … với bạn"…</summary>
    public async Task<IReadOnlyList<Notification>> UnreadNotificationsAsync(CancellationToken ct = default) =>
        (await GetAsync<Paged<Notification>>("api/v1/notifications?unreadOnly=true&page=1&pageSize=20", ct)).Items;

    /// <summary>One-time link that opens the document in ONLYOFFICE Desktop Editors signed in (2 minutes, single use).</summary>
    public async Task<EditorLink> EditorLinkAsync(string fileId, CancellationToken ct = default)
    {
        var l = await SendAsync<EditorLink>(HttpMethod.Post, "api/v1/onlyoffice-desktop/tickets", new { fileId = Guid.Parse(fileId) }, ct);
        // Relative when the server has no public address configured: make it absolute against the server.
        string Abs(string u) => Uri.TryCreate(u, UriKind.Absolute, out _) ? u : new Uri(http.BaseAddress!, u.TrimStart('/')).ToString();
        return l with { Url = Abs(l.Url), BrowserUrl = Abs(l.BrowserUrl) };
    }

    public Task<WebUrl> WebUrlAsync(string itemId, CancellationToken ct = default) => GetAsync<WebUrl>($"api/v1/sync/items/{itemId}/web-url", ct);

    public Task<ShareLink> CreateLinkAsync(string itemId, bool allowDownload, DateTime? expiresAt, bool requireLogin, CancellationToken ct = default) =>
        SendAsync<ShareLink>(HttpMethod.Post, $"api/v1/sync/items/{itemId}/share-link", new { allowDownload, expiresAt, requireLogin }, ct);

    public async Task<IReadOnlyList<UserLookup>> FindUsersAsync(string q, CancellationToken ct = default) =>
        await GetAsync<List<UserLookup>>($"api/v1/users/lookup?q={Uri.EscapeDataString(q)}&take=20", ct);

    public async Task<IReadOnlyList<Group>> FindGroupsAsync(string q, CancellationToken ct = default) =>
        (await GetAsync<Paged<Group>>($"api/v1/user-groups?q={Uri.EscapeDataString(q)}&page=1&pageSize=20", ct)).Items;

    /// <param name="type">"file" or "folder".</param>
    /// <param name="principalType">"user" / "group" / "organization".</param>
    /// <param name="accessLevel">"view" / "download" / "edit".</param>
    public Task ShareAsync(string type, string itemId, string principalType, Guid principalId, string accessLevel, string? message, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "api/v1/shares", new
        {
            resourceType = type, resourceId = Guid.Parse(itemId), targets = new[] { new { type = principalType, id = principalId } }, accessLevel,
            message = string.IsNullOrWhiteSpace(message) ? null : message,
        }, ct);

    public async Task<IReadOnlyList<Share>> SharesAsync(string type, string itemId, CancellationToken ct = default) =>
        await GetAsync<List<Share>>($"api/v1/shares?resourceType={type}&resourceId={itemId}", ct);

    // The built-in levels "Chỉnh sửa" and "Xem", the same on every server (SystemLevels).
    private static readonly Guid Editor = new("0193f000-0000-7000-8000-000000000003"), Viewer = new("0193f000-0000-7000-8000-000000000006");

    /// <summary>Access without telling anybody (a copied folder tree would send thousands of notices).</summary>
    /// <param name="to">"user" or "group" with its id.</param>
    public async Task GrantAsync(string itemId, IReadOnlyList<(string Type, Guid Id)> to, bool edit, CancellationToken ct = default) =>
        await SendAsync<JsonElement>(HttpMethod.Post, $"api/v1/items/{itemId}/permissions",
            new { targets = to.Select(t => new { kind = t.Type, id = t.Id }), levelId = edit ? Editor : Viewer, notify = false }, ct);

    /// <summary>Only those who manage the item keep the access they have from above.</summary>
    public async Task StopInheritingAsync(string itemId, CancellationToken ct = default)
    {
        using var res = await Send(new HttpRequestMessage(HttpMethod.Post, $"api/v1/items/{itemId}/inheritance?copy=false"), ct);
    }

    public async Task RemoveShareAsync(Guid shareId, CancellationToken ct = default)
    {
        using var res = await Send(new HttpRequestMessage(HttpMethod.Delete, $"api/v1/shares/{shareId}"), ct);
    }

    public async Task<IReadOnlyList<Version>> VersionsAsync(string fileId, CancellationToken ct = default) =>
        await GetAsync<List<Version>>($"api/v1/files/{fileId}/versions", ct);

    /// <summary>The chosen version becomes the current one (a new version; nothing is lost).</summary>
    public Task<Version> RestoreVersionAsync(string fileId, Guid versionId, CancellationToken ct = default) =>
        SendAsync<Version>(HttpMethod.Post, $"api/v1/files/{fileId}/versions/{versionId}/restore", null, ct);

    /// <summary>Saves an older version somewhere (the API redirects to a short-lived signed URL).</summary>
    public Task DownloadVersionAsync(string fileId, Guid versionId, Stream destination, CancellationToken ct = default) =>
        DownloadAsync($"api/v1/sync/items/{fileId}/content?version={versionId}", destination, ct);

    private async Task DownloadAsync(string url, Stream destination, CancellationToken ct)
    {
        using var res = await Send(new HttpRequestMessage(HttpMethod.Get, url), ct);
        var location = res.Headers.Location ?? throw new RemoteTransientException(Tr("Máy chủ không trả về địa chỉ tải xuống."));
        using var content = await Send(new HttpRequestMessage(HttpMethod.Get, location.IsAbsoluteUri ? location : new Uri(http.BaseAddress!, location)), ct);
        await (await content.Content.ReadAsStreamAsync(ct)).CopyToAsync(destination, ct);
    }

    // ---------------------------------------------------------------- Personal Vault (OD-013): only with the tokens of its own sign-in

    public sealed record Vault(Guid? WorkspaceId, bool Open, DateTime? ExpiresAt);
    /// <param name="Type">"file" or "folder".</param>
    public sealed record VaultItem(Guid Id, string Type, string Name, long SizeBytes, DateTime CreatedAt, DateTime? UpdatedAt);

    public Task<Vault> VaultAsync(CancellationToken ct = default) => GetAsync<Vault>("api/v1/vault", ct);
    public Task<Vault> OpenVaultAsync(CancellationToken ct = default) => SendAsync<Vault>(HttpMethod.Post, "api/v1/vault/open", null, ct);
    public Task<Vault> ExtendVaultAsync(CancellationToken ct = default) => SendAsync<Vault>(HttpMethod.Post, "api/v1/vault/extend", null, ct);
    /// <summary>Closes it in this session only.</summary>
    public Task<Vault> LockVaultAsync(CancellationToken ct = default) => SendAsync<Vault>(HttpMethod.Post, "api/v1/vault/lock?here=true", null, ct);

    /// <summary>Everything in one folder of a workspace, folders first.</summary>
    public async Task<IReadOnlyList<VaultItem>> VaultItemsAsync(Guid workspaceId, Guid? folderId, CancellationToken ct = default)
    {
        var all = new List<VaultItem>();
        for (var page = 1; ; page++)
        {
            var part = await GetAsync<Paged<VaultItem>>($"api/v1/workspaces/{workspaceId}/items?page={page}&pageSize=200{(folderId is { } f ? $"&folderId={f}" : "")}", ct);
            all.AddRange(part.Items);
            if (part.Items.Count == 0 || all.Count >= part.Total) return [.. all.OrderBy(i => i.Type == "file").ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
    }

    public async Task CreateFolderAsync(Guid workspaceId, Guid? parentId, string name, CancellationToken ct = default) =>
        await SendAsync<JsonElement>(HttpMethod.Post, "api/v1/folders", new { workspaceId, parentId, name }, ct);

    public async Task DeleteItemAsync(string type, Guid id, CancellationToken ct = default) =>
        await SendAsync<JsonElement>(HttpMethod.Post, "api/v1/items/delete", new { items = new[] { new { type, id } } }, ct);

    public Task DownloadFileAsync(Guid fileId, Stream destination, CancellationToken ct = default) => DownloadAsync($"api/v1/files/{fileId}/content", destination, ct);

    /// <summary>GET /sync/policy: limits and options set by the administrator ("Cấu hình hệ thống" → Đồng bộ).</summary>
    public sealed record SyncPolicy(
        bool Enabled, long MaxFileSizeBytes, List<string> BlockedExtensions, List<Guid> OnlineOnlyWorkspaceIds, string MinClientVersion,
        bool ViewOnlyAsLink, int PollSeconds, int JournalRetentionDays, List<string>? UploadAllowedExtensions, long UploadMaxSizeBytes, string? WebBaseUrl);

    public Task<SyncPolicy> PolicyAsync(CancellationToken ct = default) => GetAsync<SyncPolicy>("api/v1/sync/policy", ct);

    public sealed record Ticket(Guid Id, string Code);

    /// <summary>"Gửi yêu cầu hỗ trợ" (#76): creates a support ticket; the diagnostic text goes in the content.</summary>
    public Task<Ticket> CreateTicketAsync(string title, string content, bool urgent, CancellationToken ct = default) =>
        SendAsync<Ticket>(HttpMethod.Post, "api/v1/tickets", new { title, content, priority = urgent ? "khan_cap" : "khong_khan_cap" }, ct);

    private async Task<T> GetAsync<T>(string url, CancellationToken ct)
    {
        using var res = await Send(new HttpRequestMessage(HttpMethod.Get, url), ct);
        return (await res.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body, CancellationToken ct)
    {
        var req = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body, options: Json) };
        using var res = await Send(req, ct);
        return (await res.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage req, CancellationToken ct)
    {
        HttpResponseMessage res;
        try { res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException ex) { throw new RemoteTransientException(Tr("Không kết nối được máy chủ BlueDrive."), ex); }
        finally { req.Dispose(); }
        if (res.IsSuccessStatusCode || (int)res.StatusCode is >= 300 and < 400) return res;
        var text = await res.Content.ReadAsStringAsync(ct);
        var status = (int)res.StatusCode;
        res.Dispose();
        string? detail = null, code = null;
        try
        {
            if (text.StartsWith('{'))
            {
                var problem = JsonDocument.Parse(text).RootElement;
                detail = problem.TryGetProperty("detail", out var d) ? d.GetString() : null;
                code = problem.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            }
        }
        catch (JsonException) { }
        throw status switch
        {
            401 => new SignInRequiredException(detail ?? Tr("Cần đăng nhập lại.")),
            404 => new RemoteNotFoundException(req.RequestUri?.ToString() ?? ""),
            >= 500 or 408 or 429 => new RemoteTransientException(detail ?? Tr($"Máy chủ tạm thời lỗi ({status}).")),
            _ => new RemotePermanentException(detail ?? Tr($"Máy chủ từ chối thao tác ({status})."), status, code),
        };
    }
}
