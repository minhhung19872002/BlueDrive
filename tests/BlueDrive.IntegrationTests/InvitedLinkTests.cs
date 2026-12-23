using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlueDrive.Infrastructure.Jobs;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-067: sharing with an address nobody in the organisation has — a link that opens with a code sent there, without an account.</summary>
[Collection(ApiCollection.Name)]
public class InvitedLinkTests(ApiFactory factory)
{
    private FakeEmailSender Mail => factory.Services.GetRequiredService<FakeEmailSender>();
    private static string Address(string name) => $"{name}-{Guid.NewGuid():N}@doi-tac.example";

    private async Task<(HttpClient Owner, Guid Ws, Guid Folder, Guid File, Dictionary<string, Guid> Levels)> SetUpAsync()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Hồ sơ thầu" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var file = (await StorageTests.UploadAsync(owner, ws, folder, "báo giá.txt", Encoding.UTF8.GetBytes("giá 10 triệu"))).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray()
            .ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        return (owner, ws, folder, file, levels);
    }

    private static Task<HttpResponseMessage> ShareAsync(HttpClient c, Guid item, Guid level, params string[] emails) =>
        c.PostAsJsonAsync($"/api/v1/items/{item}/permissions", new { targets = Array.Empty<object>(), emails, levelId = level, notify = true, message = "Mời anh xem" });

    private static async Task<List<JsonElement>> InvitedAsync(HttpClient c, string type, Guid item) =>
        [.. (await (await c.GetAsync($"/api/v1/share-links?resourceType={type}&resourceId={item}&invited=true")).ReadJsonAsync()).EnumerateArray()];

    private string TokenIn(string to) => Regex.Match(Mail.Sent.Last(m => m.To == to && m.Body.Contains("/s/")).Body, "/s/([^\"/]+)\"").Groups[1].Value;

    private async Task<string> CodeAsync(HttpClient c, string token, string to)
    {
        (await c.PostAsJsonAsync($"/api/v1/public/s/{token}/code", new { email = to })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        return Regex.Match(Mail.Sent.Last(m => m.To == to).Subject, @"\d{8}").Value;
    }

    private static Task<HttpResponseMessage> VerifyAsync(HttpClient c, string token, string email, string code) =>
        c.PostAsJsonAsync($"/api/v1/public/s/{token}/verify", new { email, code });

    private async Task ExpireWaitAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
        await db.ShareLinkInvites.ExecuteUpdateAsync(s => s.SetProperty(i => i.CodeSentAt, i => i.CodeSentAt!.Value.AddMinutes(-2)));
    }

    [Fact]
    public async Task A_stranger_opens_what_was_shared_with_their_address_with_a_code_and_nobody_else_does()
    {
        var (owner, ws, folder, file, levels) = await SetUpAsync();
        string an = Address("an"), binh = Address("binh");
        var shared = await ShareAsync(owner, folder, levels["viewer"], an.ToUpperInvariant(), binh);
        shared.StatusCode.Should().Be(HttpStatusCode.OK, await shared.Content.ReadAsStringAsync());
        Mail.Sent.Single(m => m.To == an).Body.Should().Contain("Mời anh xem");
        var link = (await InvitedAsync(owner, "folder", folder)).Single();
        link.GetProperty("emails").EnumerateArray().Select(e => e.GetString()).Should().BeEquivalentTo(an, binh);
        // The link tab edits the newest link it gets: this one is not among them.
        (await (await owner.GetAsync($"/api/v1/share-links?resourceType=folder&resourceId={folder}")).ReadJsonAsync()).GetArrayLength().Should().Be(0);

        var token = TokenIn(an);
        var anon = factory.CreateClient();
        (await (await anon.GetAsync($"/api/v1/public/s/{token}")).ReadJsonAsync()).GetProperty("needsCode").GetBoolean().Should().BeTrue();
        // The address of the link alone opens nothing, and the page doesn't say who is on the list.
        (await anon.PostAsJsonAsync($"/api/v1/public/s/{token}/open", new { })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var stranger = Address("la");
        (await anon.PostAsJsonAsync($"/api/v1/public/s/{token}/code", new { email = stranger })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Mail.Sent.Should().NotContain(m => m.To == stranger);

        var code = await CodeAsync(anon, token, an);
        code.Should().HaveLength(8);
        (await VerifyAsync(anon, token, binh, code)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the code belongs to the other address");
        var grant = await (await VerifyAsync(anon, token, an, code)).ReadJsonAsync();
        (await VerifyAsync(anon, token, an, code)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a code works once");
        var access = Uri.EscapeDataString(grant.GetProperty("accessToken").GetString()!);
        (await (await anon.GetAsync($"/api/v1/public/s/{token}/items?access={access}")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("name").GetString()).Should().Equal("báo giá.txt");
        (await anon.GetStringAsync($"/api/v1/public/s/{token}/content?access={access}&fileId={file}&download=true")).Should().Be("giá 10 triệu");

        async Task<bool> NeedsCodeAsync() => (await (await anon.GetAsync($"/api/v1/public/s/{token}?access={access}")).ReadJsonAsync()).GetProperty("needsCode").GetBoolean();
        (await NeedsCodeAsync()).Should().BeFalse("a reload keeps what was proved");

        // Shared again with one more person: the same link, and only who was named gets a mail.
        var chi = Address("chi");
        var before = Mail.Sent.Count(m => m.To == binh);
        (await ShareAsync(owner, folder, levels["viewer"], chi)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await InvitedAsync(owner, "folder", folder)).Single().GetProperty("emails").GetArrayLength().Should().Be(3);
        Mail.Sent.Count(m => m.To == binh).Should().Be(before);
        TokenIn(chi).Should().Be(token);

        // Taken off the list: the page already open stops too, the others keep theirs.
        var id = link.GetProperty("id").GetGuid();
        (await owner.DeleteAsync($"/api/v1/share-links/{id}/invites?email={Uri.EscapeDataString(an)}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await anon.GetAsync($"/api/v1/public/s/{token}/items?access={access}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await NeedsCodeAsync()).Should().BeTrue();
        (await VerifyAsync(anon, token, binh, await CodeAsync(anon, token, binh))).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var e in new[] { binh, chi }) await owner.DeleteAsync($"/api/v1/share-links/{id}/invites?email={Uri.EscapeDataString(e)}");
        (await anon.GetAsync($"/api/v1/public/s/{token}")).StatusCode.Should().Be(HttpStatusCode.Gone);
        _ = ws;
    }

    [Fact]
    public async Task Codes_are_one_a_minute_and_stop_after_five_wrong_tries()
    {
        var (owner, _, _, file, levels) = await SetUpAsync();
        var an = Address("an");
        (await ShareAsync(owner, file, levels["view_only"], an)).StatusCode.Should().Be(HttpStatusCode.OK);
        var token = TokenIn(an);
        var anon = factory.CreateClient();
        var code = await CodeAsync(anon, token, an);
        (await CodeAsync(anon, token, an)).Should().Be(code, "a second one within the minute is not sent");
        var wrong = code == "00000000" ? "11111111" : "00000000";
        for (var i = 0; i < 5; i++) (await VerifyAsync(anon, token, an, wrong)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await VerifyAsync(anon, token, an, code)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the tries of this code are used up");
        await ExpireWaitAsync();
        var next = await CodeAsync(anon, token, an);
        next.Should().NotBe(code);
        var grant = await (await VerifyAsync(anon, token, an, next)).ReadJsonAsync();
        // View only: no download.
        grant.GetProperty("allowDownload").GetBoolean().Should().BeFalse();
        var access = Uri.EscapeDataString(grant.GetProperty("accessToken").GetString()!);
        (await anon.GetAsync($"/api/v1/public/s/{token}/content?access={access}&download=true")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>The tests' queue delivers at once; this is the Worker's, where the code must not be readable in the job.</summary>
    [Fact]
    public async Task The_queued_mail_is_encrypted_in_the_job_and_reaches_the_address()
    {
        using var scope = factory.Services.CreateScope();
        var jobs = new KeptJobs();
        var to = Address("an");
        ActivatorUtilities.CreateInstance<HangfireUserEmailQueue>(scope.ServiceProvider, jobs).EnqueueOutside(to, "Mã xác minh: 12345678", "<b>12345678</b>");
        var job = jobs.Created.Single();
        string.Join('|', job.Args).Should().NotContain("12345678").And.NotContain(to);
        await (Task)job.Method.Invoke(scope.ServiceProvider.GetRequiredService(job.Type), [.. job.Args.Take(3), CancellationToken.None])!;
        Mail.Sent.Single(m => m.To == to).Should().Be((to, "Mã xác minh: 12345678", "<b>12345678</b>"));
    }

    private sealed class KeptJobs : IBackgroundJobClient
    {
        public List<Job> Created { get; } = [];
        public string Create(Job job, IState state) { Created.Add(job); return "1"; }
        public bool ChangeState(string jobId, IState state, string expectedState) => true;
    }

    [Fact]
    public async Task The_organisations_policy_decides_also_for_links_already_sent()
    {
        var (owner, _, folder, file, levels) = await SetUpAsync();
        var admin = await factory.AdminClientAsync();
        async Task SetAsync(string key, object value) => (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { [key] = value })).IsSuccessStatusCode.Should().BeTrue();
        var an = Address("an");
        (await ShareAsync(owner, file, levels["viewer"], an)).StatusCode.Should().Be(HttpStatusCode.OK);
        var token = TokenIn(an);
        var anon = factory.CreateClient();
        var code = await CodeAsync(anon, token, an);
        try
        {
            await SetAsync("share.external", "existing_guests");
            (await ShareAsync(owner, folder, levels["viewer"], Address("moi"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await VerifyAsync(anon, token, an, code)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            await SetAsync("share.external", "new_and_existing_guests");
            await SetAsync("guest.blocked_domains", new[] { "doi-tac.example" });
            (await ShareAsync(owner, folder, levels["viewer"], Address("moi"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            await SetAsync("share.external", "anyone");
            await SetAsync("guest.blocked_domains", Array.Empty<string>());
        }
        (await VerifyAsync(anon, token, an, code)).StatusCode.Should().Be(HttpStatusCode.OK);
        // The report of what is shared outside names them.
        (await (await admin.GetAsync("/api/v1/admin/reports/external")).Content.ReadAsStringAsync()).Should().Contain(an);
        (await ShareAsync(owner, file, levels["viewer"], "khong-phai-email")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
