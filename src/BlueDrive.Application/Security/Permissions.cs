using BlueDrive.Application.Localization;

namespace BlueDrive.Application.Security;

/// <summary>
/// Functional permission catalog ("function.action"), seeded into the permissions table at startup.
/// Actions map to the 7 matrix columns of HSMT #8: Xem, Tải lên/Thêm mới, Chỉnh sửa, Xóa, Chia sẻ, Phê duyệt, Quản trị.
/// </summary>
public static class Perm
{
    public static class Actions
    {
        public const string View = "view", Upload = "upload", Edit = "edit", Delete = "delete", Share = "share", Approve = "approve", Admin = "admin";
        public static readonly (string Code, string Name)[] All =
        [
            (View, "Xem"), (Upload, "Tải lên / Thêm mới"), (Edit, "Sửa"), (Delete, "Xóa"),
            (Share, "Chia sẻ"), (Approve, "Phê duyệt"), (Admin, "Quản trị"),
        ];
    }

    public const string OrgView = "org.view", OrgCreate = "org.upload", OrgEdit = "org.edit", OrgDelete = "org.delete";
    public const string UserView = "user.view", UserCreate = "user.upload", UserEdit = "user.edit", UserDelete = "user.delete", UserAdmin = "user.admin";
    public const string GroupView = "usergroup.view", GroupCreate = "usergroup.upload", GroupEdit = "usergroup.edit", GroupDelete = "usergroup.delete";
    public const string RoleView = "role.view", RoleCreate = "role.upload", RoleEdit = "role.edit", RoleDelete = "role.delete", RoleAdmin = "role.admin";
    public const string CatalogView = "catalog.view", CatalogCreate = "catalog.upload", CatalogEdit = "catalog.edit", CatalogDelete = "catalog.delete";
    public const string AuditView = "audit.view", AuditAdmin = "audit.admin";
    public const string StatsView = "stats.view";
    public const string AlertView = "alert.view", AlertEdit = "alert.edit";
    public const string DeviceView = "device.view", DeviceAdmin = "device.admin";
    public const string SettingsView = "settings.view", SettingsEdit = "settings.edit";
    public const string BackupView = "backup.view", BackupAdmin = "backup.admin";
    public const string TicketView = "ticket.view", TicketCreate = "ticket.upload", TicketEdit = "ticket.edit", TicketAdmin = "ticket.admin";
    public const string ChangeLogView = "changelog.view", ChangeLogEdit = "changelog.edit";
    public const string IncidentView = "incident.view", IncidentCreate = "incident.upload", IncidentEdit = "incident.edit", IncidentAdmin = "incident.admin";
    public const string AnnouncementView = "announcement.view", AnnouncementEdit = "announcement.edit";
    public const string DataExportAdmin = "dataexport.admin";
    public const string RetentionView = "retention.view", RetentionAdmin = "retention.admin";
    /// <summary>eDiscovery cases: searches and exports everyone's files, the deleted ones included.</summary>
    public const string EdiscoveryAdmin = "ediscovery.admin";
    public const string EmergencyAdmin = "emergency.admin", AuditInvestigation = "investigation.admin";
    public const string AccessReportView = "accessreport.view", AccessReportAdmin = "accessreport.admin";
    public const string DocView = "doc.view", DocUpload = "doc.upload", DocEdit = "doc.edit", DocDelete = "doc.delete",
        DocShare = "doc.share", DocApprove = "doc.approve", DocAdmin = "doc.admin";
    public const string WorkspaceView = "workspace.view", WorkspaceCreate = "workspace.upload", WorkspaceEdit = "workspace.edit",
        WorkspaceDelete = "workspace.delete", WorkspaceAdmin = "workspace.admin";
    public const string TrashView = "trash.view", TrashRestore = "trash.edit", TrashPurge = "trash.delete";
    public const string SearchView = "search.view";
    public const string DashboardAdminView = "dashboard.view";
    /// <summary>BlueSite: create sites (by the tenant's creation policy); administer sites (the site admin centre).</summary>
    public const string SiteCreate = "site.upload", SiteAdmin = "site.admin";

    public sealed record Definition(string Code, string Module, [property: Localized] string ModuleName, string Function, [property: Localized] string FunctionName, string Action, [property: Localized] string Name, int SortOrder);

