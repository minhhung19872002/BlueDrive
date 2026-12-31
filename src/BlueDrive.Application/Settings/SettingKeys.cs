namespace BlueDrive.Application.Settings;

/// <summary>Keys of system_settings with their default values and Vietnamese labels (shown on the settings screen).</summary>
public static class SettingKeys
{
    public const string SessionIdleMinutes = "session.idle_timeout_minutes";
    /// <summary>SP-297: addresses and CIDR ranges the organisation is reached from; empty = anywhere.</summary>
    public const string AccessAllowedNetworks = "access.allowed_networks";
    /// <summary>OD-086: full, web_only or blocked, for devices BlueID does not know as the organisation's.</summary>
    public const string AccessUnmanagedDevices = "access.unmanaged_devices";
    public const string QuotaPersonalDefaultGb = "quota.personal_default_gb";
    public const string QuotaGroupDefaultGb = "quota.group_default_gb";
    public const string QuotaWarningPercent = "quota.warning_percent";
    /// <summary>Spec 8.2: storage of the whole system (GB, 0 = no limit), above the Spaces and Drives.</summary>
    public const string QuotaTenantGb = "quota.tenant_gb";
    public const string TrashRetentionDays = "trash.retention_days";
    /// <summary>Spec 8.1: 93 days from the first deletion, both trash stages together.</summary>
    public const int DefaultTrashDays = 93;
    public const string UploadMaxSizeMb = "upload.max_size_mb";
    public const string UploadAllowedExtensions = "upload.allowed_extensions";
    public const string DownloadUnusualPerHour = "download.unusual_per_hour";
    /// <summary>Review B11: most files and GB one zip download may hold (OneDrive: 10,000 files, 20 GB).</summary>
    public const string DownloadZipMaxFiles = "download.zip_max_files";
    public const string DownloadZipMaxGb = "download.zip_max_gb";
    public const string BackupCron = "backup.cron";
    public const string BackupRetentionCount = "backup.retention_count";
    public const string BackupFullDayOfWeek = "backup.full_day_of_week";
    public const string BackupToS3 = "backup.to_s3";
    public const string AlertEmailAdmins = "alert.email_admins";
    public const string BrandingAppName = "branding.app_name";
    public const string BrandingOrgName = "branding.org_name";
    public const string BrandingLogoUrl = "branding.logo_url";
    public const string ReportShowNationalHeader = "report.show_national_header";
    public const string ReportGoverningBody = "report.governing_body";
    public const string SyncEnabled = "sync.enabled";
    public const string SyncAllowedRoles = "sync.allowed_roles";
    public const string SyncAllowedOrganizations = "sync.allowed_organizations";
    public const string SyncMaxFileSizeMb = "sync.max_file_size_mb";
    public const string SyncBlockedExtensions = "sync.blocked_extensions";
    public const string SyncOnlineOnlyWorkspaces = "sync.online_only_workspaces";
    public const string SyncMinClientVersion = "sync.min_client_version";
    public const string SyncViewOnlyAsLink = "sync.view_only_as_link";
    public const string SyncJournalRetentionDays = "sync.journal_retention_days";
    public const string SyncPollSeconds = "sync.poll_seconds";
    public const string ShareLinkAllowEdit = "share.link_allow_edit";
    /// <summary>Office files open in BlueOffice rather than ONLYOFFICE, where BlueOffice is set up and opens the type.</summary>
    public const string OfficeOpenInBlueOffice = "office.open_in_blueoffice";
    public const string ShareShowFileViewers = "share.show_file_viewers";
    public const string ShareExternal = "share.external";
    public const string ShareAnyoneLinkMaxDays = "share.anyone_link_max_days";
    /// <summary>Names of the user groups whose members may share outside the organisation (guests, "anyone" links); empty = everyone.</summary>
    public const string ShareExternalGroups = "share.external_groups";
    /// <summary>SharePoint's default link type: who the link made when the share dialog opens reaches — existing (people with access),
    /// organization (anyone signed in to the organisation) or anyone; narrowed per item to what policy and the sharer allow.</summary>
    public const string ShareDefaultLinkScope = "share.default_link_scope";
    /// <summary>SharePoint's default link permission: view or edit (edit only where the sharer may edit and links may give it).</summary>
    public const string ShareDefaultLinkLevel = "share.default_link_level";
    /// <summary>Ask people whether they would recommend BlueDrive (BlueAdmin contract 10.5, <c>npsSurvey</c>).</summary>
    public const string FeedbackNpsSurvey = "feedback.nps_survey";

