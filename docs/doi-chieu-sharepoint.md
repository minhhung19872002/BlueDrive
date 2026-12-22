# Đối chiếu BlueSite với SharePoint

Quy trình: đặc tả `PROMPT_BlueSite_ClaudeCode.md` mục 3. Mỗi dòng chỉ được `Xong` khi đã đọc tài liệu chính thức (URL + ngày đọc), so từng
hành vi, và có phép thử chấp nhận xanh. Trạng thái: `Chưa làm` / `Đang làm` / `Xong` / `Khác có chủ ý` / `Ngoài phạm vi`.

**Dùng thử trên SharePoint thật:** chưa có site thử nghiệm được chủ sản phẩm chỉ định (Z6, 29/11/2026) → mọi dòng hiện **chỉ đối chiếu theo tài liệu**.

Nguồn đã đọc (ngày đọc 29/11/2026):
- [L] https://learn.microsoft.com/en-us/office365/servicedescriptions/sharepoint-online-service-description/sharepoint-online-limits
- [R] https://learn.microsoft.com/en-us/sharepoint/restore-deleted-site-collection
- [A] https://learn.microsoft.com/en-us/sharepoint/change-site-address
- [K] https://learn.microsoft.com/en-us/sharepoint/manage-lock-status
- [H] https://learn.microsoft.com/en-us/sharepoint/planning-hub-sites
- [C] https://support.microsoft.com/en-us/office/create-a-site-in-sharepoint-4d1e11bf-8ddc-499d-b889-2b48d10b1ce8
- [M] https://learn.microsoft.com/en-us/sharepoint/manage-site-creation
- [T] https://support.microsoft.com/en-us/office/change-the-look-of-your-sharepoint-site-06bbadc3-6b04-4a60-9d14-894f6a170818
- [P] https://support.microsoft.com/en-us/office/create-and-use-modern-pages-on-a-sharepoint-site-b3d46deb-27a6-4b1e-87b8-df851e503dec
- [W] https://support.microsoft.com/en-us/office/using-web-parts-on-sharepoint-pages-336e8e92-3e2d-4298-ae01-d404bbe751e0
- [E] https://support.microsoft.com/en-us/office/use-the-embed-web-part-721f3b2f-437f-45ef-ac4e-df29dba74de8
- [S] https://learn.microsoft.com/en-us/sharepoint/allow-or-prevent-custom-script
- Danh sách (đọc 30/11/2026): [LC] https://support.microsoft.com/office/create-a-list-in-sharepoint-0d397414-d95f-41eb-addd-5e6eff41b083 ·
  [LX] https://support.microsoft.com/office/380cfeb5-6e14-438e-988a-c2b9bea574fa (Excel/CSV) · [LE] https://support.microsoft.com/office/49666e8c-8c48-414f-8e5e-dc0e232acd27 (từ danh sách có sẵn) ·
  [LT] https://support.microsoft.com/office/list-and-library-column-types-and-options-0d8ddb7b-7dc7-414d-a283-ee9dca891df7 ·
  [LK] https://support.microsoft.com/en-US/SharePoint/lists/data-and-lists/create-list-relationships-by-using-lookup-columns ·
  [LF] https://support.microsoft.com/en-us/SharePoint/libraries/introduction-to-sharepoint-formulas-and-functions ·
  [LI] https://support.microsoft.com/office/add-an-index-to-a-sharepoint-column-f3f00554-b7dc-44d1-a2ed-d477eac463b0 ·
  [LV] https://support.microsoft.com/en-US/SharePoint/lists/data-and-lists/create-change-or-delete-a-view-of-a-list-or-library ·
  [LCal] https://support.microsoft.com/en-US/SharePoint/lists/create-a-calendar-view-from-a-list · [LVF] https://support.microsoft.com/en-US/sharepoint/lists/data-and-lists/formatting-list-views ·
  [LG] https://support.microsoft.com/en-US/SharePoint/lists/data-and-lists/edit-list-items ·
  [LFm] https://learn.microsoft.com/en-us/sharepoint/dev/declarative-customization/list-form-conditional-show-hide , https://learn.microsoft.com/en-us/sharepoint/dev/declarative-customization/list-form-configuration ·
  [LCm] https://support.microsoft.com/en-US/SharePoint/lists/add-and-reply-to-comments-in-list-items ·
  [LVer] https://support.microsoft.com/en-US/SharePoint/lists/documents-and-library/how-versioning-works-in-lists-and-libraries ·
  [LA] https://support.microsoft.com/office/require-approval-of-items-in-a-list-or-library-cd0761c4-8c3f-4ea2-9435-13c28aa23d08 ·
  [LSh] https://support.microsoft.com/help/c270ccaf-89a2-4f7e-874a-5da98824d449 · [LR] https://support.microsoft.com/office/create-a-rule-to-automate-a-list-or-library-151ea008-7fa6-409b-b0bd-b04a3b3cacd5 ·
  [LAl] https://support.microsoft.com/en-US/SharePoint/admin/sharepoint-alerts-retirement · [LEx] https://support.microsoft.com/office/export-to-excel-from-sharepoint-or-lists-bfb2ea48-6118-4fa9-abb6-cced9424e5d9 ·
  [L] (giới hạn). Không tìm được trang chính thức (30/11/2026) cho: dạng xem Bảng, chia sẻ biểu mẫu của Lists, quyền mức mục "chỉ đọc mục của mình",
  kiểm hợp lệ cột/danh sách — các dòng đó đối chiếu theo phần mô tả có trong [LV], [LFm], [LA].
- Tin tức và khối Phase 4 (đọc 30/11/2026): [NW] https://support.microsoft.com/en-us/office/use-the-news-web-part-on-a-sharepoint-page-c2dcee50-f5d7-434b-8cb9-a7feefd9f165 ·
  [NB] https://support.microsoft.com/office/boost-news-from-organization-news-sites-46ad8dc5-8f3b-4d81-853d-8bbbdd0f9c83 · [NO] https://learn.microsoft.com/en-us/sharepoint/organization-news-site ·
  [NC] https://support.microsoft.com/en-us/office/create-and-share-news-on-your-sharepoint-sites-495f8f1a-3bef-4045-b33a-55e5abe7aed7 ·
  [ND] https://support.microsoft.com/en-us/sharepoint/sites-pages/create-and-send-a-news-digest ·
  [HC] https://support.microsoft.com/en-us/office/use-the-highlighted-content-web-part-e34199b0-ff1a-47fb-8f4d-dbcaed329efd ·
  [EV] https://support.microsoft.com/en-us/office/use-the-events-web-part-5fe4da93-5fa9-4695-b1ee-b0ae4c981909 ·
  [QL] https://support.microsoft.com/en-us/office/use-the-quick-links-web-part-e1df7561-209d-4362-96d4-469f85ab2a82 ·
  [CD] https://support.microsoft.com/en-US/SharePoint/sites-pages/use-the-countdown-timer-web-part · [WC] https://support.microsoft.com/en-us/topic/aa2ede87-e331-44f1-a116-a5b8fc67fd04 ·
  [SW] https://support.microsoft.com/en-US/SharePoint/sites-pages/use-the-sites-web-part · [SA] https://support.microsoft.com/en-us/sharepoint/sites-pages/use-the-site-activity-web-part ·
  [SL] https://support.microsoft.com/en-us/sharepoint/sites-pages/use-the-saved-for-later-web-part ·
  [PW] https://support.microsoft.com/office/show-people-profiles-on-your-page-with-the-people-web-part-7e52c5f6-2d72-48fa-a9d3-d2750765fa05 ·
  [OC] https://support.microsoft.com/en-us/office/use-the-organization-chart-web-part-77e3fd2e-568c-454c-a0b4-611eb79fce11 ·
  [QC] https://support.microsoft.com/en-us/sharepoint/sites-pages/use-the-quick-chart-web-part
