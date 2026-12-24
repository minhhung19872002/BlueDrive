using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Settings;
using BlueDrive.Domain.Entities;
using BlueDrive.Infrastructure.Jobs;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.Infrastructure.Push;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-172 push notifications: phones register per sign-in, get what the bell gets, and stop with the sign-in. Google and Apple are fakes.</summary>
[Collection(BlueIdApiCollection.Name)]
public class PushTests(BlueIdApiFactory factory) : IDisposable
{
    private readonly FakePush _push = new();
    public void Dispose() => _push.Dispose();

    private static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    private HttpClient Session(FakeBlueId.Person who, string sid) => factory.BearerClient(who, factory.BlueId.AccessToken(who, sid: sid));

    private static async Task RegisterAsync(HttpClient client, string platform, string token, string language = "en", bool sandbox = false) =>
        (await client.PutAsJsonAsync("/api/v1/push-devices", new { platform, token, language, sandbox })).StatusCode.Should().Be(HttpStatusCode.NoContent);

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, AppDbContext, Task<T>> work)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<List<PushDevice>> DevicesAsync(Guid user) => InTenantAsync((_, db) => db.PushDevices.AsNoTracking().Where(d => d.UserId == user).ToListAsync());

    /// <summary>Notifies the person and runs what was queued for the Worker.</summary>
    private Task<int> NotifyAsync(Guid user, string title, string? link = null) => InTenantAsync(async (sp, db) =>
    {
        await sp.GetRequiredService<IUserNotifier>().NotifyUserAsync(user, "share", title, null, link);
        var id = await db.Notifications.Where(n => n.UserId == user && n.Title == title).Select(n => n.Id).SingleAsync();
        var queued = sp.GetRequiredService<RecordingPushQueue>().Queued.Where(q => q.NotificationId == id).ToList();
        foreach (var q in queued) await Job(sp, db).RunAsync(q.NotificationId, q.DeviceId, default);
        return queued.Count;
    });

    private PushJob Job(IServiceProvider sp, AppDbContext db) => new(db, sp.GetRequiredService<ISensitiveDataProtector>(), _push.Sender);

    [Fact]
    public async Task A_phone_gets_the_notifications_of_the_person_in_its_own_language()
    {
        var who = FakeBlueId.Person.Member();
        string android = NewToken(), ios = NewToken(), dev = NewToken();
        await RegisterAsync(Session(who, "a" + who.Sub), "android", android);
        await RegisterAsync(Session(who, "b" + who.Sub), "ios", ios, "vi");
        await RegisterAsync(Session(who, "c" + who.Sub), "ios", dev, "vi", sandbox: true);
        (await DevicesAsync(who.Sub)).Should().OnlyContain(d => d.Token.StartsWith("dp:"), "tokens are kept encrypted");

        const string title = "Lan đã chia sẻ \"Kế hoạch\" với bạn (Chỉnh sửa)";
        var link = $"/files/{Guid.NewGuid()}";
        (await NotifyAsync(who.Sub, title, link)).Should().Be(3);

        var toGoogle = _push.Sent.Single(r => r.Url.Host == "fcm.test");
        toGoogle.Url.AbsolutePath.Should().Be("/v1/projects/bluedrive-test/messages:send");
        toGoogle.Authorization.Should().Be("Bearer google-token");
        var message = JsonDocument.Parse(toGoogle.Body).RootElement.GetProperty("message");
        message.GetProperty("token").GetString().Should().Be(android);
        var data = message.GetProperty("data");
        data.EnumerateObject().Should().OnlyContain(p => p.Value.ValueKind == JsonValueKind.String, "FCM takes only strings");
        data.GetProperty("title").GetString().Should().Be("Lan shared \"Kế hoạch\" with you (Can edit)");
        JsonDocument.Parse(data.GetProperty("body").GetString()!).RootElement.GetProperty("link").GetString().Should().Be(link);

        var toApple = _push.Sent.Single(r => r.Url.Host == "apns.test");
        toApple.Url.AbsolutePath.Should().Be("/3/device/" + ios);
        toApple.Version.Should().Be(HttpVersion.Version20);
        toApple.Headers["apns-topic"].Should().Be("vn.bluestar.bluedrive");
        toApple.Headers["apns-push-type"].Should().Be("alert");
        _push.AppleAccepts(toApple.Authorization).Should().BeTrue("the token is signed with the key of the team");
        var payload = JsonDocument.Parse(toApple.Body).RootElement;
        payload.GetProperty("aps").GetProperty("alert").GetProperty("title").GetString().Should().Be(title);
        payload.GetProperty("aps").GetProperty("badge").GetInt32().Should().Be(1);
        payload.GetProperty("body").GetProperty("link").GetString().Should().Be(link);
        _push.Sent.Single(r => r.Url.Host == "apns-sandbox.test").Url.AbsolutePath.Should().Be("/3/device/" + dev);
    }

    [Fact]
    public async Task A_phone_belongs_to_the_last_sign_in_and_stops_with_it()
    {
        FakeBlueId.Person first = FakeBlueId.Person.Member(), second = FakeBlueId.Person.Member();
        var token = NewToken();
        await RegisterAsync(Session(first, "s1" + first.Sub), "android", token);
        await RegisterAsync(Session(second, "s2" + second.Sub), "android", token);
        (await DevicesAsync(first.Sub)).Should().BeEmpty("somebody else signed in on that phone");

        // The token was replaced; then the person signed out.
        var renewed = NewToken();
        await RegisterAsync(Session(second, "s2" + second.Sub), "android", renewed);
        (await DevicesAsync(second.Sub)).Should().ContainSingle();
        (await Session(second, "s2" + second.Sub).DeleteAsync("/api/v1/push-devices")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await NotifyAsync(second.Sub, "Sau khi đăng xuất")).Should().Be(0);

        // Sessions ended from elsewhere: a lost phone shows nothing more.
        string lost = "lost" + second.Sub, kept = "kept" + second.Sub;
        await RegisterAsync(Session(second, lost), "android", NewToken());
        await RegisterAsync(Session(second, kept), "android", NewToken());
        var revocations = factory.Services.GetRequiredService<BlueID.AspNetCore.IBlueIdRevocations>();
        await revocations.RevokeSessionsAsync([lost], DateTimeOffset.UtcNow, "sessions_revoked", default);
        (await DevicesAsync(second.Sub)).Should().ContainSingle(d => d.SessionId == kept);
        await revocations.RevokeUserAsync(second.Tenant, second.Sub.ToString(), DateTimeOffset.UtcNow, "password_changed", default);
        (await DevicesAsync(second.Sub)).Should().BeEmpty();
    }

    [Fact]
    public async Task Tokens_that_are_gone_are_forgotten_and_passing_failures_are_tried_again()
    {
        var who = FakeBlueId.Person.Member();
        string gone = NewToken(), goneApple = NewToken(), busy = NewToken(), refused = NewToken();
        _push.Answers[gone] = (HttpStatusCode.NotFound, """{"error":{"code":404,"status":"NOT_FOUND","details":[{"@type":"type.googleapis.com/google.firebase.fcm.v1.FcmError","errorCode":"UNREGISTERED"}]}}""");
        _push.Answers[goneApple] = (HttpStatusCode.Gone, $$"""{"reason":"Unregistered","timestamp":{{DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds()}}}""");
        _push.Answers[refused] = (HttpStatusCode.BadRequest, """{"error":{"code":400,"status":"INVALID_ARGUMENT"}}""");
        await RegisterAsync(Session(who, "g" + who.Sub), "android", gone);
        await RegisterAsync(Session(who, "h" + who.Sub), "ios", goneApple);
        await RegisterAsync(Session(who, "i" + who.Sub), "android", refused);
        await NotifyAsync(who.Sub, "Một");
        (await DevicesAsync(who.Sub)).Should().ContainSingle("a refused message says nothing about the phone").Which.SessionId.Should().StartWith("i");

        var other = FakeBlueId.Person.Member();
        await RegisterAsync(Session(other, "j" + other.Sub), "android", busy);
        _push.Answers[busy] = (HttpStatusCode.ServiceUnavailable, "");
        await FluentActions.Awaiting(() => NotifyAsync(other.Sub, "Hai")).Should().ThrowAsync<HttpRequestException>("Hangfire tries the job again");
        (await DevicesAsync(other.Sub)).Should().ContainSingle();

        // Read on the web before the next attempt: nothing to send.
        _push.Answers.TryRemove(busy, out _);
        var before = _push.Sent.Count;
        await InTenantAsync(async (sp, db) =>
        {
            var n = await db.Notifications.SingleAsync(x => x.UserId == other.Sub);
            n.IsRead = true;
            await db.SaveChangesAsync();
            var device = await db.PushDevices.SingleAsync(d => d.UserId == other.Sub);
            await Job(sp, db).RunAsync(n.Id, device.Id, default);
            return 0;
        });
        _push.Sent.Should().HaveCount(before);
    }

    [Fact]
    public async Task Only_a_signed_in_phone_registers_and_the_app_learns_what_the_server_can_send()
    {
        var client = Session(FakeBlueId.Person.Member(), "k" + Guid.NewGuid());
        var available = await (await client.GetAsync("/api/v1/push-devices/available")).ReadJsonAsync();
        available.GetProperty("android").GetBoolean().Should().BeTrue();
        available.GetProperty("ios").GetBoolean().Should().BeTrue();
        var half = new PushAvailability(Options.Create(new PushOptions { FcmKeyFile = "fcm.json", ApnsKeyFile = "apns.p8" }));
        (half.Android, half.Ios).Should().Be((true, false), "Apple needs the ids of the key and the team too");
        foreach (var bad in new object[] { new { platform = "windows", token = "a", language = "en" }, new { platform = "ios", token = "../x", language = "en" }, new { platform = "android", token = "", language = "en" } })
            (await client.PutAsJsonAsync("/api/v1/push-devices", bad)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.CreateClient().PutAsJsonAsync("/api/v1/push-devices", new { platform = "android", token = "a", language = "en" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}

/// <summary>Runs only where a Firebase key and the token of a real phone are given.</summary>
public sealed class FcmLiveFactAttribute : FactAttribute
{
    public static string? Key => Environment.GetEnvironmentVariable("FCM_LIVE_KEY") is { Length: > 0 } k ? k : null;
    public FcmLiveFactAttribute()
    {
        if (Key is null) Skip = "FCM_LIVE_KEY and FCM_LIVE_TOKEN_FILE are not set.";
    }
}

/// <summary>
/// Firebase itself, by hand: FCM_LIVE_KEY is the service account's key file, FCM_LIVE_TOKEN_FILE holds the token of a phone (or emulator with
/// Google Play) signed in to the app. The phone shows the notification; FCM_LIVE_LINK is where tapping it leads.
/// </summary>
public class PushLiveTests
{
    private sealed class RealClients : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    [FcmLiveFact]
    public async Task Firebase_takes_a_message_for_a_real_phone()
    {
        var sender = new PushSender(new RealClients(), Options.Create(new PushOptions { FcmKeyFile = FcmLiveFactAttribute.Key! }), TimeProvider.System, NullLogger<PushSender>.Instance);
        var phone = new PushDevice { Platform = PushDevice.Android };
        var token = (await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("FCM_LIVE_TOKEN_FILE")!)).Trim();
        var message = new PushMessage(Guid.NewGuid(), "share", "BlueDrive test", "Báo cáo quý 4.docx was shared with you", Environment.GetEnvironmentVariable("FCM_LIVE_LINK"), 3);
        (await sender.SendAsync(phone, token, message, default)).Should().Be(PushOutcome.Sent);
    }
}

/// <summary>Google's sign-in and FCM, Apple's APNs: record what they are sent; <see cref="Answers"/> by token of the phone, else success.</summary>
public sealed class FakePush : IDisposable
{
    public sealed record Request(Uri Url, string Body, string Authorization, Version Version, IReadOnlyDictionary<string, string> Headers);

    private readonly string _dir = Directory.CreateTempSubdirectory("bd-push-").FullName;
    private readonly ECDsa _apple = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public ConcurrentQueue<Request> Sent { get; } = new();
    public ConcurrentDictionary<string, (HttpStatusCode Status, string Body)> Answers { get; } = new();
    public PushSender Sender { get; }

    public FakePush()
    {
        using var google = RSA.Create(2048);
        string fcm = Path.Combine(_dir, "fcm.json"), apns = Path.Combine(_dir, "apns.p8");
        File.WriteAllText(fcm, JsonSerializer.Serialize(new
        {
            project_id = "bluedrive-test", client_email = "push@bluedrive-test.test", private_key = google.ExportPkcs8PrivateKeyPem(), token_uri = "https://google.test/token",
        }));
        File.WriteAllText(apns, _apple.ExportPkcs8PrivateKeyPem());
        var options = new PushOptions
        {
            FcmKeyFile = fcm, FcmUrl = "https://fcm.test", ApnsKeyFile = apns, ApnsKeyId = "KEY1", ApnsTeamId = "TEAM1", ApnsUrl = "https://apns.test", ApnsSandboxUrl = "https://apns-sandbox.test",
        };
        Sender = new PushSender(new Clients(this), Options.Create(options), TimeProvider.System, NullLogger<PushSender>.Instance);
    }

    public bool AppleAccepts(string authorization)
    {
        var parts = authorization["bearer ".Length..].Split('.');
        static byte[] Bytes(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight((s.Length + 3) / 4 * 4, '='));
        var claims = JsonDocument.Parse(Bytes(parts[1])).RootElement;
        return claims.GetProperty("iss").GetString() == "TEAM1" && JsonDocument.Parse(Bytes(parts[0])).RootElement.GetProperty("kid").GetString() == "KEY1"
               && _apple.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Bytes(parts[2]), HashAlgorithmName.SHA256);
    }

    public void Dispose()
    {
        _apple.Dispose();
        Directory.Delete(_dir, true);
    }

    private sealed class Clients(FakePush owner) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(owner));
    }

    private sealed class Handler(FakePush owner) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!;
            var body = await request.Content!.ReadAsStringAsync(ct);
            if (url.Host == "google.test") return Json(HttpStatusCode.OK, """{"access_token":"google-token","expires_in":3599}""");
            owner.Sent.Enqueue(new Request(url, body, request.Headers.Authorization!.ToString(), request.Version, request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value))));
            var token = url.Host == "fcm.test" ? JsonDocument.Parse(body).RootElement.GetProperty("message").GetProperty("token").GetString()! : url.Segments[^1];
            return owner.Answers.TryGetValue(token, out var answer) ? Json(answer.Status, answer.Body) : Json(HttpStatusCode.OK, "{}");
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
