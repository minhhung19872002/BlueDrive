# So sánh đầy đủ BlueSite với SharePoint (web)

Ngày: **2026-12-15**

Nguồn: chỉ tài liệu công khai trên Microsoft Support (`S:` = support.microsoft.com, tên bài) và Microsoft Learn (`L/` = `https://learn.microsoft.com/en-us/`),
**không đăng nhập** vào tenant nào. Danh mục 327 chức năng là ảnh chụp toàn bộ phần người dùng chạm tới của SharePoint Online (trải nghiệm modern, web):
trang bắt đầu · site · trang · khối nội dung · tin tức · thư viện · danh sách · siêu dữ liệu · tìm kiếm · thùng rác · điều hướng · phần người dùng chạm tới
của trung tâm quản trị · duyệt/tự động hoá · di động và trợ năng.

- Mã nguồn trong ngoặc vuông (`[C]`, `[T]`, `[P]`, `[W]`, `[NW]`, `[LV]`, `[AS]`, `[SH]`…) là nguồn **đã đọc** ghi ở đầu `docs/doi-chieu-sharepoint.md`
  (ngày đọc 29–30/11/2026) và `docs/doi-chieu-sharepoint-admin.md` (07/12/2026); `[manage-verticals]`, `[manage-bookmarks]`, `[search-in-sharepoint]`,
  `[View usage data]` là các URL ở cột Nguồn của mục 6.8–6.9 trong sổ đó. Lần lập bảng này (15/12/2026) **không đọc lại** các trang đó.
- Nguồn đánh dấu **†** chưa đọc trong kho: trích theo tên bài/đường dẫn đã biết của Microsoft, cần đọc lại trước khi dùng làm bằng chứng chính thức.
- Phía BlueSite dựa vào `docs/doi-chieu-sharepoint.md` (mã S-…), `docs/doi-chieu-sharepoint-admin.md` ("sổ quản trị §n"),
  `docs/00-quyet-dinh-ky-thuat-bluesite.md` (`docs/00` §n), đặc tả `PROMPT_BlueSite_ClaudeCode.md`, và mã: `web/src/routes.tsx`,
  `web/src/pages/sites/SitePage.tsx`, `web/src/features/{pages,lists,sites,siteAdmin,libraries,search}`, `src/BlueDrive.Api/Controllers/{Sites,Pages,Lists,News,Hubs}Controllers.cs`,
  `src/BlueDrive.Application/Features/Pages/{PageContent,WebPartRegistry}.cs`, `src/BlueDrive.Domain/Enums`, phép thử `tests/BlueDrive.IntegrationTests` và `web/e2e`.

Tài liệu này **không thay** `docs/doi-chieu-sharepoint.md` (vẫn là sổ ghi từng chức năng kèm phép thử chấp nhận). Nó là ảnh chụp đầy đủ: mọi dòng của
danh mục SharePoint, BlueSite đang ở đâu.

## Chú giải trạng thái

| Trạng thái | Nghĩa |
|---|---|
| `Có` | BlueSite đã có — kèm bằng chứng (đường dẫn trang/route, API, tên phép thử, mã dòng đối chiếu `Xong`) |
| `Một phần` | Có một phần, hoặc có dấu vết trong mã nhưng chưa xác nhận đủ — ghi phần còn thiếu / chưa xác nhận |
| `Chưa` | Chưa có và là việc của BlueSite/BlueDrive (hoặc cần yêu cầu sang BlueID) |
| `Cố ý khác` | Khác có chủ ý — lý do lấy từ sổ đối chiếu (`Khác có chủ ý`) hoặc `docs/00` |
| `Ngoài phạm vi` | Chỉ có ở Microsoft: Copilot/agents, Viva, Power Automate/Power Apps, Stream, Planner, Forms, Teams, ứng dụng di động gốc, SharePoint Premium/Syntex, dịch vụ ngoài (thời tiết, bản đồ, mạng xã hội), trang/site kiểu cũ (đặc tả mục 10, `S-X01`…`S-X09`, `S-330`) |

Chỉ ghi `Có` khi thấy bằng chứng trong mã hoặc dòng `Xong`/`Đã làm` của sổ đối chiếu; chỗ chưa xác nhận được ghi `Một phần` kèm điều chưa xác nhận.
Sổ đối chiếu chưa thử trên SharePoint thật (Z6) — mọi so sánh hành vi là **theo tài liệu**.

## Tổng hợp

| Khu vực | Có | Một phần | Chưa | Cố ý khác | Ngoài phạm vi | Tổng |
|---|---|---|---|---|---|---|
| 1. Trang bắt đầu SharePoint (start page / home) | 10 | 0 | 0 | 0 | 2 | 12 |
| 2. Site | 39 | 0 | 0 | 2 | 2 | 43 |
| 3. Trang (pages) | 38 | 0 | 0 | 0 | 2 | 40 |
| 4. Khối nội dung (web parts) | 31 | 1 | 0 | 1 | 10 | 43 |
| 5. Tin tức (news) | 12 | 0 | 0 | 0 | 2 | 14 |
| 6. Thư viện tài liệu | 33 | 0 | 0 | 0 | 1 | 34 |
| 7. Danh sách (lists) | 44 | 0 | 0 | 2 | 2 | 48 |
| 8. Siêu dữ liệu (term store, kiểu nội dung) | 12 | 0 | 0 | 0 | 1 | 13 |
| 9. Tìm kiếm | 15 | 0 | 0 | 1 | 1 | 17 |
| 10. Thùng rác và lưu giữ | 8 | 0 | 0 | 0 | 0 | 8 |
| 11. Điều hướng | 12 | 0 | 0 | 0 | 0 | 12 |
| 12. Quản trị site (phần người dùng chạm tới của SharePoint admin center) | 22 | 1 | 0 | 3 | 1 | 27 |
| 13. Quy trình duyệt và tự động hoá | 3 | 0 | 0 | 1 | 3 | 7 |
| 14. Di động và trợ năng | 7 | 0 | 0 | 1 | 1 | 9 |
| **Tổng** | **286** | **2** | **0** | **11** | **28** | **327** |

## 1. Trang bắt đầu SharePoint (start page / home)

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-001 | Start page — site đang theo dõi | Có | S-116, S-703; trang `/sites` (`SitesStartPage`); `SiteTests.Look_navigation…` (followed) | [C]; S: "Find your SharePoint sites and portals" † |
| SP-002 | Start page — site hay truy cập (Frequent) | Có | S-116 (frequent), `SiteTests.Look_navigation…` | S: "Find your SharePoint sites and portals" † |
| SP-003 | Start page — tin từ các site (news feed) | Có | S-703; `GET /api/v1/news` | [NC] |
| SP-004 | Start page — "+ Create site" | Có | S-106/S-107; `CreateSiteModal`, `POST /api/v1/sites` | [C], [M] |
| SP-005 | Start page — ô tìm kiếm | Có | S-801; `/sites/search` (`SearchScreen`) | [manage-verticals] |
| SP-006 | Start page — site gợi ý (Suggested sites) | Có | Trang Site, thẻ *Gợi ý*: site mở được nhưng chưa vào và chưa theo dõi, xếp theo số người vào trong 30 ngày + số người theo dõi (`/sites?kind=suggested`, `SiteTests.Suggested_sites…`); Microsoft dùng Graph theo người cộng tác — ở đây theo mức dùng chung của tổ chức | S: "Find your SharePoint sites and portals" † |
| SP-007 | Start page — tệp / tài liệu gần đây | Có | S-703 ("Thêm tệp gần đây"); khối `recentDocuments` | S: "Find your SharePoint sites and portals" † |
| SP-008 | Start page — "Saved for later" | Có | Trang `/sites` có thẻ *Lưu để đọc sau* (8 trang/tin mới lưu nhất, kèm site và ngày lưu) dưới *Tin cho bạn*; API `GET /api/v1/pages/saved-for-later`, khối `savedForLater` (S-325) | [SL] |
| SP-009 | Duyệt mọi site (site directory / "See all") | Có | S-705; `HubTests.Sites_join_a_hub…` (directory) | S: "Find your SharePoint sites and portals" † |
| SP-010 | SharePoint home site làm cổng vào tổ chức | Có | S-702, `PUT sites/{id}/home-site`; `HubTests.The_home_site_carries…` | L/sharepoint/home-site † |
| SP-011 | Viva Connections dashboard / feed trên home | Ngoài phạm vi | S-X05 (Viva) | L/viva/connections † |
| SP-012 | Copilot / SharePoint agents trên start page và site | Ngoài phạm vi | S-X05 (Copilot/AI) | L/sharepoint/agents † |

