using System.Net.Http.Json;
using BlueDrive.Sync.Client;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>
/// BlueDrive Desktop signed in through BlueID (step B4, the only sign-in since B9): the person's BlueID access token, and the installation
/// enrolled on the server (<c>POST /api/v1/sync/devices/enroll</c>), named on every call by <see cref="DeviceAuthHandler"/>. The fake token
/// lives 15 minutes, longer than any test, so no refresh at BlueID is needed.
/// </summary>
public static class DesktopSessions
{
    public static async Task<DeviceTokens> EnrollAsync(ApiFactory factory, HttpClient user, string device, string? machineId = null)
    {
        var token = user.DefaultRequestHeaders.Authorization?.Parameter ?? throw new InvalidOperationException("The user client has no BlueID token.");
        using var client = factory.CreateClient().WithToken(token);
        var enrolled = await (await client.PostAsJsonAsync("/api/v1/sync/devices/enroll",
            new { name = device, os = "Windows 11", appVersion = "1.0.0", machineId = machineId ?? Guid.NewGuid().ToString() })).ReadJsonAsync();
        return new DeviceTokens(token, "", 900, enrolled.GetProperty("deviceId").GetGuid(), enrolled.GetProperty("deviceSecret").GetString());
    }

    /// <summary>A client of the enrolled installation (the device header on every call, as the desktop app sends it).</summary>
    public static HttpClient Client(ApiFactory factory, DeviceTokens tokens)
    {
        var client = factory.CreateClient().WithToken(tokens.AccessToken);
        client.DefaultRequestHeaders.Add(DeviceAuthHandler.DeviceHeader, tokens.DeviceId.ToString());
        return client;
    }
}
