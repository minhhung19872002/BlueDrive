using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BlueDrive.Api.Infrastructure;
using BlueDrive.IntegrationTests.Infrastructure;
using BlueID.AspNetCore;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// What BlueDrive relies on in BlueID.AspNetCore, each pinned to a guarantee of BlueID docs/11 section 7 "Tham chiếu gói" (1.20) or of
/// the contract docs/05. BlueDrive does not rely on anything listed there as "không được dựa vào", nor on anything not written
/// (docs/00-quyet-dinh-ky-thuat-bluesite.md 25). When an upgrade of the package changes one of these, a test here turns red first.
/// </summary>
[Collection(BlueIdApiCollection.Name)]
public class BlueIdPackageContractTests(BlueIdApiFactory factory)
{
    private FakeBlueId BlueId => factory.BlueId;

    /// <summary>docs/11 "Nhiều nút": shared stores registered before <c>AddBlueId</c> are the ones used.</summary>
    [Fact]
    public void The_shared_revocation_and_event_stores_registered_before_AddBlueId_are_used()
    {
        factory.Services.GetRequiredService<IBlueIdRevocations>().Should().BeOfType<PgBlueIdRevocations>();
        factory.Services.GetRequiredService<IBlueIdEventStore>().Should().BeOfType<PgBlueIdEventStore>();
    }

    /// <summary>docs/11 "Sự kiện" + docs/05 7.1/7.2: a valid SET → 202 and one call of the handlers with the event's parts; marked in the store.</summary>
    [Fact]
    public async Task A_pushed_event_reaches_the_handlers_once_with_its_parts_and_is_marked_in_the_shared_store()
    {
        var sub = Guid.NewGuid().ToString();
        var jti = Guid.NewGuid().ToString();
        var toe = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3);
        var set = BlueId.SecurityEvent("user.updated", "user", sub, 7, new() { ["changed"] = new[] { "displayName" } }, toe, jti: jti);
        (await PostEventAsync(set)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var e = factory.Recorded.Of(jti).Should().ContainSingle().Subject;
        e.Type.Should().Be("user.updated", "the type without urn:blueid:event: and :v1");
        e.Version.Should().Be(1);
        e.SubjectType.Should().Be("user");
        e.SubjectId.Should().Be(sub);
        e.TenantId.Should().Be(FakeBlueId.TenantA);
        e.Seq.Should().Be(7);
        e.Toe.Should().Be(toe);
        e.Payload.GetProperty("changed")[0].GetString().Should().Be("displayName");

        var store = factory.Services.GetRequiredService<IBlueIdEventStore>();
        (await store.SeenAsync(jti, default)).Should().BeTrue();
        (await store.LastSeqAsync("user", sub, default)).Should().Be(7);
    }