## 2. Site

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-013 | Site nhóm (team site), công khai/riêng tư | Có | S-101; `SiteTests.A_site_from_a_template…` | [C] |
| SP-014 | Site truyền thông (communication site) | Có | S-101 (thêm: site truyền thông cũng chọn được riêng tư) | [C] |
| SP-015 | Tạo site: tên, địa chỉ, mô tả, quyền riêng tư, ngôn ngữ, chủ, thành viên | Có | S-107; `POST /api/v1/sites`; `SiteRulesTests.Site_addresses_follow_the_rules` | [C] |
| SP-016 | Kiểm địa chỉ còn trống khi gõ | Có | `GET sites/alias-check`; `SiteTests.Addresses_are_checked_unique_even_when_asked_at_the_same_time` | [C] |
| SP-017 | Mẫu site dựng sẵn của Microsoft (Department, Project management, Event, Training, Crisis…) | Có | 26 mẫu, mỗi mục đích Microsoft có mẫu đều có một mẫu (trang chủ, trang con, danh sách, thư viện, mẫu trang), chữ và thiết kế riêng của BlueSite; bảng đối chiếu ở `docs/00-quyet-dinh-ky-thuat-bluesite.md` (SP-017). Không làm hai mẫu cần giấy phép Syntex (Accounts Payable, Contracts Management). `SiteTests.Every_built_in_template_makes_a_whole_site`, `SiteTemplateTests` | S: "Apply and customize SharePoint site templates" (đọc 2026-12-23) |
| SP-018 | Áp mẫu lên site có sẵn + nhật ký áp mẫu | Có | S-108; `POST sites/{id}/template`, `GET sites/{id}/template-runs` | S: "Apply and customize SharePoint site templates" † |
| SP-019 | Mẫu site của tổ chức (site design/site script) | Có | S-108, S-1005; `GET/POST/PUT/DELETE sites/templates`; hành động `createList`, `joinHubSite` (`HubTests.A_template_creates_lists_and_joins_a_hub`) | L/sharepoint/dev/declarative-customization/site-design-overview † |
| SP-020 | Site information (tên, mô tả, quyền riêng tư, hub, logo) | Có | S-102; `PUT sites/{id}`, tab cài đặt `SiteSettingsTabs` | [T] |
| SP-021 | Change the look › Theme (dựng sẵn + chủ đề tổ chức) | Có | S-102; `sites/themes`; `SiteRulesTests.Every_built_in_theme_reaches_WCAG_AA_contrast` | [T] |
| SP-022 | Change the look › Header (4 bố cục, nền ảnh/màu, logo, thumbnail) | Có | S-103; `PUT sites/{id}/look` | [T] |
| SP-023 | Change the look › Navigation (ngang/dọc, megamenu/cascading, ẩn) | Có | S-704; `hideNavigation`; `SiteRulesTests.Navigation_*` | [T] |
| SP-024 | Change the look › Footer (đơn giản/mở rộng, logo chân trang) | Có | S-104 | [T] |
| SP-025 | Change the look › Phông chữ (font package / brand center) | Có | *Cài đặt site › Giao diện › Phông chữ*: 7 bộ phông có sẵn (phông của thiết bị), hoặc phông riêng của tổ chức (woff2/woff/ttf/otf trong thư viện tài sản loại Fonts) cho tiêu đề và nội dung; site gắn hub dùng phông của hub; người không mở được tệp phông thấy phông của bộ (`SiteAdminTests.A_site_takes_a_font_package…`, `fonts.layout.ts`) | [T] |
| SP-026 | App bar (thanh trái: My sites, My news, My files, Global navigation) | Có | Nút trên thanh đầu, ở mọi màn hình của BlueDrive, mở ngăn bên trái có các thẻ *Điều hướng toàn cục* (S-702, khi có site trang chủ), *Site của tôi* (hay vào + đang theo dõi), *Tin của tôi*, *Tệp của tôi*, *Danh sách của tôi* (`AppBarButton`, `appbar.layout.ts`) | L/sharepoint/sharepoint-app-bar † |
| SP-027 | Site usage (số liệu lượt dùng site) | Có | S-901; route `sites/:alias/analytics`; `AnalyticsTests.Site_and_page_usage…` | [View usage data] |
| SP-028 | Site contents (thư viện, danh sách, trang, dung lượng) | Có | S-110; route `contents`, `GET sites/{id}/contents` | [C] |
| SP-029 | Site con (subsites) | Cố ý khác | S-109: cấu trúc phẳng + hub (đặc tả 6.1.9) | [L], [M] |
| SP-030 | Đổi địa chỉ site + chuyển hướng | Có | S-112; `POST sites/{id}/address`; `SiteTests.Address_change_redirects…` | [A] |
| SP-031 | Xoá site / khôi phục (93 ngày) | Có | S-114; `DELETE sites/{id}`, `POST sites/{id}/restore` | [R] |
| SP-032 | Theo dõi / bỏ theo dõi site | Có | S-116; `POST/DELETE sites/{id}/follow` | S: "Follow content in SharePoint" † |
| SP-033 | Share site (mời người vào site, gửi thư) | Có | S-111: dùng thành viên Space + hộp thoại quyền BlueDrive | S: "Share a site" † |
| SP-034 | Nhóm Owners / Members / Visitors | Có | S-111; nhóm Space Chủ sở hữu/Thành viên/Đóng góp/Phê duyệt/Khách xem (đặc tả 0.1) | S: "Share a site" † |
| SP-035 | Advanced permissions — cấp quyền chuẩn (Full control, Design, Edit, Contribute, Read, View only, Approve, Manage hierarchy) | Có | S-105; `PermissionMatrixDocTests`, `docs/permission-matrix.md` | S-105 (ledger) |
| SP-036 | Tạo/sửa cấp quyền tuỳ chỉnh (permission levels) | Có | `/admin/access-levels` (`AccessLevelsPage`: cấp quyền = tập quyền nguyên tử, sửa được). Khác: đặt ở mức tổ chức, SharePoint ở mức tuyển tập site | S: "Customize permissions for a SharePoint list or library" † |
| SP-037 | Ngắt / khôi phục kế thừa quyền (thư viện, thư mục, tệp, mục) | Có | Z5 (ngắt kế thừa > 100.000 mục được); `items/{id}/permissions`; `ListTests.Item_permissions_and_own_items…` | [L] |
| SP-038 | Check Permissions (xem một người có quyền gì) | Có | Cài đặt site / Space → *Quyền* → *Kiểm tra quyền*: chọn một người, thấy từng cấp quyền họ có và có được qua đâu (trực tiếp, nhóm, đơn vị, thành viên site/Space, liên kết…), hạn dùng, các giới hạn đang áp (khoá, tắt tải xuống, vai trò hệ thống); quản trị vẫn có `/admin/access-reports` | S: "Customize permissions for a SharePoint list or library" † |
| SP-039 | Access requests (yêu cầu truy cập, người duyệt) | Có | S-111; `/request-access/:id`, `/access-requests`; cài đặt "Who approves access requests" | S: "Set up and manage access requests" † |
| SP-040 | Site sharing settings (chỉ chủ site / thành viên được chia sẻ) | Có | Cài đặt site › *Chia sẻ* (chủ site): chính sách chia sẻ của Space của site — tắt *Thành viên được chia sẻ ra ngoài Space* và *Cho phép chia sẻ riêng từng tệp, thư mục* là "chỉ chủ site được chia sẻ tệp, thư mục và site" (thành viên bị chặn cả mời người lẫn tạo liên kết cho tổ chức), cùng mức chia sẻ ra ngoài và người duyệt yêu cầu truy cập; phép thử `SiteTests.Only_site_owners_share_when_the_site_says_so`, `Sharing_policies_strictest_tier_wins…` | S: "Change sharing settings for a site" † |
| SP-041 | Chia sẻ ngoài của site (chặt hơn tổ chức) | Có | S-1002; `SiteAdminTests.Active_sites…` | [SH] |
| SP-042 | Cài đặt vùng (múi giờ, định dạng, lịch làm việc) | Có | S-115; `PUT sites/{id}/regional`; `AnalyticsPeriodTests` | S-115 (ledger) |
| SP-043 | Ngôn ngữ site + ngôn ngữ phụ (site đa ngôn ngữ) | Có | S-208, S-115; tên site và điều hướng dịch được | [P] |
| SP-044 | Hub — đăng ký site làm hub | Có | S-701; `PUT sites/{id}/hub-registration` | [H] |
| SP-045 | Hub — gắn / đổi / gỡ site khỏi hub | Có | `PUT sites/{id}/hub`; `HubTests.Sites_join_a_hub…` | [H] |
| SP-046 | Hub — quyền gắn hub | Có | `GET/PUT hubs/{id}/permissions` | [H] |
| SP-047 | Hub — duyệt yêu cầu gắn hub (luồng duyệt) | Có | Cài đặt site › Hub › *Gắn vào hub phải được duyệt*: site xin gắn chờ chủ hub duyệt/từ chối (kèm lý do), hai bên được báo trong ứng dụng, người xin huỷ được; mẫu site `joinHubSite` cũng phải xin; site của chủ hub gắn ngay (`HubTests.Joining_a_hub_waits…`, `hubjoin.layout.ts`) | [H] |
| SP-048 | Hub — site dùng chủ đề, điều hướng chung của hub | Có | S-701 | [H] |
| SP-049 | Hub — đồng bộ quyền hub (thêm khách xem của hub vào site) | Có | *Cài đặt site › Hub › Khách xem của hub*: chủ hub chọn tối đa 10 người/nhóm/đơn vị và bật chia sẻ; chủ mỗi site gắn trực tiếp tự quyết định cho vào. Họ vào nhóm *Khách xem* của site (SharePoint tạo nhóm riêng); đổi hub thì phải đồng ý lại (`HubTests.Visitors_of_a_hub_read_the_sites_that_accept_them`, `hubvisitors.layout.ts`) | [H] |
| SP-050 | Hub lồng hub (3 cấp) | Có | `HubTests.Hubs_nest…` | [L], [H] |
| SP-051 | Kết nối Microsoft 365 Group (site nhóm có Group, hộp thư, Planner) | Cố ý khác | Mỗi site là một Space; thành viên/nhóm lấy từ danh bạ BlueID (đặc tả 0.1, `docs/00` §3) | [C] |
| SP-052 | Kết nối Microsoft Teams ("Add real-time chat") | Ngoài phạm vi | S-X09 (chờ BlueChat) | L/sharepoint/teams-connected-sites † |
| SP-053 | Nhãn phân loại / nhạy cảm cho site | Có | Chọn nhãn ngay ở hộp thoại *Tạo site* (`CreateSiteModal`) hoặc *Cài đặt site › Thông tin site*; tệp mới trong site nhận nhãn đó; cột nhãn ở danh sách site quản trị (S-1001). Phép thử `SiteTests.A_site_made_with_a_classification_label…` | L/purview/sensitivity-labels-teams-groups-sites † |
| SP-054 | Storage metrics của site (dung lượng theo thư mục) | Có | *Nội dung site* › *Dung lượng theo thư mục* (người có quyền Quản lý Space, tức chủ site): trang Bộ nhớ chế độ *Thư mục* liệt kê thư mục và tệp ngay trong một thư mục, thư mục tính cả mọi thứ bên dưới (kể cả các phiên bản được giữ), lớn nhất trước, kèm tỉ lệ trong thư mục và đường dẫn để đi lên; mở thư mục để đi xuống; cũng dùng được cho Drive của tôi và Space mình quản lý (`SiteTests.Site_owners_see_what_each_folder_takes`) | S: "View storage metrics for your site" † |
| SP-055 | Site settings cổ điển (`_layouts/settings.aspx`) | Ngoài phạm vi | S-X03 (trang/site kiểu cũ) | [S] |

