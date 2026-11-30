using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>
/// A BlueID that exists only in the tests, issuing exactly what the integration contract 1.18 says (docs/05 of BlueID): discovery, JWKS
/// (an RSA and an EC key), access tokens <c>typ at+jwt</c> RS256 with <c>aud</c> = the resource and <c>tid</c>/<c>lic</c>/<c>roles</c>/<c>scp</c>,
/// and a token endpoint for the BFF's authorization code (PKCE S256 checked, <c>private_key_jwt</c> client assertion checked).
/// Reached through <see cref="Handler"/>, which BlueDrive uses as its back channel to BlueID.
/// </summary>
public sealed class FakeBlueId
{
    public const string Issuer = "https://id.blue.test/";
    public const string Resource = "https://api.drive.blue.test";
    public const string ClientId = "bluedrive";
    public const string ClientKeyId = "bluedrive-test-1";
    /// <summary>The tenant the API under test serves, and another one.</summary>
    public static readonly string TenantA = "0b9f3c1e-0000-4000-8000-00000000000a", TenantB = "0b9f3c1e-0000-4000-8000-00000000000b";

    private readonly RSA _signing = RSA.Create(2048);
    private readonly ECDsa _ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private const string Kid = "blueid-test-rsa", EcKid = "blueid-test-ec";
    /// <summary>The product's client key: BlueDrive signs its client assertions with it; the fake checks them with the public half.</summary>
    public RSA ClientKey { get; } = RSA.Create(2048);
    private readonly Dictionary<string, PendingCode> _codes = [];
    private readonly Lock _gate = new();

    public HttpMessageHandler Handler => new FakeHandler(this);

    /// <summary>The directory of the served tenant (<see cref="TenantA"/>).</summary>
    public FakeBlueIdDirectory Directory { get; } = new();

    /// <summary>What BlueDrive asked of BlueID's internal API: <c>PUT /internal/v1/users/{sub}/legal-hold</c> (sub, body).</summary>
    public List<(Guid Sub, string Body)> LegalHoldRequests { get; } = [];
    /// <summary>Client credentials tokens handed to BlueDrive (resource, scope, token).</summary>
    public List<(string Resource, string Scope, string Token)> ClientTokens { get; } = [];

    public string ClientKeyPem() => ClientKey.ExportPkcs8PrivateKeyPem();