    /// <summary>docs/05 7.4, <c>BlueId:PollEvents</c>: what BlueID could not deliver is fetched, handled like a push and acknowledged.</summary>
    [Fact]
    public async Task Events_that_could_not_be_delivered_are_fetched_when_polling_is_on()
    {
        var person = FakeBlueId.Person.Member();
        var client = factory.BearerClient(person);
        (await client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var jti = Guid.NewGuid().ToString();
        BlueId.Undelivered[jti] = BlueId.SecurityEvent("user.disabled", "user", person.Sub.ToString(), 1, toe: DateTimeOffset.UtcNow.AddSeconds(5), jti: jti);
        await using var polling = factory.WithWebHostBuilder(b => b.UseSetting("BlueId:PollEvents", "true"));
        using var started = polling.CreateClient();
        for (var i = 0; i < 100 && !BlueId.Undelivered.IsEmpty; i++) await Task.Delay(100);
        BlueId.Undelivered.Should().BeEmpty("the event was handled and acknowledged");
        await Task.Delay(1100); // the other node reads the revocations every second
        (await client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>docs/11: duplicate <c>jti</c> and an older <c>bid_seq</c> of the subject are dropped (202, no handler call).</summary>
    [Fact]
    public async Task Duplicates_and_older_sequence_numbers_never_reach_the_handlers()
    {
        var sub = Guid.NewGuid().ToString();
        var first = BlueId.SecurityEvent("user.updated", "user", sub, 10);
        (await PostEventAsync(first)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await PostEventAsync(first)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var older = Guid.NewGuid().ToString();
        (await PostEventAsync(BlueId.SecurityEvent("user.updated", "user", sub, 9, jti: older))).StatusCode.Should().Be(HttpStatusCode.Accepted);

        factory.Recorded.All.Count(x => x.Event.SubjectId == sub).Should().Be(1);
        factory.Recorded.Of(older).Should().BeEmpty();
    }

    /// <summary>docs/11: a handler that throws → the event is not marked and the receiver answers an error BlueID retries (docs/05 7.3: 5xx).</summary>
    [Fact]
    public async Task A_failing_handler_leaves_the_event_unmarked_and_answers_an_error_BlueID_retries()
    {
        var sub = Guid.NewGuid().ToString();
        var jti = Guid.NewGuid().ToString();
        factory.Recorded.FailOnce[jti] = true;
        var set = BlueId.SecurityEvent("user.updated", "user", sub, 1, jti: jti);

        var failed = await PostEventAsync(set);
        failed.StatusCode.Should().Be(HttpStatusCode.InternalServerError, "docs/11 7: 500 when a handler throws, BlueID sends again");
        (await factory.Services.GetRequiredService<IBlueIdEventStore>().SeenAsync(jti, default)).Should().BeFalse();

        (await PostEventAsync(set)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Recorded.Of(jti).Should().HaveCount(2, "delivered again, handled again");
        (await factory.Services.GetRequiredService<IBlueIdEventStore>().SeenAsync(jti, default)).Should().BeTrue();
    }

    public static TheoryData<string, string, string, string> RevokingEvents => new()
    {
        // type, subject type, payload JSON, reason (docs/05 7.6)
        { "user.disabled", "user", """{"reason":"admin_action"}""", "user_disabled" },
        { "user.deleted", "user", """{"permanent":false}""", "user_deleted" },
        { "user.sessions_revoked", "user", """{"reason":"admin_action","sessionIds":null}""", "sessions_revoked" },
        { "user.sessions_revoked", "user", """{"reason":"admin_action","sessionIds":["sid-under-test"]}""", "sessions_revoked" },
        { "user.credentials_changed", "user", """{"kind":"password"}""", "password_changed" },
        { "tenant.suspended", "tenant", """{"reason":"billing"}""", "tenant_suspended" },
        { "tenant.deleted", "tenant", """{"deletedAt":"2026-11-30T00:00:00Z"}""", "tenant_suspended" },
    };

    public static TheoryData<string, string> NonRevokingEvents => new()
    {
        { "user.credentials_changed", """{"kind":"mfa_added"}""" },
        { "user.credentials_changed", """{"kind":"app_password_revoked","appPasswordId":"x"}""" },
        { "user.license_changed", """{"added":[],"removed":["drive.standard"]}""" },
        { "app.consent_revoked", """{"clientId":"bluedrive","scopes":["drive.read"]}""" },
        { "user.updated", """{"changed":["displayName"]}""" },
    };

    /// <summary>docs/11 7 "IBlueIdRevocations": exactly the listed events record a revocation; these do not (BlueDrive revokes itself when it must).</summary>
    [Theory]
    [MemberData(nameof(NonRevokingEvents))]
    public async Task Other_events_record_no_revocation(string type, string payloadJson)
    {
        var sub = Guid.NewGuid().ToString();
        var payload = JsonDocument.Parse(payloadJson).RootElement.EnumerateObject().ToDictionary(p => p.Name, p => Plain(p.Value));
        var jti = Guid.NewGuid().ToString();
        (await PostEventAsync(BlueId.SecurityEvent(type, "user", sub, 1, payload, tenant: "0b9f3c1e-0000-4000-8000-0000000000cc", jti: jti)))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Recorded.All.Single(x => x.Event.Jti == jti).RevokedBefore.Should().BeNull();
    }

    /// <summary>docs/11 "Thu hồi": these events are recorded in <c>IBlueIdRevocations</c> before the product's handler runs.</summary>
    [Theory]
    [MemberData(nameof(RevokingEvents))]
    public async Task Revoking_events_are_recorded_before_the_handlers_run(string type, string subjectType, string payloadJson, string reason)
    {
        // A tenant of its own (no other test is shut out); the API serves TenantA only, so its handler ignores it.
        var subject = Guid.NewGuid().ToString();
        // A tenant of its own (deleted or suspended), so no other test is shut out.
        var tenant = subjectType == "tenant" ? subject : "0b9f3c1e-0000-4000-8000-0000000000cc";
        var payload = JsonDocument.Parse(payloadJson).RootElement.EnumerateObject().ToDictionary(p => p.Name, p => Plain(p.Value));
        var jti = Guid.NewGuid().ToString();
        (await PostEventAsync(BlueId.SecurityEvent(type, subjectType, subject, 1, payload, tenant: tenant, jti: jti))).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var (_, revokedBefore) = factory.Recorded.All.Single(x => x.Event.Jti == jti);
        revokedBefore.Should().NotBeNull($"{type} is recorded before the handler");
        revokedBefore!.Reason.Should().Be(reason);
        if (type == "tenant.suspended")
            (await PostEventAsync(BlueId.SecurityEvent("tenant.resumed", "tenant", subject, 2, tenant: tenant))).StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    /// <summary>docs/11 "Sự kiện": tenant.resumed lifts the suspension before the handlers run.</summary>
    [Fact]
    public async Task Tenant_resumed_lifts_the_suspension_before_the_handlers_run()
    {
        var tenant = Guid.NewGuid().ToString();
        (await PostEventAsync(BlueId.SecurityEvent("tenant.suspended", "tenant", tenant, 1, tenant: tenant))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var jti = Guid.NewGuid().ToString();
        (await PostEventAsync(BlueId.SecurityEvent("tenant.resumed", "tenant", tenant, 2, tenant: tenant, jti: jti))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Recorded.All.Single(x => x.Event.Jti == jti).RevokedBefore.Should().BeNull();
    }

    /// <summary>docs/11 + docs/05 7.6: a revoked, still valid access token → 401 with the re-challenge (insufficient_claims, reason, nbf = toe).</summary>
    [Fact]
    public async Task A_revoked_access_token_gets_the_insufficient_claims_challenge_of_the_contract()
    {
        var who = FakeBlueId.Person.Member();
        var token = BlueId.AccessToken(who, DateTime.UtcNow.AddSeconds(-10));
        (await factory.BearerClient(who, token).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var toe = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 2);
        (await PostEventAsync(BlueId.SecurityEvent("user.credentials_changed", "user", who.Sub.ToString(), 1, new() { ["kind"] = "password" }, toe)))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);

        var res = await factory.BearerClient(who, token).GetAsync("/api/v1/auth/me");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var header = res.Headers.WwwAuthenticate.Single();
        header.Scheme.Should().Be("Bearer");
        var p = header.Parameter!;
        p.Should().Contain("error=\"insufficient_claims\"").And.Contain("error_description=\"token revoked: password_changed\"");
        var claims = System.Text.RegularExpressions.Regex.Match(p, "claims=\"([^\"]+)\"").Groups[1].Value;
        using var doc = JsonDocument.Parse(Base64UrlEncoder.Decode(claims));
        var nbf = doc.RootElement.GetProperty("access_token").GetProperty("nbf");
        nbf.GetProperty("essential").GetBoolean().Should().BeTrue();
        nbf.GetProperty("value").GetString().Should().Be(toe.ToUnixTimeSeconds().ToString());

        // A token issued after the event is good (contract 7.5: iat ≤ toe only).
        (await factory.BearerClient(who, BlueId.AccessToken(who, toe.UtcDateTime.AddSeconds(5))).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>JSON values as the plain .NET values the fake BlueID signs (null stays a JSON null).</summary>
    private static object Plain(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString()!,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => v.EnumerateArray().Select(x => x.GetString()!).ToArray(),
        _ => null!,
    };

    private async Task<HttpResponseMessage> PostEventAsync(string set)
    {
        using var c = factory.CreateClient();
        var content = new StringContent(set, Encoding.ASCII);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/secevent+jwt");
        return await c.PostAsync("/blueid/events", content);
    }
}