## 3. Trang (pages)

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-056 | Tạo trang (+ New › Page) | Có | S-201; `POST sites/{id}/pages` | [P] |
| SP-057 | Bộ mẫu trang (Blank, Visual, Text-centric…) + mẫu của site | Có | S-201 (bố cục Bài viết, Trang chủ, Trống, Ứng dụng); `PageContentTests.Every_layout_has_valid_default_content` | [P] |
| SP-058 | Lưu trang làm mẫu | Có | `POST pages/{id}/save-as-template` | [P] |
| SP-059 | Vùng tiêu đề (bố cục, ảnh, tác giả, ngày đăng) | Có | S-202 (4 kiểu); `showAuthor` | [P] |
| SP-060 | Phần + bố cục cột (1, 2, 3, một phần ba trái/phải) | Có | S-203; `PageContent.SectionLayouts` | [P] |
| SP-061 | Phần toàn chiều rộng | Có | `fullWidth`, `PageContent.FullWidthTypes` | [P] |
| SP-062 | Phần dọc (vertical section) | Có | `vertical` (tối đa một phần dọc, kiểm ở máy chủ) | [P] |
| SP-063 | Nền phần (màu nhấn, ảnh) | Có | `BackgroundSchema` none/neutral/soft/strong/image; cảnh báo tương phản `sectionImageContrast` | [P] |
| SP-064 | Phần thu gọn được (collapsible section) | Có | `CollapsibleSchema` (tiêu đề, mở sẵn, đường chia) | [P] |
| SP-065 | Flexible section (đặt khối tự do trên lưới) | Có | Bố cục *Linh hoạt*: lưới 12 cột, kéo và đổi cỡ khối bằng chuột, bằng bàn phím (Alt+mũi tên, thêm Shift để đổi cỡ) hoặc ô số trong ngăn thuộc tính; khối bị đè tự nhường xuống dưới, khối cao hơn chỗ của nó không bị cắt, màn hẹp xếp một cột theo thứ tự đọc (`FlexibleSection`, `PageContentTests.A_flexible_section…`, `flexible.layout.ts`). Chưa kéo được khối sang phần khác | S: "Add sections and columns on a SharePoint modern page" † |
| SP-066 | Trình soạn: thêm/chép/di chuyển/xoá khối, hoàn tác, tự lưu | Có | S-204; kéo thả bằng bàn phím (Alt+mũi tên) | [P] |
| SP-067 | Xem trước trang theo thiết bị (điện thoại/máy tính bảng) | Có | Trình soạn trang (S-204): nút *Xem trên máy tính*, *Xem trên máy tính bảng* (768 px) và *Xem trên điện thoại* (375 px, một cột như trên điện thoại thật) | [P] |
| SP-068 | Soạn chung thời gian thực (co-authoring) | Có | S-206; `PageTests.Editors_edit_a_page_together_through_the_live_session`, E2E "two editors write the same page together" | [P] |
| SP-069 | Check out trang khi soạn | Có | `POST/DELETE pages/{id}/checkout` | [P] |
| SP-070 | Lưu nháp / xuất bản / bỏ xuất bản / bỏ thay đổi | Có | S-205; `save-draft`, `publish`, `unpublish`, `discard`; `PageTests.A_private_draft_is_its_authors_until_published` | [P] |
| SP-071 | Hẹn giờ xuất bản | Có | S-205; `PageTests.Scheduled_and_approved_publishing` | [P] |
| SP-072 | Phê duyệt trang (page approval) | Có | S-205; `ApprovalFlowEditor`, `GET/PUT sites/{id}/approval-flow`, `pages/approvals/{id}/decision` | [P] |
| SP-073 | Lịch sử phiên bản trang, so sánh, khôi phục | Có | S-205; `PageTests.Versions_compare_and_restore` | [P] |
| SP-074 | Page details (mô tả, ảnh thu nhỏ, thuộc tính) | Có | S-207; `PUT pages/{id}/details` | [P] |
| SP-075 | Sao chép trang | Có | `POST pages/{id}/copy`; `PageTests.Likes_comments_views_saved_for_later_and_page_operations` | [P] |
| SP-076 | Đặt làm trang chủ site | Có | `POST pages/{id}/set-home` | [P] |
| SP-077 | Promote › Post as news | Có | `POST pages/{id}/news` (`promoteNews`) | [P] |
| SP-078 | Promote › Add page to navigation | Có | Lệnh *Thêm trang vào điều hướng* trong "Thêm" của trang đã xuất bản (quyền thiết kế site): thêm nút đích trang vào cuối điều hướng site, báo nếu đã có; E2E `BlueSite: site, published page…` | [P] |
| SP-079 | Gửi trang qua email | Có | `POST pages/{id}/email` (không cấp quyền, như SharePoint) | [P] |
| SP-080 | Chia sẻ trang / sao chép liên kết | Có | S-207 (hộp thoại quyền BlueDrive) | [P] |
| SP-081 | QR code của trang | Có | Lệnh *Mã QR* của trang: mã QR của địa chỉ trang, tải PNG; E2E `BlueSite: site, published page…` | [P] |
| SP-082 | Thích trang | Có | S-210; `POST/DELETE pages/{id}/like` | [P] |
| SP-083 | Bình luận trang (+ @nhắc người) | Có | S-210; `pages/{id}/comments`; `mention` | [P] |
| SP-084 | Bật/tắt bình luận theo từng trang | Có | Công tắc *Bình luận* trong Chi tiết trang (`commentsEnabled`), máy chủ chặn bình luận khi tắt (`PageEngagement`), cài đặt toàn tổ chức `SitesPageComments`; phép thử `PageTests` | [P] |
| SP-085 | Số lượt xem trên trang | Có | S-210; `POST pages/{id}/views` | [P] |
| SP-086 | Phân tích trang (page analytics) | Có | S-211; `AnalyticsTests` | [View usage data] |
| SP-087 | Trang đa ngôn ngữ (bản dịch, người dịch, báo khi gốc đổi) | Có | S-208; `PageTranslationsBar`; `TaxonomyTests.Translations_start_as_copies…` | [P] |
| SP-088 | Đối tượng mục tiêu cho trang / phần / khối | Có | S-209; `PageContentTests` (đối tượng) | [P], [NW] |
| SP-089 | Xoá trang + khôi phục | Có | `DELETE pages/{id}`, `POST pages/{id}/restore` | [P] |
| SP-090 | Thư viện Site Pages (danh sách trang) | Có | route `sites/:alias/pages` (`SitePagesView`) | [P] |
| SP-091 | Sửa ảnh trong trang (cắt, tỷ lệ, điểm lấy nét) | Có | Ô ảnh: `aspect` (Crop), điểm lấy nét (S-103) | [W] |
| SP-092 | Ô chọn ảnh: ảnh kho (stock), tìm web, tài sản tổ chức, tải lên | Có | Nút *Chọn ảnh* (`ImagePicker.tsx`) ở mọi ô ảnh của khối và ảnh nền đầu site: *Ảnh có sẵn* (24 ảnh nền của BlueDrive), *Tìm trên web* (Wikimedia Commons, chỉ ảnh phạm vi công cộng; quản trị bật ở *Cấu hình hệ thống*, mặc định tắt), *Tài sản của tổ chức* (S-1004); cùng nút tải lên. Kho ảnh nhỏ hơn SharePoint nhiều (`WebImageTests`, `imagePicker.layout.ts`) | [W] |
| SP-093 | Kiểm tra trợ năng trước khi xuất bản | Có | `features/pages/accessibility.ts` (thiếu alt, tương phản ảnh tiêu đề/phần) | S: "Make your SharePoint site accessible" † |
| SP-094 | Copilot soạn/viết lại trang, tạo trang bằng AI | Ngoài phạm vi | S-X05 | L/sharepoint/copilot-in-sharepoint † |
| SP-095 | Topic page (Viva Topics) | Ngoài phạm vi | S-X05 | — |

## 4. Khối nội dung (web parts)

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-096 | Text | Có | S-301; khối `text` (`RichTextEditor`) | [W] |
| SP-097 | Image | Có | S-307 | [W] |
| SP-098 | Image gallery | Có | S-308 | [W] |
| SP-099 | File viewer (File and media) | Có | S-312 | [W] |
| SP-100 | Link (xem trước liên kết) | Có | S-322; `POST link-preview` (chặn SSRF); `LinkPreviewTests` | [NC] |
| SP-101 | Embed | Có | S-311: chỉ iframe https theo `bluesite.embed_hosts`, sandbox | [E] |
| SP-102 | Hero | Có | S-309 | [W] |
| SP-103 | Quick links (6 bố cục, đối tượng theo liên kết) | Có | S-321 | [QL] |
| SP-104 | News | Có | S-318; `NewsTests.News_is_trimmed…` | [NW] |
| SP-105 | Highlighted content | Có | S-319; `NewsTests.Highlighted_content…` | [HC] |
| SP-106 | Events | Có | S-320 (thêm `.ics`, đăng ký tham dự) | [EV] |
| SP-107 | Group calendar (lịch Exchange của Microsoft 365 Group) | Ngoài phạm vi | S-330; khối Sự kiện trên danh sách thay | [W] |
| SP-108 | Document library | Có | S-313 | [W] |
| SP-109 | List | Có | S-314 | [LV] |
| SP-110 | List properties (khối nối với khối List) | Có | Khối *Thuộc tính danh sách* (`listProperties`): chọn danh sách và các cột; khối *Danh sách* cùng danh sách trên trang hiện nút chọn mục, mục được chọn (mặc định mục đầu) hiện các trường ở khối này, có liên kết mở mục. Nối theo danh sách (không chọn khối nguồn như "dynamic data" của Microsoft) | [W] |
| SP-111 | People | Có | S-328 | [PW] |
| SP-112 | Button | Có | S-306 | [W] |
| SP-113 | Call to action | Có | S-306 | [W] |
| SP-114 | Divider | Có | S-304 | [W] |
| SP-115 | Spacer | Có | S-304 | [W] |
| SP-116 | Countdown timer | Có | S-326 (khác: chỉ đếm xuống, không ảnh nền) | [CD] |
| SP-117 | Weather | Ngoài phạm vi | S-330 (dịch vụ ngoài) | [W] |
| SP-118 | World clock | Có | S-327 | [WC] |
| SP-119 | Bing Maps | Ngoài phạm vi | S-330; Embed cho phép `www.openstreetmap.org` mặc định | [W] |
| SP-120 | YouTube | Có | Qua khối Nhúng: `bluesite.embed_hosts` mặc định gồm `youtube.com`, `youtube-nocookie.com` (`SettingKeys`) | [W] |
| SP-121 | Stream (video) | Ngoài phạm vi | Stream là dịch vụ Microsoft; khối `video` phát tệp video trong thư viện (S-310) thay | [W] |
| SP-122 | Twitter / X | Ngoài phạm vi | S-330 | [W] |
| SP-123 | Site activity | Có | S-324 | [SA] |
| SP-124 | Sites | Có | S-323 | [SW] |
| SP-125 | Recent documents | Có | S-316; `GET sites/{id}/webpart-data/recent-documents` | [W] |
| SP-126 | Saved for later | Có | S-325 | [SL] |
| SP-127 | Page properties | Có | S-315 | [W] |
| SP-128 | Markdown | Có | S-302 | [W] |
| SP-129 | Code snippet | Có | S-303 | [W] |
| SP-130 | Quick chart | Một phần | S-317: con số / cột / tròn từ dữ liệu danh sách; thiếu nhập số liệu tay và biểu đồ đường, cột ngang | [QC] |
| SP-131 | Organization chart | Có | S-329 (nguồn `users.manager_id`) | [OC] |
| SP-132 | Table of contents | Có | S-305 (`toc`) | [W] |
| SP-133 | Microsoft Forms | Ngoài phạm vi | S-330; Embed cho phép `forms.office.com` | [W] |
| SP-134 | Viva Engage (Yammer) | Ngoài phạm vi | S-330 | [W] |
| SP-135 | Planner | Ngoài phạm vi | S-330 | [W] |
| SP-136 | Power BI | Ngoài phạm vi | S-330; Embed cho phép `app.powerbi.com` | [W] |
| SP-137 | Kindle instant preview, Office 365 connector, Conversations | Ngoài phạm vi | Dịch vụ Microsoft/đã khai tử (S-330) | [W] |
| SP-138 | Khối tuỳ chỉnh (SPFx, App Catalog) | Cố ý khác | S-1101: gói manifest + HTML chạy iframe sandbox, quản trị duyệt (`ExtensibilityTests.Web_parts…`); SPFx là S-X02 | L/sharepoint/use-app-catalog |

