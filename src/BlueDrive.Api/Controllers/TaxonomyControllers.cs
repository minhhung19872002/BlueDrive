using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Application.Features.Pages;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record TermImportBody(string Csv);

public sealed record TermGroupBody(string Name, string? Description, IReadOnlyList<Guid>? ManagerIds, IReadOnlyList<Guid>? ContributorIds = null);

public sealed record TermSetBody(Guid GroupId, string Name, string? Description, IReadOnlyDictionary<string, string>? Labels, bool CustomSort = false);

public sealed record TermBody(Guid? ParentId, string Name, IReadOnlyDictionary<string, string>? Labels, IReadOnlyList<string>? Synonyms, int SortOrder = 0, bool IsDeprecated = false, string? NavigationUrl = null);

public sealed record ReuseBody(Guid SourceTermId, Guid? ParentId);

public sealed record ContentTypeBody(ContentTypeScope Scope, Guid? ScopeId, Guid? ParentId, string Name, string? Description, IReadOnlyList<CtColumn> Columns, Guid? DocumentTemplateFileId);

public sealed record AttachBody(Guid ContentTypeId, ColumnOwnerKind Kind, Guid? WorkspaceId, bool IsDefault = false);
public sealed record AddSiteColumnBody(Guid SiteColumnId, ColumnOwnerKind Kind, Guid? WorkspaceId);

public sealed record TranslationBody(string Language, Guid? TranslatorId);

public sealed record TranslationStateBody(TranslationStatus Status, Guid? TranslatorId);

public sealed record AudiencesBody(IReadOnlyList<Guid> Audiences);

/// <summary>Term store, content types, page translations and audiences (S-601 … S-604, S-208, S-209).</summary>
[Route("api/v1")]
[RequiresProduct(Products.Sites)]
public class TaxonomyController : ApiControllerBase
{
    [HttpGet("term-store")]
    public Task<IReadOnlyList<TermGroupDto>> TermStore([FromQuery] Guid? siteId) => Mediator.Send(new TermStoreQuery(siteId));

    /// <summary>SP-239: nhóm thuật ngữ riêng của site (tạo khi chủ site dùng lần đầu).</summary>
    [HttpPost("~/api/v1/sites/{siteId:guid}/term-group")]
    public async Task<IActionResult> SiteTermGroup(Guid siteId) => Ok(new { id = await Mediator.Send(new EnsureSiteTermGroupCommand(siteId)) });

    [HttpPost("term-groups")]
    public async Task<IActionResult> AddGroup(TermGroupBody b) => Ok(new { id = await Mediator.Send(new SaveTermGroupCommand(null, b.Name, b.Description, b.ManagerIds, b.ContributorIds)) });

    [HttpPut("term-groups/{id:guid}")]
    public async Task<IActionResult> UpdateGroup(Guid id, TermGroupBody b) => Ok(new { id = await Mediator.Send(new SaveTermGroupCommand(id, b.Name, b.Description, b.ManagerIds, b.ContributorIds)) });

    [HttpDelete("term-groups/{id:guid}")]
    public async Task<IActionResult> DeleteGroup(Guid id)
    {
        await Mediator.Send(new DeleteTermGroupCommand(id));
        return NoContent();
    }

    /// <summary>Nhập một tập thuật ngữ từ CSV theo mẫu của SharePoint (SP-238).</summary>
    [HttpPost("term-groups/{id:guid}/import")]
    public Task<ImportTermSetResult> ImportSet(Guid id, TermImportBody b) => Mediator.Send(new ImportTermSetCommand(id, b.Csv));

    [HttpPost("term-sets")]
    public async Task<IActionResult> AddSet(TermSetBody b) => Ok(new { id = await Mediator.Send(new SaveTermSetCommand(null, b.GroupId, b.Name, b.Description, b.Labels, b.CustomSort)) });

    [HttpPut("term-sets/{id:guid}")]
    public async Task<IActionResult> UpdateSet(Guid id, TermSetBody b) => Ok(new { id = await Mediator.Send(new SaveTermSetCommand(id, b.GroupId, b.Name, b.Description, b.Labels, b.CustomSort)) });

    [HttpGet("term-sets/{id:guid}")]
    public Task<TermSetDto> Set(Guid id) => Mediator.Send(new GetTermSetQuery(id));

    [HttpGet("term-sets/{id:guid}/search")]
    public Task<IReadOnlyList<TermMatchDto>> Search(Guid id, [FromQuery] string? query = null, [FromQuery] string language = "en", [FromQuery] int take = 30) =>
        Mediator.Send(new SearchTermsQuery(id, query, language, take));

    [HttpPost("term-sets/{id:guid}/terms")]
    public async Task<IActionResult> AddTerm(Guid id, TermBody b) =>
        Ok(new { id = await Mediator.Send(new SaveTermCommand(null, id, b.ParentId, b.Name, b.Labels, b.Synonyms, b.SortOrder, b.IsDeprecated, b.NavigationUrl)) });

    [HttpPut("term-sets/{id:guid}/terms/{termId:guid}")]
    public async Task<IActionResult> UpdateTerm(Guid id, Guid termId, TermBody b) =>
        Ok(new { id = await Mediator.Send(new SaveTermCommand(termId, id, b.ParentId, b.Name, b.Labels, b.Synonyms, b.SortOrder, b.IsDeprecated, b.NavigationUrl)) });

