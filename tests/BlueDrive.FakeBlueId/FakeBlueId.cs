using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BlueDrive.Testing.BlueId;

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
    /// <summary>BlueAdmin's resource identifier and address (custom app tiles, BlueAdmin contract 2.5; served by this fake too).</summary>
    public const string AdminResource = "https://admin.blue.test", AdminUrl = "https://admin.blue.test";
    /// <summary>The tenant the API under test serves, and another one.</summary>
    public static readonly string TenantA = "0b9f3c1e-0000-4000-8000-00000000000a", TenantB = "0b9f3c1e-0000-4000-8000-00000000000b";

    private readonly RSA _signing;
    private readonly ECDsa _ec;
    private const string Kid = "blueid-test-rsa", EcKid = "blueid-test-ec";
    /// <summary>The product's client key: BlueDrive signs its client assertions with it; the fake checks them with the public half.</summary>
    public RSA ClientKey { get; }

    /// <summary>Fresh keys (tests).</summary>
    public FakeBlueId() : this(RSA.Create(2048), ECDsa.Create(ECCurve.NamedCurves.nistP256), RSA.Create(2048))
    {
    }

    /// <summary>Given keys: a server that keeps its keys across restarts (tests/load/fake-blueid), so tokens and JWKS stay valid.</summary>
    public FakeBlueId(RSA signing, ECDsa ec, RSA clientKey)
    {
        _signing = signing;
        _ec = ec;
        ClientKey = clientKey;
    }
    private readonly Dictionary<string, PendingCode> _codes = [];
    private readonly Lock _gate = new();

    public HttpMessageHandler Handler => new FakeHandler(this);

    /// <summary>The directory of the served tenant (<see cref="TenantA"/>).</summary>
    public FakeBlueIdDirectory Directory { get; } = new();

    /// <summary>What <c>GET /internal/v1/tenants</c> lists: tenant id → status (nothing unless a test says so).</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, string> TenantStates { get; } = new();
    /// <summary>The short names in that list (contract 1.80): tenant id → name now, names before.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, (string Slug, string[] Former)> TenantSlugs { get; } = new();

    /// <summary>What BlueDrive asked of BlueID's internal API: <c>PUT /internal/v1/users/{sub}/legal-hold</c> (sub, body).</summary>
    public List<(Guid Sub, string Body)> LegalHoldRequests { get; } = [];
    /// <summary>BlueAdmin's custom app tiles per tenant, as <c>GET /api/launcher/tiles</c> returns them (id, name, url, description, iconUrl).</summary>
    public Dictionary<string, object[]> LauncherTiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>BlueAdmin's messages per person and language, as <c>GET /api/launcher/messages</c> returns them.</summary>
    public Dictionary<(string Sub, string Locale), object[]> OrgMessages { get; } = [];
    /// <summary>What was reported about messages: (sub, message, body).</summary>
    public List<(string Sub, string Id, string Body)> OrgMessageEvents { get; } = [];
    /// <summary>BlueAdmin does not answer (500).</summary>
    public bool AdminDown { get; set; }
    /// <summary>Token Exchanges BlueDrive made (resource, scope).</summary>
    public List<(string Resource, string Scope)> Exchanges { get; } = [];
    /// <summary>Client credentials tokens handed to BlueDrive (resource, scope, token).</summary>
    public List<(string Resource, string Scope, string Token)> ClientTokens { get; } = [];

    /// <summary>The tenant each client token was asked for (contract 3.4, <c>tenant=</c>); none = the served tenant.</summary>
    private readonly Dictionary<string, string> _tokenTenants = [];

    /// <summary>
    /// The directories of the other tenants: each lists the people given a token in it, nothing else (units and groups are
    /// <see cref="TenantA"/>'s, in <see cref="Directory"/>).
    /// </summary>
    private readonly Dictionary<string, FakeBlueIdDirectory> _otherDirectories = new(StringComparer.OrdinalIgnoreCase);

    public FakeBlueIdDirectory DirectoryOf(string? tenant)
    {
        if (tenant is null || string.Equals(tenant, TenantA, StringComparison.OrdinalIgnoreCase)) return Directory;
        lock (_gate) return _otherDirectories.TryGetValue(tenant, out var d) ? d : _otherDirectories[tenant] = new FakeBlueIdDirectory();
    }

    /// <summary>Values of <c>acr</c> (contract 5.3.1): one step, two steps.</summary>
    public const string OneStep = "urn:blueid:acr:1fa";
    public const string TwoStep = "urn:blueid:acr:mfa";

    public string ClientKeyPem() => ClientKey.ExportPkcs8PrivateKeyPem();

    /// <summary>An access token for BlueDrive as BlueID would issue it after sign-in (contract 5.3).</summary>
    /// <paramref name="scope"/>: the granted scopes (<c>scp</c>), e.g. <c>drive.admin</c> for the token BlueAdmin gets (contract 1.23 section 3.5);
    /// <paramref name="adminRoles"/>: <c>bid_admin_roles</c> (1.22); <paramref name="act"/>: the <c>act</c> claim of a support session (5.3).
    public string AccessToken(Person p, DateTime? issuedAt = null, string? audience = null, string? tenant = null, string? sid = null,
        string? scope = null, string[]? adminRoles = null, object? act = null,
        string acr = OneStep, DateTime? authTime = null)
    {
        // Each tenant's directory lists everyone given a token in it (a full round would otherwise disable the people of other tests).
        DirectoryOf(tenant ?? p.Tenant).EnsureUser(p);
        var now = issuedAt ?? DateTime.UtcNow;
        var claims = Claims();
        if (scope is not null) claims["scp"] = scope;
        if (adminRoles is not null) claims["bid_admin_roles"] = adminRoles;
        if (act is not null) claims["act"] = act;
        if (p.ManagedDevice is { } managed) claims["managed_device"] = managed;
        return Sign("at+jwt", claims);

        Dictionary<string, object> Claims() => new()
        {
            ["iss"] = Issuer, ["aud"] = audience ?? Resource, ["sub"] = p.Sub.ToString(), ["tid"] = tenant ?? p.Tenant, ["acct"] = p.Guest ? "guest" : "member",
            ["idtyp"] = "user", ["sid"] = sid ?? p.Sid, ["jti"] = Guid.NewGuid().ToString("N"), ["client_id"] = ClientId, ["scp"] = "drive.read drive.write",
            ["roles"] = p.Roles, ["lic"] = p.Licenses, ["name"] = p.Name, ["preferred_username"] = p.Upn, ["email"] = p.Upn, ["ver"] = "1.0",
            ["iat"] = Epoch(now), ["nbf"] = Epoch(now), ["exp"] = Epoch(now.AddMinutes(15)), ["auth_time"] = Epoch(authTime ?? now),
            ["acr"] = acr,
        };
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
    public sealed record Person(Guid Sub, string Tenant, string Name, string Upn, string[] Licenses, string[] Roles, bool Guest = false, bool? ManagedDevice = null)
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
        lock (_gate) _codes[code] = new PendingCode(who, q["code_challenge"]!, q["nonce"], q["redirect_uri"]!,
            q["acr_values"] == TwoStep ? TwoStep : OneStep, q["max_age"] == "0" ? Guid.NewGuid().ToString("N") : who.Sid);
        return code;
    }

    private string Token(Dictionary<string, string> form)
    {
        if (form.GetValueOrDefault("grant_type") == "client_credentials") return ClientCredentials(form);
        if (form.GetValueOrDefault("grant_type") == "urn:ietf:params:oauth:grant-type:token-exchange") return Exchange(form);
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
            ["iss"] = Issuer, ["aud"] = ClientId, ["sub"] = p.Sub.ToString(), ["tid"] = p.Tenant, ["acct"] = p.Guest ? "guest" : "member", ["sid"] = pending.Sid,
            ["name"] = p.Name, ["preferred_username"] = p.Upn, ["email"] = p.Upn, ["email_verified"] = true, ["iat"] = Epoch(now), ["exp"] = Epoch(now.AddMinutes(15)),
            ["auth_time"] = Epoch(now), ["amr"] = pending.Acr == TwoStep ? new[] { "pwd", "otp", "mfa" } : new[] { "pwd" }, ["acr"] = pending.Acr, ["ver"] = "1.0",
        };
        if (p.ManagedDevice is { } managed) idClaims["managed_device"] = managed;
        if (pending.Nonce is { } nonce) idClaims["nonce"] = nonce;
        return JsonSerializer.Serialize(new
        {
            access_token = AccessToken(p, now, sid: pending.Sid, acr: pending.Acr), token_type = "Bearer", expires_in = 900, refresh_token = Guid.NewGuid().ToString("N"),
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
        lock (_gate)
        {
            ClientTokens.Add((resource, scope, token));
            if (form.GetValueOrDefault("tenant") is { Length: > 0 } tenant) _tokenTenants[token] = tenant;
        }
        return JsonSerializer.Serialize(new { access_token = token, token_type = "Bearer", expires_in = 300 });
    }

    /// <summary>
    /// Token Exchange (contract 9) as BlueID 1.38 allows it without a platform rule: a member's BlueDrive token for BlueAdmin's
    /// <c>launcher.read</c> (section 3.5); a guest's → <c>invalid_grant</c>; any other target or scope → <c>invalid_target</c>/<c>invalid_scope</c>.
    /// </summary>
    private string Exchange(Dictionary<string, string> form)
    {
        CheckClientAssertion(form.GetValueOrDefault("client_assertion_type"), form.GetValueOrDefault("client_assertion"));
        if (form.GetValueOrDefault("subject_token_type") != "urn:ietf:params:oauth:token-type:access_token") throw new BadRequest("invalid_request");
        var subject = Validate(form.GetValueOrDefault("subject_token"), Resource) ?? throw new BadRequest("invalid_grant");
        if (subject.GetValueOrDefault("idtyp")?.ToString() != "user") throw new BadRequest("invalid_grant");
        var resource = form.GetValueOrDefault("resource") ?? "";
        if (resource != AdminResource) throw new BadRequest("invalid_target");
        var scope = form.GetValueOrDefault("scope") is { Length: > 0 } asked ? asked : "launcher.read";
        if (scope != "launcher.read") throw new BadRequest("invalid_scope");
        if (subject.GetValueOrDefault("acct")?.ToString() == "guest") throw new BadRequest("invalid_grant");
        lock (_gate) Exchanges.Add((resource, scope));
        var now = DateTime.UtcNow;
        var token = Sign("at+jwt", new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = resource, ["sub"] = subject["sub"].ToString()!, ["tid"] = subject["tid"].ToString()!, ["acct"] = "member",
            ["idtyp"] = "user", ["scp"] = scope, ["client_id"] = ClientId, ["act"] = new Dictionary<string, object> { ["sub"] = ClientId, ["client_id"] = ClientId },
            ["iat"] = Epoch(now), ["nbf"] = Epoch(now), ["exp"] = Epoch(now.AddMinutes(5)), ["jti"] = Guid.NewGuid().ToString("N"),
        });
        return JsonSerializer.Serialize(new { access_token = token, issued_token_type = "urn:ietf:params:oauth:token-type:access_token", token_type = "Bearer", expires_in = 300 });
    }

    /// <summary>The claims of a token this fake signed for <paramref name="audience"/> and still valid; null otherwise.</summary>
    private Dictionary<string, object>? Validate(string? token, string audience)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var result = new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = Issuer, ValidAudience = audience, IssuerSigningKey = new RsaSecurityKey(_signing.ExportParameters(false)), ClockSkew = TimeSpan.FromSeconds(30),
        }).GetAwaiter().GetResult();
        return result.IsValid ? new Dictionary<string, object>(result.Claims) : null;
    }

    /// <summary>Events waiting to be fetched (<c>POST /events/v1/poll</c>, contract 7.4): jti → SET, gone once acknowledged.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, string> Undelivered { get; } = new();

    private string Poll(string body)
    {
        using var asked = JsonDocument.Parse(body);
        if (asked.RootElement.TryGetProperty("ack", out var ack) && ack.ValueKind == JsonValueKind.Array)
            foreach (var jti in ack.EnumerateArray()) Undelivered.TryRemove(jti.GetString()!, out _);
        return JsonSerializer.Serialize(new { sets = Undelivered.ToDictionary(), moreAvailable = false });
    }

    private string ServedTenants() => JsonSerializer.Serialize(new
    {
        data = new
        {
            items = TenantStates.Select(t => new
            {
                id = t.Key, name = "T", status = t.Value, defaultLocale = "vi", defaultTimeZone = "Asia/Ho_Chi_Minh", dataRegion = "vn",
                slug = TenantSlugs.TryGetValue(t.Key, out var name) ? name.Slug : null, formerSlugs = name.Former ?? [],
                subscriptions = new[] { new { sku = "drive.standard", seats = 10, validFrom = "2026-01-01T00:00:00Z", validTo = (string?)null, trial = false, limits = new { } } },
            }),
            nextCursor = (string?)null,
        },
    });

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

    private sealed record PendingCode(Person Who, string Challenge, string? Nonce, string RedirectUri, string Acr, string Sid);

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
                    "/api/launcher/tiles" or "/api/launcher/messages" when request.Method == HttpMethod.Get => await Launcher(request, path, ct),
                    _ when request.Method == HttpMethod.Post && path.StartsWith("/api/launcher/messages/", StringComparison.Ordinal) => await Launcher(request, path, ct),
                    _ when request.Method == HttpMethod.Put && path.StartsWith("/internal/v1/users/", StringComparison.Ordinal)
                        && path.EndsWith("/legal-hold", StringComparison.Ordinal) => await LegalHold(request, path, ct),
                    "/events/v1/poll" when request.Method == HttpMethod.Post => id.KnownClientToken(request.Headers.Authorization?.Parameter, "events.poll")
                        ? Json(id.Poll(await request.Content!.ReadAsStringAsync(ct)))
                        : new HttpResponseMessage(HttpStatusCode.Unauthorized),
                    "/internal/v1/tenants" when request.Method == HttpMethod.Get => id.KnownClientToken(request.Headers.Authorization?.Parameter, "internal.tenants.read")
                        ? Json(id.ServedTenants())
                        : new HttpResponseMessage(HttpStatusCode.Unauthorized),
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
            // Another tenant's directory is not TenantA's: two tenants holding the same unit ids collide on the rows' keys (found in CI).
            string? asked;
            lock (id._gate) asked = id._tokenTenants.GetValueOrDefault(request.Headers.Authorization!.Parameter!);
            var directory = id.DirectoryOf(asked);
            if (parts is [var kind, "delta"]) return directory.Delta(kind, query["deltaToken"]);
            if (parts is ["groups", var group, "owners"]) return directory.Owners(group, query["cursor"]);
            if (parts is ["groups"] && query["filter"] == "type eq \"COLLABORATION\"") return directory.CollaborationGroups(query["cursor"]);
            if (parts is ["users", var user]) return directory.User(Uri.UnescapeDataString(user));
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        /// <summary>BlueAdmin's <c>/api/launcher/*</c>: only a BlueAdmin token with <c>launcher.read</c>; tiles of its <c>tid</c>, messages of its <c>sub</c>.</summary>
        private async Task<HttpResponseMessage> Launcher(HttpRequestMessage request, string path, CancellationToken ct)
        {
            if (request.RequestUri!.Host != new Uri(AdminUrl).Host) return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (id.AdminDown) return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            var claims = id.Validate(request.Headers.Authorization?.Parameter, AdminResource);
            if (claims is null) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (claims.GetValueOrDefault("scp")?.ToString()?.Split(' ').Contains("launcher.read") != true) return new HttpResponseMessage(HttpStatusCode.Forbidden);
            var sub = claims["sub"].ToString()!;
            if (path == "/api/launcher/messages")
            {
                var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
                if (query["product"] != "DRIVE") return new HttpResponseMessage(HttpStatusCode.BadRequest);
                lock (id._gate) return Json(JsonSerializer.Serialize(new { items = id.OrgMessages.GetValueOrDefault((sub, query["locale"]!)) ?? [] }));
            }
            if (path.StartsWith("/api/launcher/messages/", StringComparison.Ordinal))
            {
                var body = await request.Content!.ReadAsStringAsync(ct);
                lock (id._gate) id.OrgMessageEvents.Add((sub, path.Split('/')[4], body));
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            object[] tiles;
            lock (id._gate) tiles = id.LauncherTiles.GetValueOrDefault(claims["tid"].ToString()!) ?? [];
            return Json(JsonSerializer.Serialize(new { items = tiles }));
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
