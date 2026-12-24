using System.Globalization;
using System.Security.Claims;
using BlueID.AspNetCore;

namespace BlueDrive.Api.Infrastructure;

/// <summary>For the addresses BlueDrive signs itself, which carry no BlueID token: whether the person was signed out after one was given.</summary>
public static class RevocationChecks
{
    /// <param name="issuedAt">Unix seconds.</param>
    /// <param name="sessionId">The BlueID session the address was given to, when known.</param>
    public static async Task<bool> RevokedSinceAsync(this IBlueIdRevocations revocations, Guid tenantId, Guid userId, long issuedAt, string? sessionId, CancellationToken ct)
    {
        List<Claim> claims = [new("sub", userId.ToString()), new("tid", tenantId.ToString()), new("iat", issuedAt.ToString(CultureInfo.InvariantCulture))];
        if (sessionId is not null) claims.Add(new("sid", sessionId));
        return await revocations.CheckAsync(new ClaimsPrincipal(new ClaimsIdentity(claims)), ct) is not null;
    }
}
