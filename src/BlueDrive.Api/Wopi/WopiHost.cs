using System.Buffers.Binary;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BlueDrive.Api.Wopi;

/// <summary>
/// BlueDrive as a WOPI host for BlueOffice (contract: BlueOffice docs/wopi-bluedrive.md). Off unless <c>Wopi:DiscoveryUrl</c> is set.
/// <c>Wopi:SigningKeyFile</c>: RSA private key (PEM) the access tokens are signed with — required in Production; Development and tests
/// make one in memory. <c>Wopi:Issuer</c>: the tokens' <c>iss</c> (default <c>App:PublicBaseUrl</c>). <c>Wopi:FilesBaseUrl</c>: the files
/// endpoint as BlueOffice reaches it (default <c>{App:PublicBaseUrl}/api/v1/wopi/files</c>).
/// </summary>
public sealed class WopiOptions
{
    public string? DiscoveryUrl { get; init; }
    public string? SigningKeyFile { get; init; }
    public string Issuer { get; init; } = "";
    public string FilesBaseUrl { get; init; } = "";
    /// <summary>The web app (<c>App:PublicBaseUrl</c>): the host page of the editor's iframe, BlueDrive's links in CheckFileInfo.</summary>
    public string WebBaseUrl { get; init; } = "";
    /// <summary>Contract 5: a lock lasts 30 minutes unless refreshed.</summary>
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(30);
    /// <summary><c>Wopi:TokenMinutes</c>. Microsoft recommends access tokens of 10 hours; a short one is for trying the renewal (contract 8a).</summary>
    public TimeSpan TokenLifetime { get; init; } = TimeSpan.FromHours(10);
    public const string Audience = "blueoffice";

    public bool Enabled => !string.IsNullOrWhiteSpace(DiscoveryUrl);

    public static WopiOptions From(IConfiguration config)
    {
        var web = (config["App:PublicBaseUrl"] ?? "http://localhost").TrimEnd('/');
        return new WopiOptions
        {
            DiscoveryUrl = config["Wopi:DiscoveryUrl"],
            SigningKeyFile = config["Wopi:SigningKeyFile"],
            Issuer = (config["Wopi:Issuer"] ?? web).TrimEnd('/'),
            FilesBaseUrl = (config["Wopi:FilesBaseUrl"] ?? web + "/api/v1/wopi/files").TrimEnd('/'),
            WebBaseUrl = web,
            TokenLifetime = TimeSpan.FromMinutes(config.GetValue<int?>("Wopi:TokenMinutes") is > 0 and var minutes ? minutes : 600),
        };
    }
}

/// <summary>
/// UTF-7 (RFC 2152) as WOPI sends <c>X-WOPI-RequestedName</c>: "+" starts base64 of UTF-16BE up to "-" or the first non-base64
/// character, "+-" is "+". .NET's own <c>Encoding.UTF7</c> is obsolete (SYSLIB0001).
/// </summary>
public static class WopiUtf7
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    public static string Encode(string value)
    {
        var sb = new System.Text.StringBuilder(value.Length);
        for (var i = 0; i < value.Length;)
        {
            if (char.IsAsciiLetterOrDigit(value[i]) || " '(),-./:?_".Contains(value[i])) { sb.Append(value[i++]); continue; }
            var start = i;
            while (i < value.Length && !char.IsAsciiLetterOrDigit(value[i]) && !" '(),-./:?_".Contains(value[i])) i++;
            sb.Append('+').Append(Convert.ToBase64String(Encoding.BigEndianUnicode.GetBytes(value[start..i])).TrimEnd('=')).Append('-');
        }
        return sb.ToString();
    }

    public static string Decode(string value)
    {
        var sb = new System.Text.StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '+') { sb.Append(value[i]); continue; }
            if (i + 1 < value.Length && value[i + 1] == '-') { sb.Append('+'); i++; continue; }
            int bits = 0, count = 0, j = i + 1;
            for (; j < value.Length && Alphabet.IndexOf(value[j]) is var k and >= 0; j++)
            {
                bits = (bits << 6) | k;
                count += 6;
                if (count >= 16)
                {
                    count -= 16;
                    sb.Append((char)((bits >> count) & 0xFFFF));
                }
            }
            i = j < value.Length && value[j] == '-' ? j : j - 1;
        }
        return sb.ToString();
    }
}

