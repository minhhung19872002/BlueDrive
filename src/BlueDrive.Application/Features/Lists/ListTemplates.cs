using BlueDrive.Domain.Enums;

namespace BlueDrive.Application.Features.Lists;

/// <summary>A column a template or an import creates (names in English and Vietnamese; the list's site language picks one).</summary>
public sealed record ColumnSpec(string Key, string En, string Vi, ColumnType Type, bool Required = false, IReadOnlyList<string>? Choices = null,
    string? Formula = null, ColumnType? ResultType = null, bool Indexed = false, string? Currency = null);

/// <summary>A view a template creates.</summary>
public sealed record ViewSpec(string En, string Vi, ViewKind Kind, IReadOnlyList<string> Columns, string? SortBy = null, bool Descending = false,
    string? GroupBy = null, string? BoardColumn = null, string? CalendarStart = null, string? CalendarEnd = null, bool IsDefault = false);

/// <summary>
/// Built-in list templates (spec 6.4.1: Sự kiện, Theo dõi vấn đề, Tài sản, Nhân sự mới, Yêu cầu, Tiến độ công việc — BlueSite's own designs).
/// Every list has the "title" column (required) the template may rename.
/// </summary>
public static class ListTemplates
{
    public sealed record Definition(ListTemplate Template, string En, string Vi, string DescriptionEn, string DescriptionVi, IReadOnlyList<ColumnSpec> Columns,
        IReadOnlyList<ViewSpec> Views);

    public const string TitleKey = "title";

