using System.Text.Json;
using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Comments;
using BlueDrive.Application.Features.Lists;
using BlueDrive.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record CreateListBody(string Title, string? Description, ListTemplate Template = ListTemplate.Custom, Guid? CopyFromListId = null, bool ShowInNavigation = false);

public sealed record UpdateListBody(string Title, string? Description, ListSettings Settings);

public sealed record EnabledBody(bool Enabled);

public sealed record ListColumnBody(string Name, ColumnType Type, bool Required = false, bool Unique = false, JsonElement? DefaultValue = null, string? Validation = null,
    string? ValidationMessage = null, IReadOnlyList<string>? Choices = null, Guid? CatalogId = null, string? Description = null, JsonElement? Format = null,
    bool IsIndexed = false, JsonElement? TitleTranslations = null, string? Formula = null, ColumnType? ResultType = null, Guid? LookupListId = null,
    string? LookupColumn = null, IReadOnlyList<string>? LookupExtra = null, LookupDeleteBehavior LookupDelete = LookupDeleteBehavior.Restrict, Guid? TermSetId = null,
    bool Multi = false, string? Currency = null, bool Hidden = false, int SortOrder = 0);

public sealed record OrderBody(IReadOnlyList<Guid> Order);

public sealed record ListViewBody(string Name, ViewKind Kind, bool Personal, bool IsDefault, IReadOnlyList<string> Columns, string? SortBy = null, bool SortDescending = false,
    IReadOnlyList<ListFilter>? Filters = null, string? GroupBy = null, string? GroupBy2 = null, bool GroupDescending = false, string? BoardColumn = null,
    string? CalendarStart = null, string? CalendarEnd = null, JsonElement? Card = null, JsonElement? Totals = null, JsonElement? Format = null,
    string? SortBy2 = null, bool SortDescending2 = false);

public sealed record ListItemsBody(Guid? ViewId = null, IReadOnlyList<ListFilter>? Filters = null, string? SortBy = null, bool? SortDescending = null, string? Search = null,
    string? Cursor = null, int Page = 1, int PageSize = 100, bool IncludeTotal = true, bool IgnoreViewFilters = false, bool NoGroups = false);

public sealed record ItemValuesBody(IReadOnlyDictionary<string, JsonElement> Values);

public sealed record BulkItemsBody(IReadOnlyList<ItemPatch> Items);

public sealed record IdsBody(IReadOnlyList<Guid> Ids);

public sealed record ListRuleBody(string? Name, ListRuleTrigger Trigger, JsonElement Condition, ListRuleAction Action, JsonElement Recipients, bool Enabled = true, bool Personal = false);

public sealed record ExportListBody(Guid? ViewId = null, IReadOnlyList<ListFilter>? Filters = null, string? Search = null, string Format = "xlsx");

/// <summary>Lists of a site (S-401 …): create blank / from a template / from a list / from a file.</summary>
[Route("api/v1/sites/{siteId:guid}/lists")]
[RequiresProduct(Products.Sites)]
public class SiteListsController : ApiControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ListSummaryDto>> List(Guid siteId) => Mediator.Send(new ListSitesListsQuery(siteId));

    [HttpGet("deleted")]
    public Task<IReadOnlyList<ListSummaryDto>> Deleted(Guid siteId) => Mediator.Send(new ListDeletedListsQuery(siteId));

    [HttpPost]
    public async Task<IActionResult> Create(Guid siteId, CreateListBody body)
    {
        var id = await Mediator.Send(new CreateListCommand(siteId, body.Title, body.Description, body.Template, body.CopyFromListId, body.ShowInNavigation));
        return Ok(new { id });
    }

    [HttpPost("import/preview")]
    [RequestSizeLimit(ListImportExportHandlers.MaxFileBytes + 1024 * 1024)]
    public async Task<ImportPreview> Preview(Guid siteId, IFormFile file)
    {
        await using var s = file.OpenReadStream();
        return await Mediator.Send(new PreviewListImportCommand(file.FileName, s));
    }

    /// <summary>Multipart: file, title, description, columns (JSON array of { header, name, type, isTitle }).</summary>
    [HttpPost("import")]
    [RequestSizeLimit(ListImportExportHandlers.MaxFileBytes + 1024 * 1024)]
    public async Task<ImportResult> CreateFromFile(Guid siteId, IFormFile file, [FromForm] string title, [FromForm] string? description, [FromForm] string columns)
    {
        List<ImportColumnChoice> chosen;
        try { chosen = JsonSerializer.Deserialize<List<ImportColumnChoice>>(columns, ListFormat.Web) ?? []; }
        catch (JsonException) { throw new AppException("Danh sách cột không hợp lệ."); }
        await using var s = file.OpenReadStream();
        return await Mediator.Send(new CreateListFromFileCommand(siteId, title, description, file.FileName, s, chosen));
    }
}