## 5. Tin tức (news)

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-139 | Tạo bài tin (news post) | Có | S-501; route `news/new` | [NC] |
| SP-140 | Mẫu tin | Có | S-501 | [NC] |
| SP-141 | News link (tin là liên kết ngoài) | Có | S-501; `POST sites/{id}/news-links`; `NewsTests.A_news_link…` | [NC] |
| SP-142 | Trang tin của site (xem mọi tin) | Có | route `sites/:alias/news` (`NewsScreen`) | [NC] |
| SP-143 | Site tin tức chính thức của tổ chức | Có | S-502; `PUT sites/{id}/org-news` | [NO] |
| SP-144 | Boost tin (đẩy lên đầu, ngày hết hạn) | Có | S-502; `PUT pages/{id}/boost` (khác có chủ ý: đẩy được tin mọi site) | [NB] |
| SP-145 | Sắp xếp / ghim tin trong khối News (Organize) | Có | `NewsTests.Pinned_news_lead…` (tối đa 10) | [NW] |
| SP-146 | Lọc tin theo tiêu đề, ngày, tác giả, thuộc tính trang | Có | `NewsTests.News_filter_by…` | [NW] |
| SP-147 | Đối tượng mục tiêu cho tin | Có | S-318, S-209 (lọc trong SQL) | [NW] |
| SP-148 | News digest (thư tóm tắt tin) | Có | S-504; `POST news-digests/preview`, `news-digests`; `NewsTests.A_digest_sends…` | [ND] |
| SP-149 | Automatic news digest (tự gửi định kỳ) | Có | Tin của site › *Thư tóm tắt tự động* (người sửa được trang): hằng ngày hoặc hằng tuần (chọn ngày) lúc 08:00 giờ Việt Nam, gửi các tin đăng từ lần trước (lần đầu: 7 ngày, tối đa 30 tin); không có tin mới thì không gửi; mỗi người chỉ nhận tin mình mở được. Job `news-digests` chạy hằng giờ. Khác SharePoint: người nhận là danh sách người cố định (như thư gửi tay S-504), không tự chọn theo người chưa đọc (`NewsDigestScheduleTests`) | S: "Automatic news digest" † |
| SP-150 | Tin gộp theo hub | Có | S-318 nguồn "Hub của site này" | [NW], [H] |
| SP-151 | Chia sẻ tin lên Teams / Viva Amplify / Viva Connections | Ngoài phạm vi | S-X05 | [NC] |
| SP-152 | Đăng tin và đọc tin trên ứng dụng di động SharePoint (thông báo đẩy) | Ngoài phạm vi | S-X08 (không có ứng dụng di động gốc cho site; web chạy trên điện thoại) | [NC] |

## 6. Thư viện tài liệu

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-153 | Tạo thư viện tài liệu | Có | `CreateLibraryCommand`; S-110 | S: "What is a document library?" † |
| SP-154 | Tải lên tệp / thư mục, kéo thả | Có | `dropToUpload`; `UploadFeatures`, tus | S: "What is a document library?" † |
| SP-155 | Tạo tệp Office mới (Word, Excel, PowerPoint) | Có | `newWord`, `newExcel`; route `files/:id/edit` | S: "What is a document library?" † |
| SP-156 | Mở và đồng soạn Office trên web | Có | ONLYOFFICE + máy chủ WOPI cho BlueOffice (`docs/00` "BlueDrive làm máy chủ WOPI"); E2E `wopi.spec.ts` | S: "What is a document library?" † |
| SP-157 | Mở trong ứng dụng desktop | Có | E2E `oo-desktop.spec.ts` (ONLYOFFICE Desktop Editors qua BlueDrive Desktop) | S: "What is a document library?" † |
| SP-158 | Thư mục, đổi tên, sao chép, di chuyển | Có | `ItemOperations.cs`; `copyTo`/`moveTo` | S: "What is a document library?" † |
| SP-159 | Tải xuống nhiều tệp (zip) | Có | `DownloadFeatures`; `zipPreparing` | S: "What is a document library?" † |
| SP-160 | Xem trước tệp | Có | `/files/:id` (`FileViewerPage`) | S: "What is a document library?" † |
| SP-161 | Ngăn chi tiết / hoạt động / người đã xem tệp | Có | `FileViewers.cs`; E2E `file-viewers.spec.ts` | [admin §3] |
| SP-162 | Cột thư viện (siêu dữ liệu tệp) | Có | `LibraryColumnsPanel`, `FileColumnsEditor`; `LibraryTests.Columns_views_quick_edit_and_templates` | [LT] |
| SP-163 | Dạng xem thư viện (lọc, sắp, nhóm) | Có | `LibraryViewTab`, `ViewEditorModal`; `LibraryTests.Columns_views…` | [LV] |
| SP-164 | Sửa nhanh dạng lưới trên thư viện | Có | `LibraryTests.Columns_views_quick_edit_and_templates` | [LG] |
| SP-165 | Check out / check in / bỏ check out | Có | `CheckOutCommand`; `LibraryTests.Check_out_keeps_others_from_changing…` | S: "Check out, check in, or discard changes to files in a library" † |
| SP-166 | Bắt buộc check out | Có | `RequireCheckout` trong cài đặt thư viện | S: "Check out, check in, …" † |
| SP-167 | Phiên bản chính / phụ, giới hạn số phiên bản | Có | `VersioningMode`, `MajorLimit`/`MinorLimit`; `LibraryTests.Minor_versions_are_drafts_until_published_and_limits_hold` | [LVer] |
| SP-168 | Giới hạn phiên bản theo thời gian (version history limits) | Có | `DeleteVersionsOlderThanDays` | [LVer] |
| SP-169 | Lịch sử phiên bản tệp, khôi phục | Có | `features/versions`; `Versions_saved_at_the_same_moment_each_get_a_number` | [LVer] |
| SP-170 | Ai thấy bản nháp (draft item security) | Có | Cài đặt thư viện › *Ai thấy bản nháp*: mọi người đọc được / chỉ người sửa được (mặc định) / chỉ người duyệt và người tạo (cần bật phê duyệt nội dung); áp cho bản nháp và tệp chờ duyệt ở bộ máy quyền, danh sách, phiên bản, tải xuống, đồng bộ (`DraftVisibility`); `LibraryTests.Draft_item_security_shows_drafts_to_readers_editors_or_only_approvers` | [LVer] |
| SP-171 | Phê duyệt nội dung thư viện | Có | `ContentApproval` (`contentApprovalHint`); trang `/approvals` | [LA] |
| SP-172 | Document sets (bộ tài liệu) | Có | *Mới* › *Bộ tài liệu* trong Space và site: thư mục có mô tả, cột dùng chung đẩy xuống mọi tệp (tải lên, chuyển, chép vào), phiên bản cả bộ và khôi phục (`DocumentSetFeatures.cs`, `LibraryTests.A_document_set_*`, `documentSet.layout.ts`); chưa có tệp mặc định tạo sẵn và trang chào tự thiết kế | S: "Introduction to Document Sets" † |
| SP-173 | Mẫu tài liệu theo kiểu nội dung, nhiều kiểu nội dung/thư viện | Có | S-601; `TaxonomyTests.Content_types_inherit…` | S-601 (ledger) |
| SP-174 | Cài đặt thư viện (tên, phiên bản, loại tệp cho phép, cỡ tối đa) | Có | `LibrarySettingsCard`; `AllowedExtensions`, `MaxFileSizeMb` (hơn SharePoint) | S: "What is a document library?" † |
| SP-175 | Đồng bộ thư viện về máy (OneDrive sync, Files On-Demand) | Có | BlueDrive Desktop (Cloud Files), `/desktop-app`; E2E `desktop-app.spec.ts` | S: "Sync SharePoint and Teams files with your computer" † |
| SP-176 | Add shortcut to My files | Có | `ShortcutFeatures.cs` | S: "Add shortcuts to shared folders in OneDrive" † |
| SP-177 | Pin to top (ghim tệp lên đầu thư viện) | Có | Lệnh *Ghim lên đầu* / *Bỏ ghim* trên tệp hoặc thư mục (người sửa được thư mục chứa nó), tối đa 3 mục mỗi thư mục, thẻ ở đầu danh sách cho mọi người xem được mục đó (`PinnedItemTests`, E2E `flows.spec.ts`) | S: "What is a document library?" † |
| SP-178 | Liên kết chia sẻ (Anyone / Org / người cụ thể, hết hạn, chặn tải) | Có | Sổ quản trị §3; `Link_cannot_be_switched_to_download_without_download_right`, `SharingModelTests` | [SH] |
| SP-179 | Manage access (quyền của tệp/thư mục) | Có | Hộp thoại quyền BlueDrive (S-111) | [SH] |
| SP-180 | Bình luận trên tệp | Có | `features/comments` | — |
| SP-181 | Quy tắc thư viện (Rules: khi tệp đổi thì báo/đặt giá trị) | Có | Thư viện › *Quy tắc* (người quản lý thư viện): khi có tệp mới / tệp được sửa / tệp bị xoá / một cột đổi (thành giá trị chọn) → báo người được chọn trong ứng dụng + email và/hoặc **đặt giá trị một cột** (theo quyền của người lưu quy tắc sau cùng; giá trị do quy tắc đặt không kích quy tắc khác đặt tiếp); Worker `library-rules` đọc nhật ký kiểm toán, mỗi người chỉ được báo tệp mình xem được (`LibraryRuleTests`, `rules.layout.ts`). Chạy 5 phút một lần, không tức thời | [LR] |
| SP-182 | "Notify me" / thông báo khi tệp trong thư viện đổi | Có | Nút chuông *Báo cho tôi* trên thanh công cụ của thư mục/thư viện: Tắt / Ngay khi có thay đổi / Tóm tắt hằng ngày; Worker đọc nhật ký kiểm toán mỗi 5 phút, chỉ báo thay đổi của người khác trên tệp người nhận còn xem được, trong ứng dụng + email (`FolderAlertTests`) | [LAl] |
| SP-183 | File request (thu tệp từ người khác, chỉ tải lên) | Có | Như OD-051: lệnh *Yêu cầu tệp* trên thư mục của thư viện, trang `/r/{token}` không lộ nội dung thư mục (`FileRequestTests`) | S: "Create a file request" † |
| SP-184 | Files that need attention (thiếu cột bắt buộc) | Có | Thư viện (tab dạng xem): nút *Tệp cần chú ý: N* khi có tệp thiếu giá trị cột bắt buộc (mọi thư mục, theo quyền xem); bấm để lọc và bật sửa nhanh (`?attention=true`, `needAttention` — `LibraryTests.Files_that_need_attention…`) | S: "What is a document library?" † |
| SP-185 | Nhãn lưu giữ / nhãn phân loại trên tệp | Có | `/admin/retention`, `/admin/labels` | L/purview/retention † |
| SP-186 | Autofill columns, xử lý tài liệu bằng AI (SharePoint Premium) | Ngoài phạm vi | S-X05 | L/microsoft-365/syntex † |

