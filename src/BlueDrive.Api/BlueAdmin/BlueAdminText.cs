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
    };
}
