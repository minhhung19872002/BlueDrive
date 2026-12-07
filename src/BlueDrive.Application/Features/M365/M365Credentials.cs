using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;

namespace BlueDrive.Application.Features.M365;

/// <summary>
/// How a connection signs in to Microsoft Graph: a certificate BlueDrive made (preferred; Microsoft's advice for applications, and nothing secret
/// is ever typed or shown: the administrator uploads only the public .cer to Entra) or a client secret.
/// </summary>
public static class M365Credentials
{
    /// <summary>Validity allowed for a certificate BlueDrive makes, in months.</summary>
    public const int MinMonths = 1, MaxMonths = 24;

    /// <summary>A self-signed RSA 2048 certificate for a connection: PKCS#12 (with the private key), its thumbprint and expiry.</summary>
    public static (byte[] Pkcs12, string Thumbprint, DateTime ExpiresAt) Create(string connectionName, int months, DateTimeOffset now)
    {
        if (months is < MinMonths or > MaxMonths) throw new AppException($"Hạn chứng chỉ từ {MinMonths} đến {MaxMonths} tháng.");
        using var rsa = RSA.Create(2048);
        var name = new X500DistinguishedNameBuilder();
        var common = $"BlueDrive migration - {connectionName}";
        name.AddCommonName(common.Length > 64 ? common[..64] : common);
        var subject = name.Build();
        var request = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        using var cert = request.CreateSelfSigned(now.AddMinutes(-5), now.AddMonths(months));
        return (cert.Export(X509ContentType.Pkcs12), cert.Thumbprint, cert.NotAfter.ToUniversalTime());
    }

    /// <summary>The certificate with its private key, from the connection's protected PKCS#12.</summary>
    public static X509Certificate2 Load(string protectedPkcs12, ISensitiveDataProtector protector) =>
        X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(protector.Unprotect(protectedPkcs12)
            ?? throw new AppException("Không đọc được chứng chỉ của kết nối.")), null, X509KeyStorageFlags.EphemeralKeySet);

    /// <summary>The public part (DER, a .cer file) to upload to the Entra application.</summary>
    public static byte[] PublicPart(string protectedPkcs12, ISensitiveDataProtector protector)
    {
        using var cert = Load(protectedPkcs12, protector);
        return cert.Export(X509ContentType.Cert);
    }

    /// <summary>A Graph session for the connection: its certificate when it has one, else its secret; fails when it has neither.</summary>
    public static M365Session Session(M365Connection c, ISensitiveDataProtector protector)
    {
        if (c.ProtectedCertificate is not null) return new M365Session(c.DirectoryId, c.ClientId, null, Load(c.ProtectedCertificate, protector));
        var secret = protector.Unprotect(c.ProtectedSecret)
            ?? throw new AppException("Kết nối chưa có chứng chỉ hay client secret (đã xoá hoặc chưa tạo).");
        return new M365Session(c.DirectoryId, c.ClientId, secret);
    }

    /// <summary>
    /// The client assertion of the Microsoft identity platform (a JWT signed RS256 by the certificate, <c>x5t#S256</c> header, audience the token
    /// endpoint, issuer and subject the client id, ten minutes).
    /// </summary>
    public static string ClientAssertion(X509Certificate2 certificate, string clientId, string tokenEndpoint, DateTimeOffset now)
    {
        var header = new Dictionary<string, object> { ["alg"] = "RS256", ["typ"] = "JWT", ["x5t#S256"] = Base64Url(SHA256.HashData(certificate.RawData)) };
        var seconds = now.ToUnixTimeSeconds();
        var claims = new Dictionary<string, object>
        {
            ["aud"] = tokenEndpoint, ["iss"] = clientId, ["sub"] = clientId, ["jti"] = Guid.NewGuid().ToString(),
            ["nbf"] = seconds, ["iat"] = seconds, ["exp"] = seconds + 600,
        };
        var unsigned = $"{Base64Url(JsonSerializer.SerializeToUtf8Bytes(header))}.{Base64Url(JsonSerializer.SerializeToUtf8Bytes(claims))}";
        using var key = certificate.GetRSAPrivateKey() ?? throw new AppException("Chứng chỉ của kết nối không có khoá riêng RSA.");
        var signature = key.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{unsigned}.{Base64Url(signature)}";
    }

    internal static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
