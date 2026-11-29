# BlueSite — quyết định kỹ thuật

Đặc tả: `PROMPT_BlueSite_ClaudeCode.md`. Tài liệu này ghi bản đồ mã (Z1), các quyết định của Phase 0 (Z2–Z7) và mọi chỗ BlueSite
làm khác đặc tả hoặc thêm thư viện. Bảng đối chiếu chức năng: [`doi-chieu-sharepoint.md`](doi-chieu-sharepoint.md).

## 1. Hướng mới của kho (đặc tả 0.2.1)

- BlueDrive là **sản phẩm thương mại**; bản giao thầu cho Cục Dân số không còn được duy trì. `docs/traceability.md` (84 chức năng HSMT)
  thành **tài liệu lịch sử**; "100 % tiếng Việt" hết là điều kiện nghiệm thu: BlueSite có giao diện tiếng Anh (gốc) và tiếng Việt.
- Máy chủ `bluedrive.bluestar.com.vn` là **máy thử nghiệm**; push `main` vẫn tự triển khai (không đổi CI/CD), chỉ push khi mọi phép thử xanh.
- Phép thử hiện có giữ nguyên làm lưới an toàn. Phép thử nào bị sửa/bỏ vì chỉ kiểm yêu cầu riêng của hồ sơ thầu được ghi ở mục 10.

## 2. Bản đồ mã (Z1) — chỗ mở rộng và thứ dùng lại

| Thành phần BlueDrive | Vị trí | BlueSite dùng thế nào |
|---|---|---|
| `Workspace` (nguồn ghi) → `Space` (chiếu) | `Domain/Entities/Storage.cs`, `Access.cs`; `PermissionProjection` | **Site = Space** (cùng id với workspace nhóm). Tạo site gọi lại đúng luồng tạo Space (`SaveWorkspaceCommand`), rồi thêm bản ghi `site.sites` 1-1. Xem mục 3 về chuyện bảng `spaces` được *chiếu lại*. |
| Nhóm Space (`SpaceGroup` Chủ sở hữu / Thành viên / Đóng góp / Duyệt / Khách xem) | `PermissionProjection.DefaultGroups`, `SpaceHandlers` | Ba nhóm của site = Chủ sở hữu / Thành viên / Khách xem; thêm thành viên qua `SetWorkspaceMembers`/`AddSpaceGroupMembers` đang có. |
| Cây quyền `securables` (ltree), `acl_scopes`, `acl_entries`, `scope_grants`, `AclEditor` | `Features/Access` | Thêm `SecurableKind.Page`, `List`, `ListItem`; nút "Trang của site" là `Library`. Mọi cấp/ngắt/khôi phục quyền đi qua `AclEditor`; API `items/{id}/permissions` đang có dùng được cho trang, danh sách, mục. |
| `ItemPermissionService` (Get/Has/Demand/Explain, cache L0/L2), `Restrictions`, `SpaceState`, `ReferencePermissionEvaluator` | `Features/Access` | Một bộ tính quyền cho mọi đối tượng mới. Thêm "còn tồn tại" cho trang / danh sách / mục (như tệp), và hạn chế "bản nháp trang" như tệp chưa xuất bản. |
| `AccessFilter` (lọc trong SQL) | `Features/Access/AccessFilter.cs` | Lọc trang, tin, mục danh sách, nội dung nổi bật, tìm kiếm — cùng truy vấn con `securables × scope_grants`. |
| `AccessRight` bit 0–7, 16–24, 32–39 | `Domain/Permissions/AccessRight.cs` | Quyền mới ở bit còn trống 40–45 (mục 8). |
| Thư viện: `LibrarySettings` (phiên bản, check-out, phê duyệt), `LibraryColumn`, `LibraryView`, `FileColumnValue`, `ColumnValues.Normalize` | `Features/Libraries` | Bộ máy cột/dạng xem dùng chung (Z2, mục 4). "Trang của site" có một dòng `library_settings` riêng (phiên bản chính/phụ, phê duyệt trang). |
| `Catalog`, `CatalogItem` (danh mục phân cấp) | `Features/Catalogs` | Nền kho thuật ngữ (Phase 6): mở rộng bằng cột/bảng con, không bảng song song. |
| `Comment` (@nhắc tên), `Notification`, `IUserNotifier` (SignalR `/hubs/notifications`) | `Features/Comments`, `Infrastructure/Realtime` | Bình luận trang và mục danh sách dùng cùng bảng `comments` (cột `file_id` là id của nút được bình luận). |
| `FileSearchService`, `f_unaccent`, `files.search_vector` | `Infrastructure/Search` | Tìm kiếm thống nhất (Phase 7). |
| `IAuditLogger` (chuỗi băm), `IAuditableRequest`, `AuditBehavior`; `Perm` (`function.action`) | `Infrastructure/Auditing`, `Application/Security` | Nhật ký và quyền chức năng cho mọi thao tác BlueSite; `ResourceType` thêm `Site`, `Page`, `List`, `ListItem`. |
| `ISettingsService` (`system_settings`) | `Infrastructure/Settings` | Cài đặt tenant của BlueSite (bật/tắt, chính sách tạo site, bình luận, miền nhúng…), đọc qua một chỗ. |
| `IEmailSender`, Hangfire (API enqueue, Worker chạy) | `Infrastructure/Email`, `Jobs` | Hẹn giờ xuất bản, thư tóm tắt tin, tổng hợp lượt xem, quy tắc danh sách. |
| Web: `AppShell`, `MainLayout`, `navigation.ts`, `routes.tsx`, `locales/vi*.json`, TanStack Query, AntD | `web/src` | Cửa vào `/sites/...` trong cùng ứng dụng; chuỗi BlueSite ở `vi.sites.json` + `en.sites.json`. |

