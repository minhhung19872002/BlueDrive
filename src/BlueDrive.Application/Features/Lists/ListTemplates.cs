using BlueDrive.Domain.Enums;

namespace BlueDrive.Application.Features.Lists;

/// <summary>A column a template or an import creates (names in English and Vietnamese; the list's site language picks one).</summary>
public sealed record ColumnSpec(string Key, string En, string Vi, ColumnType Type, bool Required = false, IReadOnlyList<string>? Choices = null,
    string? Formula = null, ColumnType? ResultType = null, bool Indexed = false, string? Currency = null, bool Multi = false);

/// <summary>A view a template creates.</summary>
public sealed record ViewSpec(string En, string Vi, ViewKind Kind, IReadOnlyList<string> Columns, string? SortBy = null, bool Descending = false,
    string? GroupBy = null, string? BoardColumn = null, string? CalendarStart = null, string? CalendarEnd = null, bool IsDefault = false);

/// <summary>A rule a template creates: tells the person in <see cref="PersonColumn"/> when <see cref="Column"/> changes (null: when the item is added).</summary>
public sealed record RuleSpec(string En, string Vi, string PersonColumn, string? Column = null);

/// <summary>
/// Built-in list templates (spec 6.4.1: Sự kiện, Theo dõi vấn đề, Tài sản, Nhân sự mới, Yêu cầu, Tiến độ công việc; SP-188 adds the rest of the
/// Microsoft Lists set: content scheduler, event itinerary, recruitment, travel requests). A lookup column of a template looks up its own list.
/// Every list has the "title" column (required) the template may rename.
/// </summary>
public static class ListTemplates
{
    public sealed record Definition(ListTemplate Template, string En, string Vi, string DescriptionEn, string DescriptionVi, IReadOnlyList<ColumnSpec> Columns,
        IReadOnlyList<ViewSpec> Views, IReadOnlyList<RuleSpec>? Rules = null);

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
            new("status", "Status", "Trạng thái", ColumnType.Choice, Required: true, Choices: ["New", "In progress", "Blocked", "Resolved", "Closed", "Duplicate", "By design", "Won't fix"], Indexed: true),
            new("priority", "Priority", "Mức độ", ColumnType.Choice, Choices: ["Critical", "High", "Medium", "Low"]),
            new("assigned_to", "Assigned to", "Người xử lý", ColumnType.Person, Indexed: true),
            new("due", "Due date", "Hạn", ColumnType.DateTime, Indexed: true),
            new("description", "Description", "Mô tả", ColumnType.MultilineText),
            new("days_allowed", "Days allowed", "Số ngày được giao", ColumnType.Calculated, Formula: "=IF(ISBLANK([due]),\"\",INT([due]-[Created]))", ResultType: ColumnType.Number),
            new("related_issue", "Related issue", "Vấn đề liên quan", ColumnType.Lookup),
        ],
        [
            new("All issues", "Tất cả vấn đề", ViewKind.List, [TitleKey, "status", "priority", "assigned_to", "due"], SortBy: "due", IsDefault: true),
            new("Board", "Bảng", ViewKind.Board, [TitleKey, "priority", "assigned_to", "due"], BoardColumn: "status"),
            new("By priority", "Theo mức độ", ViewKind.List, [TitleKey, "status", "assigned_to", "due"], GroupBy: "priority"),
        ],
        [
            new("Tell the person a new issue is assigned to", "Báo người được giao vấn đề mới", "assigned_to"),
            new("Tell the person an issue is assigned to", "Báo người được giao lại vấn đề", "assigned_to", "assigned_to"),
            new("Tell the assigned person the status changed", "Báo người xử lý khi trạng thái đổi", "assigned_to", "status"),
        ]),
        new(ListTemplate.Assets, "Asset manager", "Quản lý tài sản", "Equipment, who has it and its condition.", "Thiết bị, người đang giữ và tình trạng.",
        [
            new("asset_tag", "Asset tag", "Mã tài sản", ColumnType.Text, Required: true, Indexed: true),
            new("asset_type", "Type", "Loại", ColumnType.Choice, Choices: ["Laptop", "Monitor", "Phone", "Furniture", "Other"]),
            new("status", "Status", "Trạng thái", ColumnType.Choice, Choices: ["Available", "Reserved", "In use", "In repair", "Retired"], Indexed: true),
            new("manufacturer", "Manufacturer", "Hãng sản xuất", ColumnType.Text),
            new("model", "Model", "Kiểu máy", ColumnType.Text),
            new("serial_number", "Serial number", "Số sê-ri", ColumnType.Text, Indexed: true),
            new("condition", "Condition", "Tình trạng", ColumnType.Choice, Choices: ["New", "Good", "Fair", "Broken"]),
            new("holder", "Current holder", "Người đang giữ", ColumnType.Person, Indexed: true),
            new("previous_holder", "Previous holder", "Người giữ trước", ColumnType.Person),
            new("due_back", "Due back", "Hạn trả", ColumnType.DateTime),
            new("purchase_date", "Purchase date", "Ngày mua", ColumnType.DateTime),
            new("cost", "Cost", "Giá trị", ColumnType.Currency, Currency: "VND"),
            new("order_number", "Order number", "Số đơn hàng", ColumnType.Text),
            new("condition_notes", "Condition notes", "Ghi chú tình trạng", ColumnType.MultilineText),
            new("photo", "Photo", "Ảnh", ColumnType.Image),
        ],
        [
            new("All assets", "Tất cả tài sản", ViewKind.List, [TitleKey, "asset_tag", "asset_type", "status", "holder", "due_back"], IsDefault: true),
            new("By status", "Theo trạng thái", ViewKind.List, [TitleKey, "asset_tag", "asset_type", "holder"], GroupBy: "status"),
            new("Gallery", "Thẻ ảnh", ViewKind.Gallery, [TitleKey, "asset_tag", "photo", "holder"]),
        ]),
        new(ListTemplate.Onboarding, "Employee onboarding", "Nhân sự mới", "Steps for a newcomer's first weeks.", "Các bước cho người mới trong những tuần đầu.",
        [
            new("newcomer", "Newcomer", "Người mới", ColumnType.Person, Required: true),
            new("step", "Step", "Bước", ColumnType.Choice, Choices: ["Before day 1", "Day 1", "Week 1", "Month 1"]),
            new("owner", "Owner", "Người phụ trách", ColumnType.Person),
            new("due", "Due date", "Hạn", ColumnType.DateTime),
            new("done", "Done", "Hoàn thành", ColumnType.Boolean),
            new("completed_on", "Completed on", "Ngày hoàn thành", ColumnType.DateTime),
            new("mentor", "Mentor", "Người hướng dẫn", ColumnType.Person),
            new("description", "Description", "Mô tả", ColumnType.MultilineText),
            new("link", "Relevant link", "Liên kết liên quan", ColumnType.Link),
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
            new("progress", "Progress", "Tiến độ", ColumnType.Choice, Required: true, Choices: ["Not started", "In progress", "Blocked", "Behind", "Completed"], Indexed: true),
            new("priority", "Priority", "Mức độ", ColumnType.Choice, Choices: ["Critical", "High", "Medium", "Low"]),
            new("category", "Category", "Danh mục", ColumnType.Choice, Choices: ["Planning", "Design", "Engineering", "Marketing"]),
            new("owner", "Owner", "Người làm", ColumnType.Person),
            new("start", "Start date", "Ngày bắt đầu", ColumnType.DateTime),
            new("due", "Due date", "Hạn", ColumnType.DateTime),
            new("percent", "% complete", "% hoàn thành", ColumnType.Number),
            new("rating", "Importance", "Mức quan trọng", ColumnType.Rating),
            new("description", "Description", "Mô tả", ColumnType.MultilineText),
            new("stakeholders", "Key stakeholders", "Người liên quan chính", ColumnType.Person, Multi: true),
            new("notes", "Notes", "Ghi chú", ColumnType.MultilineText),
        ],
        [
            new("Board", "Bảng", ViewKind.Board, [TitleKey, "priority", "owner", "due"], BoardColumn: "progress", IsDefault: true),
            new("Timeline", "Lịch", ViewKind.Calendar, [TitleKey, "owner"], CalendarStart: "start", CalendarEnd: "due"),
        ],
        [
            new("Tell the owner the progress changed", "Báo người làm khi tiến độ đổi", "owner", "progress"),
            new("Tell the owner the priority changed", "Báo người làm khi mức độ đổi", "owner", "priority"),
        ]),
        new(ListTemplate.ContentScheduler, "Content scheduler", "Lịch nội dung", "Plan, write and publish content on time.", "Lên kế hoạch, viết và đăng nội dung đúng hạn.",
        [
            new("status", "Status", "Trạng thái", ColumnType.Choice, Required: true, Choices: ["Planned", "Assigned", "Draft needs approval", "Ready to publish", "Published"], Indexed: true),
            new("content_type", "Content type", "Loại nội dung", ColumnType.Choice, Choices: ["Help article", "Blog post", "Video", "Social media post"]),
            new("author", "Author", "Người viết", ColumnType.Person, Indexed: true),
            new("draft_due", "Draft due by", "Hạn bản nháp", ColumnType.DateTime),
            new("publish_by", "Publish by", "Đăng trước ngày", ColumnType.DateTime, Indexed: true),
            new("description", "Description", "Mô tả", ColumnType.MultilineText),
            new("published_link", "Published link", "Liên kết bài đăng", ColumnType.Link),
            new("content_image", "Content image", "Ảnh nội dung", ColumnType.Image),
        ],
        [
            new("All content", "Tất cả nội dung", ViewKind.List, [TitleKey, "status", "content_type", "author", "draft_due", "publish_by"], SortBy: "publish_by", IsDefault: true),
            new("Publishing calendar", "Lịch đăng", ViewKind.Calendar, [TitleKey, "author"], CalendarStart: "publish_by", CalendarEnd: "publish_by"),
            new("Board", "Bảng", ViewKind.Board, [TitleKey, "author", "publish_by"], BoardColumn: "status"),
        ]),
        new(ListTemplate.EventItinerary, "Event itinerary", "Chương trình sự kiện", "Sessions of an event: who speaks, when and where.", "Các phiên của một sự kiện: ai trình bày, lúc nào, ở đâu.",
        [
            new("session_code", "Session code", "Mã phiên", ColumnType.Text),
            new("session_type", "Session type", "Loại phiên", ColumnType.Choice, Choices: ["Keynote", "Talk", "Workshop", "Panel", "Break"]),
            new("speakers", "Speakers", "Người trình bày", ColumnType.Person, Multi: true),
            new("start", "Start", "Bắt đầu", ColumnType.DateTime, Required: true, Indexed: true),
            new("end", "End", "Kết thúc", ColumnType.DateTime, Required: true),
            new("minutes", "Duration (minutes)", "Thời lượng (phút)", ColumnType.Calculated, Formula: "=IF(OR(ISBLANK([start]),ISBLANK([end])),\"\",ROUND(([end]-[start])*1440,0))", ResultType: ColumnType.Number),
            new("location", "Location", "Địa điểm", ColumnType.Text),
            new("capacity", "Capacity", "Sức chứa", ColumnType.Number),
            new("description", "Description", "Mô tả", ColumnType.MultilineText),
            new("notes", "Notes", "Ghi chú", ColumnType.MultilineText),
        ],
        [
            new("Schedule", "Lịch trình", ViewKind.List, [TitleKey, "start", "minutes", "speakers", "location", "capacity"], SortBy: "start", IsDefault: true),
            new("Calendar", "Lịch", ViewKind.Calendar, [TitleKey, "location"], CalendarStart: "start", CalendarEnd: "end"),
        ]),
        new(ListTemplate.Recruitment, "Recruitment tracker", "Theo dõi tuyển dụng", "Candidates, interviews and feedback.", "Ứng viên, phỏng vấn và nhận xét.",
        [
            new("position", "Position", "Vị trí", ColumnType.Text, Required: true, Indexed: true),
            new("progress", "Progress", "Tiến độ", ColumnType.Choice, Required: true, Choices: ["Applied", "Phone screen", "Interview", "Offer", "Hired", "Rejected"], Indexed: true),
            new("recruiter", "Recruiter", "Người tuyển dụng", ColumnType.Person),
            new("application_date", "Application date", "Ngày ứng tuyển", ColumnType.DateTime),
            new("phone_screen_date", "Phone screen date", "Ngày gọi sơ tuyển", ColumnType.DateTime),
            new("phone_screener", "Phone screener", "Người gọi sơ tuyển", ColumnType.Person),
            new("interview_date", "Interview date", "Ngày phỏng vấn", ColumnType.DateTime, Indexed: true),
            new("interviewers", "Interviewers", "Người phỏng vấn", ColumnType.Person, Multi: true),
            new("profile", "Profile link", "Liên kết hồ sơ", ColumnType.Link),
            new("notes", "Notes", "Ghi chú", ColumnType.MultilineText),
        ],
        [
            new("All candidates", "Tất cả ứng viên", ViewKind.List, [TitleKey, "position", "progress", "recruiter", "interview_date"], SortBy: "application_date", Descending: true, IsDefault: true),
            new("Board", "Bảng", ViewKind.Board, [TitleKey, "position", "recruiter"], BoardColumn: "progress"),
            new("Interviews", "Lịch phỏng vấn", ViewKind.Calendar, [TitleKey, "position"], CalendarStart: "interview_date", CalendarEnd: "interview_date"),
        ]),
        new(ListTemplate.TravelRequests, "Travel requests", "Yêu cầu công tác", "Trips to approve, with dates and estimated costs.", "Các chuyến công tác cần duyệt, kèm ngày và chi phí dự kiến.",
        [
            new("reason", "Reason for travel", "Lý do đi", ColumnType.MultilineText, Required: true),
            new("requester", "Requester", "Người đề nghị", ColumnType.Person, Required: true, Indexed: true),
            new("destination", "Destination", "Nơi đến", ColumnType.Location),
            new("start", "Travel start date", "Ngày đi", ColumnType.DateTime, Required: true, Indexed: true),
            new("end", "Travel end date", "Ngày về", ColumnType.DateTime, Required: true),
            new("days", "Travel duration (days)", "Số ngày", ColumnType.Calculated, Formula: "=IF(OR(ISBLANK([start]),ISBLANK([end])),\"\",INT([end]-[start])+1)", ResultType: ColumnType.Number),
            new("airline", "Airline", "Hãng bay", ColumnType.Text),
            new("airfare", "Estimated airfare", "Vé máy bay dự kiến", ColumnType.Currency, Currency: "VND"),
            new("hotel", "Hotel", "Khách sạn", ColumnType.Text),
            new("hotel_cost", "Estimated hotel cost", "Khách sạn dự kiến", ColumnType.Currency, Currency: "VND"),
            new("approved", "Approved", "Đã duyệt", ColumnType.Boolean),
        ],
        [
            new("All trips", "Tất cả chuyến đi", ViewKind.List, [TitleKey, "requester", "destination", "start", "end", "days", "approved"], SortBy: "start", IsDefault: true),
            new("Calendar", "Lịch", ViewKind.Calendar, [TitleKey, "requester"], CalendarStart: "start", CalendarEnd: "end"),
        ],
        [new("Tell the requester the approval changed", "Báo người đề nghị khi việc duyệt đổi", "requester", "approved")]),
    ];

    public static Definition Find(ListTemplate t) => All.First(d => d.Template == t);
}
