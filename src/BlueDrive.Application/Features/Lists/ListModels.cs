using System.Text.Json;
using System.Text.Json.Serialization;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Application.Features.Lists;

/// <summary>Settings of a list (lists.lists.settings jsonb). Unknown keys are dropped on save.</summary>
public sealed record ListSettings
{
    public bool Versioning { get; init; } = true;
    /// <summary>Versions kept per item (Microsoft 365 default: 500).</summary>
    public int VersionLimit { get; init; } = 500;
    public bool Attachments { get; init; } = true;
    public bool ContentApproval { get; init; }
    public bool Comments { get; init; } = true;
    public bool ShowInNavigation { get; init; }
    /// <summary>"all" | "own": who reads items (SharePoint advanced settings "Item-level permissions").</summary>
    public string ItemRead { get; init; } = "all";
    public string ItemEdit { get; init; } = "all";
    /// <summary>Item validation (spec 6.4.2): a formula over several columns that must be true.</summary>
    public string? Validation { get; init; }
    public string? ValidationMessage { get; init; }
    /// <summary>"Chia sẻ biểu mẫu" (spec 6.4.5): token of the link through which licensed people of the organisation only add items.</summary>
    public string? FormToken { get; init; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static ListSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new ListSettings();
        try { return JsonSerializer.Deserialize<ListSettings>(json, Json) ?? new ListSettings(); }
        catch (JsonException) { return new ListSettings(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>For the permission engine: (read own only, edit own only), without parsing the whole object twice.</summary>
    public static (bool ReadOwn, bool EditOwn) OwnOnly(string? json)
    {
        var s = Parse(json);
        return (s.ItemRead == "own", s.ItemEdit == "own" || s.ItemRead == "own");
    }
}

public sealed record ListRights(bool View, bool AddItems, bool EditItems, bool DeleteItems, bool Manage, bool Approve, bool ManagePermissions, bool ViewDrafts);

public sealed record ListDto(Guid Id, Guid SiteId, string SiteAlias, string Title, string? Description, ListTemplate Template, ListSettings Settings, int ItemCount,
    DateTime CreatedAt, DateTime? UpdatedAt, ListRights Rights);

public sealed record ListSummaryDto(Guid Id, string Title, string? Description, ListTemplate Template, int ItemCount, DateTime? UpdatedAt, bool ShowInNavigation);

public sealed record ListColumnDto(Guid Id, string Name, string Key, ColumnType Type, bool Required, bool Unique, JsonElement? DefaultValue, string? Validation,
    string? ValidationMessage, IReadOnlyList<string> Choices, Guid? CatalogId, int SortOrder, string? Description, JsonElement? Format, bool IsIndexed,
    JsonElement? TitleTranslations, string? Formula, ColumnType? ResultType, Guid? LookupListId, string? LookupColumn, IReadOnlyList<string> LookupExtra,
    LookupDeleteBehavior LookupDelete, Guid? TermSetId, bool Multi, string? Currency, bool Hidden, bool System);

public sealed record ListFilter(string Column, string Op, JsonElement? Value);

public sealed record ListViewDto(Guid Id, string Name, ViewKind Kind, bool Personal, bool IsDefault, IReadOnlyList<string> Columns, string? SortBy, bool SortDescending,
    IReadOnlyList<ListFilter> Filters, string? GroupBy, string? GroupBy2, bool GroupDescending, string? BoardColumn, string? CalendarStart, string? CalendarEnd,
    JsonElement? Card, JsonElement? Totals, JsonElement? Format, int SortOrder, string? SortBy2 = null, bool SortDescending2 = false);

public sealed record PersonRef(Guid Id, string Name);

public sealed record ListItemDto(Guid Id, int Number, JsonElement Values, int Version, ItemApprovalStatus ApprovalStatus, PersonRef? CreatedBy, DateTime CreatedAt,
    PersonRef? ModifiedBy, DateTime? ModifiedAt, int Attachments, bool CanEdit, bool CanDelete, bool HasUniquePermissions);

public sealed record ListGroupDto(JsonElement? Value, int Count, IReadOnlyList<ListGroupDto>? Children);

/// <summary>A page of a view: keyset paging (<see cref="NextCursor"/>), groups and totals over all matching items (security-trimmed).</summary>
/// <param name="TotalIsLowerBound">More items match than <see cref="Total"/> (the count stops at ListQuery.CountLimit).</param>
/// <param name="GroupsAreLowerBounds">Group counts read the first ListQuery.GroupScanLimit items only.</param>
public sealed record ListItemsPage(IReadOnlyList<ListItemDto> Items, long Total, int Page, int PageSize, string? NextCursor, IReadOnlyList<ListGroupDto>? Groups,
    IReadOnlyDictionary<string, decimal?>? Totals, IReadOnlyDictionary<string, JsonElement> Lookups, IReadOnlyDictionary<Guid, string> People,
    bool TotalIsLowerBound = false, bool GroupsAreLowerBounds = false, IReadOnlyDictionary<Guid, string>? Terms = null, bool PagedByNumber = false);

public sealed record ListItemVersionDto(Guid Id, string Label, JsonElement Values, PersonRef? ModifiedBy, DateTime ModifiedAt, bool Current);

public sealed record ListAttachmentDto(Guid Id, string FileName, string ContentType, long SizeBytes, PersonRef? CreatedBy, DateTime CreatedAt);

public sealed record ListRuleDto(Guid Id, string? Name, ListRuleTrigger Trigger, JsonElement Condition, ListRuleAction Action, JsonElement Recipients, bool Enabled,
    bool Personal);

public sealed record ListFormDto(JsonElement Layout, IReadOnlyList<ListColumnDto> Columns, string ListTitle);
