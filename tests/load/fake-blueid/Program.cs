// The test BlueID (tests/BlueDrive.FakeBlueId: discovery, JWKS, token endpoint, directory API — integration contract of BlueID) served over
// HTTPS for the load-test stack (deploy/docker-compose.perf.yml, docs/bao-cao-kiem-thu-tai.md). BlueDrive reaches it as https://id.blue.test/
// (network alias); a CA made at first start signs its certificate and is shared with BlueDrive (BlueId__CaFile), with the client key BlueDrive
// signs its assertions with (BlueId__KeyFile). Load tests get access tokens of the perf people from POST /perf/token (HTTP, 127.0.0.1 only);
// a browser signs in through the BFF after GET /perf/as?username=perfNNN (authorize answers at once, no sign-in page).
//   FAKE_BLUEID_SHARED  folder shared with the api/worker containers (default /shared)
//   PERF_USERS          perf people listed in the directory: perf000..perfNNN (default 300); perf000..perf003 hold Drive.Admin + Site.Admin
//   FAKE_BLUEID_TLS_PORT  HTTPS port (default 443; the issuer stays https://id.blue.test/)
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BlueDrive.Testing.BlueId;

var shared = Environment.GetEnvironmentVariable("FAKE_BLUEID_SHARED") ?? "/shared";
var users = int.TryParse(Environment.GetEnvironmentVariable("PERF_USERS"), out var n) ? n : 300;
Directory.CreateDirectory(shared);

// Keys and certificate are kept in the shared folder: a restart of this container keeps BlueDrive's trust, cached JWKS and tokens valid.
var id = new FakeBlueId(Rsa("signing.key.pem"), Ec("signing-ec.key.pem"), Rsa("client.key.pem"));
var backend = new HttpMessageInvoker(id.Handler);
var server = ServerCertificate();

// Everyone a load test signs in is in the directory: a full directory round never disables them.
var people = Enumerable.Range(0, users + 1).Select(PerfPerson).ToDictionary(p => p.Upn.Split('@')[0]);
foreach (var p in people.Values) id.Directory.PutUser(p);

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.ConfigureKestrel(k =>
{
    k.ListenAnyIP(int.TryParse(Environment.GetEnvironmentVariable("FAKE_BLUEID_TLS_PORT"), out var tls) ? tls : 443, l => l.UseHttps(server));
    k.ListenAnyIP(8080);
});
var app = builder.Build();

// Load tests only: an access token of a perf person, exactly as BlueID issues one after sign-in (contract 5.3).
app.MapPost("/perf/token", IResult (HttpContext ctx) =>
{
    if (ctx.Connection.LocalPort != 8080) return Results.NotFound();
    var name = ctx.Request.Query["username"].ToString();
    if (!people.TryGetValue(name, out var person)) return Results.NotFound();
    return Results.Json(new { access_token = id.AccessToken(person), token_type = "Bearer", expires_in = 900, sub = person.Sub });
});

// Browser load tests (t6): pick the perf person this browser signs in as, then /connect/authorize answers at once (no sign-in page).
app.MapGet("/perf/as", IResult (HttpContext ctx) =>
{
    var name = ctx.Request.Query["username"].ToString();
    if (!people.ContainsKey(name)) return Results.NotFound();
    ctx.Response.Cookies.Append("perf_user", name, new CookieOptions { Secure = true, HttpOnly = true, SameSite = SameSiteMode.None, Path = "/" });
    return Results.Text($"Đăng nhập BlueID giả với {name}.");
});
app.MapGet("/connect/authorize", IResult (HttpContext ctx) =>
{
    var name = ctx.Request.Query["login_hint"].FirstOrDefault() ?? ctx.Request.Cookies["perf_user"];
    if (name is null || !people.TryGetValue(name, out var person)) return Results.BadRequest("Gọi /perf/as?username=perfNNN trước.");
    var q = ctx.Request.Query;
    var code = id.Authorize(new Uri(new Uri(FakeBlueId.Issuer), "connect/authorize" + ctx.Request.QueryString), person);
    var redirect = q["redirect_uri"].ToString();
    if (q["response_mode"] == "form_post")
    {
        static string? e(string? text) => WebUtility.HtmlEncode(text);
        return Results.Content($"<!doctype html><form method=post action=\"{e(redirect)}\"><input type=hidden name=code value=\"{e(code)}\">" +
                               $"<input type=hidden name=state value=\"{e(q["state"])}\"></form><script>document.forms[0].submit()</script>", "text/html");
    }
    return Results.Redirect($"{redirect}{(redirect.Contains('?') ? '&' : '?')}code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(q["state"].ToString())}");
});

