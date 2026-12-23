using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Localization;
using BlueDrive.Application.Features.CloudImport;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record CloudConnectionBody(string Name, string Provider, CloudCredential? Credential);

public sealed record CloudMigrationBody(Guid ConnectionId, string Name, IReadOnlyList<CloudMapping>? Mappings, CloudMoveOptions? Options);

/// <summary>Administration → "Chuyển dữ liệu": files from Google Workspace, Dropbox and Box (SP-307). The handlers check <c>workspace.admin</c>.</summary>
[Route("api/v1/migrations/cloud")]
public class CloudMigrationController : ApiControllerBase
{
    [HttpGet("connections")]
    public async Task<IReadOnlyList<CloudConnectionDto>> Connections() => In(await Mediator.Send(new ListCloudConnectionsQuery()));

    [HttpPost("connections")]
    public async Task<CloudConnectionDto> Add(CloudConnectionBody b) => In(await Mediator.Send(new SaveCloudConnectionCommand(null, b.Name, b.Provider, b.Credential)));

    [HttpPut("connections/{id:guid}")]
    public async Task<CloudConnectionDto> Update(Guid id, CloudConnectionBody b) => In(await Mediator.Send(new SaveCloudConnectionCommand(id, b.Name, b.Provider, b.Credential)));

    [HttpPost("connections/{id:guid}/check")]
    public async Task<CloudConnectionDto> Check(Guid id) => In(await Mediator.Send(new CheckCloudConnectionCommand(id)));

    [HttpDelete("connections/{id:guid}/credential")]
    public async Task<CloudConnectionDto> RemoveCredential(Guid id) => In(await Mediator.Send(new RemoveCloudCredentialCommand(id)));

    [HttpDelete("connections/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await Mediator.Send(new DeleteCloudConnectionCommand(id));
        return NoContent();
    }

    /// <summary>Shared drives of Google, team folders of Dropbox; empty for Box.</summary>
    [HttpGet("connections/{id:guid}/shared-drives")]
    public Task<IReadOnlyList<CloudSharedDrive>> SharedDrives(Guid id) => Mediator.Send(new ListCloudSharedDrivesQuery(id));

    [HttpGet]
    public async Task<IReadOnlyList<CloudMigrationDto>> Migrations() => In(await Mediator.Send(new ListCloudMigrationsQuery()));

    [HttpPost]
    public async Task<CloudMigrationDto> Create(CloudMigrationBody b) => In(await Mediator.Send(new CreateCloudMigrationCommand(b.ConnectionId, b.Name, b.Mappings ?? [], b.Options)));

    [HttpPost("{id:guid}/dry-run")]
    public async Task<CloudMigrationDto> DryRun(Guid id) => In(await Mediator.Send(new StartCloudMigrationCommand(id, true)));

    [HttpPost("{id:guid}/run")]
    public async Task<CloudMigrationDto> Run(Guid id) => In(await Mediator.Send(new StartCloudMigrationCommand(id, false)));

    [HttpGet("{id:guid}/report/export")]
    public async Task<IActionResult> Export(Guid id, [FromQuery] string format = "xlsx")
    {
        var file = await Mediator.Send(new ExportCloudMigrationQuery(id, format));
        return File(file.Content, file.ContentType, file.FileName);
    }

    // What the run wrote down is Vietnamese, like every message of the code: read in the language asked for.
    private static CloudConnectionDto In(CloudConnectionDto c) => c with { CheckError = c.CheckError is { } e ? ServerText.Localize(e) : null };
    private static IReadOnlyList<CloudConnectionDto> In(IReadOnlyList<CloudConnectionDto> all) => [.. all.Select(In)];
    private static CloudMigrationDto In(CloudMigrationDto m) => m with { Error = m.Error is { } e ? ServerText.Localize(e) : null, DryRun = In(m.DryRun), LastRun = In(m.LastRun) };
    private static IReadOnlyList<CloudMigrationDto> In(IReadOnlyList<CloudMigrationDto> all) => [.. all.Select(In)];
    private static CloudRunResult? In(CloudRunResult? r) => r is null ? null : r with { Sources = [.. r.Sources.Select(s => s with { Problems = [.. s.Problems.Select(ServerText.Localize)] })] };
}
