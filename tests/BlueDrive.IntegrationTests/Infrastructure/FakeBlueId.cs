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

    public string ClientKeyPem() => ClientKey.ExportPkcs8PrivateKeyPem();

    /// <summary>An access token for BlueDrive as BlueID would issue it after sign-in (contract 5.3).</summary>
    public string AccessToken(Person p, DateTime? issuedAt = null, string? audience = null, string? tenant = null)
    {
        var now = issuedAt ?? DateTime.UtcNow;
        return Sign("at+jwt", new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = audience ?? Resource, ["sub"] = p.Sub.ToString(), ["tid"] = tenant ?? p.Tenant, ["acct"] = p.Guest ? "guest" : "member",
            ["idtyp"] = "user", ["sid"] = p.Sid, ["jti"] = Guid.NewGuid().ToString("N"), ["client_id"] = ClientId, ["scp"] = "drive.read drive.write",
            ["roles"] = p.Roles, ["lic"] = p.Licenses, ["name"] = p.Name, ["preferred_username"] = p.Upn, ["email"] = p.Upn, ["ver"] = "1.0",
            ["iat"] = Epoch(now), ["nbf"] = Epoch(now), ["exp"] = Epoch(now.AddMinutes(15)), ["auth_time"] = Epoch(now),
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

    private string Sign(string typ, Dictionary<string, object> claims) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Claims = claims,
        TokenType = typ,
        SigningCredentials = new SigningCredentials(new RsaSecurityKey(_signing) { KeyId = Kid }, SecurityAlgorithms.RsaSha256),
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
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound),
                };
            }
            catch (BadRequest e)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(JsonSerializer.Serialize(new { error = e.Message }), Encoding.UTF8, "application/json") };
            }
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

/// <summary>The API signing people in through the fake BlueID (Identity:Mode = blueid), on its own database.</summary>
public sealed class BlueIdApiFactory : ApiFactory
{
    public FakeBlueId BlueId { get; } = new();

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
        builder.ConfigureServices(services =>
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, new BlueDrive.Api.Infrastructure.BlueIdBackchannel(BlueId.Handler)));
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