// Everything else is BlueID itself.
// "{**path}": the default fallback pattern skips paths with a file extension (/.well-known/jwks.json).
app.MapFallback("{**path}", async (HttpContext ctx) =>
{
    using var request = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), new Uri(new Uri(FakeBlueId.Issuer), ctx.Request.Path + ctx.Request.QueryString));
    if (ctx.Request.ContentLength > 0 || ctx.Request.Headers.TransferEncoding.Count > 0)
    {
        var body = new MemoryStream();
        await ctx.Request.Body.CopyToAsync(body);
        request.Content = new ByteArrayContent(body.ToArray());
        if (ctx.Request.ContentType is { } type) request.Content.Headers.TryAddWithoutValidation("Content-Type", type);
    }
    foreach (var (key, value) in ctx.Request.Headers)
        if (!key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase)) request.Headers.TryAddWithoutValidation(key, value.ToArray());
    using var response = await backend.SendAsync(request, ctx.RequestAborted);
    ctx.Response.StatusCode = (int)response.StatusCode;
    foreach (var (key, value) in response.Content.Headers) ctx.Response.Headers[key] = value.ToArray();
    ctx.Response.Headers.Remove("Content-Length");
    await response.Content.CopyToAsync(ctx.Response.Body);
});

app.Run();

static FakeBlueId.Person PerfPerson(int i)
{
    var name = "perf" + i.ToString("000");
    var sub = new Guid(MD5.HashData(System.Text.Encoding.UTF8.GetBytes("bluedrive-perf:" + name)));
    // perf000..perf003 administer (the perf seed gives perf001..perf003 the administrator role, which follows Drive.Admin of BlueID).
    string[] roles = i <= 3 ? ["Drive.Admin", "Site.Admin"] : [];
    return new FakeBlueId.Person(sub, FakeBlueId.TenantA, i == 0 ? "Quản trị đo tải" : $"Người dùng {name}", name + "@perf.test",
        ["drive.standard", "site.standard"], roles);
}

RSA Rsa(string file)
{
    var path = Path.Combine(shared, file);
    var key = RSA.Create(2048);
    if (File.Exists(path)) key.ImportFromPem(File.ReadAllText(path));
    else File.WriteAllText(path, key.ExportPkcs8PrivateKeyPem());
    return key;
}

ECDsa Ec(string file)
{
    var path = Path.Combine(shared, file);
    var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    if (File.Exists(path)) key.ImportFromPem(File.ReadAllText(path));
    else File.WriteAllText(path, key.ExportPkcs8PrivateKeyPem());
    return key;
}

/// <summary>The HTTPS certificate of id.blue.test and its CA (ca.crt, which BlueDrive trusts): made once, then read back.</summary>
X509Certificate2 ServerCertificate()
{
    var pfx = Path.Combine(shared, "server.pfx");
    if (File.Exists(pfx) && File.Exists(Path.Combine(shared, "ca.crt"))) return X509CertificateLoader.LoadPkcs12FromFile(pfx, null);
    using var caKey = RSA.Create(2048);
    var caRequest = new CertificateRequest("CN=BlueDrive perf BlueID CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
    caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
    var now = DateTimeOffset.UtcNow;
    using var ca = caRequest.CreateSelfSigned(now.AddDays(-1), now.AddYears(5));

    using var key = RSA.Create(2048);
    var request = new CertificateRequest("CN=id.blue.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var san = new SubjectAlternativeNameBuilder();
    san.AddDnsName("id.blue.test");
    san.AddDnsName("localhost");
    san.AddIpAddress(IPAddress.Loopback);
    request.CertificateExtensions.Add(san.Build());
    request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
    using var issued = request.Create(ca, now.AddDays(-1), now.AddYears(2), RandomNumberGenerator.GetBytes(16));
    var bytes = issued.CopyWithPrivateKey(key).Export(X509ContentType.Pkcs12);
    File.WriteAllBytes(pfx, bytes);
    // Written last: its presence means the folder is complete (the container's health check waits for it).
    File.WriteAllText(Path.Combine(shared, "ca.crt"), ca.ExportCertificatePem());
    return X509CertificateLoader.LoadPkcs12(bytes, null);
}