Không có bộ lọc HTML trong kho trước BlueSite (chỉ có `FileNameSanitizer`): BlueSite thêm `IContentSanitizer` (mục 9).

Không có công tắc tính năng nào trước BlueSite ngoài `system_settings`: giấy phép BlueSite (Z4) là một khoá trong đó.

## 3. Bảng `spaces` là bản chiếu — hệ quả cho BlueSite

`PermissionProjection.ProjectAsync` xoá rồi dựng lại các dòng `spaces`, `libraries`, `securables` của một workspace mỗi khi có thay đổi
thành viên/cây. Vì vậy:

1. `site.sites.space_id` trỏ khoá ngoại tới **`workspaces.id`** (nguồn ghi, cùng id với Space), không tới `spaces.id` (bị xoá/chèn lại).
2. Nút do BlueSite tạo (`Page`, `List`, `ListItem`, và nút `Library` "Trang của site") **không** do bộ chiếu sở hữu: bộ chiếu bỏ qua chúng
   khi xoá/dựng lại nút của workspace và khi tính "scope đã mất". Đường dẫn ltree của chúng bắt đầu bằng id workspace (không đổi) nên
   vẫn đúng sau mỗi lần chiếu. Phép thử: `SiteTests.Projection_keeps_site_nodes`.
3. Kênh đồng bộ desktop (`SyncAccess`) chỉ nạp nút thư mục/tệp — danh sách 1 triệu mục không đi vào cây đồng bộ.

## 4. Z2 — bộ máy lược đồ cột và dạng xem dùng chung

**Quyết định:** dùng lại chính bảng `library_columns` và `library_views` làm bộ máy chung (không tạo `schema.columns` song song), mở rộng
bằng migration **chỉ thêm cột**:

- `library_columns`: `owner_kind` (`library` mặc định | `list` | `content_type`), `format` (jsonb, định dạng cột khai báo), `is_indexed`,
  `title_translations` (jsonb), `formula`, `result_type`, `lookup_list_id`, `lookup_column`, `lookup_extra` (jsonb), `lookup_delete`
  (`restrict`|`cascade`), `term_set_id`, `multi`, `currency`, `description`. `library_id` giữ tên cũ, nghĩa là **id vùng chứa** (thư viện hoặc danh sách).