[Route("api/v1/list-templates")]
[RequiresProduct(Products.Sites)]
public class ListTemplatesController : ApiControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ListTemplateDto>> List([FromQuery] string language = "en") => Mediator.Send(new ListTemplatesQuery(language));
}

/// <summary>Danh sách mở gần đây ở mọi site (SP-230, trang chủ Lists).</summary>
[Route("api/v1/lists")]
[RequiresProduct(Products.Sites)]
public class MyListsController : ApiControllerBase
{
    [HttpGet("recent")]
    public Task<IReadOnlyList<RecentListDto>> Recent([FromQuery] int take = 30) => Mediator.Send(new ListRecentListsQuery(take));

    [HttpGet("favorites")]
    public Task<IReadOnlyList<RecentListDto>> Favorites([FromQuery] int take = 100) => Mediator.Send(new ListRecentListsQuery(take, true));

    /// <summary>Danh sách cá nhân của người gọi (SP-231).</summary>
    [HttpGet("personal")]
    public Task<IReadOnlyList<RecentListDto>> Personal() => Mediator.Send(new ListPersonalListsQuery());

    /// <summary>Danh sách cá nhân đã xoá của người gọi; khôi phục bằng <c>POST /lists/{id}/restore</c>.</summary>
    [HttpGet("personal/deleted")]
    public Task<IReadOnlyList<ListSummaryDto>> PersonalDeleted() => Mediator.Send(new ListDeletedPersonalListsQuery());

    /// <summary>Nơi chứa danh sách cá nhân của người gọi, tạo ở lần đầu; danh sách mới tạo ở <c>/sites/{id}/lists</c> như mọi site.</summary>
    [HttpPost("personal/site")]
    public Task<PersonalSiteDto> PersonalSite([FromBody] PersonalSiteBody body) => Mediator.Send(new EnsurePersonalSiteCommand(body.Language));

    public sealed record PersonalSiteBody(string? Language = null);

    /// <summary>Đánh dấu / bỏ đánh dấu yêu thích một danh sách.</summary>
    [HttpPut("{id:guid}/favorite")]
    public async Task<IActionResult> Favorite(Guid id, [FromBody] FavoriteBody body)
    {
        await Mediator.Send(new SetListFavoriteCommand(id, body.Favorite));
        return NoContent();
    }

    public sealed record FavoriteBody(bool Favorite);

    [HttpPost("{id:guid}/visit")]
    public async Task<IActionResult> Visit(Guid id)
    {
        await Mediator.Send(new VisitListCommand(id));
        return NoContent();
    }
}

/// <summary>A list: settings, columns, views, form, rules, items, export and import (spec 6.4).</summary>
[Route("api/v1/lists/{id:guid}")]
[RequiresProduct(Products.Sites)]
public class ListsController : ApiControllerBase
{
    [HttpGet]
    public Task<ListDto> Get(Guid id) => Mediator.Send(new GetListQuery(id));