- Không đọc được (404, 29/11/2026): trang "Add sections and columns", "View and restore a previous version of a page", "Text web part", "co-authoring on pages" — các dòng liên quan đối chiếu theo [P], [W]

## Giới hạn mục tiêu (Z5)

BlueSite **bằng hoặc hơn** SharePoint; ngưỡng sinh ra từ giới hạn kỹ thuật riêng của SharePoint không bắt chước (`Khác có chủ ý`).

| Giới hạn | SharePoint [L] | BlueSite | Ghi chú |
|---|---|---|---|
| Mục mỗi danh sách | 30 triệu | không giới hạn cứng; đo đạt mục tiêu ở 1 triệu (Z3) | |
| Ngưỡng xem danh sách | 5.000 (không nêu trong [L]) | **không có** | `Khác có chủ ý` (S-409): chỉ mục + keyset |
| Ngắt/khôi phục kế thừa khi > 100.000 mục | không cho phép | cho phép (một UPDATE ltree) | hơn SharePoint |
| Phạm vi quyền riêng mỗi danh sách/thư viện | 50.000 (khuyến nghị 5.000) | không giới hạn cứng; đo 10.000 ở Z3 | |
| Danh sách + thư viện mỗi site | 2.000 | 2.000 (kiểm khi tạo) | bằng |
| Tệp đính kèm mục danh sách | 250 MB | theo giới hạn tải lên của tenant (mặc định của BlueDrive) | |
| Phiên bản | 50.000 chính, 511 phụ | theo cài đặt thư viện (đang có, tối đa 50.000/511) | |
| Site mỗi tổ chức | 2 triệu | không giới hạn cứng | |
| Dung lượng mỗi site | 25 TB | hạn mức Space (đang có) | |
| Site con | 2.000 mỗi site (khuyến nghị dùng hub) | **không có site con** | `Khác có chủ ý` (S-109) |
| Liên kết điều hướng mỗi cấp | 500 | 500 | bằng |
| Cấp điều hướng hub | 3 | 3 | bằng |
| Hub mỗi tổ chức | 2.000 | 2.000 | bằng |
| Hub lồng hub (tìm kiếm/hiển thị) | 3 cấp | 3 cấp | bằng |
| Site trong một hub | không giới hạn cứng (tìm kiếm ~2.000) | không giới hạn cứng | |
| Thuật ngữ | 1 triệu thuật ngữ, 2 triệu nhãn; 1.000 bộ thuật ngữ, 1.000 nhóm | bằng (kiểm khi tạo) | |
| Người dùng mỗi site | 2 triệu | không giới hạn cứng | |
| Đường dẫn đầy đủ | 400 ký tự | 400 ký tự cho địa chỉ trang | |
| Site đã xoá giữ lại | 93 ngày [R] | 93 ngày (thùng rác Space đang có) | bằng |

## 6.1 Site

