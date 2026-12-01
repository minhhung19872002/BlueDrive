using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Npgsql;

namespace BlueDrive.IntegrationTests;

/// <summary>
/// G3: behind Caddy → nginx the audit IP is the real client, not Caddy's container address, and a client cannot forge its address with
/// its own X-Forwarded-For. (Before step B9 this was checked on the IP of a built-in sign-in session; sessions are BlueID's now.)
/// </summary>
[Collection(ApiCollection.Name)]
public class ForwardedHeadersTests(ApiFactory factory)
{
    [Theory]
    [InlineData("172.18.0.7", "203.0.113.9, 172.18.0.3", "203.0.113.9")]               // client → Caddy → nginx → api
    [InlineData("172.18.0.7", "203.0.113.9, 10.0.0.2, 172.18.0.3", "203.0.113.9")]     // plus an outer proxy on the LAN
    [InlineData("172.18.0.7", "10.20.30.40, 172.18.0.3", "10.20.30.40")]               // client inside the organisation network
    [InlineData("198.51.100.4", "203.0.113.9", "198.51.100.4")]                         // direct hit with a forged header: ignored
    public async Task The_audit_ip_is_the_real_client_behind_the_proxy_chain(string connectionIp, string forwardedFor, string expectedIp)
    {
        var who = FakeBlueId.Person.Member();
        var me = factory.BearerClient(who);
        var ws = await StorageTests.PersonalWorkspaceAsync(me);
        var name = "ip-" + Guid.NewGuid().ToString("N")[..8];
        var token = factory.BlueId.AccessToken(who);
        var ctx = await factory.Server.SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(connectionIp);
            c.Request.Method = "POST";
            c.Request.Path = "/api/v1/folders";
            c.Request.Headers["X-Forwarded-For"] = forwardedFor;
            c.Request.Headers["X-Forwarded-Proto"] = "https";
            c.Request.Headers.Authorization = "Bearer " + token;
            c.Request.ContentType = "application/json";
            c.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { workspaceId = ws, name })));
        });
        ctx.Response.StatusCode.Should().BeInRange(200, 299);

        await using var conn = new NpgsqlConnection(factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT ip FROM audit_logs WHERE user_id = @u AND resource_name = @n ORDER BY id DESC LIMIT 1", conn);
        cmd.Parameters.AddWithValue("u", who.Sub);
        cmd.Parameters.AddWithValue("n", name);
        (await cmd.ExecuteScalarAsync() as string).Should().Be(expectedIp);
    }
}