    [HttpPut]
    public async Task<IActionResult> Update(Guid id, UpdateListBody body)
    {
        await Mediator.Send(new UpdateListCommand(id, body.Title, body.Description, body.Settings));
        return NoContent();
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(Guid id)
    {
        await Mediator.Send(new DeleteListCommand(id));
        return NoContent();
    }

    [HttpPost("restore")]
    public async Task<IActionResult> Restore(Guid id)
    {
        await Mediator.Send(new RestoreListCommand(id));
        return NoContent();
    }

    [HttpPost("form-link")]
    public async Task<IActionResult> FormLink(Guid id, EnabledBody body) => Ok(new { token = await Mediator.Send(new ShareListFormCommand(id, body.Enabled)) });

    // ---- columns

    [HttpGet("columns")]
    public Task<IReadOnlyList<ListColumnDto>> Columns(Guid id) => Mediator.Send(new ListColumnsQuery(id));

    [HttpPost("columns")]
    public async Task<IActionResult> AddColumn(Guid id, ListColumnBody b) => Ok(new { id = await Mediator.Send(Column(id, null, b)) });

    [HttpPut("columns/{columnId:guid}")]
    public async Task<IActionResult> UpdateColumn(Guid id, Guid columnId, ListColumnBody b) => Ok(new { id = await Mediator.Send(Column(id, columnId, b)) });

    private static SaveListColumnCommand Column(Guid id, Guid? columnId, ListColumnBody b) => new(id, columnId, b.Name, b.Type, b.Required, b.Unique, b.DefaultValue, b.Validation,
        b.ValidationMessage, b.Choices, b.CatalogId, b.Description, b.Format, b.IsIndexed, b.TitleTranslations, b.Formula, b.ResultType, b.LookupListId, b.LookupColumn, b.LookupExtra,
        b.LookupDelete, b.TermSetId, b.Multi, b.Currency, b.Hidden, b.SortOrder);

    [HttpDelete("columns/{columnId:guid}")]
    public async Task<IActionResult> DeleteColumn(Guid id, Guid columnId)
    {
        await Mediator.Send(new DeleteListColumnCommand(id, columnId));
        return NoContent();
    }

    [HttpPut("columns/order")]
    public async Task<IActionResult> ReorderColumns(Guid id, OrderBody body)
    {
        await Mediator.Send(new ReorderListColumnsCommand(id, body.Order));
        return NoContent();
    }

    [HttpGet("columns/{key}/lookup")]
    public Task<IReadOnlyList<LookupOption>> Lookup(Guid id, string key, [FromQuery] string? query = null, [FromQuery] int take = 20) =>
        Mediator.Send(new LookupOptionsQuery(id, key, query, take));

    // ---- views

    [HttpGet("views")]
    public Task<IReadOnlyList<ListViewDto>> Views(Guid id) => Mediator.Send(new ListViewsQuery(id));

    [HttpPost("views")]
    public async Task<IActionResult> AddView(Guid id, ListViewBody b) => Ok(new { id = await Mediator.Send(View(id, null, b)) });

    [HttpPut("views/{viewId:guid}")]
    public async Task<IActionResult> UpdateView(Guid id, Guid viewId, ListViewBody b) => Ok(new { id = await Mediator.Send(View(id, viewId, b)) });

    private static SaveListViewCommand View(Guid id, Guid? viewId, ListViewBody b) => new(id, viewId, b.Name, b.Kind, b.Personal, b.IsDefault, b.Columns, b.SortBy, b.SortDescending,
        b.Filters, b.GroupBy, b.GroupBy2, b.GroupDescending, b.BoardColumn, b.CalendarStart, b.CalendarEnd, b.Card, b.Totals, b.Format, b.SortBy2, b.SortDescending2);

    [HttpDelete("views/{viewId:guid}")]
    public async Task<IActionResult> DeleteView(Guid id, Guid viewId)
    {
        await Mediator.Send(new DeleteListViewCommand(id, viewId));
        return NoContent();
    }

    // ---- form

    [HttpGet("form")]
    public Task<ListFormDto> Form(Guid id) => Mediator.Send(new GetListFormQuery(id));

    [HttpPut("form")]
    public async Task<IActionResult> SaveForm(Guid id, [FromBody] JsonElement layout)
    {
        await Mediator.Send(new SaveListFormCommand(id, layout));
        return NoContent();
    }

    [HttpPost("form/evaluate")]
    public Task<FormEvaluation> Evaluate(Guid id, ItemValuesBody body) => Mediator.Send(new EvaluateListFormCommand(id, body.Values));

    // ---- rules

    [HttpGet("rules")]
    public Task<IReadOnlyList<ListRuleDto>> Rules(Guid id) => Mediator.Send(new ListRulesQuery(id));

    [HttpPost("rules")]
    public async Task<IActionResult> AddRule(Guid id, ListRuleBody b) =>
        Ok(new { id = await Mediator.Send(new SaveListRuleCommand(id, null, b.Name, b.Trigger, b.Condition, b.Action, b.Recipients, b.Enabled, b.Personal)) });

    [HttpPut("rules/{ruleId:guid}")]
    public async Task<IActionResult> UpdateRule(Guid id, Guid ruleId, ListRuleBody b) =>
        Ok(new { id = await Mediator.Send(new SaveListRuleCommand(id, ruleId, b.Name, b.Trigger, b.Condition, b.Action, b.Recipients, b.Enabled, b.Personal)) });

    [HttpDelete("rules/{ruleId:guid}")]
    public async Task<IActionResult> DeleteRule(Guid id, Guid ruleId)
    {
        await Mediator.Send(new DeleteListRuleCommand(id, ruleId));
        return NoContent();
    }

    // ---- items

    [HttpPost("items/query")]
    public Task<ListItemsPage> Items(Guid id, ListItemsBody b) =>
        Mediator.Send(new ListItemsQuery(id, b.ViewId, b.Filters, b.SortBy, b.SortDescending, b.Search, b.Cursor, b.Page, b.PageSize, b.IncludeTotal, b.IgnoreViewFilters, b.NoGroups));

    [HttpPost("items")]
    public Task<ListItemDto> AddItem(Guid id, ItemValuesBody body) => Mediator.Send(new CreateListItemCommand(id, body.Values));

    [HttpPatch("items")]
    public async Task<IActionResult> BulkUpdate(Guid id, BulkItemsBody body) => Ok(new { updated = await Mediator.Send(new BulkUpdateListItemsCommand(id, body.Items)) });

    [HttpPost("items/delete")]
    public async Task<IActionResult> DeleteItems(Guid id, IdsBody body) => Ok(new { deleted = await Mediator.Send(new DeleteListItemsCommand(id, body.Ids)) });

    [HttpGet("items/deleted")]
    public Task<IReadOnlyList<DeletedListItemDto>> DeletedItems(Guid id) => Mediator.Send(new ListDeletedItemsQuery(id));

    [HttpPost("items/restore")]
    public async Task<IActionResult> RestoreItems(Guid id, IdsBody body) => Ok(new { restored = await Mediator.Send(new RestoreListItemsCommand(id, body.Ids)) });

    [HttpPost("export")]
    public async Task<IActionResult> Export(Guid id, ExportListBody body) => FileResult(await Mediator.Send(new ExportListCommand(id, body.ViewId, body.Filters, body.Search, body.Format)));

    /// <summary>Multipart: file, mapping (JSON object header → column key).</summary>
    [HttpPost("import")]
    [RequestSizeLimit(ListImportExportHandlers.MaxFileBytes + 1024 * 1024)]
    public async Task<ImportResult> Import(Guid id, IFormFile file, [FromForm] string mapping)
    {
        Dictionary<string, string> map;
        try { map = JsonSerializer.Deserialize<Dictionary<string, string>>(mapping) ?? []; }
        catch (JsonException) { throw new AppException("Bảng ghép cột không hợp lệ."); }
        await using var s = file.OpenReadStream();
        return await Mediator.Send(new ImportListItemsCommand(id, file.FileName, s, map));
    }

    [HttpPost("import/preview")]
    [RequestSizeLimit(ListImportExportHandlers.MaxFileBytes + 1024 * 1024)]
    public async Task<ImportPreview> ImportPreview(Guid id, IFormFile file)
    {
        await using var s = file.OpenReadStream();
        return await Mediator.Send(new PreviewListImportCommand(file.FileName, s));
    }
}

/// <summary>One item: read, edit, versions, approval, attachments, comments.</summary>
[Route("api/v1/list-items/{id:guid}")]
[RequiresProduct(Products.Sites)]
public class ListItemsController : ApiControllerBase
{
    [HttpGet]
    public Task<ListItemsPage> Get(Guid id) => Mediator.Send(new GetListItemQuery(id));

