namespace BlueDrive.Api.BlueAdmin;

/// <summary>
/// Displayed strings of the BlueAdmin contract (section 3.2) in English and Vietnamese, picked by <c>Accept-Language</c>; a language without a
/// translation gets English. Keys are stable (BlueAdmin stores and compares them); texts are plain, no HTML.
/// </summary>
public static class BlueAdminText
{
    public static string Language(HttpContext ctx)
    {
        var header = ctx.Request.Headers.AcceptLanguage.ToString();
        var first = header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return first.StartsWith("vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
    }

    public static string Get(string key, string language) =>
        Texts.TryGetValue(key, out var t) ? (language == "vi" ? t.Vi : t.En) : key;

    public static IReadOnlyCollection<string> Keys => Texts.Keys;

    private static readonly Dictionary<string, (string En, string Vi)> Texts = new(StringComparer.Ordinal)
    {
        // Errors (section 14).
        ["error.unauthorized"] = ("Sign in again: the access token is missing or not valid.", "Vui lòng đăng nhập lại: thiếu thẻ truy cập hoặc thẻ không hợp lệ."),
        ["error.insufficientScope"] = ("This token does not allow administering BlueDrive.", "Thẻ này không cho phép quản trị BlueDrive."),
        ["error.forbidden"] = ("You are not a BlueDrive or BlueSite administrator.", "Bạn không phải quản trị viên BlueDrive hoặc BlueSite."),
        ["error.supportReadOnly"] = ("A support session cannot change anything.", "Phiên hỗ trợ không được thay đổi dữ liệu."),
        ["error.validation_failed"] = ("Some values are not valid.", "Một số giá trị không hợp lệ."),
        ["error.if_match_required"] = ("The If-Match header is required.", "Thiếu tiêu đề If-Match."),
        ["error.etag_mismatch"] = ("Someone changed this in the meantime. Reload and try again.", "Dữ liệu vừa được người khác thay đổi. Vui lòng tải lại rồi thử lại."),
        ["error.not_found"] = ("Not found.", "Không tìm thấy."),
        ["error.user_not_found"] = ("This person was not found.", "Không tìm thấy người dùng."),
        ["error.domain_not_found"] = ("This domain was not found.", "Không tìm thấy tên miền."),
        ["error.report_not_found"] = ("This report does not exist.", "Không có báo cáo này."),
        ["error.operation_not_found"] = ("This operation was not found.", "Không tìm thấy thao tác."),
        ["error.step_not_found"] = ("This step does not exist.", "Không có bước này."),
        ["error.step_conflict"] = ("Two of the selected steps cannot run together.", "Hai bước đã chọn không chạy cùng nhau được."),
        ["error.period_unsupported"] = ("This period is not supported.", "Không hỗ trợ khoảng thời gian này."),
        ["error.range_too_large"] = ("Ask for at most 90 days at a time.", "Mỗi lần chỉ hỏi tối đa 90 ngày."),
        ["error.cursor_invalid"] = ("The page cursor is not valid.", "Con trỏ trang không hợp lệ."),
        ["error.conflict"] = ("This conflicts with the current state.", "Xung đột với trạng thái hiện tại."),

        // Links (section 12).
        ["drive.link.adminCenter"] = ("BlueDrive admin center", "Trang quản trị BlueDrive"),
        ["drive.link.siteAdmin"] = ("BlueSite admin center", "Trang quản trị BlueSite"),
        ["drive.link.userSettings"] = ("BlueDrive settings of this person", "Cài đặt BlueDrive của người dùng"),
        ["drive.link.security"] = ("Sharing and security settings", "Cài đặt chia sẻ và bảo mật"),
        ["drive.link.reports"] = ("Storage reports", "Báo cáo dung lượng"),
        ["drive.link.driveAccess"] = ("Open this person's drive (administrator access)", "Mở ổ của người này (truy cập quản trị)"),

        // Summary (section 4).
        ["drive.summary.storageUsed"] = ("Storage used", "Dung lượng đã dùng"),
        ["drive.summary.licensedUsers"] = ("Licensed people", "Người có giấy phép"),
        ["drive.summary.sites"] = ("Sites", "Site"),
        ["drive.summary.anyoneLinks"] = ("\"Anyone\" links", "Liên kết \"bất kỳ ai\""),
        ["drive.action.storageNearLimit"] = ("The organization is almost out of storage", "Tổ chức sắp hết dung lượng"),
        ["drive.action.storageNearLimit.help"] = ("Uploads stop when the storage limit is reached. Raise the limit or clean up.", "Khi hết dung lượng, mọi người không tải tệp lên được nữa. Hãy tăng hạn mức hoặc dọn dẹp."),
        ["drive.action.siteWithoutOwner"] = ("Sites without an owner", "Site không có chủ"),
        ["drive.action.siteWithoutOwner.help"] = ("Nobody can manage the members and settings of these sites. Choose new owners.", "Không ai quản lý được thành viên và cài đặt của các site này. Hãy chọn chủ mới."),
        ["drive.action.anyoneLinks"] = ("\"Anyone with the link\" sharing is in use", "Đang có liên kết chia sẻ \"bất kỳ ai có liên kết\""),
        ["drive.action.anyoneLinks.help"] = ("Whoever gets these links opens the content without signing in. Review them.", "Ai có liên kết này cũng mở được nội dung mà không cần đăng nhập. Hãy rà soát."),

        // Health (section 13).
        ["drive.health.files"] = ("Files", "Tệp"),
        ["drive.health.storage"] = ("File storage", "Kho lưu trữ tệp"),
        ["drive.health.onlineEditing"] = ("Online editing", "Soạn thảo trực tuyến"),
        ["drive.health.bluesite"] = ("BlueSite", "BlueSite"),
        ["drive.health.desktopSync"] = ("Desktop sync", "Đồng bộ máy tính"),
        ["drive.health.backgroundJobs"] = ("Background processing (previews, scans, reports)", "Xử lý nền (bản xem trước, quét mã độc, báo cáo)"),
        ["drive.health.notConfigured"] = ("Not configured on this installation.", "Chưa cấu hình ở bản cài này."),
        ["drive.health.timeout"] = ("Slower than normal.", "Chậm hơn bình thường."),
        ["drive.health.failing"] = ("Not answering.", "Không phản hồi."),

        // Person card (section 5).
        ["drive.card.title"] = ("Files (BlueDrive)", "Tệp (BlueDrive)"),
        ["drive.card.group.storage"] = ("Storage", "Dung lượng"),
        ["drive.card.group.sites"] = ("Sites", "Site"),
        ["drive.card.quota"] = ("Storage limit", "Hạn mức dung lượng"),
        ["drive.card.quota.help"] = ("0 means no limit for this person.", "0 nghĩa là không giới hạn cho người này."),
        ["drive.card.used"] = ("Storage used", "Dung lượng đã dùng"),
        ["drive.card.files"] = ("Files uploaded", "Số tệp đã tải lên"),
        ["drive.card.ownedSites"] = ("Sites owned", "Site đang sở hữu"),
        ["drive.card.state.PROVISIONED"] = ("Has a drive", "Đã có ổ tài liệu"),
        ["drive.card.state.PENDING"] = ("Drive being prepared", "Đang chuẩn bị ổ tài liệu"),
        ["drive.card.state.NOT_LICENSED"] = ("No BlueDrive or BlueSite licence", "Chưa có giấy phép BlueDrive hoặc BlueSite"),
        ["drive.card.state.DISABLED"] = ("Disabled", "Đã khoá"),
        ["drive.card.state.DELETED"] = ("Deleted", "Đã xoá"),
        ["drive.card.state.FAILED"] = ("Could not be prepared", "Không chuẩn bị được"),
        ["drive.prov.waitingForSignIn"] = ("The drive is created at the next sign-in or directory sync (within 15 minutes).", "Ổ được tạo khi người đó đăng nhập hoặc ở lần đồng bộ danh bạ tới (trong 15 phút)."),

        // Settings (section 9).
        ["drive.set.section.sharing"] = ("Sharing", "Chia sẻ"),
        ["drive.set.section.storage"] = ("Storage", "Dung lượng"),
        ["drive.set.section.site"] = ("BlueSite", "BlueSite"),
        ["drive.set.section.branding"] = ("Branding", "Thương hiệu"),
        ["drive.set.externalSharing"] = ("External sharing", "Chia sẻ ra ngoài"),
        ["drive.set.externalSharing.help"] = ("The most open sharing allowed in the organization; sites, folders and files can only be stricter.", "Mức chia sẻ rộng nhất trong tổ chức; site, thư mục, tệp chỉ đặt chặt hơn."),
        ["drive.set.externalSharing.ONLY_ORG"] = ("Only people in the organization", "Chỉ người trong tổ chức"),
        ["drive.set.externalSharing.EXISTING_GUESTS"] = ("Existing guests", "Khách đã có"),
        ["drive.set.externalSharing.NEW_AND_EXISTING_GUESTS"] = ("New and existing guests", "Khách mới và khách đã có"),
        ["drive.set.externalSharing.ANYONE"] = ("Anyone (links that need no sign-in)", "Bất kỳ ai (liên kết không cần đăng nhập)"),
        ["drive.set.anyoneLinkMaxDays"] = ("\"Anyone\" links expire after (days)", "Liên kết \"bất kỳ ai\" hết hạn sau (ngày)"),
        ["drive.set.anyoneLinkMaxDays.help"] = ("0 means they do not have to expire.", "0 nghĩa là không bắt buộc hết hạn."),
        ["drive.set.linkAllowEdit"] = ("Links can let people edit without signing in", "Liên kết cho phép sửa mà không cần đăng nhập"),
        ["drive.set.linkAllowEdit.help"] = ("For Word, Excel and PowerPoint documents opened from a link.", "Áp dụng cho tài liệu Word, Excel, PowerPoint mở từ liên kết."),
        ["drive.set.guestsEnabled"] = ("Share with guests", "Chia sẻ cho khách"),
        ["drive.set.guestsEnabled.help"] = ("People outside the organization invited through BlueID.", "Người ngoài tổ chức được mời qua BlueID."),
        ["drive.set.defaultQuotaBytes"] = ("Default storage per person", "Dung lượng mặc định mỗi người"),
        ["drive.set.defaultQuotaBytes.help"] = ("For new drives; roles and units can set their own default.", "Cho ổ mới; vai trò và đơn vị có thể đặt mặc định riêng."),
        ["drive.set.siteCreation"] = ("Who can create sites", "Ai được tạo site"),
        ["drive.set.siteCreation.help"] = ("Everyone, after an administrator approves the request, or administrators only.", "Mọi người, sau khi quản trị viên duyệt yêu cầu, hoặc chỉ quản trị viên."),
        ["drive.set.siteCreation.EVERYONE"] = ("Everyone", "Mọi người"),
        ["drive.set.siteCreation.APPROVAL"] = ("Everyone, with approval", "Mọi người, cần duyệt"),
        ["drive.set.siteCreation.ADMINS"] = ("Administrators only", "Chỉ quản trị viên"),
        ["drive.set.organizationName"] = ("Organization name", "Tên tổ chức"),
        ["drive.set.organizationName.help"] = ("Shown in BlueDrive's header and sign-in page.", "Hiện ở đầu trang và trang đăng nhập của BlueDrive."),
        ["drive.set.logoUrl"] = ("Logo address", "Địa chỉ logo"),
        ["drive.set.logoUrl.help"] = ("An https address of the image; empty for BlueDrive's logo.", "Địa chỉ https của ảnh; để trống để dùng logo BlueDrive."),

        // Reports (section 10).
        ["drive.rep.activeUsers"] = ("Active people", "Người hoạt động"),
        ["drive.rep.activeUsers.help"] = ("People who opened, uploaded, edited or shared something each day.", "Số người mở, tải lên, sửa hoặc chia sẻ tài liệu mỗi ngày."),
        ["drive.rep.fileActivity"] = ("File activity", "Hoạt động tệp"),
        ["drive.rep.fileActivity.help"] = ("Files viewed, edited, uploaded and shared each day.", "Số lượt xem, sửa, tải lên và chia sẻ tệp mỗi ngày."),
        ["drive.rep.storagePerUser"] = ("Storage per person", "Dung lượng theo người"),
        ["drive.rep.storagePerUser.help"] = ("Each person's drive: used, limit and number of files.", "Ổ của từng người: đã dùng, hạn mức và số tệp."),
        ["drive.rep.storagePerSite"] = ("Storage per site", "Dung lượng theo site"),
        ["drive.rep.storagePerSite.help"] = ("Each site: used, limit and last activity.", "Từng site: đã dùng, hạn mức và lần hoạt động gần nhất."),
        ["drive.rep.col.date"] = ("Date", "Ngày"),
        ["drive.rep.col.activeUsers"] = ("Active people", "Người hoạt động"),
        ["drive.rep.col.viewed"] = ("Viewed", "Lượt xem"),
        ["drive.rep.col.edited"] = ("Edited", "Lượt sửa"),
        ["drive.rep.col.uploaded"] = ("Uploaded", "Lượt tải lên"),
        ["drive.rep.col.shared"] = ("Shared", "Lượt chia sẻ"),
        ["drive.rep.col.user"] = ("Person", "Người dùng"),
        ["drive.rep.col.site"] = ("Site", "Site"),
        ["drive.rep.col.storageUsed"] = ("Storage used", "Dung lượng đã dùng"),
        ["drive.rep.col.quota"] = ("Limit", "Hạn mức"),
        ["drive.rep.col.files"] = ("Files", "Số tệp"),
        ["drive.rep.col.lastActivity"] = ("Last activity", "Hoạt động gần nhất"),

        // Audit actions (section 11).
        ["drive.audit.login"] = ("Signed in", "Đăng nhập"),
        ["drive.audit.logout"] = ("Signed out", "Đăng xuất"),
        ["drive.audit.login_failed"] = ("Sign-in failed", "Đăng nhập thất bại"),
        ["drive.audit.upload"] = ("Uploaded a file", "Tải tệp lên"),
        ["drive.audit.download"] = ("Downloaded", "Tải xuống"),
        ["drive.audit.view"] = ("Opened", "Mở xem"),
        ["drive.audit.edit"] = ("Edited", "Chỉnh sửa"),
        ["drive.audit.create"] = ("Created", "Tạo mới"),
        ["drive.audit.share"] = ("Shared", "Chia sẻ"),
        ["drive.audit.unshare"] = ("Stopped sharing", "Ngừng chia sẻ"),
        ["drive.audit.rename"] = ("Renamed", "Đổi tên"),
        ["drive.audit.move"] = ("Moved", "Di chuyển"),
        ["drive.audit.copy"] = ("Copied", "Sao chép"),
        ["drive.audit.delete"] = ("Deleted", "Xoá"),
        ["drive.audit.restore"] = ("Restored", "Khôi phục"),
        ["drive.audit.purge"] = ("Deleted for good", "Xoá vĩnh viễn"),
        ["drive.audit.permission_change"] = ("Changed permissions", "Thay đổi quyền"),
        ["drive.audit.config_change"] = ("Changed settings", "Thay đổi cài đặt"),
        ["drive.audit.password_change"] = ("Changed a password", "Đổi mật khẩu"),
        ["drive.audit.password_reset"] = ("Reset a password", "Đặt lại mật khẩu"),
        ["drive.audit.session_revoke"] = ("Signed out a session", "Thu hồi phiên"),
        ["drive.audit.user_lock"] = ("Locked an account", "Khoá tài khoản"),
        ["drive.audit.user_unlock"] = ("Unlocked an account", "Mở khoá tài khoản"),
        ["drive.audit.approve"] = ("Approved", "Phê duyệt"),
        ["drive.audit.reject"] = ("Rejected", "Từ chối"),
        ["drive.audit.version_restore"] = ("Restored a version", "Khôi phục phiên bản"),
        ["drive.audit.comment"] = ("Commented", "Bình luận"),
        ["drive.audit.share_link_access"] = ("Opened a shared link", "Mở liên kết chia sẻ"),
        ["drive.audit.export"] = ("Exported", "Xuất dữ liệu"),
        ["drive.audit.backup"] = ("Backed up", "Sao lưu"),
        ["drive.audit.import"] = ("Imported", "Nhập dữ liệu"),
        ["drive.audit.permission_granted"] = ("Granted access", "Cấp quyền"),
        ["drive.audit.permission_revoked"] = ("Removed access", "Gỡ quyền"),
        ["drive.audit.permission_level_changed"] = ("Changed an access level", "Đổi mức quyền"),
        ["drive.audit.inheritance_broken"] = ("Stopped inheriting permissions", "Ngừng kế thừa quyền"),
        ["drive.audit.inheritance_restored"] = ("Inherited permissions again", "Kế thừa quyền trở lại"),
        ["drive.audit.link_created"] = ("Created a sharing link", "Tạo liên kết chia sẻ"),
        ["drive.audit.link_used"] = ("Used a sharing link", "Dùng liên kết chia sẻ"),
        ["drive.audit.link_revoked"] = ("Revoked a sharing link", "Thu hồi liên kết chia sẻ"),
        ["drive.audit.access_requested"] = ("Requested access", "Yêu cầu quyền truy cập"),
        ["drive.audit.access_request_decided"] = ("Decided on an access request", "Xử lý yêu cầu quyền truy cập"),
        ["drive.audit.ownership_transferred"] = ("Transferred ownership", "Chuyển quyền sở hữu"),
        ["drive.audit.label_changed"] = ("Changed a sensitivity label", "Đổi nhãn nhạy cảm"),
        ["drive.audit.hold_applied"] = ("Placed a hold", "Đặt giữ dữ liệu"),
        ["drive.audit.hold_removed"] = ("Removed a hold", "Gỡ giữ dữ liệu"),
        ["drive.audit.emergency_access"] = ("Used emergency access", "Truy cập khẩn cấp"),
        ["drive.audit.guest_invited"] = ("Invited a guest", "Mời khách"),
        ["drive.audit.guest_login"] = ("Guest signed in", "Khách đăng nhập"),
    };
}
