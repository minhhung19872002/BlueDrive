using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>
/// An in-memory Microsoft Graph v1.0 for the Microsoft 365 migration tests, shaped like the documentation (docs/chuyen-tu-microsoft365.md, sources):
/// client-credentials token endpoint, Sites.Selected access per site, paging by <c>@odata.nextLink</c>, drive delta with <c>@odata.deltaLink</c>
/// and 410 resync, <c>/content</c> as a 302 to a short-lived URL that honours <c>Range</c>, versions, list items, pages with canvasLayout,
/// permissions, users; throttling on demand (429/503 with or without <c>Retry-After</c>). Only in tests.
/// </summary>
public sealed class FakeGraph
{
    public const string GraphRoot = "https://graph.test/v1.0", LoginRoot = "https://login.test", DownloadRoot = "https://download.test";

    private readonly ConcurrentDictionary<string, Tenant> _tenants = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (Tenant Tenant, Item Item, Version? Version)> _downloads = new();
    private readonly ConcurrentQueue<(int Status, int? RetryAfter)> _faults = new();
    private int _sequence;
    private int _dropDownloads, _expireDownloads;

    /// <summary>The next <paramref name="count"/> ranged downloads stop half way (the connection drops).</summary>
    public void DropDownloads(int count) => Interlocked.Add(ref _dropDownloads, count);

    /// <summary>The next <paramref name="count"/> downloads find their URL expired (401), as Graph's short-lived URLs do.</summary>
    public void ExpireDownloads(int count) => Interlocked.Add(ref _expireDownloads, count);

    /// <summary>Items per page of every collection (small, so paging is exercised).</summary>
    public int PageSize { get; set; } = 3;
    public ConcurrentBag<string> UserAgents { get; } = [];
    public int Requests;