    [HttpPatch]
    public Task<ListItemDto> Update(Guid id, ItemValuesBody body) => Mediator.Send(new UpdateListItemCommand(id, body.Values));

    [HttpGet("versions")]
    public Task<IReadOnlyList<ListItemVersionDto>> Versions(Guid id) => Mediator.Send(new ListItemVersionsQuery(id));

    [HttpPost("versions/{versionId:guid}/restore")]
    public async Task<IActionResult> RestoreVersion(Guid id, Guid versionId)
    {
        await Mediator.Send(new RestoreListItemVersionCommand(id, versionId));
        return NoContent();
    }

    [HttpPost("decision")]
    public async Task<IActionResult> Decide(Guid id, DecisionBody body)
    {
        await Mediator.Send(new DecideListItemCommand(id, body.Approve, body.Comment));
        return NoContent();
    }

    [HttpGet("attachments")]
    public Task<IReadOnlyList<ListAttachmentDto>> Attachments(Guid id) => Mediator.Send(new ListAttachmentsQuery(id));

    [HttpPost("attachments")]
    [RequestSizeLimit(ListItemHandlers.MaxAttachmentBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = ListItemHandlers.MaxAttachmentBytes + 1024 * 1024)]
    public async Task<ListAttachmentDto> AddAttachment(Guid id, IFormFile file)
    {
        await using var s = file.OpenReadStream();
        return await Mediator.Send(new AddListAttachmentCommand(id, file.FileName, file.ContentType, file.Length, s));
    }