- `ColumnType` thêm `Currency`, `Image`, `Lookup`, `Calculated`, `Term`, `Rating` (lưu chuỗi snake_case như các enum khác; dữ liệu cũ không đổi).
- `library_views`: `kind` (`list` mặc định | `compact` | `gallery` | `board` | `calendar`), `board_column`, `calendar_start`, `calendar_end`,
  `card` (jsonb), `totals` (jsonb), `group_by2`, `format` (jsonb, định dạng dạng xem).
- Một luật kiểm giá trị cho cả hai lối: `ColumnValues.Normalize` (thư viện) được dùng nguyên cho mục danh sách; kiểu mới thêm nhánh vào chính
  hàm này. Phép thử hồi quy: mọi phép thử `LibraryTests` cũ chạy xanh sau khi tổng quát hoá.

**Lý do:** đổi tên/tách bảng sẽ phải viết lại mọi truy vấn thư viện đang chạy và chuyển dữ liệu; thêm cột không phá gì, và bảo đảm bài học 14.7
("hai lối tới cùng một luật").

## 5. Z3 — hiệu năng quyền trên danh sách 1.000.000 mục

Phép đo: `tests/load/bluesite/z3-list-permissions.sql`, PostgreSQL 16 (Docker, `shared_buffers=1GB`), 1 danh sách, 1.000.000 mục,
1 % (10.000) mục có quyền riêng (một nửa cấp cho một trong 50 nhóm của người xem, một nửa cho nhóm khác), người xem thuộc 50 nhóm,
cắt quyền bằng đúng truy vấn con của `AccessFilter` (`securables.acl_scope_id IN scope_grants của principal`). Đo ngày 29/11/2026, 30 lần/truy vấn.

| Truy vấn (100 dòng, đã cắt quyền) | A. `values jsonb` + chỉ mục biểu thức | B. bảng giá trị theo kiểu |
|---|---|---|
| lọc `status = Active`, sắp `due` giảm dần | p50 1,7 ms · **p95 2,7 ms** | p50 1.802 ms · p95 2.015 ms |
| lọc `priority > 90`, sắp `priority` | p50 59,5 ms · **p95 70,2 ms** | p50 1.663 ms · p95 2.666 ms |
| trang 50 bằng OFFSET 4900 | p50 1.400 ms · p95 1.748 ms | — |
| trang 50 bằng **keyset** (sau dòng cuối trang trước) | p50 73,9 ms · **p95 98,9 ms** | — |
| dạng xem mặc định không lọc, sắp `due` | p50 33,2 ms · p95 60,6 ms | — |
| nhóm theo `status` (đếm) + lọc khoảng ngày | p50 253 ms · p95 281 ms | — |
| đếm tổng có lọc | p50 352 ms · p95 411 ms | — |
| Dung lượng | 388 MB | 976 MB (thêm vào 388 MB) |

**Quyết định:**
- Giá trị cột của mục danh sách lưu ở **`lists.list_items.values` (jsonb)**; cột bật "đánh chỉ mục" có **chỉ mục biểu thức riêng phần**
  `ON lists.list_items ((values->>'key') …) WHERE list_id = …` (kiểu số/ngày ép kiểu trong biểu thức), tạo/xoá cùng lúc bật/tắt cột.
- Dạng xem phân trang **keyset** (thẻ `cursor` mã hoá giá trị sắp xếp của dòng cuối + id), OFFSET chỉ dùng cho vài trang đầu.
- Thứ tự sắp luôn kết thúc bằng `id` (khoá duy nhất); ô trống xếp cuối khi sắp giảm dần (`NULLS LAST`).
- Đếm (`total`) chạy trên cùng tập dòng đã cắt quyền (bài học 14.4); p95 ~0,4 s chấp nhận được vì không chặn hiển thị 100 dòng (tải song song).
- Cắt quyền giữ một nguồn sự thật: `securables.acl_scope_id` (không chép `acl_scope_id` sang `list_items` — ngắt kế thừa vẫn là một câu UPDATE ltree).

## 6. Z4 — giấy phép (`IProductEntitlements`)