    public static readonly IReadOnlyList<Definition> All =
    [
        new(ListTemplate.Custom, "Blank list", "Danh sách trống", "Start with a title column.", "Bắt đầu với cột Tiêu đề.", [],
            [new("All items", "Tất cả mục", ViewKind.List, [TitleKey], IsDefault: true)]),
        new(ListTemplate.Events, "Events", "Sự kiện", "Dates, places and sign-ups of events.", "Thời gian, địa điểm và đăng ký tham dự sự kiện.",
        [
            new("start", "Start", "Bắt đầu", ColumnType.DateTime, Required: true, Indexed: true),
            new("end", "End", "Kết thúc", ColumnType.DateTime, Required: true),
            new("location", "Location", "Địa điểm", ColumnType.Text),
            new("category", "Category", "Danh mục", ColumnType.Choice, Choices: ["Meeting", "Training", "Celebration", "Webinar", "Other"]),
            new("online_link", "Online meeting link", "Liên kết trực tuyến", ColumnType.Link),
            new("description", "Description", "Mô tả", ColumnType.MultilineText),
            new("all_day", "All day", "Cả ngày", ColumnType.Boolean),
        ],
        [
            new("Calendar", "Lịch", ViewKind.Calendar, [TitleKey, "location"], CalendarStart: "start", CalendarEnd: "end", IsDefault: true),
            new("Upcoming", "Sắp diễn ra", ViewKind.List, [TitleKey, "start", "end", "location", "category"], SortBy: "start"),
        ]),
        new(ListTemplate.Issues, "Issue tracker", "Theo dõi vấn đề", "Report, assign and follow issues to resolution.", "Ghi nhận, giao và theo dõi vấn đề tới khi xử lý xong.",
        [
            new("status", "Status", "Trạng thái", ColumnType.Choice, Required: true, Choices: ["New", "In progress", "Blocked", "Resolved", "Closed"], Indexed: true),
            new("priority", "Priority", "Mức độ", ColumnType.Choice, Choices: ["Critical", "High", "Medium", "Low"]),
            new("assigned_to", "Assigned to", "Người xử lý", ColumnType.Person, Indexed: true),
            new("due", "Due date", "Hạn", ColumnType.DateTime, Indexed: true),
            new("description", "Description", "Mô tả", ColumnType.MultilineText),
            new("days_allowed", "Days allowed", "Số ngày được giao", ColumnType.Calculated, Formula: "=IF(ISBLANK([due]),\"\",INT([due]-[Created]))", ResultType: ColumnType.Number),
        ],
        [
            new("All issues", "Tất cả vấn đề", ViewKind.List, [TitleKey, "status", "priority", "assigned_to", "due"], SortBy: "due", IsDefault: true),
            new("Board", "Bảng", ViewKind.Board, [TitleKey, "priority", "assigned_to", "due"], BoardColumn: "status"),
            new("By priority", "Theo mức độ", ViewKind.List, [TitleKey, "status", "assigned_to", "due"], GroupBy: "priority"),
        ]),
        new(ListTemplate.Assets, "Asset manager", "Quản lý tài sản", "Equipment, who has it and its condition.", "Thiết bị, người đang giữ và tình trạng.",
        [
            new("asset_tag", "Asset tag", "Mã tài sản", ColumnType.Text, Required: true, Indexed: true),
            new("asset_type", "Type", "Loại", ColumnType.Choice, Choices: ["Laptop", "Monitor", "Phone", "Furniture", "Other"]),
            new("condition", "Condition", "Tình trạng", ColumnType.Choice, Choices: ["New", "Good", "Fair", "Broken"]),
            new("holder", "Current holder", "Người đang giữ", ColumnType.Person, Indexed: true),
            new("purchase_date", "Purchase date", "Ngày mua", ColumnType.DateTime),
            new("cost", "Cost", "Giá trị", ColumnType.Currency, Currency: "VND"),
            new("photo", "Photo", "Ảnh", ColumnType.Image),
        ],
        [
            new("All assets", "Tất cả tài sản", ViewKind.List, [TitleKey, "asset_tag", "asset_type", "condition", "holder"], IsDefault: true),
            new("Gallery", "Thẻ ảnh", ViewKind.Gallery, [TitleKey, "asset_tag", "photo", "holder"]),
        ]),
        new(ListTemplate.Onboarding, "Employee onboarding", "Nhân sự mới", "Steps for a newcomer's first weeks.", "Các bước cho người mới trong những tuần đầu.",
        [
            new("newcomer", "Newcomer", "Người mới", ColumnType.Person, Required: true),
            new("step", "Step", "Bước", ColumnType.Choice, Choices: ["Before day 1", "Day 1", "Week 1", "Month 1"]),
            new("owner", "Owner", "Người phụ trách", ColumnType.Person),
            new("due", "Due date", "Hạn", ColumnType.DateTime),
            new("done", "Done", "Hoàn thành", ColumnType.Boolean),
        ],
        [new("By step", "Theo bước", ViewKind.List, [TitleKey, "newcomer", "owner", "due", "done"], GroupBy: "step", IsDefault: true)]),
        new(ListTemplate.Requests, "Requests", "Yêu cầu", "Requests to a team, with approval.", "Yêu cầu gửi tới một nhóm, có phê duyệt.",
        [
            new("request_type", "Request type", "Loại yêu cầu", ColumnType.Choice, Required: true, Choices: ["Purchase", "Access", "Support", "Other"]),
            new("details", "Details", "Chi tiết", ColumnType.MultilineText, Required: true),
            new("needed_by", "Needed by", "Cần trước ngày", ColumnType.DateTime),
            new("decision", "Decision", "Quyết định", ColumnType.Choice, Choices: ["Pending", "Approved", "Rejected"], Indexed: true),
        ],
        [new("Open requests", "Yêu cầu đang mở", ViewKind.List, [TitleKey, "request_type", "needed_by", "decision"], SortBy: "needed_by", IsDefault: true)]),
        new(ListTemplate.WorkProgress, "Work progress tracker", "Tiến độ công việc", "Tasks, owners, progress and dates.", "Công việc, người làm, tiến độ và thời hạn.",
        [
            new("progress", "Progress", "Tiến độ", ColumnType.Choice, Required: true, Choices: ["Not started", "In progress", "Completed"], Indexed: true),
            new("owner", "Owner", "Người làm", ColumnType.Person),
            new("start", "Start date", "Ngày bắt đầu", ColumnType.DateTime),
            new("due", "Due date", "Hạn", ColumnType.DateTime),
            new("percent", "% complete", "% hoàn thành", ColumnType.Number),
            new("rating", "Importance", "Mức quan trọng", ColumnType.Rating),
        ],
        [
            new("Board", "Bảng", ViewKind.Board, [TitleKey, "owner", "due"], BoardColumn: "progress", IsDefault: true),
            new("Timeline", "Lịch", ViewKind.Calendar, [TitleKey, "owner"], CalendarStart: "start", CalendarEnd: "due"),
        ]),
    ];

    public static Definition Find(ListTemplate t) => All.First(d => d.Template == t);
}