## 7. Danh sách (lists)

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-187 | Tạo danh sách trống | Có | S-401; `POST sites/{id}/lists` (`CreateListModal`) | [LC] |
| SP-188 | Tạo từ mẫu của Microsoft (Issue tracker, Asset manager, Travel requests…) | Có | 10 mẫu, đủ 8 mẫu của Microsoft với cột tương ứng (thêm Events, Requests riêng); kèm quy tắc báo người được giao. Tệp đính kèm dùng đính kèm của mục, không phải cột riêng (`ListTests.Every_built_in_template…`) | [LC] |
| SP-189 | Tạo từ Excel / CSV | Có | S-401 (tới 50.000 dòng); `ListTests.A_list_is_created_from_a_CSV_file…` | [LX] |
| SP-190 | Tạo từ danh sách có sẵn | Có | S-401 | [LE] |
| SP-191 | Cột văn bản một dòng / nhiều dòng | Có | `ColumnType.Text`, `MultilineText` | [LT] |
| SP-192 | Cột số, tiền tệ | Có | `Number`, `Currency` | [LT] |
| SP-193 | Cột ngày giờ | Có | `DateTime` (theo múi giờ site, S-115) | [LT] |
| SP-194 | Cột lựa chọn (một / nhiều) | Có | `Choice`, `MultiChoice`; `Multiple_choices_and_tags_are_saved_as_text…` | [LT] |
| SP-195 | Cột Có/Không | Có | `Boolean` | [LT] |
| SP-196 | Cột Người hoặc nhóm | Có | `Person` | [LT] |
| SP-197 | Cột siêu liên kết, ảnh | Có | `Link`, `Image` | [LT] |
| SP-198 | Cột tra cứu (lookup, cột thêm, chặn/xoá dây chuyền) | Có | S-402; `ListTests.Lookups_resolve_titles_and_protect_or_cascade_on_delete` | [LK] |
| SP-199 | Cột tính toán (công thức) | Có | S-402; `FormulaTests`, `bluesite-ham-cong-thuc.md` | [LF] |
| SP-200 | Cột siêu dữ liệu quản lý | Có | `Term`; S-604 | [LT] |
| SP-201 | Cột đánh giá (rating) | Có | `Rating` | [LT] |
| SP-202 | Cột vị trí (Location, bản đồ Bing) | Có | Kiểu cột *Vị trí* (`location`): một dòng địa chỉ hoặc "vĩ độ, kinh độ", ô hiện biểu tượng ghim và mở bản đồ OpenStreetMap (toạ độ → điểm, địa chỉ → tìm kiếm); lọc/sắp như văn bản (`ListTests.A_location_column…`). Không có ô chọn địa điểm trên bản đồ như Bing | [LT] |
| SP-203 | Bắt buộc, duy nhất, giá trị mặc định | Có | S-402; `ListTests.Formulas_validation_and_uniqueness…` | [LT] |
| SP-204 | Kiểm hợp lệ cột / danh sách | Có | S-402 | [LT] |
| SP-205 | Chỉ mục cột | Có | S-402 (tối đa 20, có cả cột tính toán) | [LI] |
| SP-206 | Dạng xem List / Compact | Có | `ViewKind.List`, `Compact` | [LV] |
| SP-207 | Dạng xem Gallery (thẻ) | Có | `ViewKind.Gallery` | [LV] |
| SP-208 | Dạng xem Board (Kanban) | Có | `ViewKind.Board` (`ListBoards`) | [LV] |
| SP-209 | Dạng xem Calendar | Có | `ViewKind.Calendar` | [LCal] |
| SP-210 | Lọc, sắp (2 cột), nhóm 2 cấp, tổng | Có | S-403; `ListTests.Views_filter_sort_group_total…`, `A_view_sorts_by_two_columns` | [LV] |
| SP-211 | Dạng xem cá nhân / chung | Có | S-403 | [LV] |
| SP-212 | Định dạng dạng xem / cột bằng trình thiết kế (màu, biểu tượng, thanh dữ liệu) | Có | S-403; `ListRulesTests.Formatting_accepts_only_named_colours_and_icons` | [LVF] |
| SP-213 | Định dạng JSON nâng cao | Cố ý khác | S-403: bỏ vì an toàn (chỉ bảng màu và biểu tượng có tên) | [LVF] |
| SP-214 | Sửa trong lưới (dán nhiều ô, điền xuống, hoàn tác) | Có | S-404 | [LG] |
| SP-215 | Sửa hàng loạt nhiều mục | Có | S-404; `ListTests.Versions_bulk_edit_attachments_and_comments` | [LG] |
| SP-216 | Biểu mẫu tuỳ chỉnh (nhóm, thứ tự, đầu/chân, hiện/ẩn theo điều kiện) | Có | S-405; `PUT lists/{id}/form`, `form/evaluate` | [LFm] |
| SP-217 | Biểu mẫu Lists (chia sẻ liên kết để người khác gửi mục) | Có | S-405; route `forms/:token`; `ListTests.A_shared_form_adds_items…` | [LFm] |
| SP-218 | Bình luận mục (+ @nhắc) | Có | S-406; `list-items/{id}/comments` | [LCm] |
| SP-219 | Đính kèm mục | Có | S-406 (≤ 250 MB) | [L] |
| SP-220 | Phiên bản mục, khôi phục | Có | S-406; `list-items/{id}/versions/{v}/restore` | [LVer] |
| SP-221 | Phê duyệt mục (content approval) | Có | S-406; `ListTests.Content_approval_hides_pending_items…` | [LA] |
| SP-222 | Quyền theo mục; "chỉ đọc / sửa mục của mình" | Có | S-406; `ListTests.Item_permissions_and_own_items_settings_trim_views_in_SQL` | [LSh] |
| SP-223 | Chia sẻ mục, sao chép liên kết | Có | S-406 | [LSh] |
| SP-224 | Quy tắc (Rules) | Có | S-407; `ListTests.Rules_notify_only_people_who_can_see_the_item_and_set_values` | [LR] |
| SP-225 | Alerts / "Notify me" | Có | S-407 (quy tắc cá nhân; Microsoft bỏ Alerts từ 2026) | [LAl] |
| SP-226 | Xuất Excel / CSV | Có | S-408; `POST lists/{id}/export` | [LEx] |
| SP-227 | Nhập vào danh sách có sẵn | Có | `POST lists/{id}/import`, `import/preview` | [LX] |
| SP-228 | Ngưỡng xem danh sách 5.000 mục | Cố ý khác | S-409: không có ngưỡng (chỉ mục + keyset), 1 triệu mục p95 < 400 ms | [L] |
| SP-229 | Thùng rác danh sách / mục | Có | `GET lists/{id}/items/deleted`, `items/restore`; `GET sites/{id}/lists/deleted`, `lists/{id}/restore` | [RB] |
| SP-230 | Trang chủ Microsoft Lists ("My lists", danh sách gần đây/yêu thích giữa các site) | Có | Trang `/lists` *Danh sách của tôi*: *Yêu thích* (ngôi sao ở đầu màn danh sách và trên trang này) và *Gần đây* (danh sách đã mở ở mọi site), bỏ danh sách đã xoá / mất quyền; thẻ *Danh sách gần đây* ở trang Site (`/lists/recent`, `/lists/favorites`, `PUT /lists/{id}/favorite`, `ListTests.Recent_lists…`) | [LC] |
| SP-231 | Danh sách cá nhân (My lists, lưu trong OneDrive) | Có | Trang `/lists` › *Danh sách mới* (trống, theo mẫu, từ Excel/CSV, từ danh sách có sẵn) và mục *Danh sách cá nhân*. Mỗi người có một site ẩn riêng tạo cùng danh sách đầu tiên, không hiện ở danh sách site, Space hay trung tâm quản trị; chia sẻ từng danh sách ở *Cài đặt › Quyền*; người nghỉ việc được bàn giao thì thành site thường của người nhận (`ListTests.Personal_lists…`, `personalLists.layout.ts`) | [LC] |
| SP-232 | Webhook / REST API cho danh sách | Có | S-1102, S-1103; `ExtensibilityTests.Webhooks…` | L/sharepoint/dev/apis/webhooks/overview-sharepoint-webhooks |
| SP-233 | Tuỳ biến biểu mẫu bằng Power Apps, luồng Power Automate từ danh sách | Ngoài phạm vi | S-X01 | [LFm] |
| SP-234 | Ứng dụng Microsoft Lists di động, Lists trong Teams, Copilot trong Lists | Ngoài phạm vi | S-X05, S-X08, S-X09 | [LC] |