    public Tenant AddTenant(string domain = "contoso")
    {
        var t = new Tenant(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), $"secret-{Guid.NewGuid():N}", $"{domain}{Random.Shared.Next(1000, 9999)}.sharepoint.com", this);
        _tenants[t.DirectoryId] = t;
        return t;
    }

    /// <summary>The next <paramref name="count"/> Graph calls are refused with <paramref name="status"/>.</summary>
    public void Throttle(int count, int? retryAfterSeconds = 1, int status = 429)
    {
        for (var i = 0; i < count; i++) _faults.Enqueue((status, retryAfterSeconds));
    }

    internal int NextSequence() => Interlocked.Increment(ref _sequence);

    public HttpMessageHandler CreateHandler() => new Handler(this);

    /// <summary>A permission as Graph returns it on SharePoint: <paramref name="kind"/> is user, siteUser, group or siteGroup.</summary>
    public static JsonObject Permission(string role, string kind, string name, string? email = null) => new()
    {
        ["id"] = Guid.NewGuid().ToString("N"), ["roles"] = new JsonArray(role),
        ["grantedToV2"] = new JsonObject { [kind] = new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["displayName"] = name, ["email"] = email } },
    };

    public static JsonObject SharingLink() => new()
    {
        ["id"] = Guid.NewGuid().ToString("N"), ["roles"] = new JsonArray("read"), ["link"] = new JsonObject { ["scope"] = "anonymous", ["type"] = "view", ["webUrl"] = "https://contoso.test/:f:/x" },
    };

    public sealed class Tenant(string directoryId, string clientId, string secret, string host, FakeGraph graph)
    {
        public string DirectoryId { get; } = directoryId;
        public string ClientId { get; } = clientId;
        public string Secret { get; } = secret;
        public string Host { get; } = host;
        /// <summary>Public certificates uploaded to the application (Certificates &amp; secrets): client assertions they sign are accepted.</summary>
        public List<X509Certificate2> Certificates { get; } = [];
        public List<Site> Sites { get; } = [];
        public List<User> Users { get; } = [];
        /// <summary>Application permissions granted with admin consent.</summary>
        public bool UserReadAll { get; set; } = true;
        public bool FilesReadAll { get; set; } = true;
        public bool SitesReadAll { get; set; }
        /// <summary>The app has the fullcontrol role on the sites (decision Q2): it can read who has access.</summary>
        public bool CanReadPermissions { get; set; } = true;
        internal FakeGraph Graph { get; } = graph;

        public Site AddSite(string path, string title, bool granted = true)
        {
            var site = new Site($"{Host},{Guid.NewGuid()},{Guid.NewGuid()}", path, title, $"https://{Host}{path}", this) { Granted = granted };
            site.AddDrive("Documents");
            Sites.Add(site);
            return site;
        }

        public User AddUser(string upn, string? mail = null, string? name = null)
        {
            var u = new User(Guid.NewGuid().ToString(), upn, mail ?? upn, name ?? upn.Split('@')[0], new Drive($"b!{Guid.NewGuid():N}", "OneDrive", this));
            Users.Add(u);
            return u;
        }
    }

    public sealed class Site(string id, string path, string title, string webUrl, Tenant tenant)
    {
        public string Id { get; } = id;
        public string Path { get; } = path;
        public string Title { get; } = title;
        public string WebUrl { get; } = webUrl;
        /// <summary>Sites.Selected: the application was given a role on this site.</summary>
        public bool Granted { get; set; }
        public List<Drive> Drives { get; } = [];
        public List<GraphList> Lists { get; } = [];
        public List<JsonObject> Pages { get; } = [];

        public Drive AddDrive(string name)
        {
            var d = new Drive($"b!{Guid.NewGuid():N}", name, tenant);
            Drives.Add(d);
            return d;
        }

        public GraphList AddList(string name, string template = "genericList", bool hidden = false, bool system = false)
        {
            var l = new GraphList(Guid.NewGuid().ToString(), name, template, hidden, system);
            Lists.Add(l);
            return l;
        }

        /// <summary>A modern page or news post (<paramref name="news"/>), with the canvasLayout Graph returns.</summary>
        public JsonObject AddPage(string title, bool news = false, JsonObject? canvasLayout = null, string? name = null, bool published = true, string? description = null)
        {
            var p = new JsonObject
            {
                ["@odata.type"] = "#microsoft.graph.sitePage", ["id"] = Guid.NewGuid().ToString(), ["name"] = name ?? $"{title}.aspx", ["title"] = title,
                ["description"] = description, ["eTag"] = "\"1\"", ["lastModifiedDateTime"] = "2025-06-01T00:00:00Z",
                ["promotionKind"] = news ? "newsPost" : "page", ["publishingState"] = new JsonObject { ["level"] = published ? "published" : "checkout" },
                ["canvasLayout"] = canvasLayout ?? new JsonObject { ["horizontalSections"] = new JsonArray() },
            };
            Pages.Add(p);
            return p;
        }
    }

    public sealed record GraphList(string Id, string Name, string Template, bool Hidden, bool System)
    {
        public List<JsonObject> Items { get; } = [];
        /// <summary>Column definitions as Graph returns them; Title and a few built-ins are there from the start.</summary>
        public List<JsonObject> Columns { get; } =
        [
            new() { ["id"] = "fa564e0f-0c70-4ab9-b863-0177e6ddd247", ["name"] = "Title", ["displayName"] = "Title", ["required"] = true, ["text"] = new JsonObject() },
            new() { ["id"] = "1d22ea11-1e32-424e-89ab-9fedbadb6ce1", ["name"] = "ID", ["displayName"] = "ID", ["readOnly"] = true, ["number"] = new JsonObject() },
            new() { ["id"] = "c042a256-787d-4a6f-8a8a-cf6ab767f12d", ["name"] = "ContentType", ["displayName"] = "Content Type", ["text"] = new JsonObject() },
            new() { ["id"] = "28cf69c5-fa48-462a-b5cd-27b6f9d2bd5f", ["name"] = "Modified", ["displayName"] = "Modified", ["readOnly"] = true, ["dateTime"] = new JsonObject() },
            new() { ["id"] = "67df98f4-9dec-48ff-a553-29bece9c5bf4", ["name"] = "Attachments", ["displayName"] = "Attachments", ["boolean"] = new JsonObject() },
            new() { ["id"] = "82642ec8-ef9b-478f-acf9-31f7d45fbc31", ["name"] = "LinkTitle", ["displayName"] = "Title", ["readOnly"] = true, ["text"] = new JsonObject() },
        ];
        private int _next;

        /// <summary>A column; <paramref name="facet"/> is the type facet (e.g. "number", "choice") with its settings.</summary>
        public JsonObject AddColumn(string name, string facet, JsonObject? settings = null, string? displayName = null, bool required = false, bool unique = false, bool hidden = false)
        {
            var c = new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString(), ["name"] = name, ["displayName"] = displayName ?? name, ["required"] = required, ["enforceUniqueValues"] = unique,
                ["indexed"] = unique, ["hidden"] = hidden, [facet] = settings ?? new JsonObject(),
            };
            Columns.Add(c);
            return c;
        }

        public JsonObject AddItem(JsonObject fields, DateTime? created = null, string? createdByEmail = null)
        {
            var id = (++_next).ToString();
            var at = (created ?? new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc)).ToString("O");
            fields["id"] = id;
            var item = new JsonObject
            {
                ["id"] = id, ["eTag"] = $"\"{Id},1\"", ["createdDateTime"] = at, ["lastModifiedDateTime"] = at, ["fields"] = fields,
                ["createdBy"] = new JsonObject { ["user"] = new JsonObject { ["displayName"] = "Someone", ["email"] = createdByEmail } },
            };
            Items.Add(item);
            return item;
        }

        /// <summary>Changes some fields of an item (its eTag moves on).</summary>
        public void Change(JsonObject item, JsonObject fields)
        {
            foreach (var (k, v) in fields) item["fields"]![k] = v?.DeepClone();
            var version = int.Parse(item["eTag"]!.GetValue<string>().Split(',')[1].TrimEnd('"')) + 1;
            item["eTag"] = $"\"{Id},{version}\"";
            item["lastModifiedDateTime"] = DateTime.UtcNow.ToString("O");
        }
    }

    public sealed record User(string Id, string Upn, string Mail, string DisplayName, Drive Drive);

    public sealed class Version(string id, byte[] content, DateTime modified, string by)
    {
        public string Id { get; } = id;
        public byte[] Content { get; } = content;
        public DateTime Modified { get; } = modified;
        public string By { get; } = by;
    }

    public sealed class Item(string id, string name, Item? parent, bool folder)
    {
        public string Id { get; } = id;
        public string Name { get; set; } = name;
        public Item? Parent { get; set; } = parent;
        public bool IsFolder { get; } = folder;
        public byte[] Content { get; set; } = [];
        public List<Version> Versions { get; } = [];
        public bool Deleted { get; set; }
        public int Sequence { get; set; }
        public DateTime Modified { get; set; } = DateTime.UtcNow;
        public string ModifiedBy { get; set; } = "";
        public string CTag => $"\"c:{{{Id}}},{Sequence}\"";
        /// <summary>Graph reports a wrong QuickXorHash for this file (a corrupted transfer, from BlueDrive's point of view).</summary>
        public bool WrongHash { get; set; }
        /// <summary>The file's list item fields (library columns).</summary>
        public JsonObject Fields { get; } = [];
        /// <summary>Permissions as Graph lists them on SharePoint (inherited ones included, no inheritedFrom); null: the parent's.</summary>
        public List<JsonObject>? Permissions { get; set; }

        public List<JsonObject> EffectivePermissions => Permissions ?? Parent?.EffectivePermissions ?? [];
    }

    public sealed class Drive(string id, string name, Tenant tenant)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public Item Root { get; } = new($"root-{Guid.NewGuid():N}", "root", null, true);
        /// <summary>The library's columns (its list), built-ins included.</summary>
        public List<JsonObject> Columns { get; } =
        [
            new() { ["id"] = "fa564e0f-0c70-4ab9-b863-0177e6ddd247", ["name"] = "Title", ["displayName"] = "Title", ["text"] = new JsonObject() },
            new() { ["id"] = "8553196d-ec8d-4564-9861-3dbe931050c8", ["name"] = "FileLeafRef", ["displayName"] = "Name", ["text"] = new JsonObject() },
            new() { ["id"] = "6a6a3b7b-3a5e-4b5b-9f64-4c1c3c1d2e7f", ["name"] = "_ExtendedDescription", ["displayName"] = "Description", ["text"] = new JsonObject { ["allowMultipleLines"] = true } },
            new() { ["id"] = "8c06beca-0777-48f7-91c7-6da68bc07b69", ["name"] = "Created", ["displayName"] = "Created", ["readOnly"] = true, ["dateTime"] = new JsonObject() },
            new() { ["id"] = "c042a256-787d-4a6f-8a8a-cf6ab767f12d", ["name"] = "ContentType", ["displayName"] = "Content Type", ["text"] = new JsonObject() },
        ];

        public JsonObject AddColumn(string name, string facet, JsonObject? settings = null, string? displayName = null)
        {
            var c = new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["name"] = name, ["displayName"] = displayName ?? name, [facet] = settings ?? new JsonObject() };
            Columns.Add(c);
            return c;
        }
        public List<Item> Items { get; } = [];
        /// <summary>Delta tokens older than this answer 410 (resync).</summary>
        public int ExpiredBefore { get; set; }

        public Item Folder(string name, Item? parent = null)
        {
            var f = new Item(Guid.NewGuid().ToString("N")[..16], name, parent ?? Root, true) { Sequence = tenant.Graph.NextSequence() };
            Items.Add(f);
            return f;
        }

        public Item File(string name, byte[] content, Item? parent = null, DateTime? modified = null, string by = "")
        {
            var f = new Item(Guid.NewGuid().ToString("N")[..16], name, parent ?? Root, false)
            {
                Content = content, Sequence = tenant.Graph.NextSequence(), Modified = modified ?? DateTime.UtcNow, ModifiedBy = by,
            };
            Items.Add(f);
            return f;
        }

        public void Change(Item item, byte[] content)
        {
            item.Versions.Add(new Version($"{item.Versions.Count + 1}.0", item.Content, item.Modified, item.ModifiedBy));
            item.Content = content;
            item.Modified = DateTime.UtcNow;
            item.Sequence = tenant.Graph.NextSequence();
        }

        public void Delete(Item item)
        {
            item.Deleted = true;
            item.Sequence = tenant.Graph.NextSequence();
        }
    }

    private sealed class Handler(FakeGraph graph) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref graph.Requests);
            var url = request.RequestUri!;
            if (request.Headers.UserAgent.Count > 0) graph.UserAgents.Add(request.Headers.UserAgent.ToString());
            if (url.AbsoluteUri.StartsWith(LoginRoot, StringComparison.Ordinal)) return await TokenAsync(request, ct);
            if (url.AbsoluteUri.StartsWith(DownloadRoot, StringComparison.Ordinal)) return Download(request);
            if (graph._faults.TryDequeue(out var fault))
            {
                var r = Error((HttpStatusCode)fault.Status, fault.Status == 429 ? "TooManyRequests" : "serviceNotAvailable", "Throttled.");
                if (fault.RetryAfter is { } s) r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(s));
                return r;
            }
            var token = request.Headers.Authorization?.Parameter;
            if (token is null || !graph._tenants.TryGetValue(token.Split(':')[0], out var tenant) || token != $"{tenant.DirectoryId}:{tenant.ClientId}")
                return Error(HttpStatusCode.Unauthorized, "InvalidAuthenticationToken", "Access token is empty or invalid.");
            return Route(tenant, url);
        }

        private async Task<HttpResponseMessage> TokenAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var directory = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[0];
            var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(ct));
            if (!graph._tenants.TryGetValue(directory, out var t))
                return Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "invalid_request", ["error_description"] = $"AADSTS90002: Tenant '{directory}' not found.\r\nTrace ID: x" });
            if (form["client_id"] != t.ClientId || form["grant_type"] != "client_credentials" || form["scope"] != "https://graph.microsoft.com/.default")
                return Json(HttpStatusCode.Unauthorized, new JsonObject { ["error"] = "invalid_client", ["error_description"] = "AADSTS700016: Application not found.\r\nTrace ID: x" });
            if (form["client_assertion"] is { } assertion)
            {
                if (form["client_assertion_type"] != "urn:ietf:params:oauth:client-assertion-type:jwt-bearer" || form["client_secret"] is not null
                    || !AssertionValid(t, assertion, request.RequestUri!.GetLeftPart(UriPartial.Path)))
                    return Json(HttpStatusCode.Unauthorized, new JsonObject { ["error"] = "invalid_client", ["error_description"] = "AADSTS700027: Client assertion failed signature validation.\r\nTrace ID: x" });
            }
            else if (form["client_secret"] != t.Secret)
                return Json(HttpStatusCode.Unauthorized, new JsonObject { ["error"] = "invalid_client", ["error_description"] = "AADSTS7000215: Invalid client secret provided.\r\nTrace ID: x" });
            return Json(HttpStatusCode.OK, new JsonObject { ["token_type"] = "Bearer", ["expires_in"] = 3599, ["access_token"] = $"{t.DirectoryId}:{t.ClientId}" });
        }

        /// <summary>
        /// As Entra checks a client assertion: RS256 by an uploaded certificate named by <c>x5t#S256</c>, audience the token endpoint, issuer and
        /// subject the client, in time, certificate not expired.
        /// </summary>
        private static bool AssertionValid(Tenant t, string assertion, string tokenEndpoint)
        {
            var parts = assertion.Split('.');
            if (parts.Length != 3) return false;
            static byte[] FromBase64Url(string v) => Convert.FromBase64String(v.Replace('-', '+').Replace('_', '/').PadRight(v.Length + (4 - v.Length % 4) % 4, '='));
            static string Thumb(X509Certificate2 c) => Convert.ToBase64String(SHA256.HashData(c.RawData)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var header = JsonNode.Parse(FromBase64Url(parts[0]))!;
            var claims = JsonNode.Parse(FromBase64Url(parts[1]))!;
            if ((string?)header["alg"] != "RS256") return false;
            var cert = t.Certificates.FirstOrDefault(c => Thumb(c) == (string?)header["x5t#S256"]);
            if (cert is null || cert.NotAfter.ToUniversalTime() <= DateTime.UtcNow) return false;
            using var key = cert.GetRSAPublicKey()!;
            if (!key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), FromBase64Url(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                return false;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return (string?)claims["aud"] == tokenEndpoint && (string?)claims["iss"] == t.ClientId && (string?)claims["sub"] == t.ClientId
                && (long?)claims["nbf"] <= now + 300 && (long?)claims["exp"] > now;
        }

        private HttpResponseMessage Download(HttpRequestMessage request)
        {
            var key = request.RequestUri!.AbsolutePath.Trim('/');
            if (!graph._downloads.TryGetValue(key, out var d)) return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (request.Headers.Authorization is not null) return new HttpResponseMessage(HttpStatusCode.BadRequest); // the URL carries its own authorization
            if (Interlocked.Decrement(ref graph._expireDownloads) >= 0)
            {
                graph._downloads.TryRemove(key, out _);
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }
            Interlocked.Exchange(ref graph._expireDownloads, Math.Max(0, graph._expireDownloads));
            var bytes = d.Version?.Content ?? d.Item.Content;
            var range = request.Headers.Range?.Ranges.FirstOrDefault();
            if (range is null) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            var from = range.From ?? 0;
            var to = Math.Min(range.To ?? bytes.Length - 1, bytes.Length - 1);
            if (from >= bytes.Length) return new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable);
            var slice = bytes[(int)from..(int)(to + 1)];
            if (Interlocked.Decrement(ref graph._dropDownloads) >= 0) slice = slice[..(slice.Length / 2)]; // the connection drops half way
            else Interlocked.Exchange(ref graph._dropDownloads, Math.Max(0, graph._dropDownloads));
            var r = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(slice) };
            r.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, to, bytes.Length);
            return r;
        }

        private HttpResponseMessage Route(Tenant t, Uri url)
        {
            var path = Uri.UnescapeDataString(url.AbsolutePath);
            if (!path.StartsWith("/v1.0/", StringComparison.Ordinal)) return Error(HttpStatusCode.BadRequest, "BadRequest", "Only v1.0.");
            path = path["/v1.0".Length..];
            var query = HttpUtility.ParseQueryString(url.Query);
            var skip = int.TryParse(query["$skiptoken"], out var s) ? s : 0;
            // /sites/{host}:/{server-relative path}: the site by its address.
            if (path.StartsWith("/sites/", StringComparison.Ordinal) && path.IndexOf(":/", StringComparison.Ordinal) is var colon and > 0)
                path = $"/sites/{path[7..colon]}:{path[(colon + 1)..].TrimEnd('/').Replace('/', '|')}";
            var seg = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Replace('|', '/')).ToArray();

            if (path == "/users")
                return t.UserReadAll ? Page(url, t.Users.Select(u => new JsonObject { ["id"] = u.Id, ["userPrincipalName"] = u.Upn, ["mail"] = u.Mail, ["displayName"] = u.DisplayName }), skip)
                    : Forbidden();
            if (seg.Length == 3 && seg[0] == "users" && seg[2] == "drive")
            {
                if (!t.FilesReadAll) return Forbidden();
                var u = t.Users.FirstOrDefault(x => x.Upn.Equals(seg[1], StringComparison.OrdinalIgnoreCase) || x.Id == seg[1]);
                return u is null ? Error(HttpStatusCode.NotFound, "itemNotFound", "User not found.") : Json(HttpStatusCode.OK, new JsonObject { ["id"] = u.Drive.Id, ["name"] = "OneDrive" });
            }
            if (seg.Length == 2 && seg[0] == "users")
            {
                if (!t.UserReadAll) return Forbidden();
                var u = t.Users.FirstOrDefault(x => x.Upn.Equals(seg[1], StringComparison.OrdinalIgnoreCase) || x.Id == seg[1]);
                return u is null ? Error(HttpStatusCode.NotFound, "Request_ResourceNotFound", "User not found.")
                    : Json(HttpStatusCode.OK, new JsonObject { ["id"] = u.Id, ["userPrincipalName"] = u.Upn, ["mail"] = u.Mail });
            }
            if (path == "/sites/getAllSites")
                return t.SitesReadAll ? Page(url, t.Sites.Select(x => new JsonObject { ["id"] = x.Id, ["webUrl"] = x.WebUrl, ["displayName"] = x.Title }), skip) : Forbidden();
            if (seg.Length >= 2 && seg[0] == "sites")
            {
                var site = FindSite(t, seg[1]);
                if (site is null) return Error(HttpStatusCode.NotFound, "itemNotFound", "Site not found.");
                if (!site.Granted && !t.SitesReadAll) return Forbidden();
                if (seg.Length == 2) return Json(HttpStatusCode.OK, new JsonObject { ["id"] = site.Id, ["webUrl"] = site.WebUrl, ["displayName"] = site.Title });
                switch (seg[2])
                {
                    case "drives" when seg.Length == 3:
                        return Page(url, site.Drives.Select(d => new JsonObject { ["id"] = d.Id, ["name"] = d.Name }), skip);
                    case "lists" when seg.Length == 3:
                        var lists = site.Drives.Select(d => new JsonObject { ["id"] = $"lib-{d.Id}", ["displayName"] = d.Name, ["list"] = new JsonObject { ["template"] = "documentLibrary", ["hidden"] = false } })
                            .Concat(site.Lists.Select(l =>
                            {
                                var o = new JsonObject { ["id"] = l.Id, ["displayName"] = l.Name, ["description"] = "", ["list"] = new JsonObject { ["template"] = l.Template, ["hidden"] = l.Hidden } };
                                if (l.System) o["system"] = new JsonObject();
                                return o;
                            }));
                        return Page(url, lists, skip);
                    case "lists" when seg.Length == 5 && seg[4] is "items" or "columns":
                        var list = site.Lists.FirstOrDefault(l => l.Id == seg[3] || l.Name.Equals(seg[3], StringComparison.OrdinalIgnoreCase));
                        if (list is null) return Error(HttpStatusCode.NotFound, "itemNotFound", "List not found.");
                        return Page(url, (seg[4] == "items" ? list.Items : list.Columns).Select(i => (JsonObject)i.DeepClone()), skip);
                    case "drive" when seg.Length == 3:
                        return site.Drives.Count == 0 ? Error(HttpStatusCode.NotFound, "itemNotFound", "No drive.") : Json(HttpStatusCode.OK, new JsonObject { ["id"] = site.Drives[0].Id, ["name"] = site.Drives[0].Name });
                    case "pages" when seg.Length == 4 && seg[3] == "microsoft.graph.sitePage":
                        // Listed without their canvas, as Graph does.
                        return Page(url, site.Pages.Select(p =>
                        {
                            var copy = (JsonObject)p.DeepClone();
                            copy.Remove("canvasLayout");
                            return copy;
                        }), skip);
                    case "pages" when seg.Length == 5 && seg[4] == "microsoft.graph.sitePage":
                        var one = site.Pages.FirstOrDefault(p => p["id"]!.GetValue<string>() == seg[3]);
                        return one is null ? Error(HttpStatusCode.NotFound, "itemNotFound", "Page not found.") : Json(HttpStatusCode.OK, (JsonObject)one.DeepClone());
                }
            }
            if (seg.Length >= 2 && seg[0] == "drives")
            {
                var drive = FindDrive(t, seg[1]);
                if (drive is null) return Error(HttpStatusCode.NotFound, "itemNotFound", "Drive not found.");
                if (seg.Length == 4 && seg[2] == "root" && seg[3] == "delta") return Delta(url, drive, query["token"], skip);
                if (seg.Length == 4 && seg[2] == "list" && seg[3] == "columns") return Page(url, drive.Columns.Select(c => (JsonObject)c.DeepClone()), skip);
                if (seg.Length >= 5 && seg[2] == "items")
                {
                    var item = drive.Root.Id == seg[3] ? drive.Root : drive.Items.FirstOrDefault(i => i.Id == seg[3] && !i.Deleted);
                    if (item is null) return Error(HttpStatusCode.NotFound, "itemNotFound", "Item not found.");
                    if (seg[4] == "listItem" && seg.Length == 5)
                    {
                        var fields = (JsonObject)item.Fields.DeepClone();
                        fields["FileLeafRef"] = item.Name;
                        return Json(HttpStatusCode.OK, new JsonObject { ["id"] = item.Id, ["fields"] = fields });
                    }
                    if (seg[4] == "permissions" && seg.Length == 5)
                        return t.CanReadPermissions ? Page(url, item.EffectivePermissions.Select(x => (JsonObject)x.DeepClone()), skip) : Forbidden();
                    if (seg[4] == "content") return Redirect(t, item, null);
                    if (seg[4] == "versions" && seg.Length == 5)
                        return Page(url, Enumerable.Reverse(item.Versions.Append(new Version($"{item.Versions.Count + 1}.0", item.Content, item.Modified, item.ModifiedBy)))
                            .Select(v => new JsonObject
                            {
                                ["id"] = v.Id, ["lastModifiedDateTime"] = v.Modified.ToString("O"), ["size"] = v.Content.Length,
                                ["lastModifiedBy"] = new JsonObject { ["user"] = new JsonObject { ["displayName"] = v.By } },
                            }), skip);
                    if (seg[4] == "versions" && seg.Length == 7 && seg[6] == "content")
                    {
                        var version = item.Versions.FirstOrDefault(v => v.Id == seg[5]);
                        return version is null ? Error(HttpStatusCode.NotFound, "itemNotFound", "Version not found.") : Redirect(t, item, version);
                    }
                }
            }
            return Error(HttpStatusCode.BadRequest, "invalidRequest", $"The fake does not serve {path}.");
        }

        private HttpResponseMessage Redirect(Tenant t, Item item, Version? version)
        {
            var key = Guid.NewGuid().ToString("N");
            graph._downloads[key] = (t, item, version);
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri($"{DownloadRoot}/{key}");
            return r;
        }

        /// <summary>Drive delta: everything (root first) without a token; changes after the token's sequence with one; 410 for an expired token.</summary>
        private HttpResponseMessage Delta(Uri url, Drive drive, string? token, int skip)
        {
            int? since = token is null ? null : int.TryParse(token, out var n) ? n : -1;
            if (since is { } v && (v < 0 || v < drive.ExpiredBefore))
            {
                var gone = Error(HttpStatusCode.Gone, "resyncRequired", "Resync required.");
                gone.Headers.Location = new Uri($"{GraphRoot}/drives/{drive.Id}/root/delta");
                return gone;
            }
            var items = new List<JsonObject>();
            if (since is null) items.Add(new JsonObject { ["id"] = drive.Root.Id, ["name"] = "root", ["root"] = new JsonObject(), ["folder"] = new JsonObject() });
            items.AddRange(drive.Items.Where(i => since is null ? !i.Deleted : i.Sequence > since).OrderBy(i => i.Sequence).Select(i => ItemJson(drive, i)));
            var latest = drive.Items.Count == 0 ? 0 : drive.Items.Max(i => i.Sequence);
            return Page(url, items, skip, $"{GraphRoot}/drives/{drive.Id}/root/delta?token={latest}");
        }

        private static JsonObject ItemJson(Drive drive, Item i)
        {
            if (i.Deleted) return new JsonObject { ["id"] = i.Id, ["deleted"] = new JsonObject { ["state"] = "deleted" }, ["parentReference"] = new JsonObject { ["driveId"] = drive.Id } };
            var o = new JsonObject
            {
                ["id"] = i.Id, ["name"] = i.Name, ["cTag"] = i.CTag, ["eTag"] = i.CTag, ["lastModifiedDateTime"] = i.Modified.ToString("O"),
                ["lastModifiedBy"] = new JsonObject { ["user"] = new JsonObject { ["displayName"] = i.ModifiedBy } },
                ["parentReference"] = new JsonObject { ["driveId"] = drive.Id, ["id"] = (i.Parent ?? drive.Root).Id },
            };
            if (i.IsFolder) o["folder"] = new JsonObject { ["childCount"] = drive.Items.Count(c => c.Parent == i && !c.Deleted) };
            else
            {
                o["size"] = i.Content.Length;
                var hash = BlueDrive.Application.Features.M365.QuickXorHash.Of(i.Content);
                o["file"] = new JsonObject { ["hashes"] = new JsonObject { ["quickXorHash"] = i.WrongHash ? Convert.ToBase64String(new byte[20]) : hash } };
            }
            return o;
        }

        private static Site? FindSite(Tenant t, string key)
        {
            // /sites/{host}:{path} (the ':' starts the server-relative path), /sites/{host}, /sites/{id}.
            if (key.Contains(':') && !key.Contains(','))
            {
                var parts = key.Split(':', 2);
                return parts[0].Equals(t.Host, StringComparison.OrdinalIgnoreCase) ? t.Sites.FirstOrDefault(x => x.Path.Equals(parts[1], StringComparison.OrdinalIgnoreCase)) : null;
            }
            return t.Sites.FirstOrDefault(x => x.Id == key || (key == t.Host && x.Path == "/"));
        }

        private static Drive? FindDrive(Tenant t, string id) =>
            t.Sites.SelectMany(s => s.Drives).Concat(t.Users.Select(u => u.Drive)).FirstOrDefault(d => d.Id == id);

        private HttpResponseMessage Page(Uri url, IEnumerable<JsonObject> all, int skip, string? deltaLink = null)
        {
            var list = all.ToList();
            var page = new JsonObject { ["value"] = new JsonArray(list.Skip(skip).Take(graph.PageSize).Select(x => (JsonNode)x).ToArray()) };
            if (skip + graph.PageSize < list.Count)
            {
                var q = HttpUtility.ParseQueryString(url.Query);
                q["$skiptoken"] = (skip + graph.PageSize).ToString();
                page["@odata.nextLink"] = $"{url.GetLeftPart(UriPartial.Path)}?{q}";
            }
            else if (deltaLink is not null) page["@odata.deltaLink"] = deltaLink;
            return Json(HttpStatusCode.OK, page);
        }

        private static HttpResponseMessage Forbidden() => Error(HttpStatusCode.Forbidden, "accessDenied", "Either scp or roles claim need to be present in the token.");

        private static HttpResponseMessage Error(HttpStatusCode status, string code, string message) =>
            Json(status, new JsonObject { ["error"] = new JsonObject { ["code"] = code, ["message"] = message } });

        private static HttpResponseMessage Json(HttpStatusCode status, JsonNode body) =>
            new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    }
}
