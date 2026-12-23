using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;
using BlueDrive.Application.Features.CloudImport;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>Google Drive v3, Dropbox v2 and Box 2.0 in memory, as documented (SP-307): their sign-in, paging, headers and error shapes.</summary>
public sealed class FakeClouds : IDisposable
{
    public sealed class Node
    {
        public required string Id { get; init; }
        public string? Parent { get; init; }
        public required string Name { get; init; }
        public bool Folder { get; init; }
        public byte[] Content { get; set; } = [];
        public DateTime Modified { get; set; } = new(2021, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        /// <summary>Google: document, form, shortcut…</summary>
        public string? GoogleKind { get; init; }
        /// <summary>Dropbox: the shared folder's id.</summary>
        public string? SharedId { get; init; }
        /// <summary>Box: somebody else's.</summary>
        public string? Owner { get; init; }
        public bool Blocked { get; init; }
    }

    public const string Admin = "admin@old.test", Secret = "app-secret", Refresh = "refresh-1", App = "app-1", Enterprise = "777";
    private readonly RSA _key = RSA.Create(2048);
    /// <summary>Trees by "google:lan@old.test", "dropbox:team:9"….</summary>
    public ConcurrentDictionary<string, List<Node>> Trees { get; } = new();
    public ConcurrentDictionary<string, string> Shared { get; } = new();
    /// <summary>Answers "too many requests" to that many calls.</summary>
    public int Busy;
    /// <summary>Ids whose next download breaks off half way.</summary>
    public ConcurrentDictionary<string, bool> Breaks { get; } = new();
    public ConcurrentQueue<string> Ranges { get; } = new();
    public ConcurrentQueue<string> Downloads { get; } = new();

    public string ServiceAccountJson => JsonSerializer.Serialize(new
    {
        type = "service_account", client_email = "mover@old.iam.gserviceaccount.com", private_key = _key.ExportPkcs8PrivateKeyPem(), token_uri = "https://evil.example/token",
    });

    public CloudCredential Credential(string provider) => provider switch
    {
        "google" => new CloudCredential(ServiceAccountJson, Admin),
        "dropbox" => new CloudCredential(null, Admin, App, Secret, Refresh),
        _ => new CloudCredential(null, null, App, Secret, null, Enterprise),
    };

    public HttpMessageHandler CreateHandler() => new Handler(this);
    public void Dispose() => _key.Dispose();

    private sealed class Handler(FakeClouds c) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
            var url = r.RequestUri!;
            var query = HttpUtility.ParseQueryString(url.Query);
            if (r.Method == HttpMethod.Post && url.AbsoluteUri is "https://oauth2.googleapis.com/token" or "https://api.dropboxapi.com/oauth2/token" or "https://api.box.com/oauth2/token")
                return Token(url.Host, HttpUtility.ParseQueryString(body));
            if (Interlocked.Decrement(ref c.Busy) >= 0)
            {
                var busy = url.Host == "www.googleapis.com" ? GoogleError(403, "userRateLimitExceeded", "Rate limit") : Json(429, new JsonObject { ["message"] = "Too many" });
                busy.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
                return busy;
            }
            var token = r.Headers.Authorization?.Parameter ?? "";
            return url.Host switch
            {
                "www.googleapis.com" when token.StartsWith("google:") => Google(r, url.AbsolutePath["/drive/v3".Length..], query, token["google:".Length..]),
                "api.dropboxapi.com" or "content.dropboxapi.com" when token == "dropbox" => Dropbox(r, url, body),
                "api.box.com" when token == "box" => Box(r, url.AbsolutePath["/2.0".Length..], query),
                _ => Json(401, new JsonObject { ["message"] = $"No token for {url.Host}" }),
            };
        }

        private HttpResponseMessage Token(string host, System.Collections.Specialized.NameValueCollection form)
        {
            string? token = null;
            if (host == "oauth2.googleapis.com" && form["grant_type"] == "urn:ietf:params:oauth:grant-type:jwt-bearer")
            {
                var parts = form["assertion"]!.Split('.');
                static byte[] B(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight((s.Length + 3) / 4 * 4, '='));
                var claims = JsonNode.Parse(B(parts[1]))!;
                if (!c._key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), B(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                    || (string?)claims["aud"] != "https://oauth2.googleapis.com/token" || (string?)claims["scope"] != "https://www.googleapis.com/auth/drive.readonly")
                    return Json(400, new JsonObject { ["error"] = "invalid_scope", ["error_description"] = "Bad assertion" });
                var sub = (string)claims["sub"]!;
                if (sub != Admin && !c.Trees.ContainsKey($"google:{sub}")) return Json(400, new JsonObject { ["error"] = "invalid_grant", ["error_description"] = "Invalid email or User ID" });
                token = $"google:{sub}";
            }
            else if (host == "api.dropboxapi.com" && form["grant_type"] == "refresh_token" && form["refresh_token"] == Refresh && form["client_id"] == App && form["client_secret"] == Secret) token = "dropbox";
            else if (host == "api.box.com" && form["grant_type"] == "client_credentials" && form["client_secret"] == Secret && form["box_subject_type"] == "enterprise" && form["box_subject_id"] == Enterprise) token = "box";
            return token is null ? Json(400, new JsonObject { ["error"] = "invalid_grant", ["error_description"] = "Wrong credential" })
                : Json(200, new JsonObject { ["access_token"] = token, ["expires_in"] = 3600, ["token_type"] = "bearer" });
        }