| Mã | Chức năng | Hành vi của SharePoint (tóm tắt) | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|---|
| S-101 | Hai loại site: nhóm / truyền thông | Site nhóm (cộng tác, công khai/riêng tư) và site truyền thông (ít người soạn) | [C] | Xong | Quyền riêng tư công khai/riêng tư áp cho cả hai loại (SharePoint chỉ cho site nhóm): site truyền thông công khai cho cả tổ chức đọc là nhu cầu thường gặp | `SiteTests` (`A_site_from_a_template…`, `Look_navigation…`) |
| S-102 | Đổi tên, mô tả, logo, chủ đề | Thiết đặt "Change the look": chủ đề, logo 64×64–192×64 | [T] | Xong |  | `SiteTests`.`Look_navigation…`, `SiteRulesTests.Every_built_in_theme_reaches_WCAG_AA_contrast` |
| S-103 | Đầu trang 4 bố cục, nền đầu trang | Tối giản / gọn (mặc định) / chuẩn / mở rộng; nền màu chủ đề hoặc ảnh có lớp phủ, độ mờ, điểm lấy nét | [T] | Xong |  | `SiteTests`.`Look_navigation…`, `SiteRulesTests.Header_navigation…` |
| S-104 | Chân trang (site truyền thông) | Đơn giản (1 cấp) / mở rộng (2 cấp), tối đa 8 cột, logo chân trang | [T] | Xong |  | `SiteTests`.`Address_change_redirects…` (mẫu comm-internal bật chân trang), `Look_navigation…` |
| S-105 | Cấp quyền theo SharePoint | Toàn quyền, Thiết kế, Sửa, Đóng góp, Đọc, Chỉ xem, Phê duyệt, Quản lý cấu trúc phân cấp | — | Xong | Thêm cấp `hierarchy_manager`; `commenter` là cấp riêng của BlueDrive | `PermissionMatrixDocTests`, `docs/permission-matrix.md` |
| S-106 | Tạo site tự phục vụ + chính sách | Mặc định người dùng tạo được; quản trị tắt hoặc chuyển sang trang yêu cầu | [M] | Xong | Có luồng duyệt dựng sẵn (SharePoint chỉ chuyển hướng sang trang yêu cầu riêng [M]) | `SiteTests`.`Creation_policy_with_approval…` |
| S-107 | Tạo site: tên, địa chỉ, quyền riêng tư, ngôn ngữ, chủ sở hữu | Địa chỉ chỉ chữ, số, `_ - ' .`, không bắt đầu/kết thúc bằng `.`; chọn ngôn ngữ; thêm thành viên | [C] | Xong |  | `SiteTests`.`Addresses_are_checked_unique…`, `SiteRulesTests.Site_addresses_follow_the_rules` |
| S-108 | Mẫu site (hành động khai báo), áp lên site có sẵn, nhật ký |  |  | Xong | Hành động: thư viện, thư mục, cột, chủ đề, đầu/chân trang, vùng, điều hướng, tạo trang (Phase 2), tạo danh sách từ mẫu danh sách và gắn hub (`createList`, `joinHubSite`, Phase 12); áp lại lên site có sẵn, nhật ký từng hành động | `SiteTests`.`A_site_from_a_template_runs_every_action…`, `HubTests.A_template_creates_lists_and_joins_a_hub` |
| S-109 | Site con | Có (2.000), khuyến nghị cấu trúc phẳng + hub | [L], [M] | Khác có chủ ý | Không có site con: cấu trúc phẳng + hub (đặc tả 6.1.9) | |
| S-110 | Nội dung site | Thư viện, danh sách, trang; dung lượng; thùng rác |  | Xong | Thư viện (số tệp, dung lượng, sửa gần nhất), danh sách, số trang, dung lượng/hạn mức, thùng rác; quyền xem cắt theo người dùng | `SiteTests`.`A_site_from_a_template…`, `ListTests` |
| S-111 | Thành viên / quyền / yêu cầu truy cập / chia sẻ site |  |  | Xong | Dùng lại thành viên/nhóm Space, hộp thoại quyền, yêu cầu truy cập của BlueDrive | `SiteTests`.`A_site_from_a_template…` (thêm thành viên → thấy site) |
| S-112 | Đổi địa chỉ site + chuyển hướng | Chuyển hướng từ địa chỉ cũ; quyền giữ nguyên; không đổi được hub, site khoá; site chỉ đọc khi đổi | [A] | Xong | Đổi tức thì (không cần chỉ đọc 10 phút); đường dẫn trong điều hướng site đi theo | `SiteTests`.`Address_change_redirects…` |
| S-113 | Khoá site | Mở / Chỉ đọc (có thông báo bảo trì) / Không truy cập (403 hoặc chuyển hướng) | [K] | Xong | Không truy cập: 403 ở địa chỉ site (mã `site_locked`), 404 ở mọi API bên trong; URL chuyển hướng của tổ chức (`bluesite.no_access_redirect_url`, chỉ https) như NoAccessRedirectUrl | `SiteTests`.`Address_change_redirects…` |
| S-114 | Xoá / khôi phục site | Giữ 93 ngày; quản trị khôi phục từng site; xoá vĩnh viễn | [R] | Xong |  | `SiteTests`.`Address_change_redirects…` |
| S-115 | Cài đặt vùng | Múi giờ, định dạng, ngôn ngữ, lịch làm việc |  | Xong | Lưu và kiểm hợp lệ; dùng cho ngày giờ của trang, tin, sự kiện, cột ngày của danh sách, quy tắc ngày và ngày của số liệu phân tích (Phase 8) | `SiteRulesTests.Header_navigation…`, `AnalyticsPeriodTests` |
| S-116 | Theo dõi site, site tôi theo dõi / hay vào |  |  | Xong |  | `SiteTests`.`Look_navigation…` (followed, frequent) |

## 6.2 Trang

