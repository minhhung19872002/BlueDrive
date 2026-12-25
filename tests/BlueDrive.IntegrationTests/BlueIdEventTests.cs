using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// Step B2 of the move to BlueID (docs/chuyen-sang-blueid.md 3.4): security events pushed by BlueID (contract 7), back-channel logout
/// (contract 6) and the tenant status question (contract 7.7). A revoked person loses API tokens, the web session and open realtime
/// connections; events are handled once, in order, and only for the tenant this installation serves.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class BlueIdEventTests(BlueIdApiFactory factory)
{
    private FakeBlueId BlueId => factory.BlueId;

    [Fact]
    public async Task Disabling_a_person_refuses_their_tokens_ends_the_web_session_and_closes_realtime_within_seconds()
    {
        var who = FakeBlueId.Person.Member();
        var oldToken = BlueId.AccessToken(who, DateTime.UtcNow.AddSeconds(-5));
        (await factory.BearerClient(who, oldToken).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        using var browser = await SignInBrowserAsync(who);
        await using var hub = await ConnectHubAsync(oldToken);
        var closed = new TaskCompletionSource();
        hub.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };

        var toe = DateTimeOffset.UtcNow;
        (await PostEventAsync(BlueId.SecurityEvent("user.disabled", "user", who.Sub.ToString(), 1, new() { ["reason"] = "admin_action" }, toe)))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);

        // The API token: 401 insufficient_claims with the claims to re-challenge with (contract 7.6).
        var refused = await factory.BearerClient(who, oldToken).GetAsync("/api/v1/auth/me");
        refused.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var challenge = refused.Headers.WwwAuthenticate.ToString();
        challenge.Should().Contain("insufficient_claims").And.Contain("user_disabled").And.Contain("claims=");
        // The web session, and the realtime connection (desktop sync uses the same hubs) within BlueID's 5 seconds.
        (await browser.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(5)))).Should().Be(closed.Task, "the hub connection is closed");
        (await UserAsync(who.Sub)).IsActive.Should().BeFalse();

        // Another API node knows it too: the revocation is in PostgreSQL, not in this node's memory.
        var otherNode = new PgBlueIdRevocations(factory.Services.GetRequiredService<NpgsqlDataSource>(), TimeProvider.System);
        var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new("sub", who.Sub.ToString()), new("tid", who.Tenant), new("iat", toe.AddSeconds(-1).ToUnixTimeSeconds().ToString())]));
        (await otherNode.CheckAsync(principal, default))!.Reason.Should().Be("user_disabled");

        // Enabled again: a token issued after the event works, the person is active again.
        (await PostEventAsync(BlueId.SecurityEvent("user.enabled", "user", who.Sub.ToString(), 2))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await factory.BearerClient(who, BlueId.AccessToken(who, toe.UtcDateTime.AddSeconds(2))).GetAsync("/api/v1/auth/me"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await UserAsync(who.Sub)).IsActive.Should().BeTrue();
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static System.Security.Claims.ClaimsPrincipal Principal(string sub, string tid, DateTimeOffset issued, string sid = "") =>
        new(new System.Security.Claims.ClaimsIdentity([new("sub", sub), new("tid", tid), new("sid", sid), new("iat", issued.ToUnixTimeSeconds().ToString())]));

    /// <summary>BlueID BUG-177: a revocation forgotten after 75 minutes let a disabled person back in with the cookie they still had.</summary>
    [Fact]
    public async Task A_web_session_from_before_a_revocation_is_refused_for_as_long_as_its_cookie_lives()
    {
        var cookie = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get(BlueIdSetup.CookieScheme);
        PgBlueIdRevocations.Retention.Should().BeGreaterThan(cookie.ExpireTimeSpan);

        var data = factory.Services.GetRequiredService<NpgsqlDataSource>();
        var start = DateTimeOffset.UtcNow;
        var clock = new Clock(start);
        string tid = Guid.NewGuid().ToString(), sub = Guid.NewGuid().ToString(), sid = "s" + Guid.NewGuid();
        var node = new PgBlueIdRevocations(data, clock);
        await node.RevokeUserAsync(tid, sub, start, "user_disabled", default);
        await node.RevokeSessionsAsync([sid], start, "sessions_revoked", default);
        foreach (var later in new[] { TimeSpan.FromHours(2), cookie.ExpireTimeSpan })
        {
            clock.Now = start + later;
            // Another revocation makes the node delete what is past its retention.
            await node.RevokeUserAsync(tid, Guid.NewGuid().ToString(), clock.Now, "user_disabled", default);
            foreach (var n in new[] { node, new PgBlueIdRevocations(data, clock) })
            {
                (await n.CheckAsync(Principal(sub, tid, start.AddMinutes(-1)), default))!.Reason.Should().Be("user_disabled");
                (await n.CheckAsync(Principal(Guid.NewGuid().ToString(), tid, start, sid), default))!.Reason.Should().Be("sessions_revoked");
                (await n.CheckAsync(Principal(sub, tid, start.AddMinutes(1)), default)).Should().BeNull("a sign-in after it is good");
            }
        }
    }

    [Fact]
    public async Task A_running_node_learns_what_the_others_record_without_reading_the_table_again()
    {
        var data = factory.Services.GetRequiredService<NpgsqlDataSource>();
        var clock = new Clock(DateTimeOffset.UtcNow);
        PgBlueIdRevocations here = new(data, clock), there = new(data, TimeProvider.System);
        string tid = Guid.NewGuid().ToString(), sub = Guid.NewGuid().ToString(), other = Guid.NewGuid().ToString(), sid = "s" + Guid.NewGuid();
        var before = Principal(sub, tid, clock.Now.AddMinutes(-5), sid);
        async Task<string?> Next(System.Security.Claims.ClaimsPrincipal who)
        {
            clock.Now = clock.Now.AddSeconds(2);
            return (await here.CheckAsync(who, default))?.Reason;
        }

        (await Next(before)).Should().BeNull();
        // The event is older than the node's last look: what counts is when it was recorded.
        await there.RevokeUserAsync(tid, sub, clock.Now.AddMinutes(-4), "user_disabled", default);
        (await Next(before)).Should().Be("user_disabled");
        await there.RevokeUserAsync(tid, other, clock.Now, "password_changed", default);
        (await Next(before)).Should().Be("user_disabled", "what it knew stays");
        (await Next(Principal(other, tid, clock.Now.AddMinutes(-5)))).Should().Be("password_changed");
        await there.RevokeSessionsAsync([sid], clock.Now, "sessions_revoked", default);
        (await Next(before)).Should().Be("sessions_revoked");
        await there.SuspendTenantAsync(tid, clock.Now, default);
        (await Next(before)).Should().Be("tenant_suspended");
        await there.ResumeTenantAsync(tid, default);
        (await Next(before)).Should().Be("sessions_revoked");
    }

    [Fact]
    public async Task An_event_is_handled_once_and_older_sequence_numbers_are_ignored()
    {
        var who = FakeBlueId.Person.Member();
        (await factory.BearerClient(who).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var sub = who.Sub.ToString();

        var disabled = BlueId.SecurityEvent("user.disabled", "user", sub, 5);
        (await PostEventAsync(disabled)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await UserAsync(who.Sub)).IsActive.Should().BeFalse();

        // An older event of the same person arriving late, and the same event again: accepted (202), nothing changes.
        (await PostEventAsync(BlueId.SecurityEvent("user.enabled", "user", sub, 3))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await UserAsync(who.Sub)).IsActive.Should().BeFalse("bid_seq 3 is older than 5");
        await SetActiveAsync(who.Sub, true);
        (await PostEventAsync(disabled)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await UserAsync(who.Sub)).IsActive.Should().BeTrue("the same jti is not handled twice");

        (await PostEventAsync(BlueId.SecurityEvent("user.disabled", "user", sub, 6))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await UserAsync(who.Sub)).IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Events_not_from_BlueID_or_not_for_BlueDrive_are_refused()
    {
        var sub = Guid.NewGuid().ToString();
        var wrongAudience = await PostEventAsync(BlueId.SecurityEvent("user.disabled", "user", sub, 1, audience: "https://api.mail.blue.test"));
        wrongAudience.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Err(wrongAudience)).GetProperty("err").GetString().Should().Be("invalid_audience");

        var forged = await PostEventAsync(BlueId.SecurityEvent("user.disabled", "user", sub, 1, foreignKey: true));
        forged.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Err(forged)).GetProperty("err").GetString().Should().Be("invalid_key");

        using var c = factory.CreateClient();
        (await c.PostAsync("/blueid/events", new StringContent(BlueId.SecurityEvent("user.disabled", "user", sub, 1), Encoding.UTF8, "application/json")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "RFC 8935 needs application/secevent+jwt");
    }

    [Fact]
    public async Task Events_of_another_tenant_change_nothing_here()
    {
        var who = FakeBlueId.Person.Member();
        (await factory.BearerClient(who).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var removed = new Dictionary<string, object> { ["added"] = Array.Empty<string>(), ["removed"] = new[] { "drive.standard" } };
        (await PostEventAsync(BlueId.SecurityEvent("user.license_changed", "user", who.Sub.ToString(), 1, removed, tenant: FakeBlueId.TenantB)))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await UserAsync(who.Sub)).Licenses.Should().Equal("drive.standard");
        (await factory.BearerClient(who).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Licence_events_apply_at_once_and_an_older_token_does_not_undo_them()
    {
        var who = FakeBlueId.Person.Member();
        var oldToken = BlueId.AccessToken(who, DateTime.UtcNow.AddSeconds(-5));
        (await factory.BearerClient(who, oldToken).GetAsync("/api/v1/sites")).IsSuccessStatusCode.Should().BeFalse();

        var added = new Dictionary<string, object> { ["added"] = new[] { "site.standard" }, ["removed"] = Array.Empty<string>() };
        (await PostEventAsync(BlueId.SecurityEvent("user.license_changed", "user", who.Sub.ToString(), 1, added))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var sites = await factory.BearerClient(who, oldToken).GetAsync("/api/v1/sites");
        sites.StatusCode.Should().Be(HttpStatusCode.OK, "the licence counts from the event, before the next token: " + await sites.Content.ReadAsStringAsync());
        (await UserAsync(who.Sub)).Licenses.Should().Equal("drive.standard", "site.standard");

        // Every licence taken away: tokens issued before stop working (they still carry the licence).
        var removed = new Dictionary<string, object> { ["added"] = Array.Empty<string>(), ["removed"] = new[] { "drive.standard", "site.standard" } };
        (await PostEventAsync(BlueId.SecurityEvent("user.license_changed", "user", who.Sub.ToString(), 2, removed))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var refused = await factory.BearerClient(who, oldToken).GetAsync("/api/v1/auth/me");
        refused.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        refused.Headers.WwwAuthenticate.ToString().Should().Contain("insufficient_claims");
        (await UserAsync(who.Sub)).Licenses.Should().BeEmpty();
    }

    [Fact]
    public async Task Taking_Drive_Admin_away_at_BlueID_ends_administration_even_with_an_older_token()
    {
        var admin = FakeBlueId.Person.Member(roles: ["Drive.Admin"]);
        var oldToken = BlueId.AccessToken(admin, DateTime.UtcNow.AddSeconds(-5));
        (await factory.BearerClient(admin, oldToken).GetAsync("/api/v1/users")).StatusCode.Should().Be(HttpStatusCode.OK);

        var change = new Dictionary<string, object> { ["added"] = Array.Empty<string>(), ["removed"] = new[] { "Drive.Admin" } };
        (await PostEventAsync(BlueId.SecurityEvent("role.assignment_changed", "user", admin.Sub.ToString(), 1, change))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await factory.BearerClient(admin, oldToken).GetAsync("/api/v1/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Back_channel_logout_ends_that_session_only()
    {
        var who = FakeBlueId.Person.Member();
        using var browser = await SignInBrowserAsync(who);
        var otherSession = BlueId.AccessToken(who, sid: Guid.NewGuid().ToString("N"));

        using var c = factory.CreateClient();
        (await c.PostAsync("/blueid/backchannel-logout", Form(BlueId.LogoutToken(who, withNonce: true)))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await c.PostAsync("/blueid/backchannel-logout", Form(BlueId.LogoutToken(who, withEvent: false)))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await browser.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK, "refused logout tokens end nothing");

        (await c.PostAsync("/blueid/backchannel-logout", Form(BlueId.LogoutToken(who)))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await browser.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.BearerClient(who, BlueId.AccessToken(who)).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "same sid");
        (await factory.BearerClient(who, otherSession).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK, "another session of the person");
    }

    [Fact]
    public async Task A_suspended_tenant_is_shut_out_until_it_is_resumed()
    {
        var one = FakeBlueId.Person.Member();
        var two = FakeBlueId.Person.Member();
        try
        {
            (await PostEventAsync(BlueId.SecurityEvent("tenant.suspended", "tenant", FakeBlueId.TenantA, NextTenantSeq(), new() { ["reason"] = "billing" })))
                .StatusCode.Should().Be(HttpStatusCode.Accepted);
            foreach (var who in new[] { one, two })
            {
                var r = await factory.BearerClient(who).GetAsync("/api/v1/auth/me");
                r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
                r.Headers.WwwAuthenticate.ToString().Should().Contain("tenant_suspended");
            }
        }
        finally
        {
            (await PostEventAsync(BlueId.SecurityEvent("tenant.resumed", "tenant", FakeBlueId.TenantA, NextTenantSeq()))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        }
        (await factory.BearerClient(one).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_deleted_person_under_legal_hold_is_kept_at_BlueID_and_their_data_waits_for_the_hand_over()
    {
        var who = FakeBlueId.Person.Member();
        (await factory.BearerClient(who).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.LegalHolds.Add(new LegalHold { Name = "Vụ việc", Reason = "Điều tra", ScopeKind = HoldScope.User, ScopeId = who.Sub, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        var soft = new Dictionary<string, object> { ["restoreUntil"] = DateTime.UtcNow.AddDays(30).ToString("O"), ["permanent"] = false };
        (await PostEventAsync(BlueId.SecurityEvent("user.deleted", "user", who.Sub.ToString(), 1, soft))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        BlueId.LegalHoldRequests.Should().ContainSingle(r => r.Sub == who.Sub).Which.Body.Should().Contain("until");
        BlueId.ClientTokens.Should().Contain(t => t.Resource == FakeBlueId.Issuer + "directory" && t.Scope == "internal.users.legal_hold");
        (await UserAsync(who.Sub)).IsActive.Should().BeFalse();

        var permanent = new Dictionary<string, object> { ["permanent"] = true };
        (await PostEventAsync(BlueId.SecurityEvent("user.deleted", "user", who.Sub.ToString(), 2, permanent))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var user = await UserAsync(who.Sub);
        user.BlueIdDeletedAt.Should().NotBeNull();
        user.IsActive.Should().BeFalse();
        (await PostEventAsync(BlueId.SecurityEvent("user.restored", "user", who.Sub.ToString(), 3))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await UserAsync(who.Sub)).IsActive.Should().BeFalse("deleted for good stays deleted");
    }

    [Fact]
    public async Task BlueID_can_ask_how_the_tenant_is_doing_and_nobody_else_can()
    {
        var who = FakeBlueId.Person.Member();
        (await factory.BearerClient(who).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        using var c = factory.CreateClient();

        var ok = await Status(c, FakeBlueId.TenantA, BlueId.StatusToken(FakeBlueId.TenantA));
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await ok.ReadJsonAsync();
        body.GetProperty("provisioned").GetBoolean().Should().BeTrue();
        body.GetProperty("activeUsers").GetInt64().Should().BeGreaterThan(0);
        body.GetProperty("storageBytes").GetInt64().Should().BeGreaterThanOrEqualTo(0);

        // One nobody has signed in from (other tests do sign people of tenant B in).
        var stranger = Guid.NewGuid().ToString();
        var other = await Status(c, stranger, BlueId.StatusToken(stranger));
        (await other.ReadJsonAsync()).GetProperty("provisioned").GetBoolean().Should().BeFalse();

        (await Status(c, FakeBlueId.TenantB, BlueId.StatusToken(FakeBlueId.TenantA))).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "tid must match the path");
        (await Status(c, FakeBlueId.TenantA, BlueId.AccessToken(who))).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "only blueid-status+jwt");
        (await Status(c, FakeBlueId.TenantA, null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- helpers

    private static long _tenantSeq = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>The tenant is one subject for bid_seq across tests: always a higher number.</summary>
    /// <summary>The one bid_seq counter of the tenant subject for every test class (a larger seq elsewhere would make these events "old").</summary>
    internal static long NextTenantSeq() => Interlocked.Increment(ref _tenantSeq);

    private async Task<HttpResponseMessage> PostEventAsync(string set)
    {
        using var c = factory.CreateClient();
        var content = new StringContent(set, Encoding.ASCII);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/secevent+jwt");
        return await c.PostAsync("/blueid/events", content);
    }

    private static async Task<System.Text.Json.JsonElement> Err(HttpResponseMessage res) =>
        System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();

    private static FormUrlEncodedContent Form(string logoutToken) => new(new Dictionary<string, string> { ["logout_token"] = logoutToken });

    private static async Task<HttpResponseMessage> Status(HttpClient c, string tid, string? token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/blueid/tenants/{tid}/status");
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await c.SendAsync(req);
    }

    private async Task<User> UserAsync(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking().SingleAsync(u => u.Id == id);
    }

    private async Task SetActiveAsync(Guid id, bool active)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, active));
    }

    private async Task<HubConnection> ConnectHubAsync(string token)
    {
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/notifications"), o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>(token);
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            }).Build();
        await hub.StartAsync();
        return hub;
    }

    /// <summary>The web's BFF sign-in (as in BlueIdSignInTests): the returned client holds only the session cookie.</summary>
    private async Task<HttpClient> SignInBrowserAsync(FakeBlueId.Person who)
    {
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        var challenge = await browser.GetAsync("/api/v1/auth/signin");
        var authorize = challenge.Headers.Location!;
        var query = System.Web.HttpUtility.ParseQueryString(authorize.Query);
        var code = BlueId.Authorize(authorize, who);
        var callback = await browser.PostAsync(new Uri(query["redirect_uri"]!).AbsolutePath,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = code, ["state"] = query["state"]! }));
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect, await callback.Content.ReadAsStringAsync());
        (await browser.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        return browser;
    }
}