    [HttpGet("attachments/{attachmentId:guid}")]
    public async Task<IActionResult> OpenAttachment(Guid id, Guid attachmentId)
    {
        var (content, name, type) = await Mediator.Send(new OpenListAttachmentQuery(id, attachmentId));
        return File(content, type, name);
    }

    [HttpDelete("attachments/{attachmentId:guid}")]
    public async Task<IActionResult> DeleteAttachment(Guid id, Guid attachmentId)
    {
        await Mediator.Send(new DeleteListAttachmentCommand(id, attachmentId));
        return NoContent();
    }

    [HttpGet("comments")]
    public Task<IReadOnlyList<CommentDto>> Comments(Guid id) => Mediator.Send(new ListItemCommentsQuery(id));

    [HttpPost("comments")]
    public Task<CommentDto> AddComment(Guid id, PageCommentBody body) => Mediator.Send(new AddListItemCommentCommand(id, body.ParentId, body.Content, body.Mentions));
}

/// <summary>"Chia sẻ biểu mẫu" (spec 6.4.5): licensed people of the organisation add items through the link without seeing the list.</summary>
[Route("api/v1/list-forms/{token}")]
[RequiresProduct(Products.Sites)]
public class ListFormsController : ApiControllerBase
{
    [HttpGet]
    public Task<PublicFormDto> Get(string token) => Mediator.Send(new GetPublicFormQuery(token));

    [HttpPost]
    public async Task<IActionResult> Submit(string token, ItemValuesBody body) => Ok(new { number = await Mediator.Send(new SubmitPublicFormCommand(token, body.Values)) });
}