    /// <summary>An access token for BlueDrive as BlueID would issue it after sign-in (contract 5.3).</summary>
    public string AccessToken(Person p, DateTime? issuedAt = null, string? audience = null, string? tenant = null, string? sid = null)
    {
        var now = issuedAt ?? DateTime.UtcNow;
        return Sign("at+jwt", new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = audience ?? Resource, ["sub"] = p.Sub.ToString(), ["tid"] = tenant ?? p.Tenant, ["acct"] = p.Guest ? "guest" : "member",
            ["idtyp"] = "user", ["sid"] = sid ?? p.Sid, ["jti"] = Guid.NewGuid().ToString("N"), ["client_id"] = ClientId, ["scp"] = "drive.read drive.write",
            ["roles"] = p.Roles, ["lic"] = p.Licenses, ["name"] = p.Name, ["preferred_username"] = p.Upn, ["email"] = p.Upn, ["ver"] = "1.0",
            ["iat"] = Epoch(now), ["nbf"] = Epoch(now), ["exp"] = Epoch(now.AddMinutes(15)), ["auth_time"] = Epoch(now),
        });
    }

    /// <summary>
    /// A Security Event Token as BlueID pushes it (contract 7.1): <c>typ secevent+jwt</c>, one event <c>urn:blueid:event:{type}:v1</c>, the subject
    /// in <c>sub_id</c>, <c>bid_seq</c> per subject, <c>toe</c>. <paramref name="foreignKey"/>: signed by a key BlueID does not publish.
    /// </summary>
    public string SecurityEvent(string type, string subjectType, string subjectId, long seq, Dictionary<string, object>? payload = null, DateTimeOffset? toe = null,
        string? tenant = null, string? audience = null, string? jti = null, bool foreignKey = false)
    {
        var now = DateTimeOffset.UtcNow;
        var claims = new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = audience ?? Resource, ["iat"] = now.ToUnixTimeSeconds(), ["jti"] = jti ?? Guid.NewGuid().ToString(),
            ["toe"] = (toe ?? now).ToUnixTimeSeconds(), ["txn"] = Guid.NewGuid().ToString("N"),
            ["sub_id"] = new Dictionary<string, object> { ["format"] = "opaque", ["id"] = subjectId },
            ["tid"] = tenant ?? TenantA, ["bid_subject_type"] = subjectType, ["bid_seq"] = seq,
            ["events"] = new Dictionary<string, object> { [$"urn:blueid:event:{type}:v1"] = payload ?? new Dictionary<string, object>() },
        };
        return foreignKey ? SignWith(RSA.Create(2048), "someone-else", "secevent+jwt", claims) : Sign("secevent+jwt", claims);
    }

    /// <summary>A Back-Channel Logout token (contract 6): <c>aud</c> = client_id, <c>sid</c>, the logout event, no nonce.</summary>
    public string LogoutToken(Person p, string? sid = null, bool withNonce = false, bool withEvent = true)
    {
        var now = DateTimeOffset.UtcNow;
        var claims = new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = ClientId, ["iat"] = now.ToUnixTimeSeconds(), ["exp"] = now.AddMinutes(2).ToUnixTimeSeconds(), ["jti"] = Guid.NewGuid().ToString(),
            ["sub"] = p.Sub.ToString(), ["sid"] = sid ?? p.Sid, ["tid"] = p.Tenant,
        };
        if (withEvent) claims["events"] = new Dictionary<string, object> { ["http://schemas.openid.net/event/backchannel-logout"] = new Dictionary<string, object>() };
        if (withNonce) claims["nonce"] = "n";
        return Sign("logout+jwt", claims);
    }

    /// <summary>BlueID's question about a tenant (contract 7.7): <c>typ blueid-status+jwt</c>, <c>aud</c> = the resource, <c>tid</c>, under two minutes.</summary>
    public string StatusToken(string tid)
    {
        var now = DateTimeOffset.UtcNow;
        return Sign("blueid-status+jwt", new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = Resource, ["tid"] = tid, ["iat"] = now.ToUnixTimeSeconds(), ["nbf"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(1).ToUnixTimeSeconds(), ["jti"] = Guid.NewGuid().ToString(),
        });
    }

    /// <summary>
    /// A client credentials token of an application of the tenant (contract 5.3: <c>idtyp = app</c>, <c>sub</c> = its service principal,
    /// <c>roles</c> = app roles of the resource, no <c>acct</c>/<c>lic</c>/<c>sid</c>).
    /// </summary>
    public string AppToken(Guid servicePrincipal, string clientId, string[] roles, string? tenant = null)
    {
        var now = DateTime.UtcNow;
        return Sign("at+jwt", new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = Resource, ["sub"] = servicePrincipal.ToString(), ["tid"] = tenant ?? TenantA, ["idtyp"] = "app",
            ["client_id"] = clientId, ["azp"] = clientId, ["roles"] = roles, ["jti"] = Guid.NewGuid().ToString("N"), ["ver"] = "1.0",
            ["iat"] = Epoch(now), ["nbf"] = Epoch(now), ["exp"] = Epoch(now.AddMinutes(15)),
        });
    }

    /// <summary>A person of a tenant: a fresh <c>sub</c> each time (BlueID codes are opaque, compared whole).</summary>
    public sealed record Person(Guid Sub, string Tenant, string Name, string Upn, string[] Licenses, string[] Roles, bool Guest = false)
    {
        public string Sid { get; } = Guid.NewGuid().ToString("N");

        public static Person Member(string[]? licenses = null, string[]? roles = null, string? tenant = null)
        {
            var sub = Guid.NewGuid();
            var name = "Người dùng " + sub.ToString("N")[..6];
            return new Person(sub, tenant ?? TenantA, name, $"u{sub:N}"[..13] + "@acme.test", licenses ?? ["drive.standard"], roles ?? []);
        }
    }

    /// <summary>What the browser would do at BlueID: the person signs in, BlueID sends the code back to the redirect URI.</summary>
    public string Authorize(Uri authorizeUrl, Person who)
    {
        var q = System.Web.HttpUtility.ParseQueryString(authorizeUrl.Query);
        if (q["response_type"] != "code" || q["code_challenge_method"] != "S256" || string.IsNullOrEmpty(q["code_challenge"]))
            throw new InvalidOperationException("Authorization request without code + PKCE S256 (contract 4).");
        if (q["resource"] != Resource) throw new InvalidOperationException("Authorization request without resource (contract 3.2).");
        var code = Guid.NewGuid().ToString("N");
        lock (_gate) _codes[code] = new PendingCode(who, q["code_challenge"]!, q["nonce"], q["redirect_uri"]!);
        return code;
    }

    private string Token(Dictionary<string, string> form)
    {
        if (form.GetValueOrDefault("grant_type") == "client_credentials") return ClientCredentials(form);
        if (form.GetValueOrDefault("grant_type") != "authorization_code") throw new BadRequest("unsupported_grant_type");
        CheckClientAssertion(form.GetValueOrDefault("client_assertion_type"), form.GetValueOrDefault("client_assertion"));
        if (form.GetValueOrDefault("resource") != Resource) throw new BadRequest("invalid_target");
        PendingCode pending;
        lock (_gate)
        {
            if (!_codes.Remove(form.GetValueOrDefault("code") ?? "", out pending!)) throw new BadRequest("invalid_grant");
        }
        var verifier = form.GetValueOrDefault("code_verifier") ?? "";
        if (Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) != pending.Challenge) throw new BadRequest("invalid_grant");
        if (form.GetValueOrDefault("redirect_uri") != pending.RedirectUri) throw new BadRequest("invalid_grant");
        var now = DateTime.UtcNow;
        var p = pending.Who;
        var idClaims = new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = ClientId, ["sub"] = p.Sub.ToString(), ["tid"] = p.Tenant, ["acct"] = p.Guest ? "guest" : "member", ["sid"] = p.Sid,
            ["name"] = p.Name, ["preferred_username"] = p.Upn, ["email"] = p.Upn, ["email_verified"] = true, ["iat"] = Epoch(now), ["exp"] = Epoch(now.AddMinutes(15)),
            ["auth_time"] = Epoch(now), ["amr"] = new[] { "pwd" }, ["acr"] = "urn:blueid:acr:1fa", ["ver"] = "1.0",
        };
        if (pending.Nonce is { } nonce) idClaims["nonce"] = nonce;
        return JsonSerializer.Serialize(new
        {
            access_token = AccessToken(p, now), token_type = "Bearer", expires_in = 900, refresh_token = Guid.NewGuid().ToString("N"),
            id_token = Sign("JWT", idClaims), scope = "openid profile email offline_access drive.read drive.write",
        });
    }

    /// <summary>Client credentials of the product's confidential app (contract 10): BlueID's own APIs, <c>aud = {issuer}/directory</c>.</summary>
    private string ClientCredentials(Dictionary<string, string> form)
    {
        CheckClientAssertion(form.GetValueOrDefault("client_assertion_type"), form.GetValueOrDefault("client_assertion"));
        var resource = form.GetValueOrDefault("resource") ?? "";
        if (resource != Issuer + "directory") throw new BadRequest("invalid_target");
        var scope = form.GetValueOrDefault("scope") ?? "";
        var now = DateTime.UtcNow;
        var token = Sign("at+jwt", new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = resource, ["sub"] = ClientId, ["client_id"] = ClientId, ["idtyp"] = "app", ["scp"] = scope,
            ["iat"] = Epoch(now), ["exp"] = Epoch(now.AddMinutes(5)), ["jti"] = Guid.NewGuid().ToString("N"),
        });
        lock (_gate) ClientTokens.Add((resource, scope, token));
        return JsonSerializer.Serialize(new { access_token = token, token_type = "Bearer", expires_in = 300 });
    }

    private bool KnownClientToken(string? bearer, string scope)
    {
        lock (_gate) return ClientTokens.Any(t => t.Token == bearer && t.Scope.Split(' ').Contains(scope));
    }

    private void CheckClientAssertion(string? type, string? assertion)
    {
        if (type != "urn:ietf:params:oauth:client-assertion-type:jwt-bearer" || assertion is null) throw new BadRequest("invalid_client");
        var result = new JsonWebTokenHandler().ValidateTokenAsync(assertion, new TokenValidationParameters
        {
            ValidIssuer = ClientId, ValidAudience = Issuer, IssuerSigningKey = new RsaSecurityKey(ClientKey.ExportParameters(false)),
            ValidTypes = ["client-authentication+jwt"], ClockSkew = TimeSpan.FromSeconds(60),
        }).GetAwaiter().GetResult();
        if (!result.IsValid || !result.Claims.TryGetValue("sub", out var sub) || sub?.ToString() != ClientId) throw new BadRequest("invalid_client");
    }

    private string Sign(string typ, Dictionary<string, object> claims) => SignWith(_signing, Kid, typ, claims);

    private static string SignWith(RSA key, string kid, string typ, Dictionary<string, object> claims) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Claims = claims,
        TokenType = typ,
        SigningCredentials = new SigningCredentials(new RsaSecurityKey(key) { KeyId = kid }, SecurityAlgorithms.RsaSha256),
    });

    private string Discovery() => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["issuer"] = Issuer,
        ["authorization_endpoint"] = Issuer + "connect/authorize",
        ["token_endpoint"] = Issuer + "connect/token",
        ["end_session_endpoint"] = Issuer + "connect/logout",
        ["jwks_uri"] = Issuer + ".well-known/jwks.json",
        ["response_types_supported"] = new[] { "code" },
        ["subject_types_supported"] = new[] { "public" },
        ["id_token_signing_alg_values_supported"] = new[] { "RS256", "ES256" },
        ["code_challenge_methods_supported"] = new[] { "S256" },
        ["token_endpoint_auth_methods_supported"] = new[] { "private_key_jwt", "client_secret_basic", "none" },
        ["acr_values_supported"] = new[] { "urn:blueid:acr:1fa", "urn:blueid:acr:mfa", "urn:blueid:acr:phr" },
    });

    private string Jwks()
    {
        var rsa = _signing.ExportParameters(false);
        var ec = _ec.ExportParameters(false);
        return JsonSerializer.Serialize(new
        {
            keys = new object[]
            {
                new { kty = "RSA", use = "sig", alg = "RS256", kid = Kid, n = Base64UrlEncoder.Encode(rsa.Modulus!), e = Base64UrlEncoder.Encode(rsa.Exponent!) },
                new { kty = "EC", use = "sig", alg = "ES256", kid = EcKid, crv = "P-256", x = Base64UrlEncoder.Encode(ec.Q.X!), y = Base64UrlEncoder.Encode(ec.Q.Y!) },
            },
        });
    }

    private static long Epoch(DateTime t) => new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private sealed record PendingCode(Person Who, string Challenge, string? Nonce, string RedirectUri);

    private sealed class BadRequest(string error) : Exception(error);

    private sealed class FakeHandler(FakeBlueId id) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            try
            {
                return path switch
                {
                    "/.well-known/openid-configuration" or "/.well-known/oauth-authorization-server" => Json(id.Discovery()),
                    "/.well-known/jwks.json" => Json(id.Jwks()),
                    "/connect/token" when request.Method == HttpMethod.Post =>
                        Json(id.Token((await request.Content!.ReadAsStringAsync(ct)).Split('&').Select(p => p.Split('=', 2))
                            .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p.Length > 1 ? p[1] : "")))),
                    _ when request.Method == HttpMethod.Get && path.StartsWith("/directory/v1/", StringComparison.Ordinal) => Directory(request, path),
                    _ when request.Method == HttpMethod.Put && path.StartsWith("/internal/v1/users/", StringComparison.Ordinal)
                        && path.EndsWith("/legal-hold", StringComparison.Ordinal) => await LegalHold(request, path, ct),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound),
                };
            }
            catch (BadRequest e)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(JsonSerializer.Serialize(new { error = e.Message }), Encoding.UTF8, "application/json") };
            }
        }

        /// <summary>The directory API with an app token for the served tenant (client credentials with tenant=, contract 3.4).</summary>
        private HttpResponseMessage Directory(HttpRequestMessage request, string path)
        {
            if (!id.KnownClientToken(request.Headers.Authorization?.Parameter, "directory.delta")
                && !id.KnownClientToken(request.Headers.Authorization?.Parameter, "directory.read.all"))
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            var parts = path["/directory/v1/".Length..].Split('/');
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
            if (parts is [var kind, "delta"]) return id.Directory.Delta(kind, query["deltaToken"]);
            if (parts is ["users", var user]) return id.Directory.User(Uri.UnescapeDataString(user));
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private async Task<HttpResponseMessage> LegalHold(HttpRequestMessage request, string path, CancellationToken ct)
        {
            if (!id.KnownClientToken(request.Headers.Authorization?.Parameter, "internal.users.legal_hold")) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            var sub = Guid.Parse(path["/internal/v1/users/".Length..^"/legal-hold".Length]);
            var body = await request.Content!.ReadAsStringAsync(ct);
            lock (id._gate) id.LegalHoldRequests.Add((sub, body));
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

/// <summary>The API signing people in through the fake BlueID (Identity:Mode = blueid), on its own database.</summary>
public sealed class BlueIdApiFactory : ApiFactory
{
    public FakeBlueId BlueId { get; } = new();
    public RecordedEvents Recorded { get; } = new();

    protected override void ConfigureMore(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        var keyFile = Path.Combine(StorageRoot, "bluedrive.key.pem");
        Directory.CreateDirectory(StorageRoot);
        File.WriteAllText(keyFile, BlueId.ClientKeyPem());
        builder.UseSetting("Identity:Mode", "blueid");
        builder.UseSetting("BlueId:Issuer", FakeBlueId.Issuer);
        builder.UseSetting("BlueId:Resource", FakeBlueId.Resource);
        builder.UseSetting("BlueId:ClientId", FakeBlueId.ClientId);
        builder.UseSetting("BlueId:KeyFile", keyFile);
        builder.UseSetting("BlueId:KeyId", FakeBlueId.ClientKeyId);
        builder.UseSetting("BlueId:TenantId", FakeBlueId.TenantA);
        // The directory sync runs when a test (or an event) asks, not on a timer.
        builder.UseSetting("BlueId:DirectorySyncMinutes", "0");
        builder.ConfigureServices(services =>
        {
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, new BlueDrive.Api.Infrastructure.BlueIdBackchannel(BlueId.Handler));
            // A second event handler that records what the package hands to handlers (BlueIdPackageContractTests).
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, Recorded);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped<BlueID.AspNetCore.IBlueIdEventHandler, RecordingEventHandler>(services);
        });
    }

    /// <summary>A client calling the API with a BlueID access token (desktop, mobile).</summary>
    public HttpClient BearerClient(FakeBlueId.Person who, string? token = null)
    {
        var c = CreateClient();
        c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token ?? BlueId.AccessToken(who));
        return c;
    }
}