- `IProductEntitlements.HasSitesAsync(userId)` là **chỗ đọc duy nhất**. Cài đặt hiện tại đọc tham số hệ thống `bluesite.enabled`
  (mặc định **tắt**: máy chủ BlueDrive đang chạy không đổi gì khi nâng cấp) và `bluesite.licensed_group_ids` (rỗng = mọi người dùng nội bộ
  của tổ chức; khách ngoài không bao giờ có). Khi chuyển BlueID: đọc claim `lic` chứa `site` — chỉ đổi lớp cài đặt.
- Mọi controller BlueSite mang `[RequiresProduct(Products.Sites)]`: không có giấy phép → **404** (không lộ tính năng). Web đọc
  `GET /api/v1/me/entitlements` để ẩn cửa vào `/sites`.
- Phép thử: `SiteEntitlementTests` (tắt → 404 ở mọi endpoint BlueSite, menu không có; bật → chạy; người ngoài nhóm có giấy phép → 404).

## 7. Z6 — tenant SharePoint thử nghiệm

Kiểm ngày 29/11/2026: chủ sản phẩm **chưa chỉ định site thử nghiệm** trong kho và phiên làm việc này không có trình duyệt đã đăng nhập vào
tenant Microsoft 365 thử nghiệm. Theo mục 3 bước 4, mọi dòng đối chiếu ghi **"chỉ đối chiếu theo tài liệu"** cho tới khi có site thử nghiệm;
không đoán hành vi. Không ghi thông tin đăng nhập nào.

## 8. Quyền nguyên tử mới (bit còn trống)

| Bit | Tên | Ý nghĩa | Có trong cấp |
|---|---|---|---|
| 40 | `AddAndCustomizePages` | Tạo, sửa, xuất bản trang và tin; thêm khối | Chủ sở hữu, Quản lý nội dung, Chỉnh sửa (Thiết kế) |
| 41 | `ManageSiteDesign` | Điều hướng, chủ đề, đầu/chân trang, logo | Chủ sở hữu, Quản lý nội dung |
| 42 | `ManageLists` | Tạo/xoá danh sách, sửa cột, dạng xem, quy tắc, biểu mẫu | Chủ sở hữu, Quản lý nội dung, Chỉnh sửa |
| 43 | `ManageHub` | Đăng ký/gắn hub, điều hướng hub | Chủ sở hữu |
| 44 | `ApprovePages` | Duyệt trang trong luồng duyệt trang | Chủ sở hữu, Quản lý nội dung, Duyệt nội dung |
| 45 | `ViewPageAnalytics` | Xem phân tích trang và site | Chủ sở hữu, Quản lý nội dung, Chỉnh sửa |

`AccessRights.Writes` thêm 40–44 (Space khoá/lưu trữ thì mất). Vai trò hệ thống giới hạn qua `doc.edit` (40–42), `doc.approve` (44),
`doc.share`+`doc.edit` (43) như các quyền ghi khác; `ViewPageAnalytics` đi cùng quyền đọc.
Đối chiếu tên cấp SharePoint (Toàn quyền / Thiết kế / Sửa / Đóng góp / Đọc / Chỉ xem / Phê duyệt / Quản lý cấu trúc phân cấp) ở S-105.

## 9. Thư viện thêm vào (kiểm giấy phép thương mại hoá)

| Thư viện | Dùng cho | Giấy phép |
|---|---|---|
| `HtmlSanitizer` (Ganss.Xss) + `AngleSharp` | Lọc HTML khối Văn bản, tên/mô tả, SVG — danh sách trắng thẻ/thuộc tính/giao thức URL | MIT / MIT |
| `Markdig` | Khối Markdown → HTML (rồi lọc bằng `IContentSanitizer`) | BSD-2-Clause |
| `@tiptap/react`, `@tiptap/starter-kit`, `@tiptap/extension-*` (lõi) | Soạn văn bản giàu định dạng trong khối Văn bản (không có trình soạn sẵn trong kho) | MIT |
| `highlight.js` | Tô màu cú pháp khối Mã nguồn | BSD-3-Clause |

Không dùng gói trả phí/"Pro" nào của TipTap.

