using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>Step B7a (docs/chuyen-sang-blueid.md 3.7–3.8): tenants and the one place that knows where a tenant is kept.</summary>
[Collection(ApiCollection.Name)]
public class TenantTests(ApiFactory factory)
{
    [Fact]
    public async Task The_built_in_sign_in_has_one_tenant_that_owns_the_existing_data_and_keeps_its_files_where_they_are()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ITenantStore>();
        var tenant = await store.FindAsync(Tenancy.DefaultTenantId, default);
        tenant.Should().NotBeNull("seeded at start");
        tenant!.Status.Should().Be(TenantStatus.Active);
        (await store.PlacementAsync(Tenancy.DefaultTenantId, default)).Should().Be(new TenantPlacement(null, "", null), "the shared database and the files stored so far");
    }

    [Fact]
    public async Task A_tenant_is_created_once_however_many_nodes_meet_it_and_gets_a_store_prefix_of_its_own()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ITenantStore>();
        var id = Guid.NewGuid();
        var created = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => store.EnsureAsync(id, "Công ty A", default).AsTask()));
        created.Should().OnlyContain(t => t.Id == id && t.Name == "Công ty A");
        (await store.PlacementAsync(id, default)).StoragePrefix.Should().Be($"t/{id:N}/");
        await store.SetStatusAsync(id, TenantStatus.Suspended, default);
        (await store.FindAsync(id, default))!.Status.Should().Be(TenantStatus.Suspended);
        await store.SetStatusAsync(id, TenantStatus.Deleted, default);
        await store.SetStatusAsync(id, TenantStatus.Active, default);
        (await store.FindAsync(id, default))!.Status.Should().Be(TenantStatus.Deleted, "a deleted tenant never comes back");
        await FluentActions.Awaiting(() => store.PlacementAsync(Guid.NewGuid(), default).AsTask()).Should().ThrowAsync<MissingTenantException>();
    }
}

/// <summary>Step B7a with BlueID: a tenant is provisioned the first time it is met, and follows BlueID's tenant events.</summary>
[Collection(BlueIdApiCollection.Name)]
public class BlueIdTenantTests(BlueIdApiFactory factory)
{
    [Fact]
    public async Task The_served_tenant_is_provisioned_when_first_met_and_follows_BlueIDs_tenant_events()
    {
        (await factory.BearerClient(FakeBlueId.Person.Member()).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var tid = Guid.Parse(FakeBlueId.TenantA);
        async Task<TenantStatus?> StatusAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tid))?.Status;
        }
        (await StatusAsync()).Should().Be(TenantStatus.Active);

        try
        {
            (await PostEventAsync(factory.BlueId.SecurityEvent("tenant.suspended", "tenant", FakeBlueId.TenantA, BlueIdEventTests.NextTenantSeq(), new() { ["reason"] = "billing" })))
                .StatusCode.Should().Be(HttpStatusCode.Accepted);
            (await StatusAsync()).Should().Be(TenantStatus.Suspended);
        }
        finally
        {
            (await PostEventAsync(factory.BlueId.SecurityEvent("tenant.resumed", "tenant", FakeBlueId.TenantA, BlueIdEventTests.NextTenantSeq()))).StatusCode.Should().Be(HttpStatusCode.Accepted);
        }
        (await StatusAsync()).Should().Be(TenantStatus.Active);
    }

    private async Task<HttpResponseMessage> PostEventAsync(string set)
    {
        using var c = factory.CreateClient();
        var content = new StringContent(set, Encoding.ASCII);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/secevent+jwt");
        return await c.PostAsync("/blueid/events", content);
    }
}