## 8. Siêu dữ liệu (term store, kiểu nội dung)

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-235 | Kho thuật ngữ: nhóm, bộ, thuật ngữ lồng | Có | S-603; `/sites/admin/term-store` (`TermStoreScreen`); `TaxonomyTests.Term_sets_have…` | [TS] |
| SP-236 | Nhãn đa ngôn ngữ, từ đồng nghĩa | Có | S-603 | [TS] |
| SP-237 | Dùng lại / ghim thuật ngữ, ngừng dùng, sắp tuỳ chỉnh | Có | S-603 (dùng lại = bản sao theo tên gốc) | [TS] |
| SP-238 | Nhập bộ thuật ngữ từ tệp CSV | Có | Kho thuật ngữ › nút *Nhập tập thuật ngữ* của nhóm (người quản lý nhóm): tệp CSV theo mẫu của SharePoint ("Term Set Name", "Term Set Description", "Level 1 Term" … "Level 7 Term"; các cột khác bỏ qua), có nút tải tệp mẫu; tạo tập mới, mỗi đường dẫn cấp một thuật ngữ, tối đa 30.000 thuật ngữ, 4 MB (`TaxonomyTests.A_term_set_imports_from_SharePoints_csv_layout`) | [TS] |
| SP-239 | Nhóm thuật ngữ riêng của site (local term group) | Có | *Cài đặt site* › *Kho thuật ngữ* (chủ site): *Tạo nhóm thuật ngữ của site* (một nhóm mỗi site, mang tên site); chủ site là người quản lý nhóm, thêm người đóng góp như nhóm thường; tập thuật ngữ của nhóm chỉ hiện trong site đó (cột thuật ngữ của danh sách, kiểu nội dung, cột site của site), không hiện ở kho thuật ngữ chung, danh mục hay site khác, người ngoài site đọc là 404; quản trị site thấy mọi nhóm (`TaxonomyTests.A_sites_own_term_group_is_managed_by_its_owners_and_seen_only_there`) | [TS] |
| SP-240 | Quyền đóng góp / quản lý nhóm thuật ngữ | Có | Kho thuật ngữ › nút *Sửa nhóm thuật ngữ*: quản trị site tạo nhóm và chọn *Người quản lý nhóm*; người quản lý sửa tên, mô tả và chọn *Người đóng góp* (không đổi được người quản lý); người đóng góp tạo, sửa tập và thuật ngữ của nhóm, không sửa nhóm; người dùng hoặc nhóm người dùng (`TaxonomyTests.Term_group_contributors_edit_terms_and_managers_choose_contributors`) | [TS] |
| SP-241 | Điều hướng theo siêu dữ liệu trong thư viện/danh sách | Có | S-604 (`MetadataTree`) | [TS] |
| SP-242 | Enterprise keywords (từ khoá tự do) | Có | Cột kiểu *Thẻ* của danh sách và thư viện: mỗi từ gõ vào được gom một lần vào tập *Keywords* (nhóm *System*) của kho thuật ngữ và gợi ý cho mọi người trong tổ chức khi gõ (không cần dấu; khách không được gợi ý); cùng từ khác chữ hoa/thường được viết theo cách đã có; quản trị site đổi tên hoặc ngừng dùng một từ ở kho thuật ngữ. `Keywords`; `GET /keywords`; `ListTests.Tags_become_keywords…`, `LibraryTests.Tags_of_files_share…`, `keywords.layout.ts` | [TS] |
| SP-243 | Content type gallery của tổ chức / hub | Có | S-601, S-602; `/sites/admin/content-types` | S-601 (ledger) |
| SP-244 | Kiểu nội dung của site, kế thừa | Có | S-601; `TaxonomyTests.Content_types_inherit…` | S-601 (ledger) |
| SP-245 | Xuất bản kiểu nội dung xuống site | Có | S-602 (Worker `bluesite-content-type-sync` mỗi 5 phút) | S-602 (ledger) |
| SP-246 | Cột site (site columns dùng lại cho nhiều danh sách) | Có | Cài đặt site › *Cột site* (người quản lý danh sách): cột của tổ chức, hub và site, xếp theo nhóm, số danh sách/thư viện đang dùng; *Thêm từ cột site* ở cài đặt cột của danh sách và thư viện; sửa cột site đẩy tên, bắt buộc, lựa chọn, tập thuật ngữ tới mọi nơi dùng (không đổi kiểu khi đang dùng), xoá thì cột trong danh sách giữ nguyên dữ liệu (`/site-columns`, `library_columns.site_column_id`, `TaxonomyTests.Site_columns_are_added…`). Cột site không nhận cột tính toán/tra cứu (tạo ở danh sách hoặc kiểu nội dung) | [LT] |
| SP-247 | Gắn thẻ thuật ngữ tự động bằng AI (taxonomy tagging) | Ngoài phạm vi | S-X05 | L/microsoft-365/syntex † |

## 9. Tìm kiếm

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-248 | Ô tìm trong site (phạm vi site) | Có | S-801; `SiteSearchBox` | [manage-verticals] |
| SP-249 | Phạm vi hub / tổ chức | Có | S-801 | [manage-verticals] |
| SP-250 | Dọc dựng sẵn (All, Files, Sites, News, People, Images) | Có | S-802; `UnifiedSearchTests` | [manage-verticals] |
| SP-251 | Dọc tuỳ chỉnh | Có | S-802 (loại kết quả + từ khoá bổ sung thay KQL) | [manage-verticals] |
| SP-252 | Bộ lọc tinh (loại, site, tác giả, ngày sửa, thuật ngữ) | Có | S-802 | [manage-verticals] |
| SP-253 | Gợi ý khi gõ | Có | S-802 (tiền tố) | [manage-verticals] |
| SP-254 | Đoạn trích tô sáng | Có | S-802 (`<mark>`) | [manage-verticals] |
| SP-255 | Bookmarks (kết quả ưu tiên theo từ khoá) | Có | S-803; `UnifiedSearchTests.People_sites_and_bookmarks_with_audiences`; `/sites/admin/search` | [manage-bookmarks] |
| SP-256 | Q&A và Acronyms (câu trả lời của Microsoft Search) | Có | *Cấu hình tìm kiếm* → *Câu trả lời trên đầu kết quả*: thẻ *Hỏi đáp* và *Từ viết tắt* cạnh gợi ý; tìm "SLA", "SLA là gì" hay "what does SLA stand for" đều ra nghĩa; theo đối tượng và thời hạn như gợi ý. Do quản trị nhập, không tự gom từ viết tắt trong tài liệu (`UnifiedSearchTests`, `answers.layout.ts`) | L/microsoftsearch/manage-qas † |
| SP-257 | Query rules / result types / search schema (managed properties) | Cố ý khác | S-802: dọc tuỳ chỉnh + bookmark thay KQL; kết quả dựng sẵn theo loại | L/sharepoint/manage-query-rules † |
| SP-258 | Cắt quyền kết quả | Có | S-804; `UnifiedSearchTests.Pages_news_and_items_are_found_trimmed…` | [search-in-sharepoint] |
| SP-259 | Tìm không dấu, ngôn ngữ CJK/Thái | Có | S-805; `SearchTokensTests` | [search-in-sharepoint] |
| SP-260 | Tìm người | Có | S-801 (kết quả người) | [manage-verticals] |
| SP-261 | Tìm trong danh sách / thư viện đang xem | Có | Ô tìm của `ListScreen`; xuất theo đúng tìm (S-408) | [LV] |
| SP-262 | Tìm trong nội dung tệp (Office, PDF) | Có | Chữ bên trong Word/Excel/PowerPoint (OOXML, cả mẫu và bản có macro), OpenDocument, PDF (`pdftotext`), RTF, trang web (bỏ thẻ, script, style) và tệp chữ được đọc vào `file_texts` rồi `files.search_vector`; tệp cũ đọc bù mỗi 10 phút (`DocumentTextTests`, `SearchTests.Words_inside_documents…`, `SearchTests.Words_inside_rich_text…`). Định dạng nhị phân Office 97–2003 (`.doc/.xls/.ppt`) chưa đọc chữ, chỉ tìm theo tên | [search-in-sharepoint] |
| SP-263 | Báo cáo tìm kiếm cho quản trị (truy vấn phổ biến, không kết quả) | Có | Tổng quan quản trị › *Báo cáo tìm kiếm* (quyền `dashboard.view`): số lượt tìm, từ khoá khác nhau, tỉ lệ không có kết quả, 20 từ khoá tìm nhiều nhất (kèm số kết quả trung bình) và 20 từ khoá không có kết quả, trong 7/30/90 ngày; tính cả tìm kiếm tệp lẫn tìm kiếm site, chỉ trang đầu, không ghi ai tìm, giữ 90 ngày (job `search-log-retention`) (`SearchReportTests`) | L/microsoftsearch/usage-reports † |
| SP-264 | Copilot search / trả lời bằng AI | Ngoài phạm vi | S-X05 | — |