## 10. Phép thử sửa / bỏ do đổi hướng

(Chưa có phép thử nào bị bỏ. Mỗi lần sửa/bỏ ghi: tên phép thử, yêu cầu HSMT nó kiểm, lý do, commit.)

## 11. Quyết định Z7 — soạn trang đồng thời

**Khoá khi sửa + hiện người đang sửa** (phương án đặc tả đề xuất), quyết định ngày 29/11/2026 theo đề xuất của đặc tả vì phiên làm việc
được yêu cầu chạy liên tục không dừng để hỏi; chủ sản phẩm đổi được sau. Cách làm: mở chế độ sửa lấy khoá `checked_out_by/at`
(một câu UPDATE có điều kiện → đúng một người thắng khi hai người cùng mở); khoá tự hết sau 30 phút không tự lưu; người khác thấy "X
đang sửa"; người có `ManageSiteDesign`/`CheckOutOverride` mở khoá. **Phase 11 (soạn chung thời gian thực) không làm** cho tới khi chủ sản phẩm chọn.

## 12. Quyết định Phase 1

- **Ngôn ngữ giao diện**: chuỗi BlueSite viết tiếng Anh trước (`web/src/locales/en.sites.json`, nguồn `web/scripts/sites-locales.py` sinh cả `vi.sites.json`;
  `npm run lint` kiểm hai tệp đủ khoá như nhau). Người dùng đổi ngôn ngữ ở menu tài khoản (lưu trong trình duyệt). Mặc định vẫn là tiếng Việt để
  màn hình BlueDrive hiện có không đổi; ở chế độ tiếng Anh, màn hình BlueDrive chưa dịch hiện tiếng Việt (dịch BlueDrive là việc riêng).
- **Xoá site** = Space vào thùng rác (93 ngày như SharePoint [R]) và `site.sites.deleted_at` được đặt; khôi phục/xoá Space ở trang thùng rác Space
  của BlueDrive cũng cập nhật `deleted_at` (một nguồn trạng thái: workspace; `deleted_at` chỉ là bản chép đồng bộ trong cùng thao tác). Địa chỉ của
  site đã xoá **vẫn được giữ** tới khi xoá vĩnh viễn (như SharePoint), nên chỉ mục duy nhất `(tenant_id, url_alias)` không có điều kiện `deleted_at`.
- **Lượt vào site** ("Site hay vào") lưu ở `recent_items` (action `site_visit`), không làm bảng mới; danh sách "Gần đây" của Drive bỏ qua action này.
- **Site công khai** = cấp "Chỉ xem" cho principal "Mọi người trong đơn vị" ở gốc Space (khách ngoài không thuộc principal này); đổi riêng tư thì thu lại.
- **Khoá site**: `ReadOnly` và `NoAccess` đọc trong `SpaceState` (một chỗ cho bộ tính quyền và bộ tham chiếu); bảng `sites` thuộc danh sách bảng
  làm mới bộ đệm quyết định (`PermissionGeneration`), và bộ chặn câu ghi giờ nhận cả tên bảng có schema (`site.sites`).
- **Quyền chức năng** mới: `site.upload` (tạo site, mặc định cho vai trò Chỉnh sửa) và `site.admin` (trung tâm quản trị site). Quyền mới của một
  bản phát hành được cấp một lần cho vai trò hệ thống có nó trong mặc định (`ReferenceDataSeeder`); quản trị viên bỏ đi thì giữ nguyên lựa chọn đó.
- Migration `BlueSiteSites` chỉ thêm schema `site` và bảng mới; đã chạy trên bản sao CSDL dev đang có dữ liệu (sao lưu trước, API khoẻ sau nâng cấp).

## 13. Quyết định Phase 2 (trang, khối nội dung)

- **Một lối ghi**: mọi thay đổi trang đi qua `IPageStore` (`Features/Pages/PageStore.cs`): kiểm + lọc nội dung, phiên bản, xuất bản (ngay / hẹn giờ /
  sau duyệt), khoá sửa, xoá, sao chép, chi tiết. Trang là nút `securables` (kind `page`) con của thư viện "Trang của site"; trang chưa xuất bản dùng
  **đúng luật** "tệp chỉ có bản nháp" (`Restrictions.FactsAsync`) ở bộ tính quyền, bộ tham chiếu và lọc danh sách trong SQL.
