namespace BlueDrive.Application.Security;

/// <summary>Opaque tokens of BlueDrive's own (link tokens, device secrets, tickets): hashing, random values, derivation from the server secret.</summary>
public interface ITokenService
{
    string HashToken(string token);
    string GenerateOpaqueToken(int bytes = 32);
    /// <summary>A 256-bit token bound to an id with a key derived from the server secret (so it can be shown again, yet only its hash is stored).</summary>
    string DeriveToken(string purpose, Guid id);
}