## 10. Thùng rác và lưu giữ

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-265 | Thùng rác site (giai đoạn 1) | Có | S-110 (thùng rác trong nội dung site); `Trash_restore_purge_and_quota_release` | S: "Restore items in the Recycle Bin of a SharePoint site" † |
| SP-266 | Khôi phục mục từ thùng rác | Có | `TrashFeatures.cs`; `Trash_restore_purge_and_quota_release` | S: "Restore items in the Recycle Bin…" † |
| SP-267 | Thùng rác giai đoạn 2 (tuyển tập site) | Có | `SecondStageAt`, `CanManageSecondStageAsync`; `/admin/space-trash` | S: "Manage the Recycle Bin of a SharePoint site collection" † |
| SP-268 | Giữ tổng 93 ngày rồi tự xoá | Có | Z5; `Retention_job_purges_expired_trash_files_and_folders` | [R] |
| SP-269 | Xoá vĩnh viễn / làm trống thùng rác | Có | `Trash_restore_purge_and_quota_release` | S: "Manage the Recycle Bin…" † |
| SP-270 | Thùng rác cho trang và mục danh sách | Có | `pages/{id}/restore`; `lists/{id}/items/restore` | S: "Restore items in the Recycle Bin…" † |
| SP-271 | Khôi phục cả thư viện về thời điểm trước (Restore this library) | Có | Thùng rác của Space → *Khôi phục về thời điểm trước* (`/restore?workspace=`), chỉ người quản lý Space; cùng cơ chế với OD-098 (`PointInTimeRestoreTests`) | S: "Restore a SharePoint document library" † |
| SP-272 | Lưu giữ / giữ pháp lý (Preservation Hold library) | Có | `/admin/retention` ("Retention & legal hold"), chuỗi `preserved` | L/purview/retention † |

## 11. Điều hướng

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-273 | Điều hướng ngang (site truyền thông / hub) | Có | S-704; `NavigationEditor` | [T] |
| SP-274 | Quick launch (điều hướng dọc) | Có | S-704 | [T] |
| SP-275 | Megamenu / Cascading | Có | S-704 | [T] |
| SP-276 | 3 cấp, 500 liên kết/cấp | Có | Z5; `SiteRulesTests.Navigation_*` | [L] |
| SP-277 | Nhãn không liên kết, đích là site/trang/danh sách/thư viện/URL | Có | S-704 (đích theo id, tự đi theo khi đổi tên) | [T] |
| SP-278 | Đối tượng mục tiêu trên liên kết điều hướng | Có | S-704, S-209 (lọc ở máy chủ) | [T] |
| SP-279 | Dịch nhãn điều hướng | Có | S-704, S-208 | [P] |
| SP-280 | Sửa điều hướng tại chỗ (nút "Edit" trên menu) | Có | Người có quyền thiết kế site thấy nút *Sửa* ở cuối thanh điều hướng (ngang hoặc dọc); bấm mở ngăn sửa điều hướng ngay trên trang (cùng `NavigationEditor` của cài đặt site), lưu xong menu cập nhật ngay | [T] |
| SP-281 | Điều hướng hub | Có | S-701 | [H] |
| SP-282 | Điều hướng toàn cục (global navigation) | Có | S-702; `GET/PUT global-navigation`, `GlobalNavigation` | L/sharepoint/sharepoint-app-bar † |
| SP-283 | Điều hướng chân trang | Có | S-104 (`footerNavigation`) | [T] |
| SP-284 | Managed navigation (menu site lấy từ bộ thuật ngữ) | Có | *Sửa điều hướng site* (hoặc *Cài đặt site* › *Điều hướng*) › *Từ tập thuật ngữ*: menu là các thuật ngữ của tập, tối đa 3 cấp, theo thứ tự của tập, có nhãn theo ngôn ngữ; *Liên kết điều hướng* của từng thuật ngữ đặt ở kho thuật ngữ, để trống là tiêu đề; liên kết sửa tay vẫn giữ để chuyển lại. Không có đối tượng mục tiêu và địa chỉ thân thiện theo thuật ngữ. `SiteNavigation.FromTermsAsync`; `PUT /sites/{id}/navigation-source`; `TaxonomyTests.A_site_takes_its_navigation…`, `navigationSource.layout.ts` | [TS] |

## 12. Quản trị site (phần người dùng chạm tới của SharePoint admin center)

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-285 | Active sites: danh sách, lọc, tìm, sắp, xuất | Có | S-1001; `/sites/admin/sites` (`SiteAdminCenter`); `SiteAdminTests.Active_sites…` | [AS] |
| SP-286 | Tạo site từ trung tâm quản trị | Có | Sổ quản trị §1 | [AS] |
| SP-287 | Đổi chủ sở hữu / quản trị site | Có | S-1001 | [AS] |
| SP-288 | Hạn mức dung lượng site | Có | S-1001; `bluesite.default_quota_gb` | [AS] |
| SP-289 | Khoá site (chỉ đọc / không truy cập + URL chuyển hướng) | Có | S-113; `POST sites/{id}/lock`; `readOnlyBanner` | [K] |
| SP-290 | Deleted sites: khôi phục, xoá vĩnh viễn | Có | Sổ quản trị §2; `DELETE sites/{id}/purge` | [DS] |
| SP-291 | Chính sách tạo site (mọi người / duyệt / chỉ quản trị) | Có | S-106; `/sites/admin/requests`; `SiteTests.Creation_policy_with_approval…` | [SC] |
| SP-292 | Mặc định múi giờ, hạn mức của site mới | Có | `bluesite.default_time_zone`, `bluesite.default_quota_gb` | [SC] |
| SP-293 | Mức chia sẻ ngoài tổ chức (Anyone / guests / only org) | Có | `share.external`; sổ quản trị §3 | [SH] |
| SP-294 | Giới hạn theo tên miền, chỉ nhóm chỉ định được chia sẻ ra ngoài | Có | `guest.allowed_domains`, `share.external_groups`; `SharingModelTests.Only_members_of_the_listed_groups…` | [SH] |
| SP-295 | Kiểu liên kết mặc định, hạn liên kết "Anyone", quyền khách tự hết hạn | Có | `share.default_link_scope`, `share.anyone_link_max_days`, `guest.access_expire_days` | [SH] |
| SP-296 | Thiết bị không được quản lý (chặn / web giới hạn) | Có | Quản trị site › từng site: *Thiết bị không phải của tổ chức* (`PUT /sites/admin/sites/{id}/unmanaged-devices`), chặt hơn hoặc bằng mức của tổ chức (OD-086); phép thử `UnmanagedDeviceTests`; chưa thử với chứng chỉ thiết bị thật | [AC] |
| SP-297 | Giới hạn theo vị trí mạng (IP) | Có | *Cấu hình hệ thống* → *Chỉ cho phép truy cập từ các mạng* (địa chỉ/dải CIDR IPv4, IPv6, tối đa 200): ngoài dải thì web, ứng dụng, thẻ API và liên kết công khai đều bị từ chối, desktop tự chờ rồi chạy tiếp; không lưu được danh sách thiếu địa chỉ của chính mình (`NetworkLocationTests`, `NetworkRangesTests`, `networkLocation.layout.ts`) | [NL] |
| SP-298 | Hết phiên khi không hoạt động | Có | `session.idle_timeout_minutes` | [AC] |
| SP-299 | Đăng ký hub (quản trị) | Có | S-701 | [H] |
| SP-300 | Home site, site tin tức tổ chức, chủ đề tổ chức, thư viện tài sản tổ chức | Có | S-1004; `SiteAdminTests.Governance…` | L/sharepoint/organization-assets-library |
| SP-301 | Site không chủ / không hoạt động (lifecycle) | Có | S-1003; `SiteAdminTests.Lifecycle…` | L/sharepoint/site-lifecycle-management |
| SP-302 | Data access governance reports, site access review | Có | S-1006 | [DAG] |
| SP-303 | Nhật ký kiểm toán thao tác site | Có | S-1007; `/admin/audit-logs?workspaceId=` | [AS] |
| SP-304 | Báo cáo lượt dùng | Có | S-901 | [AS] |
| SP-305 | App catalog / khối tuỳ chỉnh được phép | Có | S-1005, S-1101; `CustomWebPartsAdmin` | L/sharepoint/use-app-catalog |
| SP-306 | API access (duyệt quyền API của ứng dụng) | Cố ý khác | Sổ quản trị §6: vai trò ứng dụng gán ở BlueID | [API] |
| SP-307 | Migration Manager (file share, Google, Box, Dropbox, Microsoft 365) | Một phần | Nguồn Microsoft 365 (S-X07, `M365MigrationTab`) và ổ mạng / máy chủ tệp (`bluedrive-sync import`: kiểm tra trước, giữ ngày sửa, chạy lại thì làm tiếp, giữ quyền NTFS theo bảng ghép tài khoản, báo cáo CSV; `FolderImport.cs`, `FolderPermissions.cs`, `FolderImportTests`, `NtfsPermissionsTests`); Google Workspace, Dropbox, Box (`/admin/migration`, `RunCloudMigration`; người → Drive, ổ chung → Space, chạy thử, chạy lại chỉ lấy phần thay đổi, giữ quyền của người và nhóm, phiên bản cũ, báo cáo; `CloudSharingMover`, `CloudMigrationTests`, `cloudMigration.layout.ts`, `docs/chuyen-tu-dam-may-khac.md`). Tài khoản Google cá nhân: chuyển thư mục đã chia sẻ cho service account; đã chạy với Google Drive thật ngày 2026-12-24, tệp về đúng từng byte (`A_folder_of_a_real_Google_account_arrives_byte_for_byte`). Còn thiếu: Dropbox, Box và cách uỷ quyền toàn miền của Google Workspace mới thử với máy chủ giả | [MM] |
| SP-308 | Microsoft 365 Archive (lưu trữ site lạnh) | Cố ý khác | S-1003: dùng chỉ đọc thay lưu trữ | L/sharepoint/site-lifecycle-management |
| SP-309 | Custom script trên site | Cố ý khác | Không cho chạy script; Embed iframe sandbox (S-311), khối tuỳ chỉnh cách ly (S-1101) | [S] |
| SP-310 | Restricted access control / Restricted content discovery (SharePoint Advanced Management) | Có | *Trung tâm quản trị site* → mở site → *Giới hạn truy cập*: tối đa 10 nhóm, chỉ thành viên các nhóm đó vào được dù đã được chia sẻ; áp dụng cho trang, danh sách, tệp, tìm kiếm, đồng bộ; liên kết "Bất kỳ ai" ngừng mở. Ô *Không hiện trong tìm kiếm toàn tổ chức* trừ người đã vào site trong 30 ngày. Quản trị viên tổ chức đặt, chưa giao cho chủ site (`SiteAdminTests`, `siteRestriction.layout.ts`) | L/sharepoint/restricted-access-control † |
| SP-311 | Multi-geo | Ngoài phạm vi | S-X06 | — |