- **Phiên bản**: tạo trang = 0.1; tự lưu chỉ ghi bản làm việc (không phiên bản); "Lưu bản nháp" = phiên bản phụ; xuất bản = phiên bản chính
  (người đọc thấy `published_version_id`); khôi phục = phiên bản phụ mới; so sánh theo từng khối (thêm / bỏ / sửa, chữ trước và sau).
- **Khoá khi sửa (Z7)**: `UPDATE … WHERE checked_out_by IS NULL OR = tôi OR checked_out_at < now-5 phút` — đúng một người thắng; trình soạn gửi
  nhịp 60 s; người có `ManageSiteDesign`/`CheckOutOverride` mở khoá. 5 phút theo tài liệu [P] ("times out after 5 minutes of inactivity").
- **Duyệt trang**: bật bằng `library_settings.content_approval` của thư viện Trang (một bước) hoặc luồng nhiều bước của site (`sites.page_approval_flow`).
  Người duyệt của bước trống = ai có `ApprovePages` trên trang; quyền này đi cùng chức năng `doc.approve` của vai trò hệ thống (mô hình vai trò
  của BlueDrive: chủ site có vai trò *Chỉnh sửa* không tự duyệt được). Hai người duyệt cùng lúc: khoá lạc quan `xmin` → một quyết định.
- **Hẹn giờ** luôn dùng được (SharePoint cần bật trong thư viện Trang); job Worker `bluesite-scheduled-pages` chạy mỗi phút.
- **Nội dung**: JSON chuẩn tắc `schemaVersion = 1`, bộ chuyển đổi từ phiên bản 0 có phép thử; lược đồ thuộc tính từng khối là JSON Schema (tập
  con tự viết `JsonSchemaLite`), sổ đăng ký máy chủ `WebPartRegistry` ↔ trình duyệt `web/src/features/pages/webparts/registry.tsx` (phép thử khớp khoá).
- **Lọc nội dung**: `IContentSanitizer` (HtmlSanitizer + Markdig, Markdown tắt HTML thô) khi lưu **và** khi trả cho người đọc; khối Nhúng chỉ giữ
  `src` https thuộc `bluesite.embed_hosts`, iframe `sandbox`; tiêu đề/chú thích là văn bản thuần. Bộ mẫu XSS: `PageContentTests`.
- **Ảnh/tệp trong trang**: người đọc nhận địa chỉ ngắn hạn (vé nội dung) cho mọi tệp trang dùng mà họ mở được; tệp họ không mở được không có địa chỉ.
- **Bình luận trang** dùng bảng `comments` (cột `file_id` = id trang); người có quyền đọc bình luận và thích được (như SharePoint), tắt theo tenant
  (`bluesite.page_comments`) và theo trang. **Lượt xem** ghi `analytics.page_views` (phân vùng theo tháng, phân vùng mặc định); tenant tắt ghi
  tên người xem bằng `bluesite.track_viewers`.
- **Thư viện ngoài**: HtmlSanitizer 11.0.74 (MIT), Markdig 1.6.0 (BSD-2), TipTap 3.x lõi (MIT), highlight.js 11 (BSD-3) — như mục 9.
- **Hiệu năng quyền**: `SpaceState.LoadAsync` đọc trạng thái Space và khoá site trong **một** truy vấn (mỗi quyết định chưa có trong bộ đệm gọi nó).
- **Hạ tầng phép thử**: HttpClient của integration test chờ tối đa 5 phút (dựng lại toàn bộ mô hình quyền đã sát 100 s mặc định ngay ở bản trước BlueSite; tối ưu bộ chiếu toàn phần để ở Phase 12 — hiệu năng). Token admin dùng chung trong integration test được đăng nhập lại sau 10 phút (token sống 15 phút, cả bộ chạy lâu hơn).
