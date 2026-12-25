using Microsoft.AspNetCore.Hosting;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>A second API on its own database (the BlueID tests that change tenant-wide state, kept apart from the main collection).</summary>
public sealed class BlueIdApiFactory : ApiFactory
{
    /// <summary>BlueSite at its own addresses (SiteAddressTests); the other tests call "localhost", BlueDrive's address.</summary>
    protected override void ConfigureMore(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureMore(builder);
        builder.UseSetting("Sites:BaseUrl", "https://bluesite.test");
    }
}

[Xunit.CollectionDefinition(Name)]
public sealed class BlueIdApiCollection : Xunit.ICollectionFixture<BlueIdApiFactory>
{
    public const string Name = "blueid-api";
}

/// <summary>What event handlers were given, and whether the revocation was already recorded at that moment.</summary>
public sealed class RecordedEvents
{
    public System.Collections.Concurrent.ConcurrentQueue<(BlueID.AspNetCore.BlueIdEvent Event, BlueID.AspNetCore.Revocation? RevokedBefore)> All { get; } = new();
    /// <summary>jti values whose first delivery makes the handler throw.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, bool> FailOnce { get; } = new();

    public IReadOnlyList<BlueID.AspNetCore.BlueIdEvent> Of(string jti) => All.Where(x => x.Event.Jti == jti).Select(x => x.Event).ToList();
}

public sealed class RecordingEventHandler(RecordedEvents recorded, BlueID.AspNetCore.IBlueIdRevocations revocations) : BlueID.AspNetCore.IBlueIdEventHandler
{
    public async Task HandleAsync(BlueID.AspNetCore.BlueIdEvent e, CancellationToken ct)
    {
        // The principal a token of this subject would give, issued a second before the event (sid = the subject id, for sessions).
        var claims = new List<System.Security.Claims.Claim> { new("tid", e.TenantId), new("iat", e.Toe.AddSeconds(-1).ToUnixTimeSeconds().ToString()) };
        if (e.SubjectType == "user") claims.Add(new("sub", e.SubjectId));
        if (e.Payload.ValueKind == System.Text.Json.JsonValueKind.Object && e.Payload.TryGetProperty("sessionIds", out var sids)
            && sids.ValueKind == System.Text.Json.JsonValueKind.Array && sids.GetArrayLength() > 0)
            claims.Add(new("sid", sids[0].GetString()!));
        var revoked = await revocations.CheckAsync(new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(claims)), ct);
        recorded.All.Enqueue((e, revoked));
        if (recorded.FailOnce.TryRemove(e.Jti, out _)) throw new InvalidOperationException("test: the handler fails once");
    }
}