    public const string GuestEnabled = "guest.enabled";
    public const string GuestAllowedDomains = "guest.allowed_domains";
    public const string GuestBlockedDomains = "guest.blocked_domains";
    /// <summary>Guests given a level that shares (Chỉnh sửa and above) share on items they did not create (SharePoint "Allow guests to share items they don't own").</summary>
    public const string GuestCanShare = "guest.can_share";
    /// <summary>SharePoint's guest access expiration: a guest's access ends at most this many days after it is given or renewed (0 = off).</summary>
    public const string GuestAccessExpireDays = "guest.access_expire_days";
    // BlueSite (PROMPT_BlueSite_ClaudeCode.md): licence, site creation policy, content rules. Read through one place each.
    /// <summary>Spec 0.3: BlueSite is licensed for the organisation (until BlueID's "lic" claim replaces it).</summary>
    public const string SitesEnabled = "bluesite.enabled";
    /// <summary>Names of the user groups licensed for BlueSite (empty = every internal user of the organisation).</summary>
    public const string SitesLicensedGroups = "bluesite.licensed_groups";
    /// <summary>Who creates sites: "everyone" (self-service), "approval" (a request an administrator approves), "admins".</summary>
    public const string SitesCreation = "bluesite.site_creation";
    /// <summary>Default site template code offered first.</summary>
    public const string SitesDefaultTemplate = "bluesite.default_template";
    /// <summary>Default storage of a new site (GB).</summary>
    public const string SitesDefaultQuotaGb = "bluesite.default_quota_gb";
    /// <summary>Default time zone of new sites (IANA name).</summary>
    public const string SitesDefaultTimeZone = "bluesite.default_time_zone";
    /// <summary>Hosts the Embed web part may frame (https only; sub-domains included).</summary>
    public const string SitesEmbedHosts = "bluesite.embed_hosts";
    /// <summary>SP-092: the image picker may search the web (the words typed go to Wikimedia Commons), so an administrator turns it on.</summary>
    public const string SitesWebImages = "bluesite.web_images";
    /// <summary>S-113: where people opening a site locked "no access" are sent (an https address; empty = the site's 403 page).</summary>
    public const string SitesNoAccessRedirectUrl = "bluesite.no_access_redirect_url";
    /// <summary>Comments on pages and news, for the whole organisation (each page can still turn them off).</summary>
    public const string SitesPageComments = "bluesite.page_comments";
    /// <summary>Analytics keep who viewed a page (off = counts only, spec 6.9).</summary>
    public const string SitesTrackViewers = "bluesite.track_viewers";

    /// <summary>BlueSite lifecycle (spec 7.2): months without activity before the owners are told (0 = off), then notify or read_only.</summary>
    public const string SitesInactiveMonths = "bluesite.inactive_months";

    public const string SitesInactiveAction = "bluesite.inactive_action";

    public static readonly string[] DefaultAllowedExtensions =
    [
        "jpg", "jpeg", "png", "gif", "webp", "svg", "bmp", "tif", "tiff", "heic", "heif",
        // Camera RAW (OD-121).
        "cr2", "cr3", "nef", "nrw", "arw", "dng", "orf", "rw2", "raf", "pef", "srw",
        "mp4", "mov", "avi", "mkv", "webm", "m4v",
        "mp3", "wav", "aac", "m4a", "ogg", "flac",
        "doc", "docx", "xls", "xlsx", "ppt", "pptx", "pdf", "txt", "odt", "ods", "odp", "rtf", "csv",
        // Macro-enabled Office files (like SharePoint): kept and scanned; the online editor only shows them, macros never run there.
        "docm", "xlsm", "pptm",
        "epub", "psd", "ai", "indd", "zip", "rar", "7z",
        // Fonts for sites (SP-025), kept in the organisation's asset libraries.
        "woff2", "woff", "ttf", "otf",
    ];