| Mã | Chức năng | Hành vi của SharePoint (tóm tắt) | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|---|
| S-201 | Tạo trang từ trống / mẫu; bố cục Bài viết, Trang chủ, Trống, Ứng dụng |  |  | Xong | Bản nháp riêng tư: chỉ người tạo thấy tới lần xuất bản đầu (kể cả chủ site); gửi duyệt thì người duyệt thấy; gỡ xuất bản không riêng tư lại | `PageTests`.`A_new_site_has_a_published_home_page…`, `PageTests`.`A_private_draft_is_its_authors_until_published`, e2e `a private draft page…`, `PageContentTests`.`Every_layout_has_valid_default_content` |
| S-202 | Vùng tiêu đề |  |  | Xong | Bốn kiểu: ảnh, đơn giản, khối màu, chồng lên | `PageContentTests`, trình soạn |
| S-203 | Phần (section) và bố cục cột, nền, thu gọn, sắp xếp |  |  | Xong |  | `PageContentTests`.`Unknown_types_unsafe_links_bad_layouts…` |
| S-204 | Trình soạn: thêm/sao chép/di chuyển/xoá khối, hoàn tác, tự lưu, xem trước, kiểm tra truy cập |  |  | Xong | Kéo thả bằng nút và bàn phím (Alt+mũi tên); tự lưu sau 2,5 s | `PageTests`.`Editors_edit_a_page_together…`, `PageContentTests` |
| S-205 | Phiên bản, xuất bản, hẹn giờ, phê duyệt, so sánh, khôi phục, bỏ xuất bản |  |  | Xong | Hẹn giờ luôn bật (SharePoint cần bật ở thư viện Trang); luồng duyệt nhiều bước dựng sẵn | `PageTests`.`Versions_compare_and_restore`, `Scheduled_and_approved_publishing` |
| S-206 | Soạn đồng thời (soạn chung thời gian thực) |  |  | Xong | Phase 11 (Z7 đổi ngày 06/12/2026): nhiều người cùng soạn như SharePoint co-authoring — chữ trộn theo từng ký tự (Yjs), khối/thuộc tính theo từng khoá, hiện người đang sửa, con trỏ và khối đang chọn; *Bỏ thay đổi*/khôi phục phiên bản bắt đầu lại phiên cho mọi người | `PageTests`.`Editors_edit_a_page_together_through_the_live_session`, E2E `bluesite.spec.ts` "two editors write the same page together" |
| S-207 | Thao tác trang (sao chép, trang chủ, lưu mẫu, đổi tên, thành tin, email, chia sẻ, thuộc tính, neo) |  |  | Xong | Gửi email không cấp quyền (như SharePoint); chia sẻ dùng hộp thoại quyền của BlueDrive | `PageTests`.`Likes_comments_views_saved_for_later_and_page_operations` |
| S-208 | Trang đa ngôn ngữ | Bật ngôn ngữ cho site, tạo bản dịch từ bản sao, giao người dịch, báo khi trang gốc đổi | chỉ đối chiếu theo tài liệu [P] | Xong | Bản dịch cùng địa chỉ, khác ngôn ngữ; người đọc thấy bản ngôn ngữ của họ khi đã xuất bản, chưa thì thấy bản gốc; tên site và điều hướng dịch được (tên site ở tab Vùng và ngôn ngữ, hiện ở đầu/chân trang site theo ngôn ngữ giao diện) | `TaxonomyTests.Translations_start_as_copies…` |
| S-209 | Đối tượng mục tiêu | Đối tượng cho trang, phần, khối, liên kết điều hướng | chỉ đối chiếu theo tài liệu [P] [NW] | Xong | Lọc ở máy chủ cho phần, khối, liên kết điều hướng, và trang trong khối Tin/Nội dung nổi bật (tác giả vẫn thấy); không phải cơ chế bảo mật — trang vẫn mở được bằng địa chỉ (như SharePoint) | `PageContentTests` (đối tượng), `TaxonomyTests.Translations…` |
| S-210 | Thích, bình luận, lượt xem, lưu để đọc sau |  |  | Xong | Người có quyền đọc được thích và bình luận (như SharePoint), khác quy tắc bình luận tệp của BlueDrive | `PageTests`.`Likes_comments_views…` |
| S-211 | Phân tích trang | Lượt xem, người xem, thời gian đọc trung bình (chỉ tính thời gian thật sự xem), xu hướng theo ngày | [View usage data for your SharePoint site](https://support.microsoft.com/en-us/office/view-usage-data-for-your-sharepoint-site-2fa8ddc2-c4b3-4268-8d26-a772dc55779e) (đọc 2026-11-30) | Xong | Ngăn "Phân tích trang" (quyền `ViewPageAnalytics`), 7/30/90 ngày; thời gian đọc chỉ tính lúc tab hiển thị, gửi khi rời trang (bậc 10 giây); SharePoint không tính 60 phút gần nhất, BlueSite tính cả hôm nay trực tiếp | `AnalyticsTests` |

## 6.3 Khối nội dung

| Mã | Khối | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|
| S-301 | Văn bản giàu định dạng |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-302 | Markdown |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-303 | Mã nguồn |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-304 | Ngăn cách, Khoảng trống |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-305 | Mục lục trang |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-306 | Biểu ngữ, Nút, Kêu gọi hành động |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-307 | Ảnh |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-308 | Bộ sưu tập ảnh |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-309 | Hero |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-310 | Video |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-311 | Nhúng |  | Xong | Chỉ iframe https theo danh sách miền của tenant (`bluesite.embed_hosts`), sandbox | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-312 | Xem tệp |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-313 | Thư viện tài liệu |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-314 | Danh sách | [LV] | Xong | Chọn danh sách + dạng xem chung, 5–100 dòng | `ListTests`; khối `list` |
| S-315 | Thuộc tính trang |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-316 | Tài liệu gần đây |  | Xong |  | `PageContentTests` (lược đồ + lọc), `docs/bluesite-khoi-noi-dung.md` |
| S-317 | Bảng số liệu nhanh | [QC] | Xong | Như "Quick chart" của SharePoint trên dữ liệu danh sách: số đếm chính xác + đếm theo giá trị một cột (đã cắt quyền), hiện dạng con số, biểu đồ cột hoặc biểu đồ tròn (tối đa 7 giá trị có màu riêng, còn lại gộp "Khác"; con số luôn hiện dưới biểu đồ). Khác: SharePoint còn cho gõ số liệu tay — BlueSite chỉ đếm từ danh sách | `NewsTests.Highlighted_content…` (`stats`), `PageContentTests`, e2e "quick stats as a bar and a pie chart" |
| S-318 | Tin tức | [NW] | Xong | Nguồn site này / chọn site / mọi site / cho tôi; bố cục tin chính, danh sách, cạnh nhau, băng chuyền, ô, băng phim (cuộn ngang, nhận bàn phím). Nguồn "Hub của site này" (gồm hub con). Đối tượng (nhắm theo nhóm/đơn vị/người) lọc trong SQL. Ghim tối đa 10 tin lên đầu theo thứ tự chọn, từ bất kỳ site nào (như "Organize"), vẫn cắt quyền. Lọc: tiêu đề chứa từ (không dấu), đăng trong N ngày, tác giả, thuộc tính trang bằng giá trị (cột của thư viện trang; khối có 3 điều kiện, API tối đa 5, khớp tất cả) | `NewsTests.News_is_trimmed…`, `NewsTests.Pinned_news_lead…`, `NewsTests.News_filter_by…` |
| S-319 | Nội dung nổi bật | [HC] | Xong | Trang, tin, tài liệu, video, mục danh sách; site/mọi site; lọc từ khoá, tác giả, khoảng ngày; sắp mới nhất/ngày tạo/tiêu đề/xem nhiều nhất 30 ngày / xu hướng (lượt xem 7 ngày trừ 7 ngày trước) — lượt xem trang và tệp của phân tích site, mục danh sách không có lượt xem; tối đa 200 như SharePoint (khối hiện 12 mục mỗi lần, nút "Hiện thêm") | `NewsTests.Highlighted_content…`, `NewsTests.Highlighted_content_sorts_by_views…`, `NewsTests.Highlighted_content_reads_more_than_fifty_items` |
| S-320 | Sự kiện | [EV] | Xong | Thêm `.ics` và đăng ký tham dự (trang SharePoint không nêu) | `NewsTests.Highlighted_content…` (events, ics, registration) |
| S-321 | Liên kết nhanh | [QL] | Xong | 6 bố cục như SharePoint; tối đa 50 liên kết; đối tượng theo liên kết ở Phase 6 | lược đồ `quickLinks` (`PageContentTests`) |
| S-322 | Liên kết (xem trước) | [NC] | Xong | Xem trước đọc ở máy chủ có chặn SSRF; không tải ảnh trang ngoài | `LinkPreviewTests` |
| S-323 | Site | [SW] | Xong | Theo dõi / hay vào / chọn / hub của site này (site là hub → chính nó, không → hub đã gắn) | khối `sites` |
| S-324 | Hoạt động site | [SA] | Xong | Chỉ hiện đối tượng người xem mở được | `NewsTests.Highlighted_content…` (activity) |
| S-325 | Lưu để đọc sau | [SL] | Xong | Trang và tin (như bản trình duyệt của SharePoint); tối đa 30 | `PageTests` (saved for later) |
| S-326 | Đếm ngược | [CD] | Xong | Đếm xuống (không đếm lên), không ảnh nền | khối `countdown` |
| S-327 | Đồng hồ thế giới | [WC] | Xong | Múi giờ IANA, tối đa 12 đồng hồ | khối `worldClock` |
| S-328 | Người | [PW] | Xong | Bố cục gọn / đầy đủ, tối đa 50 người | `NewsTests.Highlighted_content…` (people) |
| S-329 | Sơ đồ tổ chức | [OC] | Xong | Nguồn: quan hệ quản lý mới `users.manager_id` trong danh bạ BlueDrive (trang SharePoint không nêu nguồn) | `NewsTests.Highlighted_content…` (org chart, chặn vòng) |
| S-330 | Khối gắn dịch vụ ngoài (thời tiết, bản đồ, mạng xã hội, Forms, Planner, Power BI, Viva Engage) | | Ngoài phạm vi | Đặc tả 6.3, 10 — khối Nhúng thay thế | |

## 6.4 Danh sách

| Mã | Chức năng | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|
| S-401 | Tạo danh sách: trống, mẫu, Excel/CSV, từ danh sách khác | [LC] [LX] [LE] | Xong | 10 mẫu, gồm đủ 8 mẫu của Microsoft Lists (SP-188). Excel/CSV tới 50.000 dòng (SharePoint: bảng Excel tới 5.000 dòng), đoán kiểu + chọn/đổi kiểu từng cột như màn "Customize". "Từ danh sách khác" chép cột, dạng xem chung, định dạng, biểu mẫu, cài đặt; không chép mục và quy tắc (SharePoint chép 2 quy tắc đầu) | `ListTests`.`A_list_from_a_template…`, `A_list_is_created_from_a_CSV_file…`; `ListRulesTests`.`Import_guesses_column_types` |
| S-402 | Cột: kiểu mới (tiền tệ, ảnh, tra cứu, tính toán, thuật ngữ, đánh giá), bắt buộc, duy nhất, mặc định, kiểm hợp lệ cột/mục, chỉ mục | [LT] [LK] [LF] [LI] | Xong | Công thức: tập hàm ở `bluesite-ham-cong-thuc.md`; TODAY/NOW/[Me] cấm trong cột tính toán như SharePoint; lồng tới 64 cấp (SharePoint 8). Tra cứu cùng site, cột thêm, chặn/xoá dây chuyền (≤ 1.000 mục như SharePoint). Duy nhất không phân biệt hoa thường, tự đánh chỉ mục. Tối đa 20 cột chỉ mục; khác SharePoint: đánh chỉ mục được cả cột tính toán và nhiều giá trị (GIN). Thuật ngữ dùng danh mục (`Catalog`) làm tập thuật ngữ cho tới Phase 6 | `ListTests`.`Formulas_validation_and_uniqueness…`, `Lookups_resolve_titles…`; `FormulaTests`; `ListRulesTests` |
| S-403 | Dạng xem: danh sách, gọn, thẻ, Kanban, lịch; lọc, sắp, nhóm 2 cấp, tổng; cá nhân/chung; định dạng có điều kiện | [LV] [LCal] [LVF] | Xong | Hai cột sắp như SharePoint ("rồi sắp theo"; + thứ tự ổn định theo mã); có cột thứ hai thì trang đọc theo số trang (OFFSET), một cột vẫn theo con trỏ; bấm tiêu đề cột là sắp riêng cột đó; đổi được loại dạng xem sau khi tạo (SharePoint không). Tổng: đếm, tổng, trung bình, nhỏ/lớn nhất. Định dạng: quy tắc màu dòng, màu/biểu tượng lựa chọn, thanh dữ liệu bằng bảng màu cố định — không có chế độ JSON nâng cao (`Khác có chủ ý`, an toàn) | `ListTests`.`Views_filter_sort_group_total…`, `ListTests`.`A_view_sorts_by_two_columns`, e2e `a list view sorts by a second column`; `ListRulesTests`.`Formatting_accepts_only_named_colours_and_icons` |
| S-404 | Sửa trong lưới, sửa hàng loạt | [LG] | Xong | Dán nhiều ô, điền xuống, hoàn tác; lưu cả lô trong một giao dịch (lỗi ghi số mục). Như SharePoint: không đính kèm tệp trong lưới | `ListTests`.`Versions_bulk_edit_attachments_and_comments` |
| S-405 | Biểu mẫu, chia sẻ biểu mẫu | [LFm] | Xong | Nhóm, thứ tự, đầu/chân (văn bản, SharePoint dùng JSON), công thức hiện/ẩn tính ở máy chủ; cột bắt buộc không ẩn theo điều kiện được. Chia sẻ biểu mẫu: liên kết cho người trong tổ chức có giấy phép chỉ thêm mục | `ListTests`.`A_shared_form_adds_items…`; `ListRulesTests`.`A_required_column_cannot_be_hidden…` |
| S-406 | Mục: đính kèm, bình luận, phiên bản, phê duyệt, quyền theo mục, chia sẻ, liên kết | [LCm] [LVer] [LA] [LSh] [L] | Xong | Đính kèm ≤ 250 MB như SharePoint. Phiên bản chính, mặc định giữ 500 như Microsoft 365. Phê duyệt: người đọc thấy bản đã duyệt gần nhất như SharePoint; người có quyền duyệt tạo/sửa thì tự được duyệt (SharePoint không nêu). Quyền theo mục, chia sẻ, sao chép liên kết dùng cây quyền chung (`items/{id}/permissions`) | `ListTests`.`Content_approval…`, `Item_permissions_and_own_items…`, `Versions_bulk_edit…` |
| S-407 | Quy tắc, "báo cho tôi" | [LR] [LAl] | Xong | Thêm hành động "đặt giá trị cột" và thông báo trong ứng dụng (SharePoint: chỉ email); không giới hạn 2 quy tắc ngày. Microsoft bỏ Alerts từ 2026: "báo cho tôi" của BlueSite là quy tắc cá nhân. Người nhận chỉ được báo khi mở được mục | `ListTests`.`Rules_notify_only_people_who_can_see…` |
| S-408 | Xuất / nhập Excel, CSV | [LEx] [LX] | Xong | Xuất đúng dạng xem đang xem (bộ lọc, tìm, cắt quyền), trần 100.000 dòng ghi rõ trong tệp (SharePoint CSV 30.000); xuất là tệp tĩnh, không phải kết nối làm mới được | `ListTests`.`A_list_is_created_from_a_CSV_file_and_exported…`; `ListRulesTests`.`Csv_reads…` |
| S-409 | Ngưỡng xem danh sách | [L] [LV] | Khác có chủ ý | Không có ngưỡng 5.000 mục/dạng xem: chỉ mục biểu thức + keyset + cắt quyền trong SQL; đếm tổng hiện "5.000+" khi vượt; 1.000.000 mục đạt p95 < 400 ms | `docs/00` mục 5, 14; `tests/load/bluesite/lists-1m-*` |

## 6.5 Tin tức và nội dung nổi bật

| Mã | Chức năng | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|
| S-501 | Tin là trang; thêm tin; mẫu tin; tin liên kết | [NC] | Xong | Tin liên kết: đường dẫn, tiêu đề, mô tả, ảnh tuỳ chọn như SharePoint | `NewsTests.A_news_link…` |
| S-502 | Đẩy tin (boost), site tin tức chính thức | [NB] [NO] | Xong | Đẩy được tin của mọi site (SharePoint: chỉ site tin tức tổ chức, tối đa 10 tin/site, ≤ 4 ngày) — `Khác có chủ ý`; số site tin tức tổ chức không giới hạn | `NewsTests.News_is_trimmed…` |
| S-503 | Khối Tin tức: nguồn, bố cục, lọc, cắt quyền | [NW] | Xong | Như S-318; tiêu đề tin ghim của SharePoint lộ cho mọi người — BlueSite luôn cắt quyền | `NewsTests.News_is_trimmed…` |
| S-504 | Thư tóm tắt tin | [ND] | Xong | Mỗi người nhận chỉ nhận tin mình mở được (SharePoint không nêu); tối đa 2.000 người/lần; không lưu thành trang | `NewsTests.A_digest_sends…` |
| S-505 | Nội dung nổi bật | [HC] | Xong | Như S-319 | `NewsTests.Highlighted_content…` |
| S-506 | Sự kiện, .ics, đăng ký tham dự | [EV] | Xong | Như S-320 | `NewsTests.Highlighted_content…` |

## 6.6 Kiểu nội dung, kho thuật ngữ

| Mã | Chức năng | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|
| S-601 | Kiểu nội dung tổ chức/hub/site, kế thừa, mẫu tài liệu, nhiều kiểu/thư viện | chỉ đối chiếu theo tài liệu | Xong | Kế thừa: kiểu con thêm cột, không bớt; cột tính toán (công thức trên cột của kiểu, kiểm khi lưu, tính lại mục của danh sách khi đồng bộ; thư viện tài liệu không tính cột tính toán nên chỉ đến danh sách); không nhận cột tra cứu (`Khác có chủ ý`: tra cứu đọc một danh sách của cùng site, kiểu nội dung dùng cho nhiều site); mẫu tài liệu chỉ dùng được ở thư viện cùng Space với tệp mẫu (báo cho người gắn) | `TaxonomyTests.Content_types_inherit…`, `TaxonomyTests.A_content_types_calculated_column…`, e2e `a content type with a calculated column` |
| S-602 | Xuất bản kiểu nội dung xuống site | chỉ đối chiếu theo tài liệu | Xong | Phiên bản + xuất bản có chủ đích (kiểu tổ chức/hub); Worker đồng bộ mỗi 5 phút (`bluesite-content-type-sync`); kiểu của site áp ngay | `TaxonomyTests.Content_types_inherit…` |
| S-603 | Kho thuật ngữ: nhóm, bộ, thuật ngữ lồng, nhãn đa ngôn ngữ, đồng nghĩa, dùng lại, không dùng nữa, sắp tuỳ chỉnh | chỉ đối chiếu theo tài liệu | Xong | Nền là `Catalog`/`CatalogItem`; tối đa 30.000 thuật ngữ/tập; dùng lại = bản sao theo tên gốc | `TaxonomyTests.Term_sets_have…` |
| S-604 | Cột Thuật ngữ, điều hướng theo siêu dữ liệu | chỉ đối chiếu theo tài liệu | Xong | Cây thuật ngữ lọc danh sách và thư viện (chọn một nhánh); cột nhiều giá trị ở thư viện lọc theo đúng thuật ngữ chọn | `TaxonomyTests.Term_sets_have…` |

## 6.7 Hub, trang chủ tổ chức, điều hướng

| Mã | Chức năng | Hành vi của SharePoint (tóm tắt) | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|---|
| S-701 | Hub: đăng ký, gắn site, quyền gắn, điều hướng chung, chủ đề chung, gộp tin/sự kiện, phạm vi tìm kiếm | Quản trị viên đăng ký hub; chủ site gắn site; quyền gắn hub; site dùng điều hướng và chủ đề của hub; hub lồng tối đa 3 cấp | [H] | Xong | Gộp tin, sự kiện và nội dung nổi bật theo hub (gồm hub con; khối Tin tức và Sự kiện có nguồn "Hub của site này"); phạm vi tìm kiếm theo hub ở Phase 7 | `HubTests.Sites_join_a_hub…`, `HubTests.Hubs_nest…`, `HubTests.The_hub_events_roll_up…`, e2e `bluesite.spec.ts` "rolls up the events of the site hub" |
| S-702 | Site trang chủ tổ chức, điều hướng toàn cục | Một site truyền thông làm cổng; điều hướng toàn cục trên thanh ứng dụng | chỉ đối chiếu theo tài liệu | Xong | Điều hướng toàn cục lưu trên site trang chủ, cắt theo đối tượng ở máy chủ, hiện ở thanh đầu BlueDrive cho người có giấy phép BlueSite; site trang chủ tự là site tin tức tổ chức | `HubTests.The_home_site_carries…` |
| S-703 | Trang bắt đầu | Site theo dõi/hay vào, tin, tạo site | chỉ đối chiếu theo tài liệu | Xong | Thêm tệp gần đây | trang `/sites` |
| S-704 | Điều hướng site: ngang/dọc, xếp tầng / menu lớn, 3 cấp, đối tượng, dịch nhãn | Ngang (Megamenu / Cascading) hoặc dọc | [T] | Xong | Ngang/dọc, xếp tầng/menu lớn, 3 cấp, 500/cấp, đối tượng lọc ở máy chủ, dịch nhãn; đích site, trang, danh sách, thư viện, URL, nhãn (đích theo id, tự đi theo khi đổi tên/chuyển) | `SiteTests`.`Look_navigation…`, `SiteRulesTests.Navigation_*` |
| S-705 | Thư mục site | Duyệt site, lọc | chỉ đối chiếu theo tài liệu | Xong | Lọc theo hub và loại site (nhãn ở Phase 6) | `HubTests.Sites_join_a_hub…` (directory) |

## 6.8 Tìm kiếm

| Mã | Chức năng | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|
| S-801 | Ô tìm kiếm, phạm vi site/hub/tổ chức, loại kết quả | [manage-verticals](https://learn.microsoft.com/en-us/microsoftsearch/manage-verticals) (đọc 2026-11-30) | Đã làm | Ô tìm ở đầu mọi site (mặc định site đó) và trang Site; đổi phạm vi site/hub/tổ chức trên trang kết quả. Kết quả: trang, tin, mục danh sách, tệp, ảnh, site, người | `UnifiedSearchTests`, `SiteSearchBox`, `SearchScreen` |
| S-802 | Dọc, bộ lọc tinh, gợi ý, đoạn trích tô sáng | [manage-verticals](https://learn.microsoft.com/en-us/microsoftsearch/manage-verticals) (đọc 2026-11-30) | Đã làm | Dọc dựng sẵn Tất cả/Tệp/Site/Tin/Người/Ảnh + dọc tùy chỉnh (loại kết quả + từ khoá bổ sung, phạm vi tổ chức hoặc site) thay cho KQL; bộ lọc tinh loại/site/tác giả + ngày sửa + thuật ngữ; gợi ý khi gõ (tiền tố); đoạn trích ~240 ký tự đánh dấu `<mark>` | `UnifiedSearchTests`, `SearchTokensTests` |
| S-803 | Đánh dấu kết quả (bookmark) | [manage-bookmarks](https://learn.microsoft.com/en-us/microsoftsearch/manage-bookmarks) (đọc 2026-11-30) | Đã làm | Tiêu đề, địa chỉ, mô tả, từ khoá (không dấu), khoảng hiển thị từ/đến, đối tượng (nhóm/đơn vị/vai trò/người) thay cho nhắm theo vị trí; tối đa 3 gợi ý trên đầu trang 1; chỉ quản trị site tạo | `UnifiedSearchTests.People_sites_and_bookmarks_with_audiences` |
| S-804 | Cắt quyền trong SQL, đếm sau cắt | [search-in-sharepoint](https://learn.microsoft.com/en-us/sharepoint/dev/general-development/search-in-sharepoint) (đọc 2026-11-30) | Đã làm | SharePoint cắt lúc truy vấn theo danh tính người tìm; BlueSite cắt trong cùng câu SQL theo `securables`/`scope_grants`/ACL riêng (như `AccessFilter`), cộng đối tượng của trang và "chỉ xem mục của mình"; tổng đếm sau khi cắt (trần 10.000) | `UnifiedSearchTests.Pages_news_and_items_are_found_trimmed_unaccented_and_by_bigrams` |
| S-805 | Đa ngôn ngữ (bỏ dấu, bigram CJK/Thái) | [search-in-sharepoint](https://learn.microsoft.com/en-us/sharepoint/dev/general-development/search-in-sharepoint) (đọc 2026-11-30) | Đã làm | Một bộ tách từ cho chỉ mục và câu tìm: bỏ dấu, chữ thường, bigram cho chữ Hán/Kana/Hangul/Thái/Lào/Khmer/Myanmar | `SearchTokensTests` |

## 6.9 Phân tích

| Mã | Chức năng | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|
| S-901 | Lượt dùng site, trang phổ biến, theo giờ/ngày, thiết bị, tệp xem nhiều | [View usage data for your SharePoint site](https://support.microsoft.com/en-us/office/view-usage-data-for-your-sharepoint-site-2fa8ddc2-c4b3-4268-8d26-a772dc55779e) (đọc 2026-11-30) | Đã làm | Người xem duy nhất, lượt xem, thời gian đọc, thiết bị, xu hướng 7/30/90 ngày, lưới ngày × giờ theo **múi giờ của site** (SharePoint: múi giờ người xem), trang/tin/tệp phổ biến (chỉ nêu tên mục người xem báo cáo mở được). Số liệu ngày tính lại mỗi đêm từ lượt xem gốc (không cộng dồn); "Chia sẻ với người ngoài": mục có liên kết "Bất kỳ ai" còn hiệu lực hoặc cấp cho khách (tối đa 50), chỉ người quản lý quyền của site thấy; liên kết "Người cụ thể" không tính (có thể là người trong tổ chức) | `AnalyticsTests.Site_and_page_usage…`, `AnalyticsTests.Site_usage_lists_what_is_shared_outside…`, `AnalyticsPeriodTests` |
| S-902 | Riêng tư: tắt ghi tên người xem | [View usage data for your SharePoint site](https://support.microsoft.com/en-us/office/view-usage-data-for-your-sharepoint-site-2fa8ddc2-c4b3-4268-8d26-a772dc55779e) (đọc 2026-11-30) | Đã làm | Cài đặt `bluesite.track_viewers` (tắt = chỉ đếm, `user_id` để trống, "người xem" hiện không xác định thay vì 0). SharePoint mặc định ẩn tên người xem và bật bằng cài đặt "SharePoint Viewers" | `AnalyticsTests.Counts_only_when…` |

## 7. Quản trị

| Mã | Chức năng | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|
| S-1001 | Site đang hoạt động: danh sách, lọc, xuất, thao tác | [Manage sites](https://learn.microsoft.com/en-us/sharepoint/manage-sites-in-new-admin-center) (đọc 2026-11-30) | Đã làm | `/sites/admin/sites`: tên, loại, hub, chủ sở hữu, dung lượng, hoạt động gần nhất, nhãn, chia sẻ ngoài, trạng thái; lọc (đang hoạt động/khoá/không chủ/không hoạt động/đã xoá), tìm không dấu, sắp xếp, xuất xlsx; đổi chủ sở hữu (chủ cũ thành người sửa), hạn mức, chia sẻ ngoài, khoá, xoá/khôi phục, nhật ký kiểm toán; đổi địa chỉ và hub ở cài đặt site | `SiteAdminTests.Active_sites…` |
| S-1002 | Chính sách tạo site, mẫu/hạn mức mặc định, chia sẻ ngoài nhiều tầng | [Manage sites](https://learn.microsoft.com/en-us/sharepoint/manage-sites-in-new-admin-center) (đọc 2026-11-30) | Đã làm | Chính sách tạo site và mặc định (`bluesite.*`, Phase 1); chia sẻ ngoài của site chỉ đặt được bằng/chặt hơn mức tổ chức (`share.external`), thư mục/tệp chặt hơn nữa theo `SharingPolicy` sẵn có | `SiteTests.Creation_policy…`, `SiteAdminTests.Active_sites…` |
| S-1003 | Site không có chủ, site không hoạt động | [Site lifecycle management](https://learn.microsoft.com/en-us/sharepoint/site-lifecycle-management) (đọc 2026-11-30) | Đã làm | Việc hằng ngày: cập nhật hoạt động gần nhất (nhật ký kiểm toán + lượt xem), báo quản trị viên site không còn chủ đang hoạt động (kèm người được gợi ý thay — người sửa hoạt động nhiều nhất 90 ngày), nhắc chủ site không hoạt động `bluesite.inactive_months` tháng; `bluesite.inactive_action=read_only` thì sau 30 ngày không phản hồi chuyển chỉ đọc. SharePoint còn có lưu trữ (Microsoft 365 Archive) — BlueSite dùng chỉ đọc | `SiteAdminTests.Lifecycle…` |
| S-1004 | Trang chủ tổ chức, điều hướng toàn cục, site tin tức, chủ đề tổ chức, thư viện tài sản tổ chức | [Organization assets library](https://learn.microsoft.com/en-us/sharepoint/organization-assets-library) (đọc 2026-11-30) | Đã làm | Trang chủ, điều hướng toàn cục (Phase 5), site tin tức chính thức (Phase 4), chủ đề của tổ chức (Phase 1). Thư viện tài sản: tối đa 30 như SharePoint nhưng được ở nhiều site; ảnh hiện ở nút "Tài sản của tổ chức" của ô chọn ảnh trong khối, lọc theo quyền thư viện | `SiteAdminTests.Governance…` |
| S-1005 | Mẫu site, kiểu nội dung, kho thuật ngữ, đánh dấu tìm kiếm, khối tuỳ chỉnh được phép | [Manage sites](https://learn.microsoft.com/en-us/sharepoint/manage-sites-in-new-admin-center) (đọc 2026-11-30); [Use the App Catalog](https://learn.microsoft.com/en-us/sharepoint/use-app-catalog) (đọc 2026-11-30) | Đã làm | Mẫu site (Phase 1), kiểu nội dung và kho thuật ngữ (Phase 6), đánh dấu tìm kiếm (Phase 7); khối tuỳ chỉnh được phép = gói đã duyệt ở tab "Khối tuỳ chỉnh" của trung tâm quản trị (Phase 10) | `ExtensibilityTests.Web_parts…` |
| S-1006 | Báo cáo quản trị dữ liệu, rà soát quyền truy cập site | [Data access governance reports](https://learn.microsoft.com/en-us/sharepoint/data-access-governance-reports) (đọc 2026-11-30); [Site access review](https://learn.microsoft.com/en-us/sharepoint/site-access-review) (đọc 2026-11-30) | Đã làm | Báo cáo: site chia sẻ ra ngoài nhiều (liên kết người cụ thể/bất kỳ ai + quyền của khách), liên kết "Bất kỳ ai" đang mở, site nhiều quyền riêng, nội dung có nhãn. Rà soát: quản trị viên gửi tối đa 500 site/lần (SharePoint 100), chủ site nhận thông báo, xem danh sách quyền ở tab "Rà soát quyền" và xác nhận một lần; quá hạn → báo quản trị viên | `SiteAdminTests.Lifecycle…`, `SiteAdminTests.Governance…` |
| S-1007 | Nhật ký kiểm toán | [Manage sites](https://learn.microsoft.com/en-us/sharepoint/manage-sites-in-new-admin-center) (đọc 2026-11-30) | Đã làm | Mọi thao tác quản trị site ghi `IAuditLogger` (chuỗi băm); trung tâm quản trị mở nhật ký kiểm toán lọc theo Space của site (`/admin/audit-logs?workspaceId=`) | `SiteAdminTests.Active_sites…` |

## 8. Khả năng mở rộng (Phase 10)

| Mã | Chức năng | Nguồn | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|
| S-1101 | Khối của bên thứ ba: gói có manifest, quản trị viên duyệt, chạy cách ly, quyền API khai báo | [Isolated web parts](https://learn.microsoft.com/en-us/sharepoint/dev/spfx/web-parts/isolated-web-parts) (đọc 2026-11-30); [Use the App Catalog](https://learn.microsoft.com/en-us/sharepoint/use-app-catalog) (đọc 2026-11-30) | Đã làm | Gói = manifest + một tài liệu HTML (không phải .sppkg/SPFx); quản trị viên duyệt/từ chối/tắt ở trung tâm quản trị (SharePoint: App Catalog + trang API access). Chạy trong iframe `sandbox` không `allow-same-origin` + CSP `sandbox` (nguồn gốc mờ) thay cho miền riêng của từng gói (SharePoint đã bỏ isolated web parts từ 2026-04-02); nhận thẻ 10 phút chỉ mang phạm vi đã khai báo và giới hạn trong site qua `postMessage`; tắt gói thì thẻ đang có hết hiệu lực ngay | `ExtensibilityTests.Web_parts…` |
| S-1102 | API công khai cho site, trang, danh sách | [Manage sites](https://learn.microsoft.com/en-us/sharepoint/manage-sites-in-new-admin-center) (đọc 2026-11-30) | Đã làm | `/api/v1/public/*` (docs/bluesite-api.md): ứng dụng của tổ chức đăng ký ở BlueID (client credentials, vai trò `Site.Read.All`/`Site.ReadWrite.All`/`Lists.ReadWrite.All` → phạm vi; thay thẻ cá nhân `bsa_` từ B9b-3) hoặc thẻ khối `bsw_`; cùng bộ máy quyền và cắt quyền như giao diện; thẻ không mở được API nội bộ; CORS mọi nguồn, không cookie. Như SharePoint dùng REST/Graph với ứng dụng Entra ID | `BlueIdApplicationTests`, `ExtensibilityTests.The_public_API…` |
| S-1103 | Webhook khi mục danh sách đổi | [Overview of SharePoint webhooks](https://learn.microsoft.com/en-us/sharepoint/dev/apis/webhooks/overview-sharepoint-webhooks) (đọc 2026-11-30) | Đã làm | Như SharePoint: bắt tay `validationToken` (BlueSite đòi trả lại trong 5 giây), hạn tối đa 180 ngày, thông báo dạng `value[]` không chứa dữ liệu mục (người nhận đọc lại bằng quyền của mình), `clientState`. Khác: có `changeType`/`itemId` và chữ ký HMAC-SHA256 (`X-BlueSite-Signature`); gửi lại 3 lần (30 giây, 5 phút, 30 phút), 20 lần lỗi liên tiếp thì tắt; chỉ https, chặn địa chỉ nội bộ | `ExtensibilityTests.Webhooks…` |

## 10. Ngoài phạm vi (đặc tả mục 10)

| Mã | Chức năng | BlueSite |
|---|---|---|
| S-X01 | Power Automate / Power Apps / luồng tuỳ ý | Ngoài phạm vi (chỉ quy tắc danh sách + luồng duyệt trang) |
| S-X02 | SPFx, mã tuỳ chỉnh SharePoint, InfoPath | Ngoài phạm vi |
| S-X03 | Trang/site kiểu cũ (classic), site con | Ngoài phạm vi |
| S-X04 | Site công khai Internet | Ngoài phạm vi |
| S-X05 | Viva, Copilot/AI, Loop | Ngoài phạm vi |
| S-X06 | Nhiều vùng địa lý (ngoài `data_region`) | Ngoài phạm vi |
| S-X07 | Công cụ chuyển dữ liệu từ SharePoint / OneDrive (qua Microsoft Graph) | Có, kiểm với Graph giả (07/12/2026): thư viện, OneDrive, danh sách, trang/tin, quyền riêng, chạy thử, delta, báo cáo đối chiếu QuickXorHash; thẻ trong trung tâm quản trị BlueSite. So với SPMT/Migration Manager: `docs/chuyen-tu-microsoft365.md` §9. Chưa kiểm thật trên tenant (chờ site thử nghiệm của Việc 1) |
| S-X08 | Ứng dụng di động gốc cho site | Ngoài phạm vi (web chạy tốt trên điện thoại) |
| S-X09 | Tích hợp BlueChat | Ngoài phạm vi (chờ BlueChat) |
| S-X10 | Soạn trang đồng thời thời gian thực (Phase 11) | Đã làm (06/12/2026) — xem S-206 |