        private HttpResponseMessage Google(HttpRequestMessage r, string path, System.Collections.Specialized.NameValueCollection q, string person)
        {
            if (path == "/drives")
                return Json(200, new JsonObject { ["drives"] = new JsonArray([.. c.Shared.Where(s => s.Key.StartsWith("google:")).Select(s => new JsonObject { ["id"] = s.Key[7..], ["name"] = s.Value })]) });
            if (path == "/files/root") return Json(200, new JsonObject { ["id"] = $"root-{person}" });
            if (path == "/files")
            {
                var shared = q["corpora"] == "drive";
                if (shared ? q["includeItemsFromAllDrives"] != "true" || q["supportsAllDrives"] != "true" : q["q"] != "trashed = false and 'me' in owners") return GoogleError(400, "invalid", "Bad query");
                var root = shared ? q["driveId"]! : $"root-{person}";
                // Children before their folders, and one item a page: neither may matter.
                var all = c.Trees[$"google:{(shared ? q["driveId"] : person)}"].AsEnumerable().Reverse().ToList();
                var at = int.Parse(q["pageToken"] ?? "0");
                var page = new JsonObject { ["files"] = new JsonArray([.. all.Skip(at).Take(1).Select(n => GoogleFile(n, root))]) };
                if (at + 1 < all.Count) page["nextPageToken"] = (at + 1).ToString();
                return Json(200, page);
            }
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var node = c.Trees.Where(t => t.Key.StartsWith("google:")).SelectMany(t => t.Value).First(n => n.Id == parts[1]);
            if (parts.Length == 3)
                return node.Content.Length > 1000 ? GoogleError(403, "exportSizeLimitExceeded", "This file is too large to be exported.")
                    : q["mimeType"]!.EndsWith("wordprocessingml.document") ? Content(r, node, exact: false) : GoogleError(400, "badRequest", "Bad type");
            return q["alt"] == "media" ? Content(r, node) : GoogleError(400, "badRequest", "No metadata asked");
        }

        private static JsonObject GoogleFile(Node n, string root)
        {
            var o = new JsonObject
            {
                ["id"] = n.Id, ["name"] = n.Name, ["parents"] = new JsonArray(n.Parent ?? root), ["modifiedTime"] = n.Modified.ToString("O"), ["createdTime"] = n.Modified.AddDays(-1).ToString("O"),
                ["mimeType"] = n.Folder ? "application/vnd.google-apps.folder" : n.GoogleKind is { } k ? $"application/vnd.google-apps.{k}" : "text/plain",
                ["capabilities"] = new JsonObject { ["canDownload"] = !n.Blocked },
            };
            if (!n.Folder && n.GoogleKind is null)
            {
                o["size"] = n.Content.Length.ToString();
                o["md5Checksum"] = Convert.ToHexStringLower(MD5.HashData(n.Content));
            }
            return o;
        }