/// <summary>The key BlueDrive signs WOPI access tokens with (contract 4: RS256, published as JWKS).</summary>
public sealed class WopiKeys
{
    public RsaSecurityKey Key { get; }

    public WopiKeys(WopiOptions options, IHostEnvironment env)
    {
        var rsa = RSA.Create();
        if (!string.IsNullOrWhiteSpace(options.SigningKeyFile)) rsa.ImportFromPem(File.ReadAllText(options.SigningKeyFile));
        else if (options.Enabled && env.IsProduction())
            throw new InvalidOperationException("Wopi:SigningKeyFile is required in Production when Wopi:DiscoveryUrl is set.");
        else rsa.KeySize = 2048; // Development and tests: a key in memory.
        var kid = Base64UrlEncoder.Encode(SHA256.HashData(rsa.ExportRSAPublicKey()))[..16];
        Key = new RsaSecurityKey(rsa) { KeyId = kid };
    }

    public object Jwks()
    {
        var p = Key.Rsa.ExportParameters(false);
        return new
        {
            keys = new[]
            {
                new { kty = "RSA", use = "sig", alg = "RS256", kid = Key.KeyId, n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) },
            },
        };
    }
}

/// <summary>Issues and reads the access tokens BlueOffice passes back on every WOPI call (contract 4).</summary>
public sealed class WopiTokens(WopiOptions options, WopiKeys keys, TimeProvider clock)
{
    public (string Token, DateTime ExpiresAt) Issue(Guid userId, string name, string tenant, Guid fileId)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now + options.TokenLifetime;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = WopiOptions.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            Claims = new Dictionary<string, object> { ["sub"] = userId.ToString(), ["name"] = name, ["tid"] = tenant, ["fid"] = fileId.ToString() },
            SigningCredentials = new SigningCredentials(keys.Key, SecurityAlgorithms.RsaSha256),
        });
        return (token, expires);
    }

    /// <summary>The token's claims when it is valid and made for this file; null otherwise.</summary>
    public async Task<ClaimsIdentity?> ReadAsync(string? token, Guid fileId)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var result = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = options.Issuer,
            ValidAudience = WopiOptions.Audience,
            IssuerSigningKey = keys.Key,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.FromMinutes(1),
            LifetimeValidator = (nbf, exp, _, _) => exp is { } e && e > clock.GetUtcNow().UtcDateTime && (nbf is null || nbf <= clock.GetUtcNow().UtcDateTime.AddMinutes(1)),
        });
        if (!result.IsValid || result.ClaimsIdentity.FindFirst("fid")?.Value != fileId.ToString()) return null;
        return result.ClaimsIdentity;
    }
}

/// <summary>One action of BlueOffice's discovery (contract 2).</summary>
public sealed record WopiAction(string App, string Name, string Extension, string UrlSrc);

/// <summary>
/// BlueOffice's discovery (contract 2): the actions per extension and the proof keys. Cached 12 hours; read again at once when a proof
/// fails (the keys may have been rotated).
/// </summary>
public sealed class WopiDiscovery(WopiOptions options, IHttpClientFactory http, TimeProvider clock, ILogger<WopiDiscovery> logger)
{
    public const string ClientName = "wopi-discovery";
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Snapshot? _current;

    public sealed record Snapshot(IReadOnlyList<WopiAction> Actions, RSA? Proof, RSA? OldProof, DateTime LoadedAt);

