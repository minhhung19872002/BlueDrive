using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.M365;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record M365ConnectionBody(string Name, string DirectoryId, string ClientId, string? Secret, DateTime? SecretExpiresAt);

public sealed record M365ResolveBody(string Url);

public sealed record M365MigrationBody(Guid ConnectionId, string Name, IReadOnlyList<string>? SiteUrls, IReadOnlyList<string>? OneDrives, M365MigrationOptions? Options);

/// <summary>BlueSite admin center → "Chuyển dữ liệu từ Microsoft 365" (docs/chuyen-tu-microsoft365.md). The handlers check <c>site.admin</c>.</summary>
[Route("api/v1/migrations/m365")]
[RequiresProduct(Products.Sites)]
public class M365MigrationController : ApiControllerBase
{
    [HttpGet("connections")]
    public Task<IReadOnlyList<M365ConnectionDto>> Connections() => Mediator.Send(new ListM365ConnectionsQuery());

    [HttpPost("connections")]
    public Task<M365ConnectionDto> AddConnection(M365ConnectionBody b) =>
        Mediator.Send(new SaveM365ConnectionCommand(null, b.Name, b.DirectoryId, b.ClientId, b.Secret, b.SecretExpiresAt));

    [HttpPut("connections/{id:guid}")]
    public Task<M365ConnectionDto> UpdateConnection(Guid id, M365ConnectionBody b) =>
        Mediator.Send(new SaveM365ConnectionCommand(id, b.Name, b.DirectoryId, b.ClientId, b.Secret, b.SecretExpiresAt));

    /// <summary>Makes a certificate for the connection (replacing one it had); its public part goes on the Entra application.</summary>
    [HttpPost("connections/{id:guid}/certificate")]
    public Task<M365ConnectionDto> CreateCertificate(Guid id, [FromQuery] int months = 6) => Mediator.Send(new CreateM365CertificateCommand(id, months));

    /// <summary>The public part of the connection's certificate (.cer) to upload in Entra → Certificates &amp; secrets.</summary>
    [HttpGet("connections/{id:guid}/certificate.cer")]
    public async Task<IActionResult> Certificate(Guid id) =>
        File(await Mediator.Send(new GetM365CertificateQuery(id)), "application/pkix-cert", $"bluedrive-m365-{id:N}.cer");

    [HttpDelete("connections/{id:guid}/secret")]
    public Task<M365ConnectionDto> RemoveSecret(Guid id) => Mediator.Send(new RemoveM365SecretCommand(id));

    [HttpDelete("connections/{id:guid}")]
    public async Task<IActionResult> DeleteConnection(Guid id)
    {
        await Mediator.Send(new DeleteM365ConnectionCommand(id));
        return NoContent();
    }

    [HttpPost("connections/{id:guid}/check")]
    public Task<M365ConnectionDto> Check(Guid id) => Mediator.Send(new CheckM365ConnectionCommand(id));

    [HttpPost("connections/{id:guid}/resolve-site")]
    public Task<M365SiteRef> ResolveSite(Guid id, M365ResolveBody b) => Mediator.Send(new ResolveM365SiteQuery(id, b.Url));

    [HttpGet]
    public Task<IReadOnlyList<M365MigrationDto>> Migrations() => Mediator.Send(new ListM365MigrationsQuery());

    [HttpPost]
    public Task<M365MigrationDto> Create(M365MigrationBody b) =>
        Mediator.Send(new CreateM365MigrationCommand(b.ConnectionId, b.Name, b.SiteUrls ?? [], b.OneDrives ?? [], b.Options));

    [HttpGet("{id:guid}")]
    public Task<M365MigrationDto> Get(Guid id) => Mediator.Send(new GetM365MigrationQuery(id));

    [HttpPost("{id:guid}/scan")]
    public Task<M365MigrationDto> Scan(Guid id) => Mediator.Send(new StartM365ScanCommand(id));

    [HttpPost("{id:guid}/dry-run")]
    public Task<M365MigrationDto> DryRun(Guid id) => Mediator.Send(new StartM365RunCommand(id, true));

    [HttpPost("{id:guid}/run")]
    public Task<M365MigrationDto> Run(Guid id) => Mediator.Send(new StartM365RunCommand(id, false));

    [HttpGet("{id:guid}/report")]
    public Task<M365ReportDto> Report(Guid id) => Mediator.Send(new GetM365ReportQuery(id));

    [HttpGet("{id:guid}/report/export")]
    public async Task<IActionResult> ExportReport(Guid id, [FromQuery] string format = "xlsx")
    {
        var file = await Mediator.Send(new ExportM365ReportQuery(id, format));
        return File(file.Content, file.ContentType, file.FileName);
    }
}