    [HttpPost("term-sets/{id:guid}/reuse")]
    public async Task<IActionResult> Reuse(Guid id, ReuseBody b) => Ok(new { id = await Mediator.Send(new ReuseTermCommand(b.SourceTermId, id, b.ParentId)) });

    [HttpDelete("terms/{id:guid}")]
    public async Task<IActionResult> DeleteTerm(Guid id)
    {
        await Mediator.Send(new DeleteTermCommand(id));
        return NoContent();
    }

    [HttpGet("content-types")]
    public Task<IReadOnlyList<ContentTypeDto>> ContentTypes([FromQuery] Guid? siteId = null) => Mediator.Send(new ListContentTypesQuery(siteId));

    [HttpPost("content-types")]
    public async Task<IActionResult> AddContentType(ContentTypeBody b) =>
        Ok(new { id = await Mediator.Send(new SaveContentTypeCommand(null, b.Scope, b.ScopeId, b.ParentId, b.Name, b.Description, b.Columns, b.DocumentTemplateFileId)) });

    [HttpPut("content-types/{id:guid}")]
    public async Task<IActionResult> UpdateContentType(Guid id, ContentTypeBody b) =>
        Ok(new { id = await Mediator.Send(new SaveContentTypeCommand(id, b.Scope, b.ScopeId, b.ParentId, b.Name, b.Description, b.Columns, b.DocumentTemplateFileId)) });

    [HttpPost("content-types/{id:guid}/publish")]
    public async Task<IActionResult> Publish(Guid id) => Ok(new { pending = await Mediator.Send(new PublishContentTypeCommand(id)) });

    [HttpDelete("content-types/{id:guid}")]
    public async Task<IActionResult> DeleteContentType(Guid id)
    {
        await Mediator.Send(new DeleteContentTypeCommand(id));
        return NoContent();
    }

    /// <summary>SP-246: cột site dùng được ở một site (của tổ chức, hub, site).</summary>
    [HttpGet("site-columns")]
    public Task<IReadOnlyList<SiteColumnDto>> SiteColumns([FromQuery] Guid? siteId = null) => Mediator.Send(new ListSiteColumnsQuery(siteId));

    [HttpPost("site-columns")]
    public async Task<IActionResult> AddSiteColumn(SaveSiteColumnCommand cmd) => Ok(new { id = await Mediator.Send(cmd with { Id = null }) });

    [HttpPut("site-columns/{id:guid}")]
    public async Task<IActionResult> UpdateSiteColumn(Guid id, SaveSiteColumnCommand cmd) => Ok(new { id = await Mediator.Send(cmd with { Id = id }) });

    [HttpDelete("site-columns/{id:guid}")]
    public async Task<IActionResult> DeleteSiteColumn(Guid id)
    {
        await Mediator.Send(new DeleteSiteColumnCommand(id));
        return NoContent();
    }

    [HttpGet("containers/{id:guid}/site-columns")]
    public Task<IReadOnlyList<SiteColumnDto>> SiteColumnsFor(Guid id, [FromQuery] ColumnOwnerKind kind, [FromQuery] Guid? workspaceId = null) =>
        Mediator.Send(new ContainerSiteColumnsQuery(id, kind, workspaceId));

    /// <summary>Thêm cột site vào danh sách / thư viện.</summary>
    [HttpPost("containers/{id:guid}/site-columns")]
    public async Task<IActionResult> AddSiteColumnTo(Guid id, AddSiteColumnBody b) => Ok(new { id = await Mediator.Send(new AddSiteColumnCommand(id, b.Kind, b.WorkspaceId, b.SiteColumnId)) });

    [HttpGet("containers/{id:guid}/content-types")]
    public Task<IReadOnlyList<ContentTypeLinkDto>> Linked(Guid id, [FromQuery] ColumnOwnerKind kind, [FromQuery] Guid? workspaceId = null) =>
        Mediator.Send(new ContainerContentTypesQuery(id, kind, workspaceId));

    [HttpPost("containers/{id:guid}/content-types")]
    public async Task<IActionResult> Attach(Guid id, AttachBody b) => Ok(new { note = await Mediator.Send(new AttachContentTypeCommand(id, b.Kind, b.WorkspaceId, b.ContentTypeId, b.IsDefault)) });

    [HttpDelete("containers/{id:guid}/content-types/{typeId:guid}")]
    public async Task<IActionResult> Detach(Guid id, Guid typeId)
    {
        await Mediator.Send(new DetachContentTypeCommand(id, typeId));
        return NoContent();
    }

    [HttpPost("pages/{id:guid}/translations")]
    public async Task<IActionResult> Translate(Guid id, TranslationBody b) => Ok(new { id = await Mediator.Send(new CreateTranslationCommand(id, b.Language, b.TranslatorId)) });

    [HttpPut("pages/{id:guid}/translation")]
    public async Task<IActionResult> TranslationState(Guid id, TranslationStateBody b)
    {
        await Mediator.Send(new UpdateTranslationCommand(id, b.Status, b.TranslatorId));
        return NoContent();
    }

    [HttpPut("pages/{id:guid}/audiences")]
    public async Task<IActionResult> Audiences(Guid id, AudiencesBody b)
    {
        await Mediator.Send(new SetPageAudiencesCommand(id, b.Audiences));
        return NoContent();
    }
}
