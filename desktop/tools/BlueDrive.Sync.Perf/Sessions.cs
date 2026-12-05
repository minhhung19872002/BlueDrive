using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Sync.Client;

/// <summary>
/// Sign-in of the measurement tools: BlueID, exactly like BlueDrive Desktop (docs/chuyen-sang-blueid.md "Thiết kế B4") — the system browser
/// opens BlueID, the code comes back to a loopback address, the installation is enrolled. BlueID keeps its own sign-in in the browser, so
/// every sign-in after the first completes without typing. Each session is its own enrolled device with its own rotating refresh token.
/// </summary>
internal sealed class Session(Uri server, MemoryTokenStore tokens, DesktopAuthenticator auth) : IDisposable
{
    public MemoryTokenStore Tokens => tokens;
    public Guid DeviceId => tokens.Load()!.DeviceId;

    /// <summary>API calls as this person (BlueID access token + device header, refreshed when it expires).</summary>
    public HttpClient Api { get; } = BlueDriveHttp.Create(server, tokens, auth);

    /// <param name="printOnly">Print the sign-in address instead of opening it (to open it in a private window, as another person).</param>
    public static async Task<Session> SignInAsync(Uri server, string deviceName, string? prompt = null, bool printOnly = false)
    {
        if (prompt is not null) Console.Error.WriteLine(prompt);
        var auth = new DesktopAuthenticator(server);
        var store = new MemoryTokenStore();
        Action<Uri>? open = printOnly ? u => Console.Error.WriteLine(u) : null;
        store.Save(await auth.SignInAsync(new DeviceInfo(deviceName, "Windows 11", "perf", Guid.NewGuid().ToString()), open, TimeSpan.FromMinutes(5)));
        return new Session(server, store, auth);
    }

    public async Task<JsonElement> MeAsync() => await Api.GetFromJsonAsync<JsonElement>("api/v1/auth/me");

    public void Dispose() => Api.Dispose();
}