        private HttpResponseMessage Dropbox(HttpRequestMessage r, Uri url, string body)
        {
            string? Header(string name) => r.Headers.TryGetValues(name, out var v) ? v.Single() : null;
            var json = body.Length > 0 ? JsonNode.Parse(body)! : new JsonObject();
            switch (url.AbsolutePath)
            {
                case "/2/team/members/get_info_v2":
                    var email = (string)json["members"]![0]!["email"]!;
                    return Json(200, new JsonObject
                    {
                        ["members_info"] = new JsonArray(email == Admin || c.Trees.ContainsKey($"dropbox:{email}")
                            ? new JsonObject { [".tag"] = "member_info", ["profile"] = new JsonObject { ["team_member_id"] = $"dbmid:{email}", ["email"] = email } }
                            : new JsonObject { [".tag"] = "id_not_found", ["id_not_found"] = email }),
                    });
                case "/2/team/namespaces/list":
                    return Json(200, new JsonObject
                    {
                        ["has_more"] = false, ["cursor"] = "n",
                        ["namespaces"] = new JsonArray([.. c.Shared.Where(s => s.Key.StartsWith("dropbox:")).Select(s => new JsonObject
                            { ["namespace_id"] = s.Key[8..], ["name"] = s.Value, ["namespace_type"] = new JsonObject { [".tag"] = "team_folder" } }),
                            new JsonObject { ["namespace_id"] = "1", ["name"] = "Root", ["namespace_type"] = new JsonObject { [".tag"] = "team_member_folder" } }]),
                    });
            }
            var key = Header("Dropbox-API-Select-User") is { } user ? $"dropbox:{user["dbmid:".Length..]}"
                : Header("Dropbox-API-Select-Admin") == $"dbmid:{Admin}" && Header("Dropbox-API-Path-Root") is { } root ? $"dropbox:{JsonNode.Parse(root)!["namespace_id"]}" : null;
            if (key is null || !c.Trees.TryGetValue(key, out var tree)) return Json(400, new JsonObject { ["error_summary"] = "invalid_select_user/" });
            if (url.AbsolutePath == "/2/files/download")
            {
                var arg = Header("Dropbox-API-Arg")!;
                return Content(r, tree.First(n => n.Id == (string)JsonNode.Parse(arg)!["path"]!), ranges: false);
            }
            string PathOf(Node n) => (n.Parent is null ? "" : PathOf(tree.First(p => p.Id == n.Parent))) + "/" + n.Name;
            var at = url.AbsolutePath.EndsWith("/continue") ? int.Parse((string)json["cursor"]!) : 0;
            return Json(200, new JsonObject
            {
                ["cursor"] = (at + 1).ToString(), ["has_more"] = at + 1 < tree.Count,
                ["entries"] = new JsonArray([.. tree.Skip(at).Take(1).Select(n =>
                {
                    var o = new JsonObject { [".tag"] = n.Folder ? "folder" : "file", ["id"] = n.Id, ["name"] = n.Name, ["path_lower"] = PathOf(n).ToLowerInvariant(), ["path_display"] = PathOf(n) };
                    if (n.SharedId is not null) o["sharing_info"] = new JsonObject { ["shared_folder_id"] = n.SharedId };
                    if (n.Folder) return o;
                    o["size"] = n.Content.Length;
                    o["rev"] = "r";
                    o["client_modified"] = n.Modified.ToString("yyyy-MM-ddTHH:mm:ssZ");
                    o["is_downloadable"] = !n.Blocked;
                    // content-hash as documented: SHA-256 of the SHA-256 of each block of 4 MB.
                    o["content_hash"] = Convert.ToHexStringLower(SHA256.HashData([.. n.Content.Chunk(4 * 1024 * 1024).SelectMany(SHA256.HashData)]));
                    return o;
                })]),
            });
        }

        private HttpResponseMessage Box(HttpRequestMessage r, string path, System.Collections.Specialized.NameValueCollection q)
        {
            if (path == "/users")
                return Json(200, new JsonObject
                {
                    ["entries"] = new JsonArray([.. c.Trees.Keys.Where(k => k.StartsWith("box:") && k[4..].StartsWith(q["filter_term"] ?? "")).Select(k => new JsonObject { ["id"] = $"u-{k[4..]}", ["login"] = k[4..] })]),
                });
            var person = r.Headers.TryGetValues("As-User", out var v) ? v.Single()["u-".Length..] : "";
            if (!c.Trees.TryGetValue($"box:{person}", out var tree)) return Json(403, new JsonObject { ["code"] = "forbidden", ["message"] = "No user" });
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts[0] == "files") return Content(r, tree.First(n => n.Id == parts[1] && !n.Folder));
            var all = tree.Where(n => (n.Parent ?? "0") == parts[1]).ToList();
            var at = int.Parse(q["marker"] ?? "0");
            return Json(200, new JsonObject
            {
                ["next_marker"] = at + 1 < all.Count ? (at + 1).ToString() : null,
                ["entries"] = new JsonArray([.. all.Skip(at).Take(1).Select(n => new JsonObject
                {
                    ["id"] = n.Id, ["type"] = n.Folder ? "folder" : "file", ["name"] = n.Name, ["size"] = n.Content.Length, ["etag"] = "0", ["sha1"] = n.Folder ? null : Convert.ToHexStringLower(SHA1.HashData(n.Content)),
                    ["content_modified_at"] = n.Modified.ToString("yyyy-MM-ddTHH:mm:sszzz"), ["owned_by"] = new JsonObject { ["id"] = $"u-{n.Owner ?? person}", ["login"] = n.Owner ?? person },
                })]),
            });
        }

        private HttpResponseMessage Content(HttpRequestMessage r, Node node, bool exact = true, bool ranges = true)
        {
            c.Downloads.Enqueue(node.Id);
            var from = (int)(r.Headers.Range?.Ranges.Single().From ?? 0);
            if (from > 0) c.Ranges.Enqueue($"{node.Id}:{from}");
            var bytes = ranges ? node.Content[from..] : node.Content;
            Stream stream = new MemoryStream(bytes);
            if (c.Breaks.TryRemove(node.Id, out _)) stream = new Broken(bytes[..(bytes.Length / 2)]);
            var response = new HttpResponseMessage(ranges && from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(stream) };
            if (!exact) response.Headers.TransferEncodingChunked = true;
            return response;
        }

        private static HttpResponseMessage GoogleError(int status, string reason, string message) => Json(status, new JsonObject
        {
            ["error"] = new JsonObject { ["code"] = status, ["message"] = message, ["errors"] = new JsonArray(new JsonObject { ["domain"] = "usageLimits", ["reason"] = reason, ["message"] = message }) },
        });

        private static HttpResponseMessage Json(int status, JsonObject body) =>
            new((HttpStatusCode)status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    private sealed class Broken(byte[] half) : MemoryStream(half)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            Position < Length ? base.ReadAsync(buffer, ct) : throw new IOException("Connection reset");
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    }
}