    public async Task<Snapshot> GetAsync(CancellationToken ct, bool reload = false)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (!reload && _current is { } c && now - c.LoadedAt < Lifetime) return c;
        await _gate.WaitAsync(ct);
        try
        {
            if (!reload && _current is { } again && now - again.LoadedAt < Lifetime) return again;
            var xml = await http.CreateClient(ClientName).GetStringAsync(options.DiscoveryUrl, ct);
            _current = Parse(xml, now);
            return _current;
        }
        finally { _gate.Release(); }
    }

    /// <summary>The action for a file: <paramref name="wanted"/> (edit, view, editnew) when the extension has it, else null.</summary>
    public async Task<WopiAction?> ActionAsync(string extension, string wanted, CancellationToken ct)
    {
        var ext = extension.TrimStart('.').ToLowerInvariant();
        return (await GetAsync(ct)).Actions.FirstOrDefault(a => a.Extension == ext && a.Name == wanted);
    }

    private static Snapshot Parse(string xml, DateTime now)
    {
        var doc = XDocument.Parse(xml);
        var actions = doc.Descendants("app").SelectMany(app => app.Elements("action").Select(a => new WopiAction(
            (string?)app.Attribute("name") ?? "", (string?)a.Attribute("name") ?? "", ((string?)a.Attribute("ext") ?? "").ToLowerInvariant(),
            (string?)a.Attribute("urlsrc") ?? ""))).Where(a => a.Extension.Length > 0 && a.UrlSrc.Length > 0).ToList();
        var key = doc.Descendants("proof-key").FirstOrDefault();
        return new Snapshot(actions, Rsa(key, "modulus", "exponent"), Rsa(key, "oldmodulus", "oldexponent"), now);
    }

    private static RSA? Rsa(XElement? key, string modulus, string exponent)
    {
        if ((string?)key?.Attribute(modulus) is not { Length: > 0 } m || (string?)key.Attribute(exponent) is not { Length: > 0 } e) return null;
        var rsa = RSA.Create();
        rsa.ImportParameters(new RSAParameters { Modulus = Convert.FromBase64String(m), Exponent = Convert.FromBase64String(e) });
        return rsa;
    }

    /// <summary>
    /// Contract 6: the request comes from BlueOffice when one of proof/current, proofOld/current, proof/old verifies the signed data and the
    /// timestamp is at most 20 minutes old. A failure reads the discovery again once (rotated keys) before refusing.
    /// </summary>
    public async Task<bool> VerifyProofAsync(string token, string url, string? timestamp, string? proof, string? proofOld, CancellationToken ct)
    {
        if (!long.TryParse(timestamp, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var ticks)
            || ticks > DateTime.MaxValue.Ticks || proof is null) return false;
        // At most 20 minutes old — or ahead, for clocks that drift (as BlueOffice's own check).
        var age = clock.GetUtcNow().UtcDateTime - new DateTime(ticks, DateTimeKind.Utc);
        if (age.Duration() > TimeSpan.FromMinutes(20)) return false;
        var data = ProofData(token, url, ticks);
        if (Check(await GetAsync(ct), data, proof, proofOld)) return true;
        logger.LogInformation("WOPI proof did not verify with the cached discovery; reading it again");
        return Check(await GetAsync(ct, reload: true), data, proof, proofOld);
    }

    private static bool Check(Snapshot s, byte[] data, string proof, string? proofOld) =>
        Verify(s.Proof, data, proof) || (proofOld is not null && Verify(s.Proof, data, proofOld)) || Verify(s.OldProof, data, proof);

    private static bool Verify(RSA? key, byte[] data, string signature)
    {
        if (key is null) return false;
        try
        {
            return key.VerifyData(data, Convert.FromBase64String(signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>len(token) ‖ token ‖ len(URL) ‖ URL in upper case ‖ len = 8 ‖ timestamp — lengths and timestamp big-endian.</summary>
    public static byte[] ProofData(string token, string url, long ticks)
    {
        var t = Encoding.UTF8.GetBytes(token);
        var u = Encoding.UTF8.GetBytes(url.ToUpperInvariant());
        var buffer = new byte[4 + t.Length + 4 + u.Length + 4 + 8];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteInt32BigEndian(span, t.Length);
        t.CopyTo(span[4..]);
        BinaryPrimitives.WriteInt32BigEndian(span[(4 + t.Length)..], u.Length);
        u.CopyTo(span[(8 + t.Length)..]);
        BinaryPrimitives.WriteInt32BigEndian(span[(8 + t.Length + u.Length)..], 8);
        BinaryPrimitives.WriteInt64BigEndian(span[(12 + t.Length + u.Length)..], ticks);
        return buffer;
    }
}