    private static readonly (string Module, string ModuleName, string Function, string FunctionName, string[] Actions)[] Functions =
    [
        ("admin", "Quản trị hệ thống", "org", "Cơ cấu tổ chức", ["view", "upload", "edit", "delete"]),
        ("admin", "Quản trị hệ thống", "user", "Người dùng", ["view", "upload", "edit", "delete", "admin"]),
        ("admin", "Quản trị hệ thống", "usergroup", "Nhóm người dùng", ["view", "upload", "edit", "delete"]),
        ("admin", "Quản trị hệ thống", "role", "Vai trò & phân quyền", ["view", "upload", "edit", "delete", "admin"]),
        ("admin", "Quản trị hệ thống", "catalog", "Danh mục dùng chung", ["view", "upload", "edit", "delete"]),
        ("admin", "Quản trị hệ thống", "retention", "Lưu giữ & giữ pháp lý", ["view", "admin"]),
        ("admin", "Quản trị hệ thống", "ediscovery", "Vụ việc eDiscovery (tìm và xuất tệp của mọi người)", ["admin"]),
        ("monitor", "Giám sát hệ thống", "audit", "Nhật ký hoạt động", ["view", "admin"]),
        ("monitor", "Giám sát hệ thống", "stats", "Thống kê dung lượng", ["view"]),
        ("monitor", "Giám sát hệ thống", "alert", "Cảnh báo bất thường", ["view", "edit"]),
        ("monitor", "Giám sát hệ thống", "incident", "Sự cố an toàn thông tin", ["view", "upload", "edit", "admin"]),
        ("monitor", "Giám sát hệ thống", "device", "Thiết bị đồng bộ (BlueDrive Desktop)", ["view", "admin"]),
        ("monitor", "Giám sát hệ thống", "dashboard", "Dashboard quản trị", ["view"]),
        ("monitor", "Giám sát hệ thống", "emergency", "Truy cập khẩn cấp (tối đa 24 giờ, có ghi nhật ký và thông báo)", ["admin"]),
        ("monitor", "Giám sát hệ thống", "investigation", "Điều tra (truy cập khẩn cấp không thông báo)", ["admin"]),
        ("monitor", "Giám sát hệ thống", "accessreport", "Báo cáo quyền truy cập & thao tác hàng loạt", ["view", "admin"]),
        ("ops", "Vận hành", "settings", "Cấu hình hệ thống", ["view", "edit"]),
        ("ops", "Vận hành", "backup", "Sao lưu & phục hồi", ["view", "admin"]),
        ("ops", "Vận hành", "ticket", "Hỗ trợ & sự cố", ["view", "upload", "edit", "admin"]),
        ("ops", "Vận hành", "changelog", "Nhật ký thay đổi", ["view", "edit"]),
        ("ops", "Vận hành", "announcement", "Thông báo hệ thống", ["view", "edit"]),
        ("ops", "Vận hành", "dataexport", "Xuất toàn bộ dữ liệu", ["admin"]),
        ("storage", "Lưu trữ tư liệu", "doc", "Tư liệu (thư mục/tệp)", ["view", "upload", "edit", "delete", "share", "approve", "admin"]),
        ("storage", "Lưu trữ tư liệu", "workspace", "Nhóm tài nguyên", ["view", "upload", "edit", "delete", "admin"]),
        ("storage", "Lưu trữ tư liệu", "trash", "Thùng rác", ["view", "edit", "delete"]),
        ("storage", "Lưu trữ tư liệu", "search", "Tìm kiếm & khai thác", ["view"]),
        ("sites", "BlueSite", "site", "Site, trang, tin tức, danh sách", ["upload", "admin"]),
    ];

    public static IReadOnlyList<Definition> All { get; } = Build();

    private static List<Definition> Build()
    {
        var list = new List<Definition>();
        var order = 0;
        foreach (var f in Functions)
            foreach (var a in f.Actions)
            {
                var actionName = Actions.All.First(x => x.Code == a).Name;
                list.Add(new Definition($"{f.Function}.{a}", f.Module, f.ModuleName, f.Function, f.FunctionName, a, $"{f.FunctionName} - {actionName}", order++));
            }
        return list;
    }

    /// <summary>System role codes (not deletable).</summary>
    public static class Roles
    {
        public const string Admin = "quan_tri", Editor = "bien_tap", Approver = "phe_duyet", Viewer = "chi_xem", Guest = "khach";
        /// <summary>BlueSite administrators without the rest of the system (BlueID app role "Site.Admin").</summary>
        public const string SiteAdmin = "quan_tri_site";
        /// <summary>
        /// BlueID applications of the tenant (step B6, contract 1.19 R6): "Site.Read.All" reads every site, "Site.ReadWrite.All" /
        /// "Lists.ReadWrite.All" also write. Given only to application principals; their reach comes from a system ACL entry on every site.
        /// </summary>
        public const string AppReader = "ung_dung_doc", AppWriter = "ung_dung_ghi";
    }

    public static IReadOnlyDictionary<string, string[]> DefaultRolePermissions { get; } = new Dictionary<string, string[]>
    {
        [Roles.Admin] = All.Select(p => p.Code).ToArray(),
        [Roles.Editor] = [DocView, DocUpload, DocEdit, DocDelete, DocShare, WorkspaceView, WorkspaceCreate, WorkspaceEdit, TrashView, TrashRestore, TrashPurge,
            SearchView, CatalogView, TicketCreate, SiteCreate],
        [Roles.Approver] = [DocView, DocApprove, DocShare, WorkspaceView, TrashView, TrashRestore, SearchView, CatalogView, TicketCreate],
        [Roles.Viewer] = [DocView, WorkspaceView, SearchView, CatalogView, TicketCreate],
        // Guests work only on what is shared with them; what they may do there comes from the level they were given (never sharing).
        [Roles.Guest] = [DocView, DocUpload, DocEdit, SearchView],
        [Roles.SiteAdmin] = [SiteAdmin, SiteCreate, DocView, WorkspaceView, SearchView, CatalogView, TicketCreate],
        // Rights reached through a role are capped by its doc.* functions: reading needs doc.view, writing list items the rest.
        [Roles.AppReader] = [DocView],
        [Roles.AppWriter] = [DocView, DocUpload, DocEdit, DocDelete],
    };
}