[Xunit.CollectionDefinition(Name)]
public sealed class BlueIdApiCollection : Xunit.ICollectionFixture<BlueIdApiFactory>
{
    public const string Name = "blueid-api";
}

/// <summary>What event handlers were given, and whether the revocation was already recorded at that moment.</summary>
public sealed class RecordedEvents
{
    public System.Collections.Concurrent.ConcurrentQueue<(BlueID.AspNetCore.BlueIdEvent Event, BlueID.AspNetCore.Revocation? RevokedBefore)> All { get; } = new();
    /// <summary>jti values whose first delivery makes the handler throw.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, bool> FailOnce { get; } = new();

    public IReadOnlyList<BlueID.AspNetCore.BlueIdEvent> Of(string jti) => All.Where(x => x.Event.Jti == jti).Select(x => x.Event).ToList();
}

public sealed class RecordingEventHandler(RecordedEvents recorded, BlueID.AspNetCore.IBlueIdRevocations revocations) : BlueID.AspNetCore.IBlueIdEventHandler
{
    public async Task HandleAsync(BlueID.AspNetCore.BlueIdEvent e, CancellationToken ct)
    {
        // The principal a token of this subject would give, issued a second before the event (sid = the subject id, for sessions).
        var claims = new List<System.Security.Claims.Claim> { new("tid", e.TenantId), new("iat", e.Toe.AddSeconds(-1).ToUnixTimeSeconds().ToString()) };
        if (e.SubjectType == "user") claims.Add(new("sub", e.SubjectId));
        if (e.Payload.ValueKind == System.Text.Json.JsonValueKind.Object && e.Payload.TryGetProperty("sessionIds", out var sids)
            && sids.ValueKind == System.Text.Json.JsonValueKind.Array && sids.GetArrayLength() > 0)
            claims.Add(new("sid", sids[0].GetString()!));
        var revoked = await revocations.CheckAsync(new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(claims)), ct);
        recorded.All.Enqueue((e, revoked));
        if (recorded.FailOnce.TryRemove(e.Jti, out _)) throw new InvalidOperationException("test: the handler fails once");
    }
}