## 13. Quy trình duyệt và tự động hoá

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-312 | Phê duyệt nội dung (thư viện, danh sách) | Có | `ContentApproval`; `ListTests.Content_approval…` | [LA] |
| SP-313 | Luồng duyệt trang (page approval flow, nhiều bước) | Có | S-205; `ApprovalFlowEditor` | [P] |
| SP-314 | Approvals app (trung tâm việc duyệt) | Cố ý khác | Trang `/approvals` của BlueDrive gom việc duyệt (quyền `doc.approve`), không qua Power Automate | S: "Request sign-off" † |
| SP-315 | Request sign-off trên mục/tệp (luồng Power Automate) | Ngoài phạm vi | S-X01 | S: "Request sign-off" † |
| SP-316 | Quy tắc không cần mã (list rules) | Có | S-407 | [LR] |
| SP-317 | Power Automate / Power Apps | Ngoài phạm vi | S-X01 | — |
| SP-318 | Workflow SharePoint 2010/2013 | Ngoài phạm vi | S-X03 | — |

## 14. Di động và trợ năng

| # | Chức năng SharePoint | BlueSite | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| SP-319 | Site và trang hiển thị tốt trên điện thoại (web đáp ứng) | Có | Commit 15d06de "responsive layout check on every screen"; `web/e2e/layout/`, `mobile.spec.ts` | S: "Make your SharePoint site accessible" † |
| SP-320 | Ứng dụng SharePoint di động gốc | Ngoài phạm vi | S-X08 (ứng dụng Expo `mobile/` chỉ phục vụ Drive) | — |
| SP-321 | Thao tác bàn phím trong trình soạn (di chuyển khối, bộ chọn khối) | Có | S-204; `docs/00` §22 (Phase 12) | S: "Make your SharePoint site accessible" † |
| SP-322 | Trình đọc màn hình (tên điều khiển, focus, landmark) | Có | `docs/00` §22; `a11y/iconNames.ts`; E2E `screenReaderTree` | S: "Make your SharePoint site accessible" † |
| SP-323 | Chủ đề đạt tương phản WCAG AA | Có | `SiteRulesTests.Every_built_in_theme_reaches_WCAG_AA_contrast` | [T] |
| SP-324 | Cảnh báo thiếu văn bản thay thế ảnh | Có | `accessibility.ts` (`imageAlt`, `galleryAlt`) | S: "Make your SharePoint site accessible" † |
| SP-325 | Immersive Reader cho trang/tin | Có | Nút *Trình đọc chân thực* trên thanh của trang/tin: chỉ chữ của trang (tiêu đề, đoạn, mục liệt kê), cỡ chữ 4 mức, màu nền sáng/nâu nhạt/tối, giãn cách rộng, *Đọc to* bằng giọng của trình duyệt (tô sáng đoạn đang đọc, bấm một đoạn để đọc từ đó); lựa chọn lưu trong trình duyệt. Chưa có tách âm tiết / từ loại / từ điển hình như bản Microsoft | S: "Use Immersive Reader in SharePoint" † |
| SP-326 | Ngôn ngữ giao diện (~50 ngôn ngữ) | Cố ý khác | Giao diện chỉ có en + vi, không thêm ngôn ngữ (quyết định 2026-12-24); nội dung trang/điều hướng dịch được mọi ngôn ngữ (S-208) | [P] |
| SP-327 | Chế độ tương phản cao của Windows | Có | `global.css` "Windows high contrast" (`forced-colors: active`): mục đang chọn, dòng đang chọn, công tắc, radio/ô tích, thanh tab dùng màu hệ thống Highlight; ô nhập có viền focus. Phép thử `e2e/layout/contrast.layout.ts` (mô phỏng forced colors trên 11 màn) | S: "Make your SharePoint site accessible" † |

## Ưu tiên làm tiếp

Các dòng `Chưa` / `Một phần` mà người dùng hằng ngày gặp, xếp theo tần suất chạm × công sức (cao trước). Mỗi dòng một phác thảo cách làm.

| Hạng | # | Việc | Phác thảo |
|---|---|---|---|
| 1 | SP-183 | File request (thu tệp, chỉ tải lên) — **xong 15/12** | Kiểu liên kết chia sẻ mới `upload_only` trên thư mục: trang tải lên ẩn danh/BlueID không liệt kê nội dung, tên người gửi ghép vào tên tệp, báo chủ thư mục; tôn trọng `share.external` và hạn liên kết |
| 2 | SP-182 | "Notify me" cho thư viện — **xong 15/12** | Dùng lại quy tắc cá nhân của danh sách (S-407) cho sự kiện tệp thêm/sửa/xoá trong thư viện; gửi thông báo trong ứng dụng + email, cắt quyền như danh sách |
| 3 | SP-181 | Quy tắc thư viện | Đưa bộ máy `rules` của danh sách sang thư viện (điều kiện trên cột tệp, hành động báo/đặt giá trị cột), chạy ở Worker khi `files` đổi — **xong phần báo 15/12** |
| 4 | SP-177 | Pin to top (thư viện) — **xong 15/12** | Cột `pinned_order` trên thư mục/thư viện (tối đa 3 như SharePoint), dải thẻ ở đầu `LibraryViewTab`, quyền sửa thư viện mới ghim |
| 5 | SP-078 | Promote › Add page to navigation — **xong 15/12** | Nút trên thanh trang gọi `PUT sites/{id}/navigation` thêm nút đích trang theo id (đã hỗ trợ) |
| 6 | SP-084 | Bật/tắt bình luận theo trang — **đã có (bảng lập sai)** | Cờ `comments_enabled` trong chi tiết trang + cài đặt site mặc định; API bình luận trả 403 khi tắt |
| 7 | SP-081 | QR code của trang — **xong 15/12** | Dùng lại thành phần `qr` của tệp BlueDrive trong hộp "Chia sẻ" của trang |
| 8 | SP-149 | Automatic news digest | Việc Hangfire định kỳ theo site/hub dùng lại `news-digests` (đã cắt quyền theo người nhận), người nhận đăng ký/huỷ |
| 9 | SP-008 / SP-006 | Start page: Saved for later + site gợi ý | Thêm cột "Đã lưu" từ `pages/saved-for-later`; gợi ý site từ lượt xem của người cùng nhóm/đơn vị (bảng phân tích S-901), cắt quyền |
| 10 | SP-325 | Immersive Reader | Chế độ đọc: tách văn bản trang/tin, cỡ chữ, giãn dòng, đọc to bằng Web Speech API của trình duyệt (không dịch vụ ngoài) |
| 11 | SP-130 | Quick chart: số liệu nhập tay, biểu đồ đường/cột ngang | Thêm nguồn `manual` (bảng nhãn–giá trị trong thuộc tính khối) và kiểu `line`/`barH` cho `StatsChart` |
| 12 | SP-202 | Cột vị trí | Kiểu cột `Location` (địa chỉ + toạ độ), bản đồ qua OpenStreetMap đã trong `embed_hosts`; lọc theo thành phố/quốc gia |
| 13 | SP-110 | Khối List properties | Khối mới nhận sự kiện "chọn mục" từ khối `list` cùng trang (kênh trong `webparts/context.ts`), hiện các cột đã chọn |
| 14 | SP-230 | Trang "Danh sách của tôi" | Route `/lists` gom danh sách gần đây/yêu thích giữa các site (bảng `recent_items` có sẵn), cắt quyền — **xong 15/12** |
| 15 | SP-184 | Files that need attention | Truy vấn tệp thiếu cột bắt buộc của kiểu nội dung, đếm ở đầu thư viện, lọc nhanh để điền — **xong 15/12** |
| 16 | SP-172 | Document sets | Thư mục có kiểu nội dung "bộ tài liệu": cột chung đẩy xuống tệp, trang chào, phiên bản cả bộ — **xong 23/12** |
| 17 | SP-065 | Flexible section — **xong 23/12** | Kiểu phần `flex` lưới 12 cột × hàng, khối có toạ độ (x, y, w, h), kiểm chồng lấn ở `PageContent`, Yjs giữ toạ độ như thuộc tính khối |
| 18 | SP-026 | App bar | Thanh trái của BlueDrive thêm ngăn "Site của tôi / Tin của tôi / Tệp" dùng API sẵn có |
| 19 | SP-280 | Sửa điều hướng tại chỗ | Nút "Sửa" trên `SiteNavMenu` mở `NavigationEditor` dạng ngăn kéo ngay trên site |
| 20 | SP-040 / SP-038 | Cài đặt chia sẻ site, Check Permissions cho chủ site | Tab Quyền của site: "chỉ chủ site được chia sẻ" (thu hẹp `SharingPolicy`) và ô "kiểm quyền của một người" gọi bộ máy quyền hiện có |
| 21 | SP-271 | Khôi phục thư viện về thời điểm trước — **xong 22/12** | Dùng nhật ký kiểm toán + phiên bản: liệt kê thay đổi sau mốc, khôi phục hàng loạt (xoá → khôi phục thùng rác, sửa → khôi phục phiên bản) |
| 22 | SP-262 / SP-263 | Tìm trong nội dung tệp; báo cáo tìm kiếm | Xác nhận trích chữ PDF/Office vào `search_vector` (bổ sung bộ trích nếu thiếu); ghi truy vấn ẩn danh và báo cáo "phổ biến / không kết quả" |
