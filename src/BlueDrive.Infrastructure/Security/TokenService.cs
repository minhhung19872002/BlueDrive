using System.Security.Cryptography;
using System.Text;
using BlueDrive.Application.Security;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BlueDrive.Infrastructure.Security;

/// <summary>The server secret (<c>Jwt:Secret</c>, JWT_SECRET in .env): the key behind derived tokens such as share links — changing it ends them.</summary>
public sealed class JwtOptions
{
    public string Secret { get; set; } = "";
}

public sealed class TokenService(IOptions<JwtOptions> options) : ITokenService
{
    private readonly string _secret = options.Value.Secret;

    public string HashToken(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public string DeriveToken(string purpose, Guid id)
    {
        if (_secret.Length < 32) throw new InvalidOperationException("Jwt:Secret phải có tối thiểu 32 ký tự (đặt JWT_SECRET trong .env).");
        var key = SHA256.HashData(Encoding.UTF8.GetBytes($"bluedrive:{purpose}:{_secret}"));
        return Base64UrlEncoder.Encode(HMACSHA256.HashData(key, id.ToByteArray()));
    }

    public string GenerateOpaqueToken(int bytes = 32) => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(bytes));
}