    /// <summary>
    /// Settings of the platform (step B7e), the same for every tenant: backups, the operator's alerts, the largest upload the servers take,
    /// the oldest desktop client they serve. Every other key is a tenant policy: a tenant's own value, else the platform's, else the default.
    /// </summary>
    public static readonly IReadOnlySet<string> PlatformOnly = new HashSet<string>(StringComparer.Ordinal)
    {
        BackupCron, BackupRetentionCount, BackupFullDayOfWeek, BackupToS3, AlertEmailAdmins, UploadMaxSizeMb, SyncMinClientVersion,
    };

    public sealed record Definition(string Key, object Default, string Group, string Label, string Type);

    public static readonly IReadOnlyList<Definition> All =
    [
        new(SessionIdleMinutes, 30, "Đăng nhập & phiên", "Tự đăng xuất khi không hoạt động (phút)", "number"),
        new(AccessAllowedNetworks, Array.Empty<string>(), "Đăng nhập & phiên", "Chỉ cho phép truy cập từ các mạng (địa chỉ IP hoặc dải CIDR, ví dụ 203.0.113.0/24; áp cho cả liên kết công khai và ứng dụng; để trống = mọi nơi)", "networks"),
        new(AccessUnmanagedDevices, "full", "Đăng nhập & phiên", "Thiết bị không phải của tổ chức (cần bật kiểm tra thiết bị ở BlueID; từng site đặt chặt hơn được)", "unmanaged_devices"),
        new(QuotaPersonalDefaultGb, 10, "Dung lượng", "Dung lượng mặc định cá nhân (GB)", "number"),
        new(QuotaGroupDefaultGb, 50, "Dung lượng", "Dung lượng mặc định nhóm (GB)", "number"),
        new(QuotaWarningPercent, 80, "Dung lượng", "Ngưỡng cảnh báo dung lượng đầu tiên (%) — cảnh báo tiếp ở 90% và 100%", "number"),
        new(QuotaTenantGb, 0, "Dung lượng", "Dung lượng toàn hệ thống (GB, 0 = không giới hạn)", "number"),
        new(TrashRetentionDays, DefaultTrashDays, "Lưu trữ", "Số ngày giữ trong thùng rác (cả 2 tầng, tính từ lúc xóa)", "number"),
        new(UploadMaxSizeMb, 5120, "Lưu trữ", "Kích thước tải lên tối đa (MB)", "number"),
        new(UploadAllowedExtensions, DefaultAllowedExtensions, "Lưu trữ", "Định dạng tệp cho phép", "tags"),
        new(DownloadZipMaxFiles, 10_000, "Lưu trữ", "Số tệp tối đa khi tải nhiều mục thành một tệp zip", "number"),
        new(DownloadZipMaxGb, 20, "Lưu trữ", "Dung lượng tối đa khi tải nhiều mục thành một tệp zip (GB)", "number"),
        new(ShareExternal, "anyone", "Chia sẻ", "Chia sẻ ra ngoài (tầng hệ thống; Space, thư mục, tệp chỉ đặt chặt hơn)", "external"),
        new(ShareAnyoneLinkMaxDays, 30, "Chia sẻ", "Thời hạn tối đa của liên kết cho bất kỳ ai (ngày, 0 = không giới hạn)", "number"),
        new(ShareExternalGroups, Array.Empty<string>(), "Chia sẻ", "Chỉ thành viên các nhóm được chia sẻ ra ngoài — cho khách, liên kết cho bất kỳ ai (tên nhóm; để trống = mọi người)", "tags"),
        new(ShareDefaultLinkScope, "existing", "Chia sẻ", "Kiểu liên kết mặc định khi mở hộp thoại chia sẻ (hẹp lại theo chính sách của mục và quyền của người chia sẻ)", "link_scope"),
        new(ShareDefaultLinkLevel, "view", "Chia sẻ", "Quyền mặc định của liên kết", "link_level"),
        new(GuestEnabled, true, "Khách bên ngoài", "Cho phép chia sẻ cho khách bên ngoài (khách mời BlueID)", "boolean"),
        new(GuestAllowedDomains, Array.Empty<string>(), "Khách bên ngoài", "Chỉ chia sẻ cho khách có email thuộc các tên miền (để trống = mọi tên miền)", "tags"),
        new(GuestBlockedDomains, Array.Empty<string>(), "Khách bên ngoài", "Không chia sẻ cho khách có email thuộc các tên miền", "tags"),
        new(GuestCanShare, true, "Khách bên ngoài", "Khách được chia sẻ tiếp tệp, thư mục không do họ tạo (khi được cấp quyền Chỉnh sửa trở lên)", "boolean"),
        new(GuestAccessExpireDays, 0, "Khách bên ngoài", "Quyền của khách tự hết hạn sau số ngày kể từ lúc cấp hoặc gia hạn (0 = không bắt buộc)", "number"),
        new(ShareShowFileViewers, true, "Chia sẻ", "Người sửa được tệp xem tên người đã mở tệp (tệp trong site còn theo cài đặt ghi tên người xem của BlueSite)", "boolean"),
        new(ShareLinkAllowEdit, true, "Chia sẻ", "Cho phép liên kết chia sẻ cho người không đăng nhập chỉnh sửa tài liệu (Word, Excel, PowerPoint)", "boolean"),
        new(OfficeOpenInBlueOffice, false, "Lưu trữ", "Mở tệp Word, Excel, PowerPoint bằng BlueOffice thay cho trình soạn có sẵn (khi hệ thống đã nối với BlueOffice)", "boolean"),
        new(FeedbackNpsSurvey, true, "Góp ý", "Hỏi người dùng có muốn giới thiệu BlueDrive không (mỗi người nhiều nhất 90 ngày một lần, câu trả lời không kèm tên)", "boolean"),
        new(DownloadUnusualPerHour, 200, "Giám sát", "Ngưỡng tải xuống bất thường (tệp/giờ)", "number"),
        new(AlertEmailAdmins, true, "Giám sát", "Gửi email cảnh báo cho quản trị viên", "boolean"),
        new(BackupCron, "0 2 * * *", "Sao lưu", "Lịch sao lưu tự động (cron)", "cron"),
        new(BackupRetentionCount, 7, "Sao lưu", "Số bản sao lưu giữ lại", "number"),
        new(BackupFullDayOfWeek, 0, "Sao lưu", "Ngày sao lưu đầy đủ trong tuần (0 = Chủ nhật)", "number"),
        new(BackupToS3, false, "Sao lưu", "Sao chép bản sao lưu lên S3", "boolean"),
        new(BrandingAppName, "BlueDrive", "Giao diện", "Tên phần mềm", "text"),
        new(BrandingOrgName, "", "Giao diện", "Tên đơn vị", "text"),
        new(BrandingLogoUrl, "", "Giao diện", "Đường dẫn logo", "text"),
        new(ReportShowNationalHeader, true, "Báo cáo", "Hiển thị Quốc hiệu trên bản in", "boolean"),
        new(ReportGoverningBody, "", "Báo cáo", "Cơ quan chủ quản (dòng trên tiêu đề bản in)", "text"),
        new(SyncEnabled, true, "Đồng bộ máy tính", "Cho phép đồng bộ bằng BlueDrive Desktop", "boolean"),
        new(SyncAllowedRoles, Array.Empty<string>(), "Đồng bộ máy tính", "Chỉ cho phép các vai trò (mã vai trò; để trống = tất cả)", "tags"),
        new(SyncAllowedOrganizations, Array.Empty<string>(), "Đồng bộ máy tính", "Chỉ cho phép các đơn vị (mã đơn vị, gồm đơn vị con; để trống = tất cả)", "tags"),
        new(SyncMaxFileSizeMb, 0, "Đồng bộ máy tính", "Kích thước tệp tối đa được đồng bộ (MB, 0 = theo giới hạn tải lên)", "number"),
        new(SyncBlockedExtensions, Array.Empty<string>(), "Đồng bộ máy tính", "Đuôi tệp không đồng bộ xuống máy", "tags"),
        new(SyncOnlineOnlyWorkspaces, Array.Empty<string>(), "Đồng bộ máy tính", "Nhóm tài nguyên bắt buộc chỉ trực tuyến (tên nhóm; không cho \"Luôn giữ trên thiết bị\")", "tags"),
        new(SyncMinClientVersion, "1.0.0", "Đồng bộ máy tính", "Phiên bản ứng dụng tối thiểu", "text"),
        new(SyncViewOnlyAsLink, true, "Đồng bộ máy tính", "Tư liệu chỉ có quyền Xem hiện dạng liên kết \"Mở trên web\" (tắt = ẩn)", "boolean"),
        new(SyncJournalRetentionDays, 90, "Đồng bộ máy tính", "Giữ nhật ký thay đổi đồng bộ (ngày)", "number"),
        new(SitesEnabled, false, "BlueSite", "Bật BlueSite cho tổ chức (site, trang, tin tức, danh sách)", "boolean"),
        new(SitesLicensedGroups, Array.Empty<string>(), "BlueSite", "Chỉ các nhóm người dùng có giấy phép BlueSite (tên nhóm; để trống = mọi người dùng nội bộ)", "tags"),
        new(SitesCreation, "everyone", "BlueSite", "Ai được tạo site: everyone (tự tạo), approval (gửi yêu cầu, quản trị duyệt), admins (chỉ quản trị)", "site_creation"),
        new(SitesDefaultTemplate, "team-project", "BlueSite", "Mẫu site mặc định (mã mẫu)", "text"),
        new(SitesDefaultQuotaGb, 50, "BlueSite", "Dung lượng mặc định của site mới (GB)", "number"),
        new(SitesDefaultTimeZone, "Asia/Ho_Chi_Minh", "BlueSite", "Múi giờ mặc định của site mới (tên IANA)", "text"),
        new(SitesEmbedHosts, new[] { "youtube.com", "youtube-nocookie.com", "player.vimeo.com", "www.google.com", "docs.google.com", "forms.office.com", "app.powerbi.com", "www.openstreetmap.org" },
            "BlueSite", "Miền được nhúng vào trang (khối Nhúng, chỉ https, gồm miền con)", "tags"),
        new(SitesWebImages, false, "BlueSite", "Tìm ảnh trên web trong ô chọn ảnh (Wikimedia Commons, chỉ ảnh thuộc phạm vi công cộng; từ khoá tìm được gửi ra ngoài)", "boolean"),
        new(SitesNoAccessRedirectUrl, "", "BlueSite", "Địa chỉ chuyển người mở site bị khoá \"Không truy cập\" tới (https; để trống = trang báo khoá)", "https_url"),
        new(SitesPageComments, true, "BlueSite", "Cho phép bình luận trên trang và tin tức", "boolean"),
        new(SitesTrackViewers, true, "BlueSite", "Phân tích trang ghi tên người xem (tắt = chỉ đếm lượt xem)", "boolean"),
        new(SitesInactiveMonths, 6, "BlueSite", "Số tháng không hoạt động trước khi báo chủ site (0 = tắt)", "number"),
        new(SitesInactiveAction, "notify", "BlueSite", "Site không hoạt động: notify (chỉ báo chủ) hoặc read_only (sau 30 ngày không phản hồi thì chuyển chỉ đọc)", "text"),
        new(SyncPollSeconds, 30, "Đồng bộ máy tính", "Chu kỳ hỏi thay đổi khi không có kết nối thời gian thực (giây)", "number"),
    ];

    public static Definition? Find(string key) => All.FirstOrDefault(d => d.Key == key);

    /// <summary>The documented default of a setting (what is used while nobody changed it).</summary>
    public static T DefaultOf<T>(string key) => (T)Find(key)!.Default;
}
