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

- `PageTests.Editing_is_locked_to_one_person_and_the_lock_can_be_lifted` (06/12/2026) — không kiểm yêu cầu HSMT; kiểm lựa chọn Z7 "khoá khi
  sửa". Chủ sản phẩm chọn Phase 11 (soạn chung): thay bằng `PageTests.Editors_edit_a_page_together_through_the_live_session` (mục 56).
- `TenantTests` (phần B7d "khóa theo tổ chức", 06/12/2026) — không kiểm yêu cầu HSMT; kỳ vọng phiên bản tệp có `WrappedKey` `t1:…` đổi thành `c1:<tổ chức>` vì
  phiên bản tệp giờ lưu theo khối (mục 57); ý của phép thử giữ nguyên: tiền tố theo tổ chức, khóa theo tổ chức, quên khóa tổ chức → không đọc được.

## 11. Quyết định Z7 — soạn trang đồng thời

**Khoá khi sửa + hiện người đang sửa** (phương án đặc tả đề xuất), quyết định ngày 29/11/2026 theo đề xuất của đặc tả vì phiên làm việc
được yêu cầu chạy liên tục không dừng để hỏi; chủ sản phẩm đổi được sau. Cách làm: mở chế độ sửa lấy khoá `checked_out_by/at`
(một câu UPDATE có điều kiện → đúng một người thắng khi hai người cùng mở); khoá tự hết sau 30 phút không tự lưu; người khác thấy "X
đang sửa"; người có `ManageSiteDesign`/`CheckOutOverride` mở khoá. **Đổi ngày 06/12/2026**: chủ sản phẩm chọn Phase 11 — soạn chung thời gian thực thay cho khoá khi sửa (mục 56).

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

## 14. Quyết định Phase 3 (danh sách, bộ máy cột dùng chung)

- **Lưu trữ** (theo Z2, Z3): `lists.lists`, `lists.list_items` (`values` jsonb theo mã cột, `published_values` cho phê duyệt, `number` = ID của
  SharePoint, không dùng lại), `list_item_versions`, `attachments`, `rules`, `forms`, `rule_firings`. Cột và dạng xem nằm ở `library_columns` /
  `library_views` (`owner_kind = list`, `library_id` = id danh sách); migration chỉ **thêm** cột, giá trị mặc định cho dòng thư viện cũ là
  `owner_kind = library`, `kind = list`, `lookup_delete = restrict`. Luật kiểm giá trị dùng chung `ColumnValues.Normalize` (thêm nhánh Tiền tệ,
  Đánh giá, Ảnh, Tra cứu, Thuật ngữ, nhiều giá trị) — phép thử thư viện cũ chạy nguyên.
- **Một lối ghi**: `ListItemStore` cho tạo, sửa, sửa hàng loạt (≤ 500, tất cả hoặc không), nhập, xoá, khôi phục, khôi phục phiên bản và biểu mẫu
  chia sẻ. Mỗi mục là nút `list_item` của cây quyền dưới nút `list` (cha là gốc Space của site). Duy nhất: khoá tư vấn theo (danh sách, cột)
  trong giao dịch + so sánh không phân biệt hoa thường; cột duy nhất luôn được đánh chỉ mục (như SharePoint).
- **Công thức**: bộ máy tự viết (`Features/Lists/Formulas`, hàm ở `bluesite-ham-cong-thuc.md`); cột tính toán tính khi lưu mục theo thứ tự phụ
  thuộc (chặn vòng), đổi công thức thì tính lại mọi mục theo trang 500; kiểm hợp lệ cột chạy khi giá trị cột đổi, kiểm hợp lệ mục mỗi lần lưu.
  Ngày lưu UTC, công thức thấy giờ địa phương của site.
- **Truy vấn dạng xem** (`ListQuery`, SQL tham số hoá; mã cột phải khớp `^[a-z0-9_]{1,64}$` trước khi vào câu SQL):
  - chỉ mục biểu thức riêng phần `((values->>'k')[::numeric] NULLS FIRST, id) WHERE list_id = … AND deleted_at IS NULL` (mảng: GIN), tối đa 20 cột/danh sách;
  - thứ tự: ô trống **đầu** khi tăng, **cuối** khi giảm (như SharePoint), `id` cùng chiều — đúng thứ tự của chỉ mục đọc xuôi/ngược;
  - con trỏ keyset so sánh theo hàng `(expr, id) > (v, id)` chia đoạn rỗng/không rỗng (không dùng `OR`); OFFSET chỉ cho dạng xem nhóm;
  - cắt quyền: khi phạm vi ACL của danh sách thấy được, chỉ loại các mục có ACL riêng mà người xem không thấy (anti-join trên chỉ mục riêng phần
    `securables(parent_id) WHERE has_unique_acl`); nếu không (quyền chỉ cấp trên riêng danh sách) kiểm từng mục như `AccessFilter`;
  - "chỉ đọc mục của mình", phê duyệt (người đọc thấy `published_values`), xoá mềm — cùng câu SQL;
  - đếm tổng dừng ở 5.000 (`TotalIsLowerBound` → giao diện ghi "5.000+"); đếm nhóm đọc tối đa 100.000 mục (`GroupsAreLowerBounds`); trong nhóm
    không sắp thì theo `id` (v7 = thứ tự tạo) để chỉ mục cột nhóm cho sẵn thứ tự.
- **Số đo nghiệm thu** (`tests/load/bluesite/lists-1m-seed.sql` + `lists-1m-bench.py`, 30/30 lần, PostgreSQL 16 Docker trên máy dev đang chạy
  các stack khác, đo ở máy khách HTTP gồm API + bộ quyền + SQL; 1.000.000 mục, 1 % có ACL riêng bị ẩn), ngày 30/11/2026:

  | Kịch bản (100 dòng) | p50 ms | p95 ms |
  |---|---|---|
  | dạng xem mặc định | 119 | 228 |
  | `status = Active`, sắp `due` giảm | 91 | 172 |
  | `priority > 90`, sắp `priority` | 79 | 112 |
  | `due` trong tháng 11/2026, sắp `due` | 58 | 77 |
  | trang 50 theo con trỏ (sắp `due` giảm) | 51 | 141 |
  | đếm `status = Active` (tải song song, dừng ở 5.000) | 113 | 204 |
  | nhóm theo `status` (đếm nhóm + 100 dòng đầu) | 98 | 122 |

  Đạt mục tiêu đặc tả 8 (p95 < 400 ms). Lần đo này chạy trước bản sửa `IS NOT TRUE` của phép cắt quyền (đã có phép thử chặn).
- **Đo lại ở Phase 12** (30/11/2026, cùng máy và dữ liệu, sau `ANALYZE`, 30/30 lần, kịch bản cuối kiểm 0 dòng bị lộ):

  | Kịch bản (100 dòng) | p50 ms | p95 ms |
  |---|---|---|
  | dạng xem mặc định | 72 | 82 |
  | `status = Active`, sắp `due` giảm | 75 | 88 |
  | `priority > 90`, sắp `priority` | 74 | 86 |
  | `due` trong tháng 11/2026, sắp `due` | 75 | 83 |
  | trang 50 theo con trỏ (sắp `due` giảm) | 76 | 94 |
  | đếm `status = Active` (dừng ở 5.000) | 81 | 99 |
  | nhóm theo `status` (đếm nhóm + 100 dòng đầu) | 147 | 188 |
  | `priority = 0` — đúng 1 % mục có ACL riêng, đều bị ẩn (0 dòng trả về) | 80 | 97 |

  Kịch bản cuối ban đầu mất p95 2,96 s: không sắp xếp nên PostgreSQL đi chỉ mục `(list_id, number)` và đọc cả 1.000.000 mục tìm 100 mục thấy được
  (mọi mục khớp đều bị cắt). Sửa: **không sắp mà có lọc `eq` trên cột có chỉ mục thì đọc chỉ mục (biểu thức, id) của cột đó** — mọi dòng cùng giá trị nên
  thứ tự là theo `id` (v7 = thứ tự tạo, như dạng xem nhóm); phép thử `ListTests.Views_filter_sort_group_total_and_page_with_a_cursor` giữ thứ tự và con trỏ. Lần đo trước khi sửa: trang 50 bằng con trỏ có `OR` p95 2,7 s; đếm nhóm với `EXISTS … OR` 26 s.
- **Quy tắc**: chạy sau khi lưu (thông báo trong ứng dụng; email qua `IEmailSender`, lỗi máy thư không làm hỏng thao tác); người nhận chỉ được báo
  khi mở được mục; "đặt giá trị" chạy trước khi lưu trong cùng phiên bản và không kích hoạt quy tắc lần nữa; "tới ngày" là việc Worker mỗi giờ
  (ngày của site tính theo múi giờ của site, `rule_firings` giữ một lần/mục/quy tắc/ngày); cảnh báo cá nhân chỉ người tạo thấy và sửa.
- **Biểu mẫu**: thứ tự, nhóm, đầu/chân, công thức hiện/ẩn tính ở máy chủ (`form/evaluate`, cùng bộ máy với lúc lưu); cột bắt buộc không được ẩn
  theo điều kiện. **Chia sẻ biểu mẫu**: mã ngẫu nhiên 24 byte trong cài đặt danh sách (chỉ người quản lý danh sách thấy); người có giấy phép
  BlueSite trong tổ chức thêm mục qua liên kết mà không thấy danh sách; tắt là liên kết cũ hết dùng.
- **Định dạng khai báo**: màu là tên trong bảng màu cố định, biểu tượng trong tập cố định; không nhận CSS/HTML người dùng gõ (khác JSON định dạng
  cột của SharePoint — `Khác có chủ ý`).
- **Nhập/xuất**: `.xlsx` (IExcelReader có sẵn) và CSV (RFC 4180, tự nhận dấu phân cách); đoán kiểu Có/Không, Số, Ngày, Liên kết, Lựa chọn (giá trị
  lặp), Văn bản nhiều dòng; dòng lỗi bỏ qua và báo (100 lỗi đầu). Xuất theo đúng truy vấn của màn hình (bộ lọc, tìm, cắt quyền), trần
  100.000 dòng ghi rõ trong tệp; CSV chặn chèn công thức (`'` trước `= + - @`).
- **Đính kèm**: lưu qua `IFileContentService` (mã hoá lúc nghỉ như tài liệu), ≤ 250 MB (như SharePoint), chặn phần mở rộng thực thi và kiểm
  chữ ký tệp; tải về cần quyền Tải xuống trên mục.

## 15. Quyết định Phase 4 (tin tức, nội dung nổi bật, sự kiện, con người)

- **Tin** là trang `is_news` (đã có từ Phase 2); **tin liên kết** là trang `news_kind = link` + `news_link_url`, xuất bản ngay. Xem trước liên kết
  (`ILinkPreviewService`) chạy ở máy chủ với chặn SSRF tại tầng kết nối: phân giải DNS rồi từ chối nếu *bất kỳ* địa chỉ nào là nội bộ
  (loopback, 10/8, 172.16/12, 192.168/16, 169.254/16, 100.64/10, fc00::/7, fe80::/10, IPv4 ánh xạ), không theo chuyển hướng, 5 s, 512 KB, chỉ HTML;
  không lưu ảnh của trang ngoài (trình duyệt người đọc không tải ảnh bên thứ ba). Phép thử `LinkPreviewTests`, `NewsTests.A_news_link…`.
- **Đẩy tin**: `boost_order` + `boost_until` (bắt buộc có hạn), quyền Thêm/sửa trang. **Site tin tức của tổ chức**: cờ `is_org_news_site`, chỉ quản trị
  viên site đặt, có thể nhiều site.
- **Truy vấn tin** (`NewsQuery`): một câu SQL đã cắt quyền (`AccessFilter.Visible` + chỉ trang đã xuất bản + site không xoá/khoá), thứ tự: tin đang
  đẩy (theo thứ tự) → tin site tổ chức (trừ nguồn "site này") → mới nhất. "Tin cho tôi" = site theo dõi + site đã xem 30 ngày + site tin tức tổ chức.
- **Thư tóm tắt tin**: người gửi chỉ chọn được tin mình đọc được; **mỗi người nhận chỉ nhận các tin họ mở được** (không có thì không gửi), tối đa
  2.000 người/lần, nội dung mã hoá HTML ở máy chủ, xem trước trong iframe `sandbox`. Ghi `pages.news_digests`.
- **Nội dung nổi bật**: trang/tin (đã xuất bản), tệp/video (`AccessFilter.Files` — gồm luật tệp chưa duyệt), mục danh sách (đã duyệt, bỏ danh sách
  "chỉ đọc mục của mình" trừ mục của người xem) — mỗi loại một truy vấn đã cắt quyền, gộp và sắp ở máy chủ.
- **Sự kiện**: đọc danh sách mẫu Sự kiện bằng chính truy vấn dạng xem (cắt quyền, phê duyệt). Đăng ký tham dự: `lists.event_registrations`; tệp
  `.ics` theo RFC 5545 (escape `\ ; ,` và xuống dòng).
- **Con người**: thẻ hồ sơ từ danh bạ BlueDrive; **sơ đồ tổ chức** dùng cột mới `users.manager_id` (thêm, không phá), quản trị viên người dùng
  đặt trong biểu mẫu người dùng; chặn vòng quản lý.
- **Hoạt động site**: nhật ký kiểm toán của Space (tạo, tải lên, sửa, bình luận, đổi tên, chuyển) — chỉ hiện đối tượng người xem mở được *bây giờ*.
- **Số liệu nhanh**: đếm chính xác (không chặn 5.000) trên cùng câu SQL đã cắt quyền của danh sách, kèm đếm theo giá trị một cột.
- **Khối mới** (13): Tin tức, Nội dung nổi bật, Sự kiện, Liên kết nhanh, Liên kết, Site, Hoạt động site, Lưu để đọc sau, Đếm ngược, Đồng hồ thế giới,
  Người, Sơ đồ tổ chức, Số liệu nhanh — lược đồ ở `WebPartRegistry`, dữ liệu luôn lấy từ API đã cắt quyền (nội dung trang chỉ lưu tham số).

## 16. Quyết định Phase 5 (hub, trang chủ tổ chức, điều hướng toàn cục)

- **Gắn hub** dùng `site.sites.hub_id` (một hub mỗi site); bảng `site.hub_permissions` (hub, principal) — rỗng = ai mở được hub cũng gắn được.
  Đăng ký/huỷ hub: chỉ quản trị viên site (`site.admin`), tối đa 2.000 hub/tổ chức; huỷ thì gỡ mọi site và hub con, xoá điều hướng hub.
- **Hub lồng**: hub gắn vào hub khác; chặn vòng và quá 3 cấp (tính cả cấp hub con bên dưới). Tin/nội dung nổi bật "từ hub" lấy hub + site + hub con.
- **Điều hướng hub** là `NavigationArea.Hub` trên site hub, sửa bằng trình sửa điều hướng chung; hiện ở thanh trên mọi site của hub (cắt đối tượng).
  **Chủ đề**: site gắn hub dùng chủ đề của hub (như SharePoint).
- **Site trang chủ**: một site truyền thông mỗi tổ chức (chỉ mục duy nhất `is_home_site`), đặt nó thì bỏ site cũ và bật cờ tin tức tổ chức.
  **Điều hướng toàn cục** = `NavigationArea.Global` trên site trang chủ; `GET /global-navigation` cắt theo đối tượng, địa chỉ site trang chủ chỉ trả
  cho người mở được nó; nút ở thanh đầu BlueDrive (người có giấy phép BlueSite).
- **Trang bắt đầu** `/sites`: site hay vào/theo dõi/mọi site, tin cho tôi, tệp gần đây, tạo site; **thư mục site** = "mọi site" lọc hub và loại.

## 17. Quyết định Phase 6 (kho thuật ngữ, kiểu nội dung, đa ngôn ngữ, đối tượng)

- **Kho thuật ngữ** mở rộng `Catalog`/`CatalogItem` (không bảng song song): `taxonomy.term_groups` (người quản lý là principal), tập thuật ngữ = catalog
  có `term_group_id`; thuật ngữ thêm `labels` (jsonb theo ngôn ngữ), `synonyms`, `is_deprecated`, `source_term_id` (dùng lại: bản sao đi theo tên gốc).
  Thuật ngữ ngưng dùng không còn được gán mới (kiểm ở `ListItemStore`) và không hiện ở bộ chọn.
- **Kiểu nội dung** `schema.content_types` (phạm vi tổ chức/hub/site, cha → con, cột jsonb, mẫu tài liệu, `version` / `published_version`),
  `schema.content_type_links` (danh sách hoặc thư viện, phiên bản đã đồng bộ). Gắn → thêm cột vào `library_columns` của vùng chứa; xuất bản phiên bản mới →
  việc Worker `bluesite-content-type-sync` (5 phút) thêm cột mới, cập nhật tên/lựa chọn/bắt buộc; cột khác kiểu ở vùng chứa được giữ nguyên dữ liệu.
- **Điều hướng siêu dữ liệu**: cây thuật ngữ của cột Thuật ngữ/Danh mục đầu tiên; chọn một thuật ngữ lọc cả nhánh (danh sách: phép `in`; thư viện:
  `metadataColumn`/`metadataValues` của truy vấn thư viện).
- **Bản dịch trang**: trang `translation_of_id` cùng slug, khác ngôn ngữ (ngôn ngữ phải được bật ở cài đặt vùng của site); người dịch phải sửa được trang;
  xuất bản lại trang gốc → bản dịch "Đã dịch" thành "Cần cập nhật" và người dịch được báo. Tra theo slug: bản ngôn ngữ của người đọc nếu họ mở được, không
  thì bản gốc.
- **Đối tượng của trang** `pages.audiences` (uuid[]) lọc trong truy vấn Tin và Nội dung nổi bật (tác giả luôn thấy); như SharePoint, đây không phải quyền.

## 18. Quyết định Phase 7 (tìm kiếm thống nhất)

- **Chỉ mục riêng** `search.documents` (SQL thô, không qua EF): một dòng cho mỗi trang/tin đã xuất bản và mỗi mục danh sách, `tokens` tsvector
  (`simple`, tiêu đề trọng số A, nội dung D). Chỉ đánh chỉ mục điều người đọc thấy: bản xuất bản của trang (không bản nháp), giá trị đã duyệt của mục
  (mục chờ duyệt lần đầu chưa tìm được). `PageStore`/`ListItemStore` ghi chỉ mục ngay sau khi lưu; việc đêm `bluesite-search-reindex` (02:30 giờ VN) và
  nút "Lập lại chỉ mục" dựng lại toàn bộ để sửa lệch.
- **Tách từ** `SearchText.Tokens` dùng chung cho chỉ mục và câu tìm: bỏ dấu, chữ thường, bigram cho chữ viết liền (Hán, Kana, Hangul, Thái, Lào,
  Khmer, Myanmar). Không dùng từ điển hình thái của PostgreSQL vì nội dung trộn nhiều ngôn ngữ. Từ cuối của câu tìm là tiền tố (tìm khi đang gõ).
- **Cắt quyền trong cùng câu SQL** với tìm và đếm: nút `securables` của tài liệu có `acl_scope_id` thuộc các grant `ViewItems` của người tìm, hoặc ACL
  riêng không kế thừa, hoặc là chủ sở hữu (cùng luật với `AccessFilter`); thêm đối tượng của trang (không phải quyền, nhưng tin chỉ hiện cho đối tượng)
  và cài đặt "chỉ xem mục của mình" của danh sách. Đếm sau khi cắt, trần 10.000.
- **Tệp** dùng lại `IFileSearchService` sẵn có (đã cắt quyền trong SQL); site và người tìm bằng `f_unaccent` trên bảng gốc. Kết quả nhiều nguồn ghép theo
  điểm xếp hạng của từng nguồn hoặc theo ngày sửa; bộ lọc tinh (loại/site/tác giả) tính trên chỉ mục tài liệu.
- **Giới hạn chi phí (Phase 12, đo bằng k6)**: điểm liên quan chỉ chấm trên tập ứng viên đã cắt quyền — tối đa 1.000 tài liệu khớp ở tiêu đề + 2.000 tài liệu
  khớp bất kỳ — tính một lần mỗi yêu cầu rồi dùng lại cho xếp hạng, tổng (chưa chạm trần = đúng số; chạm trần = "hơn 1.000") và bộ lọc tinh (cận dưới).
  Phạm vi tổ chức của chỉ mục tài liệu chỉ gồm các site người xem tới được (Space mở được hoặc có mục ACL riêng cấp cho họ; đệm 1 phút theo người và tập
  principal). Trên 1.000.000 mục: từ phổ biến 8 s → 0,2–0,5 s, từ hiếm ~0,05 s (một yêu cầu, máy dev).
- **Đánh dấu** `search.bookmarks` (từ khoá so khớp không dấu, khoảng hiển thị, đối tượng); **dọc tùy chỉnh** `search.verticals` (loại kết quả + từ khoá
  bổ sung, phạm vi tổ chức hoặc site) thay cho KQL của SharePoint — đủ cho các dọc thường gặp mà không mở một ngôn ngữ truy vấn mới.

## 19. Quyết định Phase 8 (phân tích)

- **Dữ liệu gốc**: `analytics.page_views` (có sẵn) và `analytics.file_views` (mới, tệp của thư viện site mở trong trình xem), phân vùng theo tháng;
  việc đêm tạo trước phân vùng của 2 tháng tới (tháng hiện tại có thể đã có dòng trong phân vùng mặc định nên không tạo).
- **Số liệu ngày** `daily_site_stats`, `daily_site_hours`, `daily_page_stats`, `daily_file_stats`: việc `bluesite-analytics-daily` (01:15) **xoá và dựng lại**
  3 ngày gần nhất của các site có lượt xem, từ dữ liệu gốc, theo **múi giờ của site** (cài đặt vùng; id Windows đổi sang tên IANA cho PostgreSQL).
  Quản trị viên tính lại N ngày bằng `POST /sites/analytics/recompute`. Báo cáo lấy các ngày trước từ bảng ngày, hôm nay từ dữ liệu gốc (không đếm hai lần).
- **Người xem duy nhất** của cả khoảng (và của từng mục phổ biến) đếm trên dữ liệu gốc — số người xem của các ngày không cộng được.
- **Thời gian đọc**: lượt xem trả về id; trang gửi thời gian tab thực sự hiển thị khi rời trang (`fetch keepalive`), lưu bậc 10 giây; chỉ ghi một lần,
  trong 2 giờ, và lượt xem có tên chỉ do chính người xem ghi.
- **Riêng tư**: `bluesite.track_viewers` = tắt → không ghi `user_id`; "người xem" trả `null` (không biết) thay vì 0.
- **Nội dung phổ biến** được cắt quyền: chỉ nêu tên trang/tệp mà người xem báo cáo mở được (tối đa 10, chọn từ 30 mục đầu).

## 20. Quyết định Phase 9 (trung tâm quản trị site)

- **Chủ sở hữu site** = thành viên Space vai trò `Owner` (chủ chính, `workspaces.owner_id`) hoặc `Manager`, người dùng đang hoạt động. Quản trị viên đổi chủ
  sở hữu: chủ cũ không còn trong danh sách chuyển thành `Editor` (không âm thầm mất quyền).
- **Hoạt động gần nhất** `site.sites.last_activity_at`: việc `bluesite-site-lifecycle` (01:45) lấy max của nhật ký kiểm toán theo Space và lượt xem trang trong 2 ngày
  gần nhất (ngày chỉ tiến lên); null = ngày tạo. Danh sách quản trị đọc cột này nên không phải gộp nhật ký mỗi lần mở.
- **Vòng đời**: site không có chủ → báo những ai có `site.admin` (30 ngày một lần); site không hoạt động `bluesite.inactive_months` tháng → báo chủ;
  `bluesite.inactive_action=read_only` và 30 ngày sau lần báo vẫn không có hoạt động → khoá chỉ đọc (ghi kiểm toán). Trang chủ tổ chức không bị khoá tự động.
- **Chia sẻ ngoài của site** ghi `workspaces.external_sharing`; không cho đặt rộng hơn `share.external` của tổ chức; mức hiệu lực của từng mục vẫn do `SharingPolicy` tính.
- **Báo cáo quản trị dữ liệu** tính trực tiếp trên `share_links`, `acl_entries`, `securables` (không bảng chụp); liên kết "Bất kỳ ai" không hết hạn xếp trước.
- **Rà soát quyền** `site.access_reviews`: ảnh chụp danh sách quyền ở gốc site (jsonb), thông báo cho chủ; chủ (quyền `ManagePermissions`) hoặc quản trị viên xác nhận một lần
  (409 nếu đã kết thúc); quá hạn → `expired` và báo quản trị viên. Mỗi site chỉ một đợt đang chờ.
- **Thư viện tài sản của tổ chức** `site.org_asset_libraries` (tối đa 30, một thư viện một lần): thư viện là nút `securables` kiểu `Library` của site; người dùng chỉ thấy tệp
  mà quyền thư viện cho xem (`AccessFilter.Files`).

## 48. B9b-3 — gỡ thẻ cá nhân `bsa_` và mã quyền `session.*` (2026-12-05)

- **Thẻ cá nhân `bsa_` gỡ**: bảng `site.app_tokens` (migration `RemovePersonalAppTokens`), `/api/v1/app-tokens`, nhánh `bsa_` của
  `AppTokenValidator`. Chương trình tích hợp dùng **ứng dụng của tổ chức đăng ký ở BlueID** (B6: client credentials, vai trò →
  phạm vi). Thẻ `bsa_` cũ trả 401. Trang web *Site → Cho nhà phát triển* thành trang hướng dẫn (các bước, địa chỉ API, bảng vai trò →
  phạm vi). Thẻ khối `bsw_` giữ nguyên (thẻ nội bộ của BlueSite).
  Lý do không giữ: thẻ cá nhân là thông tin đăng nhập dài hạn BlueDrive tự phát, ngoài tầm kiểm soát của BlueID (khoá người ở BlueID
  không chặn được thẻ tới lần đồng bộ kế tiếp); quyết định (a) của kế hoạch chuyển đổi là chỉ BlueID phát thông tin đăng nhập.
- **Mã quyền `session.view`/`session.admin` gỡ** khỏi danh mục chức năng (phiên là của BlueID từ B9b-1). Lần khởi động đầu tiên của bản
  mới, bộ nạp danh mục xoá mã quyền thừa và các dòng `role_permissions` của chúng (cơ chế sẵn có, không cần migration).
- Web: gỡ trang *Phiên đăng nhập* (quản trị `/admin/sessions`, cá nhân `/sessions`), lệnh "Thu hồi toàn bộ phiên" của người dùng; ô
  "Người đang hoạt động (30 phút)" của bảng điều khiển quản trị dẫn tới danh sách người dùng.
- Phép thử: `ExtensibilityTests.Personal_tokens_carry_only_their_scopes_and_sites` → `The_public_API_takes_a_session_with_every_scope_and_no_personal_tokens`
  (giữ kiểm phiên đủ phạm vi, CORS; thêm `/app-tokens` là 404/405, `bsa_` là 401); kiểm "thẻ chỉ tới đúng site" và "thẻ không mở API nội
  bộ" chuyển sang phép thử khối tuỳ chỉnh (thẻ `bsw_`). `BlueIdApplicationTests.BlueSite_personal_tokens_keep_working…` →
  `A_person_s_BlueID_token_reaches_the_public_API`.

## 49. B9c-1 — web chỉ còn đăng nhập BlueID (2026-12-06)

- **Web là BFF thuần**: bỏ chế độ `local` (`identity.ts` chỉ còn đọc địa chỉ danh bạ BlueID), bỏ thẻ trong trình duyệt (store `auth`
  không còn `accessToken`/`refreshToken`, không lưu `localStorage`; bản cũ để lại khoá `bluedrive-auth` → xoá khi khởi động), bỏ làm mới
  thẻ ở axios/tus/SignalR/đọc-thời-gian/trang chia sẻ công khai: mọi lời gọi đi bằng cookie phiên + `X-BlueDrive-Csrf`, 401 → `bffSignIn`.
- **Gỡ trang**: đăng nhập, quên/đặt lại mật khẩu, khách đăng nhập bằng mã, đổi mật khẩu (thường và bắt buộc), cho phép desktop
  (`/connect/authorize` luôn chuyển sang BlueID), mở ONLYOFFICE Desktop bằng vé (`/oo-desktop/open`). `/login` chuyển về `/` (trang chủ tự
  đăng nhập qua BlueID). Trang chia sẻ công khai cần đăng nhập: nút "Đăng nhập" gọi BlueID rồi quay lại đúng liên kết.
- **Quản trị người/nhóm/đơn vị chỉ xem + vai trò** (B3 đã chặn ở API): gỡ biểu mẫu thêm/sửa/xoá người, khoá/mở khoá, đặt lại mật khẩu,
  gán hàng loạt, nhập Excel, biểu mẫu nhóm, biểu mẫu/xoá/kéo thả đơn vị; danh sách khách chỉ xem (mời/gỡ ở BlueID).
- **Lỗi tìm ra**: thông báo "quản lý ở BlueID" và nút vai trò hiện khoá thô `blueid.*` (khoá đúng là `blueId.*`) từ B3; proxy dev của
  Vite chuyển `/files/*` sang API nên mở `/files/:id` trên máy dev là 404 (API không có đường `/files`) — gỡ mục proxy; hộp thoại "Thêm
  thông báo hệ thống" mở lần đầu có trường trống (`setFieldsValue` chạy trước khi Modal `destroyOnHidden` gắn Form) → `initialValues`.
- **ONLYOFFICE Desktop Editors**: BlueDrive Desktop mở thẳng trang soạn thảo web nên không còn trang vé gọi `portal:login`; ứng dụng tự
  gọi `portal:login` (đăng ký vào "Đám mây đã kết nối") khi chạy trong Desktop Editors và đã biết người dùng (`AppShell`).
- **E2E qua BlueID dev** (`e2e/blueid.ts`): `auth.setup.ts` đăng nhập `admin@acme.test` ở BlueID (cần vai trò ứng dụng `Drive.Admin` +
  `Site.Admin` ở BlueID); phép thử nhiều người dùng người mẫu có giấy phép của `acme.test` (`E2E_BLUEID_MEMBERS`), gán đúng một vai trò
  BlueDrive rồi trả lại vai trò cũ, chỉ dọn tệp mang dấu của lượt chạy. Mỗi người một ngữ cảnh trình duyệt; trang và lời gọi API của
  người đó đi qua ngữ cảnh ấy; header CSRF chỉ gắn cho ngữ cảnh API (gắn vào ngữ cảnh trình duyệt thì lọt sang font và `api.js` của
  ONLYOFFICE, CORS chặn và trình soạn thảo không lên). Phép thử bỏ: `realtime.spec` (khoá sau 5 lần sai mật khẩu — của BlueID), "tạo người dùng phải chọn vai
  trò", "thêm đơn vị" (thành kiểm màn hình chỉ xem). Phép thử đổi: desktop đăng nhập = chuyển tới `authorize` của BlueID với PKCE;
  ONLYOFFICE Desktop mở trang soạn thảo web bằng phiên đã đăng nhập. Regex `/ Tên/` (khoảng trắng đầu do tên biểu tượng) của menu ngữ
  cảnh không còn khớp từ khi ẩn tên biểu tượng → `/^Tên/` (hai kiểm `toHaveCount(0)` trước đó đúng một cách vô nghĩa).

## 50. B9c-2 — BlueDrive Desktop chỉ đăng nhập BlueID (2026-12-06)

- `DesktopAuthenticator`: bỏ đổi mã/làm mới thẻ ở máy chủ BlueDrive (`/api/v1/connect/token`). `GET /api/v1/auth/desktop` là bắt buộc;
  máy chủ cũ không có (404) → `SignInRequiredException` "Máy chủ BlueDrive này chưa đăng nhập qua BlueID…" thay vì đăng nhập cục bộ.
- Công cụ đo `BlueDrive.Sync.Perf` (`latency`, `acceptance`): bỏ `--user/--password`; đăng nhập BlueID trong trình duyệt như ứng dụng
  (`Sessions.cs`), mỗi "máy" một thiết bị đăng ký riêng (refresh token xoay vòng không dùng chung); đồng nghiệp của kịch bản nghiệm thu
  là một người BlueID khác, đăng nhập bằng liên kết in ra (mở trong cửa sổ ẩn danh).
- Phép thử: bỏ `Pkce_loopback_sign_in…` (máy chủ tự phát thẻ); PKCE S256 + loopback vẫn kiểm trong `With_BlueID_the_desktop_signs_in…`;
  "state sai bị từ chối" và "làm mới hỏng xoá thẻ" chạy trên BlueID giả; thêm `A_server_without_BlueID_sign_in_is_refused…`.

## 51. B9c-3 — ứng dụng di động chỉ đăng nhập BlueID (2026-12-06)

- Màn hình đăng nhập chỉ còn địa chỉ máy chủ + "Đăng nhập bằng BlueID"; máy chủ không trả `GET /api/v1/auth/mobile` → báo máy chủ chưa
  dùng BlueID. Bỏ đăng nhập mật khẩu, `/auth/refresh`, `/auth/logout`, đổi mật khẩu (màn hình, mục cài đặt, chặn "phải đổi mật khẩu"),
  tên đăng nhập nhớ lần trước. Thẻ lưu bởi bản cũ (không có cấu hình BlueID) → làm mới thất bại có chủ đích, người dùng đăng nhập lại.

## 52. B9d-1 — dữ liệu mẫu theo tổ chức BlueID, compose và cài đặt trỏ BlueID (2026-12-06)

- **Dữ liệu mẫu** (`Seed:Demo=true`, `DemoData`): không còn tạo người `canbo1..5` có mật khẩu. Mỗi tổ chức (tenant BlueID) nhận dữ liệu mẫu
  **một lần**, ngay sau vòng đồng bộ danh bạ (`BlueIdDirectorySync`), khi đã có ≥ 3 người hoạt động được cấp `drive.standard` (lấy tối đa 5
  người đầu theo tên đăng nhập): Drive cá nhân, 2 Space ("Phòng Truyền thông - Tư liệu chung" gắn đơn vị BlueID đầu tiên, "Chiến dịch
  Ngày Dân số…") với vai trò thành viên, tệp mẫu mọi loại, ảnh trong Drive cá nhân của 2 người, site truyền thông `tin-tuc-dan-so`
  (`SiteProvisioner`). Không đổi vai trò/giấy phép của ai (của BlueID). Đánh dấu "đã nạp" = Space chiến dịch tồn tại trong tenant. Chạy
  thật với BlueID dev `acme.test`: 5 người, 2 Space, tệp, site.
- **Compose production**: bỏ `ADMIN_PASSWORD`/`ADMIN_EMAIL`/`DEMO_PASSWORD`; thêm `BLUEID_ISSUER`, `BLUEID_RESOURCE`, `BLUEID_CLIENT_ID`,
  `BLUEID_KEY_ID`, `BLUEID_PLATFORM_TENANT_ID` (bắt buộc), `BLUEID_EVENT_BEARER_TOKEN`; khoá riêng của client gắn chỉ đọc
  (`BLUEID_KEY_FILE`, mặc định `deploy/blueid/client.key.pem`, đã `.gitignore`) vào api và worker. `JWT_SECRET` giữ: còn là khoá dẫn
  xuất của liên kết chia sẻ và địa chỉ ký.
- **Script**: `install.ps1/.sh` nhận issuer, tài nguyên, tenant nền tảng, tệp khoá (thiếu → dừng); `seed.ps1/.sh` chỉ bật `SEED_DEMO`;
  `ci.ps1/.sh` và job compose của GitHub Actions dùng giá trị BlueID giả để kiểm cấu hình.
- Phép thử: `Demo_seed_creates_users…` → `Demo_data_of_a_BlueID_tenant_uses_its_licensed_people…` (một lần mỗi tenant, đủ loại tệp, site,
  tenant chưa có người thì chưa nạp).

## 53. B9d-2 — tài liệu theo BlueID (2026-12-06)

- Hướng dẫn sử dụng (đăng nhập BlueID, khách mời BlueID, ứng dụng di động), quản trị (đơn vị/người/nhóm/khách chỉ xem + vai trò BlueDrive,
  phiên là của BlueID, nghỉ việc → khoá ở BlueID), cài đặt (mục 2a: biến `BLUEID_*`, địa chỉ cần đăng ký ở BlueID; đăng nhập lần đầu =
  người có `Drive.Admin`), kịch bản vận hành thử (người mẫu = 5 người có giấy phép đầu tiên; dòng đăng nhập/mật khẩu/phiên kiểm ở BlueID),
  README di động, `CLAUDE.md`; đặc tả gốc `PROMPT_BlueDrive_ClaudeCode.md` giữ làm lịch sử, thêm ghi chú phần đăng nhập đã thay thế.
- `scripts/test-large-upload.ps1` nhận `-AccessToken` thay cho tên/mật khẩu; thẻ lấy bằng `bluedrive-perf token --server URL` (đăng nhập
  BlueID trong trình duyệt như BlueDrive Desktop, in thẻ truy cập). Ảnh chụp màn hình phiên đăng nhập (đã gỡ) xoá khỏi `docs/images`.

## 54. B9d-3 — công cụ đo tải và đo hiệu năng đăng nhập qua BlueID giả (2026-12-06)

- **BlueID giả dùng chung**: `FakeBlueId` + `FakeBlueIdDirectory` (đúng hợp đồng: discovery, JWKS RSA/EC, thẻ `at+jwt`, token endpoint với
  `private_key_jwt`/PKCE, API danh bạ) chuyển từ phép thử tích hợp sang thư viện `tests/BlueDrive.FakeBlueId` (namespace
  `BlueDrive.Testing.BlueId`); phép thử tích hợp, Benchmarks và máy chủ đo tải cùng dùng.
- **Stack đo tải** (`docker-compose.perf.yml`): dịch vụ `fake-blueid` (`tests/load/fake-blueid`) chạy BlueID giả qua HTTPS với tên
  `id.blue.test` trong mạng (CA tự sinh lúc khởi động; CA và khoá client chia qua volume `blueid_perf` → `BlueId__CaFile`/`KeyFile` của
  api/worker), liệt kê `perf000..perfNNN` trong danh bạ (`perf000` có `Drive.Admin`/`Site.Admin`) để vòng đồng bộ đầy đủ không vô hiệu
  hoá họ. `POST /perf/token?username=` (HTTP, chỉ 127.0.0.1) cấp thẻ như BlueID sau đăng nhập; `GET /perf/as` + `/connect/authorize`
  trả lời ngay cho trình duyệt (T6 đăng nhập qua BFF như người thật). Ảnh không bao giờ dùng cho production.
- **k6** (`lib.js` và các kịch bản): lấy thẻ ở BlueID giả rồi gọi `/auth/me` (lời gọi đầu tạo người), làm mới bằng thẻ mới trước khi hết
  hạn; T3 đo "lời gọi đầu tiên của ngày" thay cho `POST /auth/login`. **PerfSeed**: chờ danh bạ đưa người perf vào, gán đúng một vai trò
  BlueDrive cho mỗi người, chạy trong tenant đo tải (`FixedTenant`); trước đó công cụ đã hỏng từ B9b-2 (dùng `PasswordService`).
  **Benchmarks** (`PerfHost`): cấu hình BlueID giả như `ApiFactory`, người mẫu đăng nhập bằng thẻ, nhóm mẫu từ danh bạ giả.
- `scripts/perf-up.ps1` sinh `.env.perf` với `BLUEID_*` của BlueID giả, cổng `PERF_ID_PORT`/`PERF_ID_TLS_PORT`; `tests/load/run.ps1`
  truyền `PERF_ID_URL`, thẻ quản trị lấy của `perf000`. Báo cáo đo tải ghi chú số liệu cũ đo trước thay đổi.
- `docs/attt-742.md` mục 1–2 (xác thực, phiên) viết lại theo BlueID.
- **Chạy thử thật** (stack tối giản postgres + fake-blueid + api + worker): API tin CA giả, lấy JWKS, chấp nhận thẻ; vòng danh bạ đưa người
  perf vào; PerfSeed chạy trọn; chuỗi băm nhật ký `verify` toàn vẹn; k6 T1 30 giây đạt mọi ngưỡng (0 % lỗi). Lỗi tìm ra và sửa:
  compose dựng image API thiếu secret `nuget_token` (gói BlueID từ GitHub Packages — `install`/`perf-up` với `--build` hỏng) → thêm
  `secrets` build lấy `GITHUB_PACKAGES_TOKEN`; `.dockerignore` loại `tests/` → mở cho BlueID giả; BlueID giả sinh khoá/CA mới mỗi lần khởi
  động (API giữ CA/JWKS cũ → 401) → lưu khoá, chứng chỉ trong volume, api chờ healthcheck (`ca.crt` ghi sau cùng); `DirectorySyncMinutes=0`
  làm vòng danh bạ không chạy lúc khởi động → bỏ; vai trò "Quản trị" của perf001–003 bị gỡ ở mỗi lần dùng thẻ (theo `Drive.Admin`) → BlueID
  giả cấp `Drive.Admin` cho perf000–003; PerfSeed ghi nhật ký thiếu `tenant_id` và theo chuỗi chung (từ B7b mỗi tenant một chuỗi) → sửa
  khoá, `prev_hash`, cột; PerfSeed chưa từng dựng mô hình quyền mới (thư mục trong Space trả 404) → gọi
  `POST /admin/permission-model/rebuild` ở cuối.

## 21. Quyết định Phase 10 (khả năng mở rộng)

- **Gói khối** = manifest (id dạng tên miền ngược, phiên bản a.b.c, phạm vi, thuộc tính phẳng text/number/boolean, chiều cao) + **một** tài liệu HTML tự chứa
  (≤ 2 MB) lưu trong `site.custom_web_parts`, mỗi (id, phiên bản) một dòng; trình soạn dùng phiên bản được duyệt mới nhất. Không chạy mã của gói trên máy chủ.
- **Cách ly**: iframe `sandbox="allow-scripts allow-forms allow-popups"` (không `allow-same-origin`) và CSP `sandbox …` trên chính phản hồi → nguồn gốc mờ ("null"):
  không đọc cookie, localStorage hay DOM của BlueSite dù cùng tên miền. Địa chỉ khung ký HMAC, hết hạn 1 giờ (HTML của gói không công khai).
- **Thẻ khối** `bsw_` tự chứa (HMAC, khoá suy ra từ khoá máy chủ): người dùng, gói, site, phạm vi, hạn 10 phút; mỗi lần dùng kiểm gói còn được duyệt.
  Trang chỉ trả lời tin nhắn đến từ đúng `contentWindow` của khung với nguồn gốc `"null"` (khung chuyển đi nơi khác thì không nhận thẻ).
- **Thẻ cá nhân** `bsa_` (băm SHA-256 lưu `site.app_tokens`, hiện một lần, phạm vi + giới hạn site, ≤ 365 ngày, ≤ 20 thẻ hiệu lực). Scheme `BlueSiteApp` chỉ được
  khai báo trên `PublicApiControllerBase`; chính sách mặc định của mọi API khác vẫn chỉ nhận JWT phiên → thẻ không vượt sang API nội bộ.
- **API công khai** `/api/v1/public` gọi lại đúng các truy vấn MediatR của giao diện (cùng kiểm quyền, cùng cắt quyền); giới hạn site của thẻ trả 404.
  Kiểm giấy phép BlueSite ở bộ lọc phạm vi (bộ lọc `RequiresProduct` chạy trước khi scheme thẻ xác thực).
- **Webhook** `lists.webhooks`: tạo cần quyền quản lý danh sách và bắt tay `validationToken`; sự kiện từ `ListItemStore` (thêm/sửa/duyệt/xoá/khôi phục) → mỗi
  đăng ký một việc Hangfire; khoá HMAC suy ra từ id đăng ký (không lưu). HTTP đi qua client `bluesite-webhooks`: chặn địa chỉ nội bộ lúc kết nối, không theo
  chuyển hướng, đọc tối đa 64 KB.


## 22. Quyết định Phase 12 (truy cập bằng bàn phím và trình đọc màn hình)

- **Tên biểu tượng AntD**: `@ant-design/icons` luôn gắn `role="img" aria-label="<tên biểu tượng>"`, nên nút "Tải lên" được đọc thành "upload Tải lên".
  `web/src/a11y/iconNames.ts` (gọi một lần ở `main.tsx`, theo dõi DOM bằng `MutationObserver`) đặt `aria-hidden` cho biểu tượng còn mang tên mặc định
  khi điều khiển chứa nó đã có tên khác, hoặc khi nó đứng riêng làm trang trí. Không đụng tới biểu tượng có `aria-label` riêng, cũng không đụng tới
  biểu tượng là tên duy nhất của nút chỉ có biểu tượng (nút không tên còn tệ hơn tên tiếng Anh). Chọn cách này thay vì sửa hàng trăm chỗ dùng biểu tượng.
- **Ngăn thuộc tính của trình soạn** là Drawer không che trang (`mask={false}`) nên đặt `autoFocus={false}`: Tab tới một khối sẽ chọn khối đó và mở ngăn,
  nhưng con trỏ ở lại khối. Nút "Thuộc tính" đưa con trỏ vào ô đầu của ngăn; Escape trong ngăn trả con trỏ về khối mà không mở lại ngăn.
- **Bộ chọn khối / phần** là Popover: tự đưa con trỏ vào ô tìm (hoặc bố cục đầu) sau khi hiện (`autoFocus` chạy trước khi Popover hiện nên không
  dùng được), Escape đóng và trả con trỏ về nút "+". Bộ lọc không phân biệt dấu (`normalizeText`).
- Đầu site: logo lặp link của tên site được bỏ khỏi thứ tự Tab và cây truy cập khi tên site hiện; nút biểu tượng "Lượt dùng site" / "Cài đặt site" là
  link (một điểm Tab), không phải nút trong link; vùng nội dung site là `div` vì khung ứng dụng đã có `<main>`.

## 23. Chuyển sang BlueID và nhiều khách hàng (quyết định 2026-11-30, kế hoạch: `docs/chuyen-sang-blueid.md`)

- **BlueID là nơi đăng nhập và danh bạ duy nhất** cho web, SignalR, desktop đồng bộ, ONLYOFFICE desktop, di động và API công khai
  BlueSite (hợp đồng 1.18, gói `BlueID.AspNetCore` 1.18.1). Đăng nhập tự làm (JWT tự phát, mật khẩu, phiên, khách OTP, máy chủ OAuth
  của desktop, thẻ `bsa_`) bị gỡ hẳn ở bước cuối; cờ chạy song song chỉ tồn tại trong lúc chuyển.
- **(a) Không giữ dữ liệu cũ**, kể cả trên bluedrive.bluestar.com.vn: không có bước chuyển người dùng; migration gỡ bảng đăng nhập cũ;
  dữ liệu gắn với người cũ làm mới; dữ liệu mẫu dựng lại trên `bluemail.test` và `acme.test`. Trước khi đẩy lên máy thử nghiệm:
  `scripts/backup-now` một lần, ghi tên bản sao lưu, rồi mới xoá CSDL — hỏi chủ sản phẩm trước.
- **(b) Nhiều khách hàng ngay trong đợt này**, thứ tự: đăng nhập BlueID với một tenant cấu hình → cách ly dữ liệu toàn phần lõi → mở
  nhiều tenant (tenant chỉ lấy từ `tid` của thẻ). Không phát hành giữa chừng.
- **Mô hình như Microsoft 365**: hạ tầng dùng chung, cách ly logic: `tenant_id NOT NULL` trên mọi bảng nghiệp vụ, bộ lọc toàn cục EF
  Core, chỉ mục duy nhất có `tenant_id` (ngoại lệ toàn hệ thống ghi rõ: mã liên kết chia sẻ, vé nội dung, khoá tài liệu ONLYOFFICE, mã
  thiết bị đồng bộ, `jti` sự kiện, `sid` phiên BFF — tra theo các mã này vẫn kiểm tenant), SQL viết tay lọc `tenant_id` (phép thử quét
  mã), cài đặt tách nền tảng/tenant, kho tệp theo tiền tố tenant với khoá tenant bọc bằng khoá chủ, hạn mức theo tenant, SignalR theo
  tenant, mỗi việc nền chạy trong ngữ cảnh một tenant, quản trị nền tảng tách khỏi quản trị tenant.
- **Không giả định mọi tenant chung một CSDL/kho**: chuỗi kết nối, kho tệp, khoá chọn theo tenant qua `ITenantStore` (một chỗ duy nhất),
  để sau này tách tenant lớn sang CSDL/kho riêng mà không sửa mã nghiệp vụ. Giai đoạn này mọi tenant dùng chung một CSDL và một kho.
- **Để sau** (chưa làm, thiết kế không được chặn đường):
  - *Khoá do khách giữ* (kiểu Microsoft 365 Customer Key): khoá dữ liệu của tenant được bọc bằng khoá nằm trong kho khoá của khách
    (HSM/KMS), khách thu hồi được. Chỗ nối: KEK theo tenant trong `TenantPlacement` thay cho khoá chủ chung.
  - *Dữ liệu theo vùng địa lý* (kiểu Multi-Geo): tenant (hoặc người dùng) ở vùng lưu trữ riêng theo `dataRegion` của BlueID
    (`GET /directory/v1/tenant`). Chỗ nối: `ITenantStore` trả CSDL/kho của vùng; tìm kiếm và đồng bộ không gộp dữ liệu khác vùng.

## 24. B1 — đăng nhập qua BlueID (2026-11-30)

- **Hai chế độ trong lúc chuyển**: `Identity:Mode = local | blueid` (mặc định `local`; không phát hành bản `blueid` trước B9). Ở `blueid`
  mọi endpoint của đăng nhập cũ (`login`, `refresh`, `logout`, đổi/quên/đặt lại mật khẩu, mã khách, phiên, `/connect` của desktop) trả 404
  (`[LocalIdentityOnly]`), không xoá mã trước B9.
- **Một scheme chính sách**: yêu cầu có `Authorization: Bearer` → scheme `BlueID` của `BlueID.AspNetCore` (kiểm thẻ theo hợp đồng 5.2,
  thu hồi); không có → cookie BFF `__Host-bd_session`. Chính sách phân quyền dùng scheme mặc định (trước gắn cứng JwtBearer).
- **BFF dưới `/api`**: `/api/v1/auth/signin|signout` để vite/nginx không phải đổi; chỉ hai đường gọi lại OIDC (`/signin-oidc`,
  `/signout-callback-oidc`) và `/blueid/*` cần thêm vào proxy. Ứng dụng dev `bluedrive` của BlueID giữ nguyên địa chỉ đã khai (`localhost:5200`).
- **Giấy phép và vai trò lấy từ access token** của BlueDrive (ID token không có `lic`), lưu vào bản đệm `users.licenses` để
  `IProductEntitlements` kiểm được cho bất kỳ ai. `Drive.Admin` → vai trò hệ thống "Quản trị hệ thống"; `Site.Admin` → vai trò hệ thống mới
  "Quản trị site" (`quan_tri_site`: quản trị BlueSite, tạo site, xem); vai trò cơ bản khi người mới xuất hiện: thành viên "Chỉnh sửa",
  khách "Khách bên ngoài"; vai trò gán thêm trong BlueDrive được giữ. Người không có `drive.standard` lẫn `site.standard` → 403.
- **CSRF**: mọi yêu cầu ghi qua cookie phải có header `X-BlueDrive-Csrf` (cùng `SameSite=Lax`); yêu cầu dùng thẻ Bearer không cần.

## 25. B2 — sự kiện BlueID, thu hồi, tình trạng tenant (2026-11-30)

- **Chỉ dựa vào điều đã công bố** (chỉ đạo của chủ sản phẩm 2026-11-30): hợp đồng `docs/05` và `docs/11` của BlueID, cùng
  `samples/SampleProduct`. Không dùng điều đọc được từ mã đã dịch ngược của `BlueID.AspNetCore` làm giả định trong mã. Điều cần mà tài
  liệu chưa ghi → yêu cầu R10–R13 (`docs/chuyen-sang-blueid.md` mục 6). Trong lúc làm B2 đã lỡ dịch ngược gói để xem chữ ký kiểu; mã
  sau đó đã bỏ mọi chỗ dựa vào điều chỉ biết từ đó: thẻ ứng dụng (client credentials) và metadata của BlueID tự lấy theo hợp đồng mục 10
  qua bộ xử lý OIDC của BlueDrive (như `SampleProduct`), không qua lớp/HttpClient/`ConfigurationManager` nội bộ của gói; thời gian giữ thu
  hồi là hằng của BlueDrive (75 phút ≥ 60 phút của hợp đồng 7.5), không phải tuỳ chọn của gói; `tenant.deleted` do BlueDrive tự ghi thu hồi.
- **Nhiều máy chủ**: `IBlueIdRevocations` và `IBlueIdEventStore` dùng chung trên PostgreSQL (`blueid_revocations`, `blueid_seen_events`,
  `blueid_subject_seqs` — bảng nền tảng, không `tenant_id`), đăng ký trước `AddBlueId` như `docs/11` hướng dẫn. Mỗi nút đệm bảng thu hồi
  trong bộ nhớ và đọc lại tối đa mỗi giây (nút khác thấy thu hồi trong ~1 s; mục tiêu hợp đồng 5 s).
- **Handler idempotent, không phụ thuộc thứ tự ngoài hợp đồng**: chỉ dựa thứ tự theo từng đối tượng (hợp đồng 7.3); cùng một sự kiện tới
  hai lần hay tới hai nút cùng lúc cho cùng kết quả (đặt trạng thái, thêm/bớt tập giấy phép/vai trò, PUT giữ pháp lý, báo quản trị một lần
  nhờ `blue_id_deleted_at`). Sự kiện của tenant không phục vụ bị bỏ qua (hợp đồng 7.1).
- **Thẻ cũ không ghi đè sự kiện mới**: `users.blue_id_changed_at` = `toe` của sự kiện gần nhất đổi giấy phép/vai trò/trạng thái; thẻ có
  `iat` ≤ mốc đó không cập nhật giấy phép, vai trò, trạng thái của bản đệm. Mất giấy phép BlueDrive/BlueSite cuối cùng → thu hồi các thẻ đã
  cấp (lý do `policy`, hợp đồng 7.6), vì cửa vào còn kiểm `lic` trong thẻ. Thẻ mới hơn mốc → người hoạt động lại (trừ người đã xoá hẳn).
- **Đóng kết nối realtime**: bộ lọc hub ghi các kết nối của nút; khi nhận sự kiện / đăng xuất kênh sau và mỗi giây sau đó, kết nối có
  thẻ/phiên bị thu hồi bị `Abort()` (desktop đồng bộ dùng cùng hub).
- **Xoá người**: `user.deleted` xoá mềm → khoá; người đang bị giữ pháp lý → `PUT /internal/v1/users/{sub}/legal-hold` với `until` một năm
  (giữ pháp lý của BlueDrive không có hạn; gửi lại mỗi lần sự kiện xoá tới). Xoá hẳn → khoá, ghi `blue_id_deleted_at`, báo người có
  `user.admin`; dữ liệu chờ bàn giao ở màn hình nghỉ việc (không tự chọn người nhận). `tenant.deleted` → từ chối mọi thẻ của tenant; xoá
  dữ liệu tenant làm ở B8.
- **Phép thử hợp đồng gói** (`BlueIdPackageContractTests`): mỗi hành vi của gói mà BlueDrive dựa vào gắn với dòng tài liệu hứa nó (kho
  dùng chung được dùng, các phần của sự kiện, chống trùng / `bid_seq` cũ, handler lỗi → không đánh dấu + 5xx, các sự kiện thu hồi được ghi
  trước handler với lý do của hợp đồng 7.6, `tenant.resumed`, thách thức `insufficient_claims` đúng 7.6). Nâng gói mà hành vi đổi → đỏ.
- **Proxy**: nginx thêm `/signin-oidc`, `/signout-callback-oidc`, `/blueid/` về API (vite dev đã có từ B1).
- **Đối chiếu với tài liệu tham chiếu gói** (BlueID 1.20, `docs/11` mục 7 — trả lời R10–R13; gói nâng lên 1.20.0): nguồn đúng về gói từ nay là
  mục đó cùng chú thích XML. Theo đó: `tenant.deleted` do gói ghi thu hồi (handler thôi tự ghi); thẻ ứng dụng lấy bằng `BlueIdTokenClient`
  và `BlueIdDefaults.HttpClient` đã công bố (bỏ `BlueIdAppTokens` tự viết ở trên); thu hồi phiên và tenant cũng không yếu đi khi sự kiện cũ tới
  muộn. Các ghi chú phía trên giữ nguyên để thấy vì sao từng có mã tự viết.

## 26. B3a — danh bạ BlueID trong BlueDrive (2026-11-30)

- **Nguồn**: delta `/directory/v1/{orgUnits,users,groups}/delta` của tenant phục vụ qua `IBlueIdTenants.Directory(tid)` (hợp đồng 3.4, 8.5;
  `docs/11` mục 7) và sự kiện `org_unit.*`, `group.*`, `user.created/updated` (7.2). Nhóm trong thẻ (`groups`) **không** dùng: delta + sự kiện
  là một nguồn duy nhất cho thành viên **trực tiếp** (thẻ cho nhóm bắc cầu, trộn hai thứ làm lệch bảng `user_group_members`).
- **Khoá**: id BlueID là khoá chính của `organizations` và `user_groups` (như `sub` của người); cột `from_blue_id` phân biệt dữ liệu của BlueID
  với dữ liệu cũ (vòng đầy đủ chỉ gỡ hàng `from_blue_id`). Đơn vị cần mã duy nhất: `BID-<id>`. Tên nhóm duy nhất ở BlueDrive nhưng không ở
  BlueID: trùng thì thêm 8 ký tự đầu của id.
- **Chỉ nhóm bảo mật** (`SECURITY`, `MAIL_SECURITY`) mang quyền; nhóm phân phối bị bỏ (đổi sang phân phối = gỡ). Thành viên nhóm lồng →
  `group_nestings`, chặn vòng lặp.
- **Một người ghi một lúc**: vòng delta và sự kiện danh bạ cùng lấy `pg_advisory_xact_lock('bluedrive:blueid-directory:<tid>')` trong một
  transaction (đã gặp: sự kiện thêm thành viên chạy song song vòng nền → `DbUpdateConcurrencyException`). Token delta ghi cùng transaction với
  dữ liệu của vòng (`docs/11` 7).
- **Bộ chiếu quyền**: thay đổi người/nhóm/đơn vị đi qua EF có theo dõi để `AccessModelInterceptor` chiếu lại và tăng `membership_versions`;
  hai chỗ bộ chặn không thấy được chiếu tường minh: nhóm lồng đổi (thành viên của nhóm con và các nhóm bên trong), đơn vị chuyển chỗ
  (người trong đơn vị đó và đơn vị con — đường dẫn tính lại trong bộ nhớ trước khi lưu, không dùng `RebasePathsAsync`).
- **Người từ danh bạ** có mặt trước lần đăng nhập đầu (để chia sẻ, nhóm, đơn vị gọi được); vai trò vẫn chỉ theo thẻ/sự kiện; giấy phép lấy
  `drive.*`/`site.*` trong `licenses` của danh bạ; danh bạ không ghi `blue_id_changed_at` (để vai trò trong thẻ mới không bị chặn). Tài khoản
  tài nguyên (phòng, hộp thư dùng chung) không phải người của BlueDrive.
- **Vòng đầy đủ** (lần đầu, hoặc token hết hạn 410 → `DeltaRound.IsFullSync`): người không còn → khoá; nhóm không còn → xoá cùng quyền/chia sẻ
  của nhóm (như quản trị viên xoá nhóm); đơn vị không còn → ngừng hoạt động (giữ hàng vì Space/hồ sơ có thể trỏ tới).

## 27. B3b — vai trò cho nhóm BlueID, quản trị chỉ đọc (2026-11-30)

- **Vai trò cho nhóm** (`group_roles`): BlueDrive vẫn quyết định vai trò/chức năng; với BlueID, quản trị viên gán vai trò cho **nhóm** thay vì
  từng người. Mọi người tính trong nhóm (cả qua nhóm lồng — đọc từ `principal_memberships` đã làm phẳng) có chức năng của vai trò, và vai trò
  vào tập thành viên của họ trong cây quyền (quyền cấp cho vai trò trên tệp cũng tới họ). Bộ đệm chức năng (`PermissionService`, 5 phút) được
  xoá khi danh bạ đổi thành viên nhóm và khi gán vai trò; ở nút API khác, chức năng theo nhóm có thể trễ tới 5 phút (quyền trên tệp thì không:
  đi theo `membership_versions`).
- **Vai trò quản trị** (`quan_tri`, `quan_tri_site`) chỉ đi theo vai trò ứng dụng `Drive.Admin`/`Site.Admin` ở BlueID (B1); gán tay cho người
  hay nhóm bị từ chối ở chế độ BlueID (nếu không, lần đăng nhập sau gỡ mất hoặc hai nơi cùng quyết định).
- **Quản trị chỉ đọc**: tạo/sửa/xoá/chuyển người, nhóm, đơn vị; khoá/mở khoá, đặt lại mật khẩu, nhập Excel, gán hàng loạt → 404
  (`[LocalIdentityOnly]`, như đăng nhập cũ ở B1). Web ẩn các nút đó (`useCan` từ chối `org.upload/edit/delete`, `user.upload/delete`,
  `usergroup.upload/delete`, `session.admin` ở chế độ BFF) và hiện liên kết cổng BlueID (`/api/v1/auth/mode` → `directoryUrl` =
  `BlueId:PortalUrl`, mặc định issuer; web chỉ dùng địa chỉ `https://`). Xử lý nghỉ việc (`user.admin`) giữ nguyên.

## 28. B4 — BlueDrive Desktop đăng nhập qua BlueID (2026-11-30)

- **Máy khách công khai của BlueID** `bluedrive-desktop` (hợp đồng 1.19 mục 3.1; `docs/12` mục 4: redirect `http://127.0.0.1/oauth/callback`, cổng
  bất kỳ): desktop không có bí mật; thẻ và refresh token xoay vòng do BlueID cấp; BlueDrive không còn phát thẻ cho desktop ở chế độ BlueID.
- **Trình duyệt mở ngay trang của máy chủ** (`/connect/authorize`, như trước): ở chế độ BlueID trang đó chuyển tiếp tới
  `/api/v1/auth/desktop/authorize`, API dựng yêu cầu authorize của BlueID (máy khách desktop, `resource`, phạm vi, PKCE, `claims` có `cp1` và
  `nbf` của thách thức lại) và trả 302. Lý do: dò chế độ trước khi mở trình duyệt làm lần bấm lại (thẻ trình duyệt đã đóng) không mở được
  trình duyệt kịp (phép thử `Wizard_sign_in_can_be_started_again_after_the_browser_tab_was_closed`); desktop chỉ hỏi chế độ
  (`GET /api/v1/auth/desktop`) sau khi có code để biết đổi code ở đâu.
- **Thiết bị tách khỏi thẻ**: thẻ BlueID không mang `did`; desktop đăng ký bản cài ở `POST /api/v1/sync/devices/enroll` (cùng luật một thiết bị
  mỗi bản cài, bí mật thiết bị cho lệnh xoá từ xa có chữ ký) và gửi `X-BlueDrive-Device` ở mọi lời gọi và kết nối SignalR. Cổng BlueID của API
  chỉ nhận thiết bị **đang hoạt động của đúng `sub`**, rồi đặt claim `did` để mọi mã dùng `ICurrentUser.DeviceId` (SyncHub, LAN sync, ONLYOFFICE
  desktop) không đổi. Trạng thái thiết bị đệm 10 giây; thiết bị bị thu hồi/xoá → 403 kèm `X-BlueDrive-Device-Status: revoked`, desktop xoá thẻ
  và dừng đồng bộ.
- Thu hồi của BlueID: desktop làm mới thẻ một lần; vẫn `401 insufficient_claims` → `SignInRequiredException` mang `claims`, lần đăng nhập sau
  gửi kèm để BlueID buộc đăng nhập lại (hợp đồng 7.6).

## 29. B5 — app di động đăng nhập qua BlueID (2026-11-30)

- **Máy khách công khai** `bluedrive-mobile` của BlueID (hợp đồng 1.19 mục 3.1; `docs/12` mục 4: redirect `vn.bluestar.bluedrive:/oauth`). Khác desktop
  (B4), app tự mở trang BlueID: `expo-auth-session` (Expo SDK 58) đã lo PKCE, trình duyệt hệ thống và quay về qua scheme của app; cấu hình lấy ở
  `GET /api/v1/auth/mobile`, máy chủ chưa dùng BlueID trả 404 → giữ đăng nhập mật khẩu (một bản app dùng được cả hai trong lúc chuyển).
- **Không có thiết bị** như desktop: app di động không có đồng bộ/xoá từ xa nên không đăng ký bản cài (`X-BlueDrive-Device` chỉ cho desktop).
- **Làm mới xoay vòng** ở token endpoint của BlueID (`refreshAsync` với `resource`); giữ cơ chế một lời gọi làm mới đang chạy cho mọi yêu cầu
  song song (BlueID coi dùng lại refresh token là bị đánh cắp và thu hồi cả chuỗi). Làm mới bị từ chối → đăng xuất cục bộ.
- **Thu hồi**: sau một lần làm mới vẫn `401 insufficient_claims` → lưu `claims` của thách thức vào SecureStore, lần đăng nhập sau gửi kèm
  (`claims` luôn có `xms_cc: cp1`).
- **Mã ứng dụng** đổi từ `vn.gov.danso.bluedrive` sang `vn.bluestar.bluedrive` (quyết định của chủ sản phẩm, kế hoạch mục 8.4): ứng dụng mới trên
  cửa hàng, người dùng cài lại. Scheme cũ `bluedrive` giữ thêm cho liên kết sẵn có.
- `expo-auth-session` kéo `expo-constants`/`expo-linking` bản vá mới hơn → nâng hai gói này ở gốc (`npx expo install`) để bản dựng native không
  có hai phiên bản. `expo-doctor` còn báo các gói có sẵn từ trước có bản vá nhỏ mới hơn — không thuộc B5.

## 30. B6 — ứng dụng của tenant trên API công khai BlueSite (2026-12-01)

- **Vấn đề**: thẻ client credentials của ứng dụng (`idtyp = app`) mang vai trò `Site.Read.All` / `Site.ReadWrite.All` / `Lists.ReadWrite.All` —
  quyền trên **mọi** site của tenant — trong khi BlueSite không có lối "quyền toàn bộ" nào (kể cả quản trị site): mọi truy cập xét ACL từng nút.
- **Chủ sản phẩm chọn (2026-12-01): cấp qua ACL hệ thống**, không sửa bộ máy quyền. Ứng dụng là một tài khoản ứng dụng trong bản đệm
  (`User.IsApp`, id = service principal; không hiện trong danh sách/tra cứu người, không đăng nhập web). Hai vai trò hệ thống mới
  `ung_dung_doc` (chức năng `doc.view`) và `ung_dung_ghi` (`doc.view/upload/edit/delete` — quyền đến qua vai trò bị giới hạn theo chức năng
  `doc.*`) có mục ACL nguồn `Direct` ở **gốc mọi site** với mức "Chỉ xem" / "Chỉnh sửa"; quản trị viên thấy chúng trong quyền của site. Bảo đảm
  mỗi lời gọi ứng dụng (hai truy vấn nhỏ), nên site tạo sau cũng có ngay. Dựng lại mô hình quyền có nhập ACL cũ (`import`) xoá các mục này;
  lời gọi ứng dụng kế tiếp tạo lại.
- **Cửa vào**: thẻ ứng dụng chỉ mở `/api/v1/public/*` (chỗ khác → 403); vai trò ứng dụng thành phạm vi API công khai (`Site.Read.All` → đọc
  site/trang/danh sách; `Lists.ReadWrite.All` → đọc site/danh sách + ghi mục; `Site.ReadWrite.All` → tất cả, kể cả webhook); không xét giấy phép
  cá nhân (`AppScope`). Không vai trò nào trong ba vai trò → 403; tenant khác → 401. Hai vai trò ứng dụng không gán tay được (như vai trò quản trị).
- **Lỗi từ B1 sửa cùng bước này**: lớp cơ sở API công khai khai `AuthenticationSchemes = "Bearer,BlueSiteApp"`, nhưng ở chế độ BlueID không có
  scheme `Bearer` → thêm scheme chính sách `Bearer` chuyển sang scheme BlueID (cùng bộ xử lý, cùng kết quả đệm trong yêu cầu nên claim cổng thêm
  vẫn còn). Thẻ `bsa_`/`bsw_` vẫn chạy (phép thử `BlueSite_personal_tokens_keep_working_when_people_sign_in_through_BlueID`).

## 31. B7a — nền tenant (2026-12-01)

- **Chia B7 thành phần nhỏ** (a nền tenant, b cột + bộ lọc, c SQL viết tay + quét, d kho tệp + khoá, e SignalR/Hangfire/cài đặt/hạn mức + đo):
  mỗi phần có phép thử riêng và để toàn bộ phép thử hiện có xanh, thay vì một thay đổi đụng 111 bảng một lần.
- **Bảng nền tảng `tenants`**: id chính là `tid` của BlueID (không đặt id riêng rồi ánh xạ). Đăng nhập sẵn có dùng một tenant cố định
  `00000000-0000-7000-8000-0000000000d1`, seed lúc khởi động, sở hữu mọi dòng có từ trước khi có tenant (B7b gán mặc định cột cho chúng).
- **`ITenantStore` là nơi duy nhất biết tenant ở đâu** (mục 3.8 kế hoạch): chuỗi kết nối (null = CSDL dùng chung), tiền tố kho tệp, khoá dữ
  liệu bọc. Tenant mặc định có tiền tố rỗng để tệp đã lưu không phải chuyển; tenant khác `t/<tid không gạch>/`. Đọc qua `NpgsqlDataSource`
  có đệm 30 giây (vị trí: 5 phút); tạo bằng `INSERT … ON CONFLICT DO NOTHING` nên hai nút gặp tenant mới cùng lúc vẫn ra một dòng.
- **`ITenantContext`**: BlueID — chỉ lấy từ `tid` của thẻ/phiên đã xác thực (cổng đã từ chối tenant không phục vụ); không bao giờ từ cấu hình
  hay tham số yêu cầu. Yêu cầu chưa đăng nhập không có tenant: hỏi thì ném `MissingTenantException`, không bao giờ hiểu là "mọi tenant".
  Worker: `SystemTenantContext` — chế độ BlueID thì việc nền phải đặt tenant trước khi chạy.
- **Trạng thái tenant theo sự kiện**: `tenant.suspended`/`tenant.resumed` đổi trạng thái (gói vẫn tự từ chối thẻ, docs/11 7), `tenant.deleted`
  đặt "đã xoá" và không quay lại. Tình trạng tenant trả cho BlueID (hợp đồng 7.7): "đã cấp" = có dòng và chưa xoá.
- Phép thử dùng chung một bộ đếm `bid_seq` cho chủ thể tenant (`BlueIdEventTests.NextTenantSeq`): một seq lớn hơn ở lớp khác làm sự kiện
  tenant của lớp này bị coi là cũ (hợp đồng 7.1) — lỗi gặp khi viết `BlueIdTenantTests`.

## 32. B7b — cột `tenant_id`, bộ lọc tenant, chỉ mục duy nhất (2026-12-01)

- **Tenant mặc định là `StableGuid.Tenant`** (`0193f000-…-a1`), id mô hình quyền đã gán cho "tenant duy nhất" (`Space.TenantId`, bảng
  BlueSite). B7a đã đặt một id khác (`…d1`) cho cùng khái niệm — B7b bỏ nó (migration xoá dòng `tenants` đó), chỉ còn một id.
- **Bảng nền tảng** (không có `tenant_id`, `AppDbContext.PlatformTypes`): `tenants`, `blueid_revocations`, `blueid_seen_events`,
  `blueid_subject_seqs`, `blueid_delta_tokens`, khoá Data Protection, danh mục mã chức năng (`permissions`), lịch sử phát hành
  (`change_logs`), nhật ký hệ thống, sao lưu, cài đặt (`system_settings` — tách nền tảng/tenant ở B7e). Mọi bảng khác là nghiệp vụ.
- **Cột**: 80 bảng thêm `tenant_id uuid NOT NULL` (thuộc tính bóng của EF; thực thể BlueSite đã có thuộc tính `TenantId`). Migration gán
  dòng cũ cho tenant mặc định rồi **bỏ giá trị mặc định**: SQL viết tay nào quên `tenant_id` lỗi ngay thay vì lặng lẽ ghi vào tenant mặc định.
- **Đọc**: bộ lọc truy vấn có tên `tenant` (EF Core 10, độc lập với bộ lọc khác) trên mọi thực thể nghiệp vụ, đọc `CurrentTenantId` của
  context (từ `ITenantContext`); thiếu tenant → `MissingTenantException`, không bao giờ là "mọi tenant". Chủ đề và mẫu site có sẵn
  (`tenant_id` null) dùng chung cho mọi tenant (`tenant_id IS NULL OR = tenant`). `FromSqlRaw` trên thực thể được EF bọc bộ lọc (các câu
  `SELECT *` hiện có đủ cột); `SqlQuery`/`ExecuteSql` không được lọc — B7c.
- **Ghi**: dòng mới nhận tenant **lúc bắt đầu được theo dõi** (`ChangeTracker.Tracked`/`StateChanged` sang `Added`), không phải trong
  `SaveChanges` — các interceptor (nhật ký thay đổi, mô hình quyền) thêm dòng trong lúc lưu, sau khi một bản ghi đè `SaveChanges` đã chạy;
  lần đầu làm trong `SaveChanges` thì các nút `securables` do interceptor thêm nhận tenant rỗng, bị bộ lọc giấu, và phép chiếu quyền ghi
  trùng khoá chính. Sửa `TenantId` của dòng đã có → lỗi.
- **Chỉ mục duy nhất**: `tenant_id` đứng đầu mọi chỉ mục duy nhất của bảng nghiệp vụ (tên nhóm, mã vai trò, mã đơn vị, tên đăng nhập…),
  trừ mã băm của thẻ/liên kết (`TokenHash`, `CodeHash` — tra trước khi biết tenant; nơi tra phải kiểm tenant của dòng tìm được, B8) và
  khoá ngoại một-một (id đã duy nhất toàn hệ thống).
- **Nhật ký kiểm toán**: mỗi tenant một chuỗi băm (khoá tư vấn và dòng trước theo tenant); dòng cũ là chuỗi của tenant mặc định, nên kiểm
  chuỗi cũ vẫn đúng. `tenant_id` không vào giá trị băm (dòng không bao giờ đổi tenant).
- **Giai đoạn một tenant BlueID (đến B8)**: yêu cầu chưa đăng nhập (liên kết công khai, vé nội dung, gọi lại ONLYOFFICE, BlueID gọi vào),
  việc lúc khởi động và việc nền thuộc tenant đang phục vụ (`BlueId:TenantId`). Dữ liệu một cài đặt chế độ BlueID tạo trước B7b nằm ở
  tenant mặc định (migration không đọc được cấu hình) — chỉ có ở máy dev, B9 làm lại dữ liệu.
- **Để lại cho B8** (nhiều tenant): các dòng có id cố định dùng chung một id cho mọi tenant — mức quyền hệ thống (`SystemLevels`), nút
  "Mọi người" (`StableGuid.Everyone`), mẫu/chủ đề site (`StableGuid.From(StableGuid.Tenant, …)`), khoá ký webhook BlueSite (dẫn từ
  `StableGuid.Tenant`); khoá tư vấn toàn cục của phép chiếu quyền; tra theo mã băm phải kiểm tenant; yêu cầu chưa đăng nhập lấy tenant
  từ đối tượng.
- **Phép thử sửa**: `FoundationTests.Search_vector_matches_unaccented_query` tự `INSERT` thô vào `users`/`workspaces`/`files` để thử trigger
  tìm kiếm; cột `tenant_id` mới bắt buộc nên ba câu đó thêm `tenant_id` của tenant mặc định — điều phép thử kiểm không đổi.
- Lỗi khi làm: lời gọi `ConfigureTenancy` đặt nhầm ở cuối `ConfigureAccessModel` (không phải cuối `OnModelCreating`) nên các thực thể cấu
  hình sau (danh sách, trang, `FileText`…) thiếu cột và bộ lọc — phép thử bắt được (`The property 'FileText.TenantId' could not be found`).

## 33. B7c — SQL viết tay theo tenant, phép thử quét (2026-12-01)

- **Mọi câu SQL viết tay trên bảng nghiệp vụ lọc `tenant_id`**, kể cả khi đã lọc theo một id lấy qua EF (đã lọc tenant): phòng thủ hai lớp,
  và để phép thử quét có một luật đơn giản. Giá trị lấy từ `IAppDbContext.TenantId` (mã nghiệp vụ) hoặc `AppDbContext.CurrentTenantId` /
  `ITenantContext` (hạ tầng). Truy vấn con về quyền (`securables`, `scope_grants`, `acl_entries`, `permission_levels`) cũng lọc tenant;
  phép nối giữa hai bảng nghiệp vụ nối thêm `tenant_id` hai bên.
- **Danh sách 1 triệu mục**: `ListQuery.Where` bắt đầu bằng `i.tenant_id = …`; mọi câu của lớp này dùng lại `Where`. Chỉ mục riêng của từng
  cột (`(expr NULLS FIRST, id) WHERE list_id = …`) vẫn dùng được (tenant là điều kiện lọc thêm); đo lại `lists-1m` ở B7e.
- **Bảng chỉ ghi bằng SQL** — `search.documents`, `analytics.daily_site_stats/hours`, `daily_page_stats`, `daily_file_stats` — có
  `tenant_id` (migration `TenantRawTables`, dòng cũ thuộc tenant mặc định, cột không giữ mặc định). Ghi đè chỉ mục tìm kiếm
  (`ON CONFLICT (id) DO UPDATE … WHERE search.documents.tenant_id = EXCLUDED.tenant_id`) không bao giờ ghi sang dòng của tenant khác.
- **Phép thử quét `RawSqlTenantScanTests`** (đơn vị, không cần Docker): bảng nghiệp vụ lấy từ mô hình EF (`AppDbContext.IsTenantOwned`,
  không cần CSDL) cộng các bảng chỉ ghi bằng SQL; với mỗi câu lệnh C# (giữa hai dấu `;`) có `FROM|JOIN|UPDATE|INTO <bảng>`, câu đó phải
  nhắc `tenant_id` hoặc là `FromSql…` (EF bọc bộ lọc tenant quanh nó), nếu không phải có trong `Allowed` kèm lý do. Ngoại lệ không còn khớp
  thì phép thử đỏ (không để ngoại lệ chết). Chú thích cả dòng bị bỏ trước khi quét. Đã thử đột biến: bỏ `tenant_id` khỏi
  `OrganizationTree.RebasePathsAsync` → phép thử đỏ, chỉ đúng chỗ đó.
- Ngoại lệ hiện có: các câu của `ListQuery` / thống kê danh sách dùng `{Where}` của `ListQuery` (bắt đầu bằng `i.tenant_id`).
- Ngoài phạm vi quét (không đọc bảng nghiệp vụ): khoá tư vấn, `LISTEN`/`pg_notify` (kênh thông báo theo tenant: B7e), tạo/xoá chỉ mục
  của cột danh sách, bảng nền tảng (`blueid_*`, `tenants`).
- Lỗi khi làm: thêm `tenant_id` làm cột đầu của `INSERT … SELECT` trong `SiteAnalyticsStore` làm lệch `GROUP BY` theo vị trí (`GROUP BY 2`
  trỏ sang cột khác) — `AnalyticsTests.Site_and_page_usage_is_recomputed…` bắt được; vị trí đã dời theo.

## 34. B7d — kho tệp theo tenant, khoá dữ liệu của tenant (2026-12-01)

- **Tiền tố**: `FileContentService.SaveAsync` đặt tệp mới dưới `ITenantStore.PlacementAsync(tenant).StoragePrefix` + tiền tố cũ
  (`files/…`, `thumbs/…`, `lists/…`, `reports/…`). Tenant mặc định có tiền tố rỗng: tệp đã lưu không phải chuyển và khoá đối tượng của
  cài đặt hiện có không đổi. Tenant khác: `t/<tid không gạch>/…` — xoá tenant là xoá một tiền tố (B8). Mọi ghi tệp của sản phẩm đi qua
  `SaveAsync` (đã rà: tải lên, ONLYOFFICE, ảnh thu nhỏ, đính kèm danh sách, báo cáo, dữ liệu mẫu); sao lưu/phục hồi và kiểm tra tình trạng
  ghi khoá của chính chúng (nền tảng).
- **Khoá ba tầng**: khoá chủ (`STORAGE_MASTER_KEY`, KEK) bọc khoá của tenant (32 byte ngẫu nhiên, lưu đã bọc ở `tenants.wrapped_data_key`);
  khoá tenant bọc khoá ngẫu nhiên của từng tệp. Khoá bọc của tệp mới có dạng `t1:<tid>:<base64>` — **mang id tenant**, nên giải mã chọn
  đúng khoá tenant mà không phụ thuộc ngữ cảnh yêu cầu (sao lưu, việc nền, liên kết công khai). Khoá bọc không có `t1:` là tệp lưu trước
  B7d (bọc bằng khoá chủ), vẫn đọc được — không phải mã lại kho.
- **Tạo khoá tenant lười**, lần đầu tenant lưu một tệp mã hoá: `UPDATE tenants SET wrapped_data_key = … WHERE wrapped_data_key IS NULL`
  rồi đọc lại — hai nút tạo cùng lúc vẫn chỉ còn khoá ghi trước. Khoá đã mở đệm 10 phút trong bộ nhớ.
- **Xoá mật mã**: quên khoá tenant (đặt `wrapped_data_key` NULL, B8 khi `tenant.deleted`) thì mọi tệp của tenant — kể cả trong bản sao lưu
  cũ — không giải mã được (phép thử). B8 phải xoá cả khoá đã đệm trên các nút.
- `IFileContentService` chuyển **singleton → scoped** (cần tenant của yêu cầu); mọi lớp dùng nó đều scoped/transient (đã rà). Hàm dựng hai
  tham số (không tenant: không tiền tố, bọc bằng khoá chủ) giữ cho công cụ và phép thử của chính kho.

## 35. Nguyên nhân PostgreSQL "sập" trên CI: kho Hangfire toàn cục (2026-12-01)

- **Triệu chứng**: ba lần (30/11) `OperationsTests.Change_log_and_system_status` lỗi `57P01 terminating connection due to unexpected postmaster
  exit` khi đọc thống kê Hangfire; lượt CI của B7c thì hàng loạt phép thử lỗi `Background job creation failed … Failed to connect to
  127.0.0.1:32772 … Connection refused`. Log PostgreSQL của các CSDL phép thử (giữ lại từ B7b) không có sự cố nào; bộ nhớ, đĩa đều dư.
- **Nguyên nhân**: `AddHangfire(c => c.UsePostgreSqlStorage(…))` đặt kho vào `JobStorage.Current` — **biến tĩnh của cả tiến trình**. Bộ
  phép thử tích hợp có nhiều host trong một tiến trình (`ApiFactory`, `BlueIdApiFactory`), mỗi host một PostgreSQL; host dựng sau ghi đè
  kho của host trước, nên host kia xếp việc và đọc thống kê vào CSDL của host khác. Khi lớp phép thử của host đó xong và container dừng:
  đang tắt → "postmaster exit", đã tắt → "connection refused". Phụ thuộc thứ tự chạy nên lúc có lúc không; chạy từng lớp ở máy dev (mỗi
  tiến trình một host) không bao giờ thấy.
- **Sửa**: mỗi host đăng ký kho Hangfire của chính nó (`services.AddSingleton<JobStorage>(…)` **trước** `AddHangfire`, vốn chỉ thêm khi
  thiếu; cấu hình dùng `UseStorage(sp.GetRequiredService<JobStorage>())`); `SystemStatusService` đọc thống kê từ kho được tiêm, không từ
  `JobStorage.Current`. Ở sản phẩm (một host mỗi tiến trình) hành vi không đổi.
- Kiểm: chạy cả bộ tích hợp trong một tiến trình như CI (không chỉ từng lớp).

## 36. B7e — SignalR, việc nền và cài đặt theo tenant (2026-12-01)

- **SignalR**: mọi nhóm mang tenant — `t:<tid>:user:<id>`, `t:<tid>:file:<id>`, `t:<tid>:all`, `t:<tid>:ws:<id>`, `t:<tid>:device:<id>`
  (`RealtimeGroups.Of`). Id đều là GUID duy nhất toàn hệ thống, nên chỗ lộ thật là nhóm `all` (thông báo hệ thống): trước B7e, thông báo
  của một tenant đến mọi kết nối. Hub lấy tenant từ `tid` của kết nối (không có: tenant của yêu cầu); bên gửi (`DbNotificationPublisher`)
  gắn tenant của context; `SyncChangeBroadcaster` là việc **của nền tảng**: đọc nhật ký thay đổi của mọi tenant (bỏ bộ lọc tenant có chủ
  đích, `IgnoreQueryFilters(["tenant"])`) và gửi mỗi thay đổi vào nhóm của đúng tenant của dòng đó. Phép thử
  `TenantTests.Realtime_messages_stay_within_their_tenant`.
- **Việc nền (Hangfire)**: `IBackgroundJobClient` của ứng dụng (`TenantJobClient`, scoped) ghi tenant của yêu cầu/việc đang chạy vào tham
  số `tenant` của việc; `TenantJobActivator` mở scope của việc với `SystemTenantContext` = tenant đó. Yêu cầu không có tenant thì không
  xếp được việc. Việc định kỳ (không có tham số) chạy cho tenant của Worker — tenant mặc định, hoặc tenant BlueID đang phục vụ đến B8; B8
  chạy chúng lần lượt từng tenant đang hoạt động. Phép thử `TenantTests.Background_jobs_run_in_the_tenant_that_enqueued_them`.
- **Cài đặt**: `system_settings` (nền tảng) giữ nguyên, thêm `tenant_settings` (khoá chính `(tenant_id, key)`). Khoá nền tảng
  (`SettingKeys.PlatformOnly`: sao lưu, cảnh báo cho người vận hành, kích thước tải lên tối đa, phiên bản desktop tối thiểu) chỉ ở
  `system_settings`, tenant không ghi đè. Mọi khoá khác là chính sách của tenant: đọc giá trị của tenant, không có thì giá trị nền tảng
  (chính là giá trị đã lưu trước khi có tenant — tenant mặc định thấy y như cũ, không phải chuyển dữ liệu), không có nữa thì mặc định
  trong mã; ghi vào dòng của tenant. Phép thử `TenantTests.Settings_are_the_tenants_own_over_the_platforms`.
- **Để lại**: ai được sửa khoá nền tảng (quản trị nền tảng tách khỏi quản trị tenant) và hạn mức tenant theo giấy phép/gói (R7) làm ở B8
  cùng màn quản trị nền tảng; hạn mức tổng của tenant (`quota.tenant_gb`) đã đọc theo tenant (bộ lọc tenant khi cộng dung lượng).

## 37. B7 — đo lại hiệu năng sau khi thêm tenant (2026-12-01)

- **Môi trường**: PostgreSQL 16 trong container riêng tạo cho lần đo (`shared_buffers` 512 MB, xoá sau khi đo), API chạy từ mã nguồn bản
  Release trên máy dev (các stack khác vẫn chạy); 1.000.000 mục trong một danh sách, 1 % có ACL riêng bị ẩn
  (`tests/load/bluesite/lists-1m-seed.sql`, sửa cho B7: mọi dòng ghi `tenant_id` của danh sách — cột bắt buộc, không còn mặc định).
- **`lists-1m-bench.py`, 30 lần/kịch bản** (ngưỡng p95 < 400 ms):

  | Kịch bản (100 dòng) | p50 ms | p95 ms |
  |---|---|---|
  | dạng xem mặc định | 37 | 53 |
  | `status = Active`, sắp `due` giảm | 66 | 82 |
  | `priority > 90`, sắp `priority` | 39 | 62 |
  | `due` trong tháng 11/2026, sắp `due` | 58 | 76 |
  | trang 50 theo con trỏ (sắp `due` giảm) | 40 | 56 |
  | đếm `status = Active` | 64 | 76 |
  | nhóm theo `status` (đếm nhóm + 100 dòng đầu) | 106 | 129 |
  | đã lọc quyền: `priority = 0` (1 % có ACL riêng, phải ra 0 dòng) | 67 | 78 |

  Đều đạt, không thấy chậm đi so với bảng 30/11 (môi trường khác — CSDL riêng ít tranh chấp hơn — nên không so trực tiếp từng số).
  Điều kiện `tenant_id = …` thêm vào là lọc phụ trên chỉ mục cột hiện có; chưa cần đổi chỉ mục thành `(tenant_id, …)`.
- **k6 `k6-search-home.js`** trên 1.000.000 tài liệu chỉ mục tìm kiếm (nạp từ chính 1 triệu mục), 50 người dùng ảo, 60 s, nghỉ 1 s, 50 %
  tìm kiếm, một tài khoản quản trị dùng chung (nặng hơn thực tế): tìm kiếm **p95 376 ms** (< 1 s), trang chủ site **p95 26 ms** (< 200 ms),
  0 lỗi / 4.208 yêu cầu.
- **Chưa làm**: lượt 5.000.000 đối tượng / 500 tài khoản riêng của `docs/bluesite-ke-hoach-phat-hanh.md` — cần dừng các stack khác và
  dành ~10 GB cho PostgreSQL như lượt 30/11; máy dev lúc này không đủ điều kiện (ổ C gần đầy, nhiều stack chạy). Chạy lại khi có máy riêng
  8 nhân/16 GB như kế hoạch phát hành đã ghi.

## 38. B8a — id cố định theo tenant, thẻ ứng dụng mang tenant (2026-12-01)

- **B8 cũng chia nhỏ**: a id cố định + thẻ mang tenant; b khởi tạo tenant (dữ liệu tham chiếu, cây quyền); c cổng nhận mọi tenant có giấy
  phép, yêu cầu chưa đăng nhập lấy tenant từ đối tượng, sự kiện/danh bạ/việc định kỳ theo từng tenant; d vòng đời (tạm ngừng, xoá dữ
  liệu + tiền tố + khoá); e quản trị nền tảng/tenant; f phép thử truy cập chéo đầy đủ.
- **Id cố định dùng chung**: mức quyền hệ thống (`SystemLevels`, mã tham chiếu như hằng số ở 19 chỗ) và nút "Mọi người"
  (`StableGuid.Everyone`). Hai cách: (1) id riêng mỗi tenant (`StableGuid.From(tenant, …)`), phải sửa mọi chỗ dùng và mọi dữ liệu;
  (2) **khoá chính `(tenant_id, id)`** — cùng id hằng tồn tại một lần trong mỗi tenant. Chọn (2): không bảng nào có khoá ngoại trỏ vào
  `permission_levels`/`principals` (đã rà), mọi truy vấn EF đã lọc tenant, SQL viết tay đã nối `l.tenant_id = e.tenant_id` (B7c); mã và dữ
  liệu hiện có giữ nguyên. Thêm chỉ mục `principals(id)` cho tra theo id.
- Mẫu/chủ đề site: dòng có sẵn (id cố định) có `tenant_id` NULL và dùng chung; dòng do tenant tạo mang id v7 ngẫu nhiên — không đụng nhau,
  không cần đổi.
- **Thẻ `bsw_` (phần web)**: nội dung có thêm tenant `T`; khoá ký dẫn từ tenant (`DeriveToken("bluesite-…", tenant)`, tenant mặc định
  ra đúng khoá cũ vì trước đây dẫn từ `StableGuid.Tenant`). Kiểm: đọc `T` trước, rồi xác minh chữ ký bằng khoá của `T` — sửa `T` trong thẻ
  làm hỏng chữ ký (phép thử). Địa chỉ khung phần web ký bằng khoá của tenant yêu cầu.
- **Thẻ `bsa_` (cá nhân)**: tra theo mã băm — mã duy nhất toàn hệ thống — trên mọi tenant (bỏ bộ lọc tenant có chủ đích,
  `Tenancy.QueryFilter`), rồi kiểm người dùng trong **đúng tenant của thẻ**. Bộ xác thực `BlueSiteApp` gắn claim `tid` = tenant của thẻ, nên
  phần còn lại của yêu cầu (`HttpTenantContext`) chạy trong tenant đó dù thẻ không đến từ BlueID.

## 39. B8b — khởi tạo tenant (2026-12-01)

- **Tenant mới nhận gì**: vai trò hệ thống kèm chức năng (`Perm.DefaultRolePermissions`) và ba nhãn bảo mật mặc định — dữ liệu tham
  chiếu chung (`TenantReferenceData`). Mức quyền hệ thống và "Mọi người" do phép chiếu quyền tạo ở lần chiếu đầu (như trước); cài đặt lấy
  giá trị nền tảng (B7e); đơn vị và người từ danh bạ BlueID (B3).
- **Không cho tenant mới**: danh mục "Loại sản phẩm truyền thông / Chủ đề dân số…", đơn vị gốc "TTTT" và các phòng, tài khoản `admin` cục
  bộ — dữ liệu của gói thầu cũ, chỉ còn ở tenant mặc định (đăng nhập sẵn có) như trước. Mã không phụ thuộc vào mã danh mục/đơn vị nào (đã rà).
- **Khi nào**: lần đầu cổng BlueID gặp tenant (người hoặc ứng dụng), sau khi tạo dòng `tenants` và **trước** khi ánh xạ vai trò BlueID vào
  vai trò BlueDrive. Trong transaction có khoá tư vấn theo tenant (`bluedrive:tenant-provision:<tid>`), các bước đều idempotent → hai nút
  gặp cùng lúc ra một bộ (phép thử). Xong ghi `tenants.provisioned_at`; tenant có từ trước B8b được coi là đã khởi tạo (migration).
- **Khi khởi động**: seeder chạy phần nền tảng (danh mục chức năng, lịch sử phát hành), dữ liệu của tenant khởi động (mặc định / tenant
  BlueID đang phục vụ, như cũ), rồi `TenantReferenceData` cho **mọi tenant đã khởi tạo khác** — chức năng mới của bản phát hành đến vai trò
  hệ thống của mọi tenant.

## 40. B8c-1 — phục vụ mọi tenant có giấy phép (2026-12-01)

- **Cổng**: bỏ luật "chỉ tenant cấu hình sẵn" (B1–B7, kế hoạch mục 3.7 đã ghi là tạm). Người (thẻ Bearer và phiên BFF) và ứng dụng của
  **mọi** tenant có giấy phép BlueDrive/BlueSite vào được; tenant được tạo và khởi tạo lần đầu gặp (B8b); dữ liệu tách theo B7. Thẻ không
  có `tid` hợp lệ → 401. Tenant bị tạm ngừng/xoá: gói tự từ chối thẻ (docs/11 7).
- **`ITenantSwitch`** (scoped, `HttpTenantContext`/`SystemTenantContext`): mã nền tảng đặt tenant cho scope của nó trước khi đọc/ghi.
  Thứ tự của ngữ cảnh tenant: tenant đã đặt → `tid` của người đã đăng nhập → (yêu cầu ẩn danh, đến B8c-2) tenant cấu hình `BlueId:TenantId`.
  Đăng nhập BFF (`OnTokenValidated`) đặt tenant của thẻ trước khi khởi tạo tenant và chép người — lúc đó thẻ chưa là người dùng của yêu cầu.
- **Sự kiện BlueID**: mỗi sự kiện xử lý trong **scope riêng** đặt tenant của sự kiện (không dựa vào việc gói gọi handler trong scope nào).
  Sự kiện `tenant.*` luôn cập nhật trạng thái tenant; sự kiện khác của tenant chưa khởi tạo (chưa từng gặp) bị bỏ qua — hợp đồng 7.1
  "tenant không phục vụ". Tenant khởi động được ghi đã khởi tạo lúc seed, nên sự kiện tới trước yêu cầu đầu tiên vẫn được xử lý.
- **Tình trạng tenant** (hợp đồng 7.7): đếm người/dung lượng trong scope của tenant được hỏi.
- **Đồng bộ danh bạ**: mỗi vòng chạy lần lượt từng tenant BlueID đã khởi tạo (bỏ tenant mặc định — của đăng nhập sẵn có), mỗi tenant một
  scope; lỗi của một tenant không chặn tenant khác. `tid` gọi danh bạ dựng lại từ GUID (R14 xin BlueID xác nhận dạng chữ).
- **Yêu cầu ẩn danh** (liên kết công khai, vé nội dung, gọi lại ONLYOFFICE): tạm vẫn thuộc tenant cấu hình — đối tượng của tenant khác
  chỉ ra "không tìm thấy" (an toàn, không lộ). B8c-2 lấy tenant từ chính đối tượng.
- **Phép thử sửa** (luật cũ của B1, kế hoạch đã ghi là tạm, không phải yêu cầu của gói thầu): `BlueIdSignInTests.Tokens_of_another_tenant…`
  bỏ khẳng định "tenant khác → 401" (đổi tên `Tokens_of_another_audience_or_without_a_licence_are_refused`); `BlueIdApplicationTests` đổi
  "ứng dụng tenant khác → 401" thành "ứng dụng tenant khác chỉ thấy site của tenant đó". Hành vi mới có phép thử riêng
  `BlueIdTenantTests.Every_licensed_tenant_is_served_and_sees_only_its_own_data` (người, site, địa chỉ site trùng giữa hai tenant).

## 41. B8c-2 — yêu cầu ẩn danh và việc định kỳ theo tenant (2026-12-01)

- **Yêu cầu không có người** chạy trong tenant của **đối tượng nó nêu** (middleware `UseAnonymousTenantResolution`, sau cổng BlueID, chỉ ở
  chế độ BlueID): liên kết công khai và cấu hình ONLYOFFICE công khai (mã liên kết → mã băm → `share_links`), gọi lại ONLYOFFICE (id tệp),
  khung phần web (id gói), nội dung qua vé ký (vé → id tệp, hoặc mục đầu của gói zip). Đối tượng được tra **trên mọi tenant** (bỏ bộ lọc
  tenant có chủ đích — mã/id duy nhất toàn hệ thống) rồi `ITenantSwitch.Use(tenant của nó)`; mọi lần đọc sau đó lại là của tenant đó như
  thường (kiểm tra liên kết, quyền, khoá giải mã tệp). Không tìm thấy → giữ tenant cấu hình, nơi đối tượng cũng không có → "không tìm thấy".
  Phép thử `BlueIdTenantTests.A_public_link_of_any_tenant_opens_in_that_tenant` (đã thử đột biến: gỡ middleware → 404).
- **Chưa thuộc phạm vi**: vé mở ONLYOFFICE Desktop (`tickets/redeem`) và các đường đăng nhập cục bộ (đăng nhập, khách bằng mã, quên mật
  khẩu) — tạo phiên cục bộ, thuộc đăng nhập cũ, gỡ ở B9.
- **Việc định kỳ**: mỗi lịch chạy `EveryTenantJob`, xếp việc thật **một lần cho mỗi tenant đã khởi tạo và đang hoạt động**, trong tenant đó
  (tham số `tenant` của `TenantJobClient`, `TenantJobActivator` chạy đúng tenant). Tenant bị tạm ngừng: việc nền dừng (kế hoạch 3.7). Id của
  các việc định kỳ giữ nguyên (bản cài đặt hiện có chỉ thay mục). Sao lưu là việc của nền tảng, đăng ký thẳng. Phép thử
  `TenantTests.Recurring_jobs_are_enqueued_once_for_every_active_tenant`.

## 42. B8d — xoá tenant khi BlueID xoá (2026-12-01)

- **`tenant.deleted`** (hợp đồng 7.2): đánh dấu tenant "đã xoá" (không quay lại) và xếp **một** việc nền `TenantPurger` (sự kiện trùng thấy
  tenant đã xoá, không xếp lần hai). Không bao giờ cho tenant mặc định. Gói đã tự từ chối mọi thẻ của tenant (docs/11 7).
- **`TenantPurger`** (việc nền tảng, cố ý vượt bộ lọc tenant, chỉ chạy cho tenant đã đánh dấu xoá): trong một transaction xoá mọi dòng
  `tenant_id = <tid>` của các bảng chỉ ghi bằng SQL rồi **mọi bảng nghiệp vụ theo thứ tự con trước cha** (sắp topo theo khoá ngoại lấy từ mô
  hình EF, `TablesChildrenFirst` — không phải duy trì danh sách tay khi thêm bảng); rồi xoá mọi tệp dưới tiền tố kho của tenant; cuối cùng
  quên khoá dữ liệu (`wrapped_data_key = NULL`) — phần còn lại ở đâu (bản sao lưu cũ) cũng không giải mã được. Chạy lại được (idempotent).
- **Nhật ký kiểm toán** vẫn chỉ ghi thêm, với **một ngoại lệ hẹp** (migration `TenantPurge`): trigger cho `DELETE` dòng của đúng tenant
  ghi trong `bluedrive.purge_tenant`, biến chỉ `TenantPurger` đặt cục bộ trong transaction (`set_config(…, true)`). `UPDATE` và `TRUNCATE`
  vẫn bị chặn; xoá thường vẫn bị chặn (phép thử `FoundationTests` giữ nguyên, xanh).
- Phép thử `BlueIdTenantTests.A_tenant_BlueID_deletes_is_purged_of_its_rows_files_and_key`: người, tệp, site của tenant mới → sự kiện xoá
  → chạy bộ dọn → 0 dòng ở `users/workspaces/files/file_versions/securables/audit_logs/site.sites/roles/principals`, tiền tố kho trống,
  khoá đã quên, người của tenant khác còn nguyên.
- **Thời gian giữ trước khi xoá** là việc của BlueID (tenant.deleted đến khi BlueID thật sự xoá); BlueDrive xoá ngay khi nhận.

## 43. B8e — quản trị nền tảng và quản trị tổ chức (2026-12-01)

- **Tổ chức nền tảng** (`PlatformTenant`): chế độ BlueID là tenant cấu hình `BlueId:TenantId` (tenant của người vận hành), đăng nhập sẵn có là
  tenant mặc định. **Người vận hành nền tảng** = người có chức năng `settings.view`/`settings.edit` **trong** tổ chức nền tảng — không thêm
  vai trò mới; quản trị viên của tổ chức khác dùng đúng vai trò đó nhưng chỉ trên tổ chức của mình.
- **Cài đặt**: khoá nền tảng (`SettingKeys.PlatformOnly`) chỉ người vận hành sửa được — ở tổ chức khác, `PUT /settings` trả lỗi theo khoá
  (400) và `GET /settings` trả `platform = true, editable = false`; trang Cài đặt gắn nhãn "Nền tảng" và khoá ô đó. Chính sách của tổ chức
  (các khoá khác) mỗi quản trị viên tổ chức tự sửa (B7e).
- **Danh sách tổ chức**: `GET /api/v1/platform/tenants` (người vận hành): mã, tên, trạng thái, ngày gặp lần đầu/khởi tạo, số người đang hoạt
  động và dung lượng — đếm trong scope của từng tổ chức. Ngoài tổ chức nền tảng trả **404** (không lộ rằng có tổ chức khác).
  `GET /api/v1/platform` trả `{ operator }` để web hiện mục "Tổ chức" (trang `admin/tenants`) chỉ cho người vận hành. Chuỗi en/vi sinh từ
  `web/scripts/locales_blueid.py` (`PLATFORM`).
- **Để lại**: hạn mức tổ chức theo gói/giấy phép BlueID (R7) — khi hợp đồng có; tên tổ chức (BlueID `GET /directory/v1/tenant`, kế hoạch
  3.7) — lấy khi đồng bộ danh bạ khi BlueID công bố.
- Phép thử: `TenantTests.With_the_built_in_sign_in_the_administrator_operates_the_platform`,
  `BlueIdTenantTests.Only_the_platform_tenants_administrators_operate_the_platform`.

## 44. B8f — phép thử truy cập chéo (2026-12-01)

- **`BlueIdTenantTests.Another_tenants_objects_are_never_reached_by_id_or_by_search`**: tenant A tạo tệp, liên kết chia sẻ, bình luận, site,
  trang, danh sách, mục danh sách; **quản trị viên** tenant B (mọi chức năng của B) gọi 16 đường đọc với id của A → chỉ 404/403 và nội dung
  trả về không chứa từ khoá của A; ba đường ghi với id của A không thành công, tệp của A còn nguyên; tìm kiếm của B không thấy từ khoá.
  **Đối chứng**: chính A đọc được từng đường đó và tìm thấy từ khoá — 404 của B là do cách ly, không do đường dẫn sai (lần viết đầu đã bắt
  được hai đường dẫn sai: `GET /share-links/{id}` không có — 405; cấu hình ONLYOFFICE không áp cho `.png`).
- **`PermissionEngineProperties.Rows_of_another_tenant_never_change_a_decision`** (tính chất, unit, SQLite): dựng thế giới ngẫu nhiên ở một
  tenant, ghi mọi quyết định (người, nút); thêm "nhiễu" ở tenant khác nhắm thẳng vào nó — nhóm của tenant kia chứa người của tenant này,
  cấp quyền đầy đủ và mục "Chủ sở hữu" trên mọi phạm vi riêng, mục ACL nêu đích danh người — mọi quyết định giữ nguyên, bộ máy vẫn bằng bộ
  đánh giá tham chiếu. Đột biến (nhiễu ghi vào **cùng** tenant) → đỏ.
- Trùng tên/địa chỉ giữa hai tenant (được) và trong một tenant (bị chặn): `Every_licensed_tenant_is_served…` (địa chỉ site) và
  `TenantTests.Each_tenant_reads_and_writes_only_its_own_rows…` (mã vai trò).
- **Còn lại của B8 — hai tenant trên hai CSDL** (kế hoạch 3.8): `ITenantStore.PlacementAsync` đã có chỗ cho chuỗi kết nối riêng, nhưng
  `AppDbContext` vẫn dựng trên kho kết nối dùng chung. Định tuyến theo tenant cần biết tenant **lúc dựng** context, trong khi B8c cho phép
  đặt tenant sau đó (`ITenantSwitch`, đăng nhập BFF, sự kiện) — phải dựng lại cách các scope nền tảng lấy context. Chưa tenant nào cần CSDL
  riêng; làm khi có nhu cầu (tenant lớn), kèm phép thử hai CSDL như kế hoạch ghi.

## 45. B9a — cả bộ phép thử tích hợp chạy với BlueID (2026-12-01)

- **Hạ tầng**: `ApiFactory` luôn ở chế độ BlueID với bộ phát thẻ giả (phần cấu hình chuyển từ `BlueIdApiFactory`, nay là lớp con rỗng cho
  bộ thứ hai trên CSDL riêng). `AdminClientAsync` = người BlueID có `Drive.Admin` + `Site.Admin`, thẻ mới mỗi lần (không còn thẻ quản trị
  dùng chung hết hạn giữa lượt chạy dài). `CreateUserClientAsync(vai trò…)` = người BlueID có hai giấy phép, vai trò BlueDrive do quản trị
  viên gán (`PUT /users/{id}/roles`, B3b); tên "Người dùng <tên đăng nhập>" như người tạo cục bộ trước đây. Nhóm và đơn vị tạo ở **danh bạ
  BlueID giả** rồi chạy một vòng đồng bộ (`CreateGroupAsync`, `AddToGroupAsync`, `CreateUnitAsync`, `MoveToUnitAsync`) — API quản trị nhóm/
  đơn vị cục bộ trả 404 ở chế độ BlueID (B3). Desktop/đồng bộ: `DesktopSessions.EnrollAsync` = thẻ BlueID + đăng ký thiết bị (B4).
- **Danh bạ giả liệt kê mọi người lấy được thẻ** của tenant được phục vụ (`FakeBlueIdDirectory.EnsureUser`, khi phát thẻ, nếu chưa có): ở
  BlueID thật ai có thẻ đều có trong danh bạ; không vậy thì một vòng đồng bộ đầy đủ vô hiệu hoá người do phép thử khác tạo.
- **Lỗi sản phẩm tìm ra**: thiết bị BlueID có lệnh **xoá từ xa** đang chờ bị cổng từ chối mọi lời gọi, kể cả hai lời gọi của chính lệnh xoá
  (đọc lệnh đã ký, báo đã xoá) → lệnh xoá không bao giờ tới máy. Sửa: thiết bị `wipe_pending` chỉ được gọi `/api/v1/sync/devices/current…`.
- **Phép thử bỏ** (kiểm tính năng đăng nhập cục bộ, gỡ ở B9; BlueID đảm nhận): cả `AuthTests` (đăng nhập lần đầu đổi mật khẩu, khoá sau 5
  lần sai, chặn IP, refresh xoay vòng, thu hồi phiên, quên mật khẩu, lỗi đăng nhập) — riêng phép thử IP sau chuỗi proxy (G3) **giữ ý** và
  chuyển thành `ForwardedHeadersTests` (IP trong nhật ký kiểm toán thay cho IP phiên); `AdminTests.User_crud_lock_reset_bulk_assign_and_export`,
  `Organization_crud_tree…`, `Import_users_from_excel…` (người và đơn vị là của BlueID, B3 đã trả 404 và có phép thử);
  `SyncTests.Pkce_login_registers_a_device_session…` và `DesktopClientTests.Expired_access_token_is_refreshed…` (OAuth/refresh cục bộ của
  desktop — đường BlueID có `BlueIdDesktopTests` và phép thử của dự án desktop); `DesktopClientTests.OnlyOffice_desktop_ticket…` (vé tạo
  phiên cục bộ — quyết ở B9b); `TenantTests.With_the_built_in_sign_in…` (chế độ cục bộ; chế độ BlueID có `Only_the_platform_tenants…`).
- **Phép thử đổi** (cùng điều kiểm, đường BlueID): `Users_created_in_parallel…` (8 người BlueID đăng nhập lần đầu và được gán vai trò cùng
  lúc), `Role_permission_matrix…` (đổi vai trò qua API vai trò), `Guest_invited_by_email…` → `A_guest_sees_only_what_is_shared_with_them`
  (khách BlueID, bỏ mời bằng email/mã), kịch bản #11 nhật ký bỏ `login`/`logout`/`password_change` (đăng nhập ở BlueID), `Long_lists…`
  (tìm nhật ký của một người tạo hai thư mục thay cho admin cục bộ), `Without_a_licence…` (giấy phép là `lic` của BlueID thay cho cài đặt
  nhóm được cấp phép), thư bản tin gửi tới thư BlueID của người, thiết bị đã xoá/thu hồi nhận 403 "revoked" thay cho 401 của phiên cục bộ,
  chính sách tắt đồng bộ chặn **đăng ký thiết bị** thay cho cấp mã OAuth cục bộ, phép thử tìm kiếm/hạn mức theo đơn vị dùng đơn vị BlueID,
  dữ liệu mẫu bỏ bước đăng nhập mật khẩu (dữ liệu mẫu cho tenant BlueID: B9d); kỳ vọng tenant của `TenantTests` theo tenant được phục vụ.

## 46. B9b-1 — gỡ đăng nhập cũ ở lớp API (2026-12-01)

- **BlueID là cách đăng nhập duy nhất**: bỏ cờ `Identity:Mode` (`BlueIdSetup.Enabled`), bỏ JWT do BlueDrive tự phát (`AddLocalJwt`, kiểm phiên
  `ISessionValidator` ở mỗi yêu cầu), bỏ bộ lọc "phải đổi mật khẩu". Thiếu cấu hình BlueID (`BlueId:Issuer`, `Resource`, `TenantId`) → API
  dừng ngay khi khởi động (không chạy nửa vời).
- **Endpoint gỡ**: `auth/login|refresh|logout|change-password|guest/code|guest/verify|forgot-password|reset-password|password-policy`,
  `/sessions` (phiên là của BlueID), `/connect/authorize|token` (OAuth cục bộ của desktop — desktop đăng nhập BlueID từ B4), 16 endpoint
  sửa người/nhóm/đơn vị, khoá/mở khoá, đặt lại mật khẩu, gán hàng loạt, nhập Excel (người, nhóm, đơn vị là của BlueID từ B3). `auth/mode`
  luôn trả `bff` (web và di động cũ vẫn hỏi). Gọi tới đường đã gỡ: 404 hoặc 405.
- **ONLYOFFICE Desktop Editors**: không còn vé đổi lấy phiên web cục bộ. `POST /onlyoffice-desktop/tickets` trả thẳng địa chỉ trang soạn thảo
  web; ONLYOFFICE Desktop Editors mở trang đó và người dùng đăng nhập qua BlueID như trên web. `tickets/redeem` gỡ. Ứng dụng desktop không
  phải đổi.
- **Máy thử nghiệm**: chủ sản phẩm đồng ý đẩy B9 dù máy mất đăng nhập tới B10. Thực tế API ở đó sẽ **không khởi động** (thiếu cấu hình
  BlueID) và bước deploy của CI đỏ ở `/health` cho tới B10 (dựng BlueID cho máy — hỏi trước).
- B9b-2 gỡ phần còn lại: handler/dịch vụ không còn đường gọi, thực thể và bảng (mật khẩu, phiên, refresh token, mã OAuth, khách/OTP, thẻ
  `bsa_`), khoá cài đặt đăng nhập, unit test của chúng.
- Phép thử sửa: kiểm "sửa cục bộ bị chặn" nhận 404 hoặc 405; bỏ kiểm `/sessions` và giới hạn tần suất của các endpoint đăng nhập đã gỡ.

## 47. B9b-2 — gỡ mã, bảng và cài đặt của đăng nhập cũ (2026-12-01)

- **Gỡ mã**: đăng nhập/làm mới/đăng xuất/đổi-quên-đặt lại mật khẩu, chính sách mật khẩu, khoá theo IP (`LoginIpGuard`), phiên
  (`SessionFeatures`, `SessionRevoker`, `ISessionValidator`), máy chủ OAuth cục bộ của desktop (`SyncAuth`), `IPasswordService`,
  phát JWT (`ITokenService.IssueAsync`; `TokenService` chỉ còn băm/sinh/dẫn xuất thẻ — khoá dẫn xuất vẫn là `Jwt:Secret`, đổi khoá là
  mất mọi liên kết chia sẻ), sửa người/nhóm/đơn vị, khoá/mở khoá, đặt lại mật khẩu, gán hàng loạt, nhập Excel.
- **Migration `RemoveLocalSignIn`**: xoá bảng `user_sessions`, `refresh_tokens`, `password_histories`, `password_reset_tokens`,
  `oauth_authorization_codes`, `guests`, `guest_otps`; cột `users.password_hash|password_changed_at|lockout_end|failed_login_count|
  must_change_password|security_stamp|is_locked` (khoá tài khoản = vô hiệu ở BlueID → `is_active = false`); giá trị của các khoá cài
  đặt đã bỏ (`password.*`, `lockout.*`, `login.ip_*`, `sync.device_refresh_days`, `guest.inactive_days`). `session.idle_timeout_minutes`
  giữ (web tự đăng xuất khi không dùng).
- **Khách bên ngoài = khách mời BlueID** (`acct = guest`, hợp đồng 4.1): quản trị tenant mời ở BlueID; BlueDrive nhận qua đồng bộ danh bạ
  (`users.is_guest`). Chia sẻ theo email chỉ tìm người hoặc khách **đã có** trong danh bạ; email lạ → 400 "chưa có trong danh bạ… mời làm
  khách ở BlueID trước" (BlueDrive không tự tạo khách — API mời của BlueID là API quản trị, hợp đồng không cho sản phẩm gọi; nếu cần
  "mời ngay khi chia sẻ" thì là yêu cầu mới cho BlueID). Chính sách "khách mới và khách đã có" giờ như "khách đã có". Danh sách khách
  (`GET /admin/guests`) đọc từ người dùng `is_guest`; bỏ bật/tắt, xoá khách và "xoá khách không hoạt động" (BlueID rà soát/hết hạn).
  Thư "đã chia sẻ với bạn" gửi khách liên kết thẳng tới mục, đăng nhập qua BlueID.
- **Không còn tài khoản `admin` cục bộ** (`Seed:AdminPassword` bỏ): quản trị là người có vai trò ứng dụng `Drive.Admin`. Dữ liệu mẫu cũ
  (`Seed:Demo`) tạm tạo người không có mật khẩu (không đăng nhập được) — B9d viết lại theo người BlueID.
- **Thu hồi thiết bị / xoá từ xa**: không còn phiên để thu hồi; cổng thiết bị (`X-BlueDrive-Device`) từ chối thiết bị đã thu hồi/đã xoá.
  **Nghỉ việc**: "vô hiệu hoá" chỉ trong BlueDrive, báo quản trị khoá ở BlueID để chặn đăng nhập (lần đăng nhập BlueID kế tiếp bật lại
  người còn hiệu lực — tài khoản là của BlueID).
- **"Người đang hoạt động"** của bảng điều khiển quản trị: người có thẻ BlueID được thấy trong 30 phút (`users.last_login_at`, ghi khi
  đồng bộ người từ thẻ, tối đa 5 phút một lần) thay cho phiên cục bộ.
- Còn lại: thẻ cá nhân `bsa_` (B9b-3, cùng trang quản lý trên web), mã quyền `session.*` trong danh mục chức năng, công cụ đo tải
  (`tests/BlueDrive.Benchmarks`, `tests/load/seed`) đăng nhập bằng mật khẩu → chuyển sang BlueID ở B9d.
- Phép thử sửa/bỏ: `LoginIpGuardTests` (tính năng gỡ); trợ giúp OAuth cục bộ chết trong `SyncTests`; `FoundationTests` chèn `users` bằng
  SQL không còn cột mật khẩu; bỏ kiểm `delete-inactive-guests`; `TenantTests` đổi khoá cài đặt mẫu của tenant sang
  `session.idle_timeout_minutes`; `ApiFactory` bỏ `Seed:AdminPassword`.

## 55. R14 — mã của BlueID là chuỗi mờ (2026-12-06)

BlueID trả lời R14 trong hợp đồng docs/05 mục 1 quy tắc 4 (commit 36d555f, gói vẫn 1.21.0): `sub`, `tid`, mã người/nhóm/đơn vị, `sub_id.id`
của sự kiện là chuỗi mờ, so nguyên chuỗi (phân biệt hoa thường), không suy ra gì từ định dạng; cột uuid chỉ được dùng nếu ghi ra và so lại
đúng chuỗi BlueID gửi. BlueDrive giữ cột uuid (đổi sang chuỗi là đổi khoá của mọi bảng người/nhóm/đơn vị/tenant) và đọc mọi mã BlueID qua
một chỗ, `BlueIdIds.TryParse`: chỉ nhận chuỗi mà Guid ghi lại ra **y hệt** (hiện là UUID chữ thường có gạch), chuỗi khác (chữ hoa, không
gạch, không phải UUID) bị từ chối, không chuẩn hoá. Dùng ở thẻ (`sub`, `tid` → `Tenancy.FromBlueId`), danh bạ `/directory/v1`, sự kiện.
Nếu một ngày BlueID gửi mã không phải UUID chữ thường, BlueDrive từ chối đăng nhập/bỏ qua mục đó (an toàn) và khi đó mới phải đổi cột sang
chuỗi. Mã thiết bị (`X-BlueDrive-Device`) là của BlueDrive nên không đổi. Phép thử: `BlueIdIdsTests`.

**Rủi ro BlueDrive tự nhận** (BlueID nhắc lại 2026-12-06): quy tắc 4 cũng nói sản phẩm không kiểm mẫu khi nhận mã, và BlueID không coi
đổi định dạng mã là thay đổi phá vỡ. Đọc chặt như trên là kiểm mẫu — chấp nhận có chủ đích, vì đổi sang cột chuỗi là đổi khoá của mọi bảng
người/nhóm/đơn vị/tenant mà hiện không có lợi gì. Điều kiện giữ: BlueID hiện không có kế hoạch đổi định dạng và đã cam kết ghi ở lịch sử hợp
đồng (docs/05 mục 14) và báo các sản phẩm trước khi phát hành — cam kết này đã nằm trong hợp đồng, docs/05 mục 1 quy tắc 4 (BlueID commit 7d9950b). Khi có thông báo đó: đổi các cột mã BlueID sang `text` trước khi BlueID phát hành.

## 56. Phase 11 — soạn trang chung thời gian thực (2026-12-06)

Chủ sản phẩm chọn Phase 11 (đổi Z7, mục 11). Cách làm:

- **CRDT Yjs** (MIT) trong trình duyệt, không tự viết OT: một tài liệu Yjs cho mỗi trang — `meta` (giá trị gốc của nội dung), `title` (Y.Text),
  `sections` (Y.Array các phần; cột là Y.Array các khối; khối là Y.Map với `props` trộn theo từng khoá, khối văn bản có `body` Y.XmlFragment do
  TipTap `@tiptap/extension-collaboration` + `-caret` trộn theo ký tự). `web/src/features/pages/live/liveDoc.ts`. Yjs không có "di chuyển":
  di chuyển khối/phần = xoá + chèn bản sao trong cùng giao dịch (sửa đồng thời đúng khối đang bị di chuyển thì mất — giới hạn đã biết của Yjs).
- **Máy chủ không đọc cập nhật Yjs**: chỉ giữ nhật ký (`pages.page_live_updates`, khoá `(page_id, epoch, seq)`), đánh số bằng một câu
  `UPDATE … SET live_seq = live_seq + 1 … RETURNING` (hai người gửi cùng lúc nhận hai số liền nhau) và phát qua nhóm SignalR `page:{id}` của
  tenant (`RealtimeRelay`/NOTIFY). Bản làm việc (`pages.content`) vẫn do trình soạn tự lưu như cũ — kiểm + lọc nội dung, phiên bản, tìm kiếm,
  người đọc không đổi gì. API `/api/v1/pages/{id}/live` (join), `/live/updates` (gửi, kéo), `/live/compact`, `/live/awareness`; mọi lời gọi đều
  `DemandEditAsync` (mất quyền giữa phiên thì không gửi được nữa); hub `JoinPage` kiểm `AddAndCustomizePages`.
- **Tài liệu đầu tiên tất định**: phiên mới (nhật ký trống) → mọi trình duyệt dựng tài liệu từ bản làm việc với `clientID = 1` → cùng một chuỗi
  byte, hai người mở cùng lúc gửi trùng cũng không nhân đôi nội dung (Yjs bỏ mục trùng id).
- **Thế hệ (`live_epoch`)**: *Bỏ thay đổi* và *khôi phục phiên bản* đổi bản làm việc ngoài phiên → thế hệ mới, xoá nhật ký, phát `pageReset`;
  cập nhật của thế hệ cũ bị từ chối 409, trình soạn tự tham gia lại. Phiên im lặng quá 5 phút mà nhật ký đã nằm hết trong bản làm việc
  (`live_saved_seq ≥ live_seq`, mỗi lần tự lưu gửi kèm số cập nhật đã gộp) cũng bắt đầu thế hệ mới khi có người vào — nhật ký không phình mãi,
  thay đổi chưa lưu (trình duyệt đóng ngang) không mất.
- **Cỡ**: cập nhật ≤ 4 000 ký tự base64 đi kèm thông điệp realtime (NOTIFY tối đa 8 000 byte), lớn hơn chỉ gửi số → trình soạn kéo về; khoảng
  trống trong dãy số cũng kéo; kéo định kỳ 15 s khi mất kết nối realtime. Quá 400 cập nhật → máy khách gửi trạng thái gộp (`compact`).
- **Hoàn tác** chỉ lùi thay đổi của chính mình (`Y.UndoManager` theo origin cục bộ; chữ trong khối văn bản dùng hoàn tác của TipTap/Yjs).
- **Hiện diện**: y-protocols awareness qua `/live/awareness` (không lưu) — tên, màu, khối/phần đang chọn, con trỏ trong văn bản.
- **Cột `checked_out_by/at`** giờ chỉ là dấu hiệu còn người sửa (danh sách trang hiện "X đang sửa"), không chặn ai; `checkout` luôn thành công.
- Phép thử: `PageTests.Editors_edit_a_page_together_through_the_live_session` (đánh số đồng thời, người đọc bị chặn ở API và hub, cập nhật lớn
  qua kéo, nén nhật ký, bỏ thay đổi → thế hệ mới + 409); E2E `bluesite.spec.ts` hai trình duyệt gõ cùng một đoạn cùng lúc, thêm khối, sửa
  tiêu đề, tự lưu chứa thay đổi của cả hai, bỏ thay đổi → bên kia được báo và tải lại.

## 57. Chống trùng khối phía máy chủ (2026-12-06)

Chủ sản phẩm đổi quyết định bỏ qua ngày 04/11/2026 (đặc tả Desktop Sync-Phase 12). Chi tiết ở `desktop/docs/sync-architecture.md` mục
"Máy chủ lưu khối dùng chung". Điểm chính: chỉ áp cho phiên bản tệp (tiền tố `files`, khi `Storage:EncryptAtRest` bật); ảnh thu nhỏ, báo cáo,
tệp đính kèm danh sách vẫn lưu nguyên. Bỏ trùng **trong một tổ chức** (tên khối là HMAC theo khóa tổ chức) — bỏ trùng giữa các tổ chức sẽ
lộ việc tổ chức khác có cùng nội dung. Hạn mức tính theo kích thước tệp, không theo dung lượng thật. SQL viết tay của `DedupStore` ghi rõ
`tenant_id` (bảng `storage_chunks`, `storage_blobs`).

## 58. Nâng thư viện bản chính — đánh giá (2026-12-06)

Các bản nhỏ của dependabot đã nâng thẳng trên `main` (SkiaSharp + gói native cùng phiên bản, FsCheck, plugin React, Playwright 1.65,
BenchmarkDotNet, `setup-dotnet` v6, coverlet 10, react-i18next 18 + i18next 27). Các bản chính (cập nhật 2026-12-07; React 19, react-router 7, SignalR 10, ESLint 10 đã nâng — commit `8b8893c`; gói mobile #8/#9/#10/#19 không gộp vì Expo SDK 58 cố định phiên bản):

| Gói | Kết quả thử | Việc phải làm nếu nâng |
|---|---|---|
| AntD 6 (+ icons 6) | **Đã nâng** — xem mục 59 | — |
| TypeScript 7 (web #15, mobile #23) | `typescript-eslint` 8 chỉ nhận `typescript <6.1` (lỗi `reading 'Intrinsic'`) | Chờ `typescript-eslint` hỗ trợ TS 7 |
| .NET 11 (image Docker, gói Microsoft 11) | EF Core 11, ASP.NET Core 11 (DataProtection.EF…) chỉ nhắm `net11.0` → không dùng được trên `net10.0`; image `aspnet:11.0` không chạy app `net10.0` | Chuyển cả nền tảng sang .NET 11 (**STS**, hỗ trợ ngắn hơn .NET 10 **LTS**) — quyết định sản phẩm; nếu làm: SDK 11 trên máy dev/CI, `TargetFramework`, Npgsql EF 11, image Docker, MediatR giữ 12.5. Đề xuất ở lại .NET 10 LTS tới .NET 12 LTS |
| Avalonia 12 | **Đã nâng** 12.1.6 (cả Themes.Fluent, Fonts.Inter, Headless.XUnit): `IClipboard.SetTextAsync` thành phương thức mở rộng (`using Avalonia.Input.Platform`), `Watermark`→`PlaceholderText`, `SystemDecorations`→`WindowDecorations`; Headless.XUnit 12 dùng xUnit v3 → `BlueDrive.Desktop.Tests` chuyển `xunit.v3` (`OutputType` Exe) | — |

## 59. AntD 6 (2026-12-06, nhánh `deps/antd-6`)

Nâng `antd` 6.7 + `@ant-design/icons` 6 (thay PR dependabot #30). Đổi tên prop bị khai tử bằng một script hiểu thẻ JSX (thuộc tính nhiều dòng):
`Space direction→orientation` (116), `Alert message→title` (87), `Drawer width/height→size` (18), `Spin tip→description`, `Statistic
valueStyle→styles.content`, `Tag bordered={false}→variant="filled"`, `Divider type→orientation` và `orientation="left"→titlePlacement="start"`,
`notification message→title`, `dropdownRender→popupRender`, `Select suffixIcon→suffix`, `Modal styles.content→styles.container`, `size="default"→"medium"`.

- **`List`** (khai tử, `Listy` là danh sách ảo không có item/meta/chân) → thành phần riêng `SimpleList` (cùng prop BlueDrive đã dùng: `dataSource`,
  `renderItem`, `size`, `split`, `bordered`, `header`, `footer`, `loading`, `locale.emptyText`; `Item` với `actions`/`extra`/`onClick`; `Item.Meta`),
  màu và khoảng cách từ token chủ đề (chủ đề site vẫn áp); dòng bấm được có `role="button"` + Enter/Space; `key` theo `key`/`id`/vị trí như `List`.
- **`addonBefore/addonAfter`** → `AddonInput`/`AddonInputNumber` (`Space.Compact` + `Space.Addon`), các prop khác chuyển cho ô nhập nên `Form.Item` không đổi.
- Nút xoá của `allowClear` thành nút nhận Tab có tên (AntD 6, tốt cho bàn phím) — giữ; gói `vi_VN` thiếu `global.clear` → vá "Xóa" ở `LocaleRoot`.
  Phép thử bàn phím BlueSite Tab qua nút này.
- E2E bám lớp nội bộ đổi tên: `.ant-drawer-content`→`.ant-drawer-section`, `.ant-select-selection-item`→`.ant-select` + `hasText`.
- `context-menu` "Cắt / Sao chép / Dán": URL đổi trước khi danh sách thư mục cha thay danh sách cũ (`ExplorerInner` dựng lại theo thư mục)
  → bấm phải trong khoảng đó mở menu ở danh sách sắp bị bỏ (chập chờn ~1/3 với AntD 6); phép thử chờ dòng của thư mục cha trước.

## 60. Hợp đồng quản trị BlueAdmin `/blueadmin/v1` (2026-12-07)

Yêu cầu `P-DRIVE-01…11` của BlueAdmin (`D:\Source\BlueAdmin\docs\yeu-cau\P-drive.md`, hợp đồng `docs/05-hop-dong-quan-tri.md` 1.0).
Mã ở `src/BlueDrive.Api/BlueAdmin/`, phép thử `BlueAdminContractTests`.

- **Thẻ** (P-DRIVE-01): `/blueadmin/v1` chỉ nhận thẻ BlueID bearer (không cookie BFF) — thẻ người có phạm vi `drive.admin` (BlueID 1.23 mục
  3.5) và người đó là quản trị BlueDrive/BlueSite, hoặc thẻ ứng dụng `blueadmin` có vai trò `AdminCenter.Read` (chỉ `GET` health/summary/
  reports). Bộ chặn riêng chạy **trước** bộ chặn BlueID thường (không cần giấy phép BlueDrive: người quản trị có thể không dùng BlueDrive);
  mọi trả lời, kể cả 401/403/404, có `BlueAdmin-Contract: 1.0` và khuôn `{ success, data, message, errors }`. Ngược lại, thẻ có `drive.admin`
  bị từ chối ở mọi đường khác (`/api/v1`, hub, tus): nó sinh ra để quản trị, không để đụng tệp của người đó.
- **Quản trị viên toàn cục** (`bid_admin_roles` có `GLOBAL_ADMIN`, BlueID 1.22) được coi như có `Drive.Admin` + `Site.Admin` **ở mọi nơi** trong
  BlueDrive (vai trò cục bộ "Quản trị hệ thống"/"Quản trị site"), như Global Admin của Microsoft 365 quản trị SharePoint. Chỉ áp ở
  `/blueadmin/v1` thì vai trò cục bộ bật/tắt theo từng lần đăng nhập. Không phải leo thang: người đó tự gán được `Drive.Admin` ở BlueID.
  Sự kiện `role.assignment_changed` gỡ `Drive.Admin` của một quản trị viên toàn cục bỏ vai trò cục bộ tới thẻ kế tiếp (≤ 15 phút).
- Phiên hỗ trợ (`act.bid_support`) chỉ đọc (`403 support_session_read_only`).
- Chuỗi hiển thị en/vi ở `BlueAdminText` (theo `Accept-Language`, thiếu → tiếng Anh) — không lẫn vào tệp dịch của web.
- Thẻ người (mục 5): `users.id` chính là `sub`; người chưa có ở bản sao danh bạ hoặc thuộc tenant khác → `404 user_not_found`.
  Hạn mức sửa được (bytes, 0 = không giới hạn), ghi cả `users.quota_bytes` lẫn ổ cá nhân, ETag theo giá trị sửa được, nhật ký `ConfigChange`
  `{via: blueadmin}`. Liên kết `user_settings` = `/admin/users?user={sub}` (trang Người dùng lọc đúng một người).
- Tình trạng (mục 13): thăm dò CSDL, kho tệp (ghi/xoá), ONLYOFFICE, Worker Hangfire; mỗi phép 1,5 s, đệm 30 s; không lộ máy/địa chỉ (chi tiết
  chỉ ở log). BlueSite và đồng bộ máy tính chạy trên API + CSDL nên theo trạng thái CSDL.
- Tóm tắt (mục 4): hạn mức tổ chức = cài đặt `quota.tenant_gb` (BlueDrive chưa có giới hạn theo gói/SKU); việc cần làm: sắp hết dung lượng
  (ngưỡng `quota.warning_percent`), site không chủ, liên kết "bất kỳ ai" còn hiệu lực.
- Cài đặt (mục 9): mỗi trường là một cài đặt BlueDrive có sẵn (`share.external`, `share.anyone_link_max_days`, `share.link_allow_edit`,
  `guest.enabled`, `quota.personal_default_gb`, `bluesite.site_creation`, `branding.org_name`, `branding.logo_url`) — ghi qua
  `UpdateSettingsCommand` (kiểm, nhật ký thay đổi, nhật ký kiểm toán) như trang Cài đặt. Quản trị BlueSite chỉ sửa `siteCreation`.
  **Không có**: "loại liên kết mặc định" (BlueDrive chưa có cài đặt này; thêm công tắc không ai đọc là trái mục 3.4) và màu nhấn thương hiệu
  (chỉ có màu theo từng site).
- Nhật ký (mục 11): `audit_logs` của tenant, hành động `drive.<tên_snake>`; chỉ quản trị BlueDrive (BlueDrive chưa có vai trò "đọc tuân thủ").
- Báo cáo (mục 10): `activeUsers`/`fileActivity` đếm nhật ký kiểm toán theo ngày UTC (BlueDrive không có bảng hoạt động theo ngày; "hoạt động"
  = có hành động được kiểm toán); `storagePerUser`/`storagePerSite` là số hiện tại. Tên miền (mục 7): BlueDrive không cần bản ghi DNS →
  `items: []` (site chỉ có địa chỉ `/sites/{alias}` dưới tên miền BlueDrive); BlueDrive không biết tên miền của tenant nên không trả
  `domain_not_found` trừ khi tên sai cú pháp.
- Nghỉ việc (mục 6) và thao tác dài (mục 8): các bước là các bước của trang Nghỉ việc của BlueDrive, tách ra `OffboardingSteps` dùng chung
  (trang cũ vẫn chạy tất cả một lần): `transferFiles` (cả ổ vào "Dữ liệu từ …" của người nhận), `grantDriveAccess` (người nhận được quyền
  Quản lý nội dung trên ổ và mọi chỗ có quyền riêng bên dưới, `acl_entries.expires_at` sau N ngày — 1–365, mặc định 30 — hết hạn tự hết như truy
  cập khẩn cấp), `transferSiteOwnership` (chủ sở hữu/Quản lý của site và Space), `revokeSharingLinks`. Người nhận mặc định là `users.manager_id`
  (chưa có thì bắt chọn). `transferFiles` và `grantDriveAccess` xung đột (chuyển đi rồi thì ổ trống). Một lần chạy là một dòng `admin_operations`
  (bản ghi idempotent theo `request_id`, duy nhất trong tenant, không xoá — giữ quá 7 ngày, gửi lại `requestId` bao lâu cũng nhận lại kết quả cũ):
  có `transferFiles` → `202` + thao tác, Worker chạy (hàng đợi `reports`), không có → chạy ngay, `200`. Kết quả lưu khoá thông điệp + tham số,
  dịch khi đọc. Không vô hiệu hoá tài khoản: khoá đăng nhập là việc của BlueID/BlueAdmin.

## 61. Chuyển dữ liệu từ Microsoft 365 (S-X07, 2026-12-07)

Đặc tả: `docs/chuyen-tu-microsoft365.md`. Quyết định khi làm:
- Gọi Graph bằng `HttpClient` + OAuth client credentials tự viết (`GraphClient`), không MSAL/Graph SDK: chỉ cần một POST lấy thẻ và GET,
  không thêm phụ thuộc. `HttpClient` tên `m365graph` tắt tự chuyển hướng: địa chỉ tải lấy từ 302 rồi gọi không kèm thẻ (theo tài liệu).
- 429/503/504: chờ `Retry-After` (giây hoặc ngày), không có thì luỹ thừa có nhiễu, tối đa `Migration:M365:MaxBackoffSeconds`; 401 một lần →
  đăng nhập lại. User-Agent `ISV|BlueStar|BlueDrive/<phiên bản>`. Số lần bị điều tiết ghi vào kiểm kê/báo cáo.
- QuickXorHash tự viết theo mô tả (xoay 11 bit trong khối 160 bit), phép thử so với mã tham chiếu của Microsoft chép nguyên văn trong
  `tests/` (Microsoft không công bố vectơ thử).
- Client secret: `ISensitiveDataProtector` (Data Protection, khoá trong CSDL), không bao giờ trả về; xoá được, kết nối đã dùng thì không xoá
  được (báo cáo của lượt chuyển cần nó).
- Việc nền: hàng đợi Hangfire riêng `migration` (Worker), không chung `reports`.
- Bảng `m365_connections`, `m365_migrations`, `m365_sources`, `m365_items` (tenant hoá như mọi bảng nghiệp vụ).
- Ghép người: tên đăng nhập BlueID = UPN, rồi email (băm, vì email lưu mã hoá).
- Phép thử: `FakeGraph` (chỉ trong `tests/`) là `HttpMessageHandler` thay cho `m365graph`, dữ liệu trong bộ nhớ theo hình dạng tài liệu.
- Bước 2 (thư viện, OneDrive): mỗi drive đọc bằng delta, `next_link` lưu sau mỗi trang (dừng giữa chừng → chạy lại tiếp từ trang đó),
  `delta_link` lưu khi xong (lượt sau chỉ lấy thay đổi); 410 → đọc lại toàn bộ, nhận ra cái đã chuyển bằng id + cTag. Mục có cha chưa gặp
  chờ trang sau (delta không hứa cha trước con). Tệp đổi ở nguồn → phiên bản mới; xoá ở nguồn → giữ, báo cáo; **di chuyển/đổi tên ở nguồn sau
  lượt đầu không được áp** (ghi rõ trong báo cáo sau này). Tải theo đoạn (`Migration:M365:ChunkBytes`, 10 MiB) vào thẳng kho của BlueDrive
  (mã hoá, chống trùng như tải lên); đoạn lỗi tải lại từ byte đang dừng bằng URL mới. QuickXorHash khác → tải lại một lần, vẫn khác → giữ và
  báo `hash_mismatch`. Phiên bản cũ: N bản gần nhất trước bản hiện tại, giữ ngày; người sửa ghi trong ghi chú phiên bản (người tạo là người
  chạy lượt chuyển). Site đích tạo bằng `SiteProvisioner` (site nhóm, riêng tư, alias theo địa chỉ, trùng thì `-2`), chủ sở hữu là người chạy
  (Graph không đọc được thành viên nhóm SharePoint); mỗi drive → thư viện cùng tên. Việc Hangfire `TransferAsync` không tự thử lại
  (`AutomaticRetry 0`): chạy lại là tiếp tục.
- Bước 3 (danh sách, `M365Lists`): mọi danh sách của site (bỏ hệ thống, ẩn, thư viện) → danh sách Custom; cột tạo trước ở mọi danh sách,
  rồi cột tra cứu (cần danh sách đích và cột của nó), rồi mục; giá trị tra cứu trỏ tới mục chưa chuyển được điền ở cuối lượt → thứ tự danh
  sách và vòng tra cứu không quan trọng. Ánh xạ kiểu: text/nhiều dòng, number, currency, dateTime, boolean, choice (`displayAs=checkBoxes`
  → nhiều lựa chọn — Graph không có dấu hiệu nào khác), personOrGroup → Person (id trong "User Information List" ẩn → email → người dùng
  BlueID; không ghép được → để trống, báo cáo), hyperlinkOrPicture → Link, lookup → Lookup, calculated → giá trị tĩnh theo `outputType` (cú
  pháp công thức SharePoint không chuyển thẳng được; công thức ghi trong mô tả cột và báo cáo), term → chữ (nhãn); geolocation/thumbnail →
  bỏ, báo cáo. Bắt buộc/không trùng/chỉ mục áp **sau** khi có mục (SharePoint cho mục cũ phạm luật thêm sau); trùng → không bật, báo cáo.
  Ngày tạo/sửa và người tạo (khớp email) giữ theo nguồn. Chạy lại: so `eTag` của mục; mục mất ở nguồn → giữ, báo cáo. Tệp đính kèm: Graph
  không đọc được → đếm, báo cáo (Q1).
- Sửa lỗi có sẵn: `ListItemStore` kiểm "tham chiếu còn tồn tại" cho mọi giá trị mảng → mục có cột nhiều lựa chọn/nhãn lỗi 500
  (`Guid.Parse`); giờ chỉ kiểm các kiểu tham chiếu (phép thử `ListTests.Multiple_choices_and_tags…`).
- Bước 4 (trang, `M365Pages`): danh sách trang qua `pages/microsoft.graph.sitePage`, từng trang đọc lại kèm `$expand=canvasLayout`. Phần
  ngang giữ bố cục (oneColumn/twoColumns/threeColumns/oneThird*/fullWidth) và nền (`emphasis` none/neutral/soft/strong); thừa cột thì
  gộp vào cột cuối; phần dọc đặt cuối trang (báo cáo). `textWebPart` → khối `text` (HTML qua bộ làm sạch như mọi trang); `standardWebPart`
  → khối chữ gồm tiêu đề, `searchablePlainTexts`, `links` — **không ánh xạ theo GUID `webPartType`** (Graph không công bố, đổi được bất cứ
  lúc nào), báo cáo từng phần. `Home.aspx` điền vào trang chủ có sẵn của site (giữ tiêu đề là tên site). Trang đã xuất bản → xuất bản ngay;
  chưa → bản nháp. Chạy lại: so `eTag`; đổi → mở phiên sửa, lưu, xuất bản lại.
- Thư viện mặc định của site SharePoint (`/sites/{id}/drive`, "Documents") → thư viện mặc định của site BlueSite (gốc không gian), các
  thư viện khác → thư viện cùng tên. Điều hướng (Graph không đọc được, Q1): thêm một liên kết cho mỗi thư viện khác và mỗi danh sách đã
  chuyển, không trùng khi chạy lại.
- Bước 5 (quyền, `M365Permissions`, chỉ khi bật `options.permissions`): Graph trên SharePoint không trả `inheritedFrom` → mục có **tập quyền
  khác thư mục cha** coi là quyền riêng: ngắt kế thừa (chỉ giữ người quản lý quyền) rồi cấp theo vai trò (read → Người xem, write → Biên
  tập, owner/full control → Chủ sở hữu; limited access bỏ). Người → BlueID theo email; nhóm Entra → nhóm BlueID cùng tên; nhóm SharePoint
  "… Owners/Members/Visitors" → nhóm của không gian; nhóm SharePoint khác không ghép (Graph không đọc được thành viên; nhóm tuỳ biến của
  không gian bị bộ chiếu dựng lại) — báo cáo. Liên kết chia sẻ không chuyển, đếm. Thiếu vai trò `fullcontrol` (Q2): 403 → báo một lần, lượt
  chạy tiếp không quyền. Quyền của danh sách/mục danh sách: Graph v1.0 không có API → không chuyển.
- Cột của thư viện: `/drives/{id}/list/columns`, cùng bảng ánh xạ kiểu và chuyển giá trị với danh sách (`M365Lists.ValueAsync`); Title và
  `_ExtendedDescription` → tiêu đề, mô tả của tệp; giá trị đọc từ `listItem?expand=fields` của từng tệp. Tra cứu trong thư viện và kiểu
  nội dung không chuyển (báo cáo).
- Bước 6 (báo cáo, giao diện): `GET migrations/m365/{id}/report` gộp kiểm kê, kết quả chạy thử và lần chạy gần nhất (giữ trong `stats_json`;
  quét lại chỉ thay phần kiểm kê), số lượng `m365_items` theo loại và kết quả, 500 mục cần xem lại (lỗi, mã băm khác, đổi tên, xoá ở nguồn);
  `…/report/export` xuất mọi mục (XLSX/PDF, tối đa 100 000 dòng, ghi nhật ký kiểm toán) kèm QuickXorHash nguồn và của BlueDrive. Thẻ
  "Chuyển dữ liệu từ Microsoft 365" trong trung tâm quản trị BlueSite; danh sách lượt chuyển tự làm mới 4 giây/lần khi có lượt đang chạy.

## P-DRIVE-12 — site cho BlueAdmin (07/12/2026)

- `GET /blueadmin/v1/sites?search=&cursor=&top=` (site đang hoạt động; `cursor` là số trang dạng chuỗi, `top` 1–200, mặc định 50),
  `GET|PATCH|DELETE /blueadmin/v1/sites/{id}`, `POST /blueadmin/v1/sites`. Mục: `id`, `name`, `url` (tuyệt đối), `owners[]` (`sub`, chủ chính
  trước), `storageUsedBytes`, `storageQuotaBytes`, `externalSharing` (mức riêng của site: `ONLY_ORG|EXISTING_GUESTS|NEW_AND_EXISTING_GUESTS|ANYONE`,
  cùng giá trị với khoá `externalSharing` của mục 9; `null` = theo tổ chức), `effectiveExternalSharing` (mức đang áp dụng), `createdAt`, `lastActivityAt`, `etag` (cũng ở tiêu đề `ETag`).
- PATCH nhận thẳng `{ name?, storageQuotaBytes?, externalSharing?, owners? }` (khoá vắng mặt = giữ nguyên, `externalSharing: null` = trở về
  mức của tổ chức — thân đọc thủ công vì model binding coi `null` như vắng mặt; khoá lạ → `field_unknown`) (không bọc `values` như phiếu người/thiết đặt — mục của site không
  phải tài liệu trường), cần `If-Match`, kiểm mọi giá trị trước khi ghi. Mỗi thay đổi đi qua lệnh của trung tâm quản trị BlueSite (hạn mức,
  chia sẻ, chủ sở hữu) và để một dòng kiểm toán; đổi tên dùng `RenameSiteCommand` mới (quản trị viên không phải chủ site, còn
  `UpdateSiteInfoCommand` chỉ cho chủ site).
- POST tạo site nhóm riêng tư, địa chỉ suy từ tên (thêm `-2`, `-3` khi trùng, kể cả site đã xoá), chủ sở hữu đúng như `owners` (người gọi
  không tự thành chủ). DELETE là xoá mềm, khôi phục ở trung tâm quản trị BlueSite. Ghi cần quản trị viên BlueDrive hoặc BlueSite, không
  nhận phiên hỗ trợ / thẻ ứng dụng. Phép thử `BlueAdminContractTests.Sites_are_listed_created_changed_and_deleted_P_DRIVE_12`.

## Chuyển từ Microsoft 365: đăng nhập bằng chứng chỉ (07/12/2026)

- Kết nối Microsoft 365 đăng nhập Graph bằng **chứng chỉ do BlueDrive tạo** (nên dùng) hoặc client secret. Chủ sản phẩm yêu cầu thử thật
  không dùng secret (không bí mật nào hiện trên màn hình, đi qua chat hay transcript).
- BlueDrive tự sinh cặp khoá thay vì để khách tải PFX lên: khoá riêng không bao giờ rời BlueDrive (PKCS#12 mã hoá bằng
  `ISensitiveDataProtector` trong cột `protected_certificate`), khách chỉ tải `.cer` công khai lên Entra. Không đọc kho chứng chỉ của hệ điều
  hành (API chạy trong Docker).
- Thẻ: client assertion RS256 (`x5t#S256`, `aud` = endpoint token, `iss`/`sub` = client id, 10 phút) — `M365Credentials.ClientAssertion`, dùng
  chung cho kiểm tra, quét và chuyển (`M365Credentials.Session`, ưu tiên chứng chỉ).
- `FakeGraph` kiểm assertion như Entra (chữ ký bằng chứng chỉ đã tải lên, `aud`, `iss`/`sub`, hạn): phép thử
  `A_connection_can_sign_in_with_a_certificate_BlueDrive_makes_and_only_its_public_part_leaves`. Script thử thật
  `scripts/m365-test-site.ps1` dùng chứng chỉ trong `Cert:\CurrentUser\My` (`M365_TEST_CERT_THUMBPRINT`).

## Mã lỗi máy đọc được trong ProblemDetails (07/12/2026)

- `AppException.Code` → trường `code` của ProblemDetails (`GlobalExceptionHandler`, cả lỗi chặn ở `BlueIdSetup`). Sản phẩm khác (BlueMail,
  docs/16 mục 3.1 của BlueMail) rẽ nhánh theo `code`, không theo mã HTTP hay chữ tiếng Việt. Giá trị cố định (`ErrorCodes`):
  `quota_exceeded` (413, hết hạn mức nhóm/cá nhân/hệ thống), `file_too_large` (413, vượt `upload.max_size_mb`), `file_type_blocked` (415,
  phần mở rộng bị chặn/không cho phép hoặc nội dung không khớp), `not_licensed` (403, thẻ không có giấy phép BlueDrive/BlueSite),
  `product_not_licensed` (404 của API sản phẩm chưa có giấy phép, vd. BlueSite). Lỗi không có mã giữ nguyên như cũ; thêm mã mới không đổi mã cũ.

## Lưu tệp đính kèm từ BlueMail (D1, 07/12/2026)

- `POST /api/v1/me/special-folders/email-attachments` → `{ id, name, workspaceId, webUrl }`: thư mục "Email attachments" ở gốc Drive của
  tôi, tạo khi chưa có (`FolderChain`, theo tên — người dùng đổi tên/xoá thì lần lưu sau tạo lại; không thêm cột chỉ để giữ id). Loại khác: 404.
- `PUT /api/v1/folders/{id}/content?name=&conflict=rename|fail`: thân request là nội dung tệp (≤ 512 MB, lớn hơn dùng tus), đi đúng đường
  tải lên multipart (`ValidateUploadCommand` → `CompleteUploadCommand`: quyền nơi đến, loại tệp, kích thước, hạn mức, mã `code`). Thiếu
  `Content-Length` → 411; nhận thiếu byte → 400.
- Thẻ trao đổi của BlueMail (scope `drive.write`, claim `act`) chưa kiểm: làm cùng D3, sau khi đọc docs/05 mục 9 của BlueID.

## Báo cáo adoption cho BlueAdmin (P-DRIVE-13, hợp đồng BlueAdmin 10.3, 07/12/2026)

- `GET /blueadmin/v1/reports/adoption?period=D7|D30` (PER_USER), cột `user`, `contentCollaboration`, `teamwork`, `mobility` = số ngày UTC
  trong kỳ (đến hôm qua, như các báo cáo khác) có hoạt động; chỉ người có giá trị > 0, sắp theo tổng giảm dần.
- Đếm từ nhật ký audit: cộng tác nội dung = chia sẻ/tạo liên kết/cấp quyền/mời khách, sửa/đổi tên/khôi phục phiên bản, bình luận trên tệp
  hoặc thư mục; làm việc nhóm = mọi thao tác được audit trong không gian của một site; di động = mọi thao tác có User-Agent `BlueDriveMobile/`.
- `lastActivityDate` (P-DRIVE-17, 25/12/2026): ngày UTC cuối cùng trong kỳ có một trong ba loại hoạt động trên.
- Phép thử gọi thẳng `BlueAdminReportsController.AdoptionAsync` với kỳ hôm nay: không dời được đồng hồ của ứng dụng (gói BlueID dùng chung
  `TimeProvider`, thẻ hết hạn) và không chèn dòng audit tay (chuỗi băm).

## Cấp quyền khi gửi thư từ BlueMail (D3, 07/12/2026)

- `POST /api/v1/items/{id}/grant` `{ recipients: [email ≤ 50], role: "view"|"edit" }` → `{ results: [{ email, outcome, reason? }] }`:
  `view` = cấp "Chỉ xem", `edit` = "Chỉnh sửa". `granted` = đã cấp; `link_only` = người nhận đã mở được ở mức đó (không đổi gì); `refused` =
  địa chỉ chưa có trong danh bạ/khách, chính sách khách/tên miền, … (kèm lý do). Người gửi phải được chia sẻ mục ở mức đó (403 nếu không).
- Không thông báo, không gửi thư (kể cả thư mời khách: `GrantItemPermissionCommand.SkipGuestInvitation`, không nhận từ JSON) — thư của
  BlueMail là lời mời. Mọi lần cấp vẫn qua `GrantItemPermissionCommand` (chính sách, audit).
- `GET /api/v1/files/{id}/content` → 302 tới URL ký ngắn hạn của `download-url` (Range ở đó).

## Thẻ trao đổi của sản phẩm khác (BlueID hợp đồng mục 9, 07/12/2026)

- Thẻ có `act` (không phải phiên hỗ trợ `act.bid_support`) là sản phẩm khác gọi thay người dùng (BlueMail: luật đổi thẻ BlueMail →
  BlueDrive ở BlueID). Cổng BlueID của BlueDrive giữ nó trong phạm vi luật cấp: ghi (mọi phương thức trừ GET/HEAD/OPTIONS) cần `drive.write`,
  đọc cần `drive.read` hoặc `drive.write`; thiếu → 403 `code = insufficient_scope`. Thẻ của chính người dùng không bị giới hạn ở đây (như trước).
- Audit: dòng do thẻ đó tạo có `actingClient` (= `act.client_id`) trong `detail` (`ICurrentUser.ActingClient`, cùng chỗ với `deviceId`).

## Bộ chọn tệp cho sản phẩm khác (BlueMail D2, 07/12/2026)

- Trang `/picker?origin=<origin của sản phẩm>&multiple=1` mở bằng popup (không nhúng: nginx `frame-ancestors 'self'`), cần đăng nhập
  BlueDrive. Thẻ: Drive của tôi (duyệt thư mục), Gần đây, Được chia sẻ với tôi; chọn một hoặc nhiều tệp.
- Kết quả gửi `window.opener.postMessage` **chỉ tới đúng origin** trong `?origin=` và chỉ khi origin đó có trong `Picker:AllowedOrigins`
  (`GET /api/v1/picker/origins`; `.env` `PICKER_ALLOWED_ORIGINS`, dev `http://localhost:5173`): `{ type: "bluedrive.picker.picked", files:
  [{ id, name, sizeBytes, mimeType, webUrl }] }` hoặc `{ type: "bluedrive.picker.cancelled" }` (nút Huỷ hoặc đóng cửa sổ). Origin không được
  phép / không có opener → trang báo lỗi, không gửi gì. Phép thử E2E `web/e2e/picker.spec.ts`.
- Đăng nhập trong bộ chọn (thêm 08/12/2026, phát hiện khi BlueMail chạy e2e D2 với Drive thật): BlueID trả trang authorize với
  `Cross-Origin-Opener-Policy: same-origin`, nên popup bộ chọn đi qua BlueID thì mất `window.opener` vĩnh viễn. Bộ chọn không bao giờ rời
  origin của Drive: `PickerSession` tự xử lý 401 (`handleSignInHere` trong `api/identity.ts`), hiện nút "Đăng nhập" mở **cửa sổ riêng**
  (`/api/v1/auth/signin?returnUrl=/auth/done`); trang `/auth/done` báo trên `BroadcastChannel("bluedrive.auth")` rồi tự đóng; bộ chọn tải lại
  `/auth/me` và vẫn giữ opener. Không cần BlueID đổi COOP.

## BlueDrive làm máy chủ WOPI cho BlueOffice (07/12/2026)

- Theo hợp đồng `BlueOffice docs/wopi-bluedrive.md` 1.0. Bật khi có `Wopi:DiscoveryUrl` (`.env` `WOPI_DISCOVERY_URL`); không có → mọi
  đường WOPI là 404, nút "Mở bằng BlueOffice" không hiện. ONLYOFFICE giữ nguyên, hai trình soạn song song.
- Token truy cập: JWT RS256 do BlueDrive ký (`iss` = `Wopi:Issuer`, mặc định `App:PublicBaseUrl`; `aud=blueoffice`; `sub`, `name`, `tid`,
  `fid`; 10 giờ), khoá công khai ở `GET /api/v1/wopi/jwks.json`. Khoá riêng: `Wopi:SigningKeyFile` (PEM, ngoài kho mã, bắt buộc ở
  Production); dev/phép thử sinh khoá trong bộ nhớ.
- Đầu cuối tệp `/api/v1/wopi/files/{id}` (`Wopi:FilesBaseUrl`, đúng địa chỉ BlueOffice gọi — chữ ký proof tính trên URL đó): kiểm proof
  (ba cách chấp nhận, ≤ 20 phút, sai → đọc lại discovery một lần rồi mới 500), rồi token khớp `fid`, rồi đóng vai người trong token
  (`HttpContext.User`: quyền, tenant, audit). Quyền xét lại ở **mỗi** lời gọi: mất quyền xem → 404 (không 401).
- CheckFileInfo: `UserCanWrite` = sửa được (hoặc "chỉ mục của mình" với tệp của mình), không bị người khác check-out, không bị khoá ghi;
  `DisableExport`/`DisablePrint` theo quyền tải/in. GetFile trả bản hiện tại, hoặc bản đã xuất bản cho người không xem được bản nháp.
- Khoá WOPI: bảng `wopi_locks` (một dòng mỗi tệp, 30 phút), mọi thay đổi khoá tuần tự qua `pg_advisory_xact_lock` theo tệp. PutFile cần đúng
  khoá; tệp chưa khoá chỉ ghi được khi 0 byte (`editnew`). PutFile đi qua `ValidateUploadCommand` + `CompleteUploadCommand` (hạn mức, loại tệp,
  quét, phiên bản mới, audit) → `X-WOPI-ItemVersion` = id phiên bản mới. PutRelativeFile/đổi tên: 501 (`UserCanNotWriteRelative`).
- Web: `POST /api/v1/files/{id}/office` trả `actionUrl` (urlsrc của discovery, `<ui=UI_LLCC&>` → ngôn ngữ, thêm `WOPISrc`) + token; trang
  `/files/:id/office` POST form (token không nằm trong URL) vào iframe. CSP của nginx là template: `BLUEOFFICE_ORIGIN` thêm vào `frame-src` và
  `form-action` (`NGINX_ENVSUBST_FILTER=^BLUEOFFICE_` để không đụng biến `$host`… của nginx).
- `editnew` (hợp đồng mục 8.6): khi discovery có `editnew` cho loại đó, "Mới → Word/Excel/PowerPoint" tạo tệp **0 byte**
  (`CreateDocumentCommand.Empty`) và mở `/files/:id/office`; mở một tệp 0 byte để sửa thì chọn `editnew`. Không có BlueOffice → mẫu trống
  và ONLYOFFICE như trước. `GET /api/v1/wopi/extensions` → `{ open, create }`.
- Token WOPI nằm trên URL (`?access_token=`, giao thức WOPI): access log của nginx dùng định dạng `bd_noquery` (không chuỗi truy vấn, không
  referer — cả URL tải về có chữ ký cũng thôi bị ghi); `location /api/v1/wopi/` chỉ ghi error log mức `crit` vì error log của nginx in
  nguyên dòng yêu cầu. Log yêu cầu của API (Serilog `RequestPath`) không có chuỗi truy vấn. Caddy dùng chung trên VM (`~/proxy`, ngoài kho)
  không được bật access log cho site này.
- Sự kiện gộp theo hub (S-701, thêm 08/12/2026): `GET /api/v1/hubs/{id}/events` đọc các danh sách Sự kiện người đọc thấy (lọc `Visible` trong
  SQL) ở các site của hub và hub con (`HubSitesAsync`), mỗi danh sách qua chính truy vấn của nó (`EventsQuery` → `ListItemsQuery`: cắt quyền
  mục, duyệt, "chỉ mục của mình"), gộp rồi sắp theo giờ bắt đầu. Tối đa 20 danh sách (`MaxHubEventLists`) — mỗi danh sách một truy vấn, không
  gộp SQL chung vì luật cắt quyền của danh sách nằm ở `ListItemsQuery`. Khối Sự kiện có `source` `list` (mặc định, trang cũ giữ nguyên) |
  `hub`; khối Tin tức và khối Site thêm nguồn `hub` (khối Site đọc danh bạ site lọc `hubId`). Hub được xác định khi trang hiển thị (site là hub → chính nó, không → hub đã gắn), không lưu trong
  thuộc tính khối, nên đổi hub không phải sửa trang.
- Ghim tin (S-318, thêm 08/12/2026): thuộc tính `pinnedIds` (≤ 10) của khối Tin tức, gửi kèm `GET /news?pinnedIds=`. Tin ghim đi qua cùng
  luật cắt quyền/xuất bản/đối tượng nhưng bỏ qua nguồn (ghim được tin của site khác, như SharePoint), đứng đầu theo thứ tự chọn rồi mới tới
  tin của nguồn (không lặp); phân trang trừ số tin ghim người đọc thực sự thấy. Tin ghim lưu trong nội dung trang, nên khi tin bị xoá hay mất
  quyền nó tự biến mất khỏi khối mà không phải sửa trang.
- Lọc tin theo thuộc tính trang (S-318): `DbFn.JsonText` ánh xạ `jsonb_extract_path_text(pages.properties, key)` (hàm có sẵn của PostgreSQL,
  không migration), so bằng đúng giá trị dạng chữ — đủ cho cột chữ/lựa chọn; cột nhiều giá trị và số chưa lọc được theo nghĩa của chúng.
  Một điều kiện (SharePoint cho nhiều) để giữ ô cài đặt đơn giản; tin ghim không bị bộ lọc này loại (ghim là chủ ý của người sửa).
- Tên site theo ngôn ngữ (S-208): `SiteLanguages.Titles` (ngôn ngữ → tên) nằm trong jsonb `sites.languages` sẵn có (không migration), chỉ cho
  ngôn ngữ dịch của site, ≤ 255 ký tự, bỏ ký tự điều khiển. Tên gốc vẫn là tên của Space (danh bạ, tìm kiếm, quản trị dùng tên gốc); bản dịch
  chỉ đổi phần hiển thị trong site (đầu trang, chân trang) theo ngôn ngữ giao diện — như tên site đa ngôn ngữ của SharePoint.
- Chuyển hướng site khoá "Không truy cập" (S-113): cài đặt tổ chức `bluesite.no_access_redirect_url` (kiểu `https_url`: rỗng hoặc https tuyệt
  đối ≤ 2000 ký tự). Địa chỉ site vẫn trả 403 (mã `site_locked`) kèm `redirectUrl` trong ProblemDetails (`AppException.Extensions`), web chuyển
  trang — không chuyển hướng HTTP ở máy chủ vì địa chỉ site là trang của SPA; API bên trong vẫn 404.
- Nhiều điều kiện thuộc tính trang cho khối Tin (S-318): API `propertyKey`/`propertyValue` lặp (cặp theo thứ tự, tối đa 5, ghép AND, mỗi điều
  kiện một `jsonb_extract_path_text`); khối có 3 cặp ô cố định (`propertyKey`, `propertyKey2`, `propertyKey3`) — trang cũ giữ nguyên lược đồ.
- Cột tính toán trong kiểu nội dung (S-601): `CtColumn.Formula/ResultType`; công thức kiểm khi lưu trên cột của kiểu (riêng + kế thừa + tiêu
  đề, không vòng) bằng chính bộ kiểm của danh sách. `ContentTypeSync` ghi công thức vào cột của danh sách và chạy `RecalculateAllAsync` khi cột
  mới hoặc công thức đổi; thư viện tài liệu bỏ qua cột này (thư viện chưa tính cột tính toán). Tra cứu vẫn chỉ tạo ở danh sách.
- Cột sắp thứ hai của dạng xem danh sách (S-403): `library_views.sort_by2/sort_descending2`. Trang có hai cột sắp đọc bằng OFFSET (như dạng
  xem nhóm, `pagedByNumber`), không con trỏ: con trỏ trên hai cột có thể trống cần nhiều khoảng ghép `OR` — đúng thứ làm PostgreSQL đọc cả
  danh sách (mục 14). Đường một cột (chỉ mục `(expr NULLS FIRST, id)` + con trỏ theo hàng) giữ nguyên, nên số đo 1 triệu mục không đổi; dạng
  xem hai cột trên danh sách rất lớn nên kèm bộ lọc theo cột có chỉ mục.
- "Chia sẻ với người ngoài" của lượt dùng site (S-901): đọc trực tiếp `share_links` (phạm vi `anyone`, chưa thu hồi, chưa hết hạn) và
  `acl_entries` của khách trên các nút của site — không qua số liệu đêm. Chỉ trả cho người có `ManagePermissions` trên site (với người khác
  trường là `null`): danh sách nêu tên mục mà người xem báo cáo có thể không mở được, như báo cáo quyền của chủ site.
- Bản nháp riêng tư của trang (S-201): cờ `pages.is_private_draft`, không phải ACL riêng — dữ kiện `FileFacts.PrivateDraft` trong
  `Restrictions.Apply` cắt mọi quyền (kể cả quyền Chỉnh sửa/Duyệt/Xem nháp của site) trừ người tạo; câu liệt kê trang lặp lại luật trong SQL.
  Cờ tắt khi xuất bản lần đầu và khi gửi duyệt (người duyệt phải xem được); gỡ xuất bản sau đó là bản nháp thường. Như SharePoint, quản trị
  hệ thống (`doc.admin`) cũng không thấy — chỉ thấy khi người tạo xuất bản/gửi duyệt hoặc trang bị xoá theo site.
- "Xem nhiều nhất" của khối Nội dung nổi bật (S-319): đếm lượt xem gốc 30 ngày (`page_views`/`file_views`, chỉ mục `(id, viewed_at)`) bằng truy vấn
  con trong cùng câu SQL đã cắt quyền — không dùng bảng số liệu ngày (tính lại mỗi đêm, theo site chứ không theo mục). Mục danh sách không có
  lượt xem nên xếp sau. "Xu hướng": lượt xem 7 ngày gần nhất trừ 7 ngày trước đó (tăng nhiều lên đầu, rồi theo lượt xem gần đây) — đơn
  giản, giải thích được cho người dùng; SharePoint không công bố công thức.
- Bí mật nằm trong đường dẫn (link chia sẻ `/s/{token}`, form công khai `/forms/{token}`, vé tải `/api/v1/content/{ticket}`,
  `public/s`, `list-forms`, `office/public-config`): log yêu cầu của API (`LogRedaction`, Serilog `GetMessageTemplateProperties`) và access
  log nginx (`map $request_uri $bd_log_uri`) ghi `/s/***` — hai danh sách tiền tố phải giữ khớp nhau (phép thử `LogRedactionTests`). Còn
  lại: error log của nginx khi API không phản hồi in nguyên dòng yêu cầu (chỉ khi lỗi upstream; đường WOPI đã ở mức `crit`).
- Phép thử `WopiTests` dùng `FakeBlueOffice` (discovery + ký proof, xoay khoá).

## Làm nóng API khi khởi động (07/12/2026)

- BlueAdmin cho mỗi sản phẩm 3 giây để trả thẻ trang chủ (`/blueadmin/v1/summary`); quá hạn thì hiện "không phản hồi" và không tự thử lại.
  Tiến trình vừa khởi động (dựng mô hình EF, biên dịch truy vấn, JIT, lần dùng đầu của bộ xác thực) từng mất hơn 3 giây ở lần gọi đầu.
- `StartupWarmup` (hosted service) chạy sau `ApplicationStarted`: các truy vấn của thẻ tóm tắt (`BlueAdminOverviewController.CountsAsync`)
  và báo cáo adoption với tenant rỗng (`Guid.Empty`, chỉ cần hình dạng câu truy vấn), rồi một yêu cầu không có thẻ hợp lệ qua cổng
  loopback (401). Lỗi chỉ ghi log, không chặn API. Dev: ~0,8 giây; lần gọi đầu sau đó ~20 ms.

## Bảng số liệu nhanh dạng biểu đồ (S-317, 2026-12-08)

- Khối `quickStats` thêm `display` = `numbers` | `bar` | `pie` (mặc định con số). Biểu đồ chỉ vẽ khi có cột đếm theo (`groupBy`); các con số
  luôn hiện dưới biểu đồ — vừa là nhãn trực tiếp vừa là bảng thay cho người không phân biệt màu.
- Biểu đồ cột: ngang, một màu (một chuỗi số liệu, không chú giải). Biểu đồ tròn: bảng 7 màu phân loại theo thứ tự cố định, kiểm bằng
  `validate_palette.js` (dataviz) trên nền sáng `#ffffff` và nền tối `#141414` — đều đạt; giá trị thứ 8 trở đi gộp "Khác" (màu chữ mờ),
  không sinh thêm màu. Nền tối của site (theme tối) dùng bộ màu tối riêng.
- `recharts` (đã có trong gói) nạp lười: trang không có biểu đồ không tải thư viện.
- Không làm: nhập số liệu tay như Quick chart của SharePoint — số liệu tay trên trang không cắt quyền và lỗi thời ngay; dùng danh sách.

## Địa chỉ chạy thật của BlueMail và BlueOffice (2026-12-08)

- BlueMail: `https://mail.bluestar.com.vn` (theo BlueMail `docs/14-chay-that.md`) → `PICKER_ALLOWED_ORIGINS`. Bản thử cũ
  `bm.bluestar.com.vn` đã bỏ, không thêm.
- BlueOffice: `https://office.bluestar.com.vn`; `WOPI_DISCOVERY_URL=https://office.bluestar.com.vn/hosting/discovery`,
  `BLUEOFFICE_ORIGIN=https://office.bluestar.com.vn` (theo BlueOffice `docs/wopi-bluedrive.md` §2; `urlsrc` trả về dạng
  `https://office.bluestar.com.vn/edit?action=…`). Dev giữ `http://localhost:5310/hosting/discovery`.
- Hai tên miền chưa có bản ghi DNS (08/12/2026): ghi vào `deploy/.env.example` làm giá trị chạy thật; `.env` trên VM chỉ đổi khi chủ dự án
  xác nhận trực tiếp, và BlueOffice chỉ bật được khi có DNS + khoá ký trong `deploy/wopi/`.
- **Đã bật trên VM (08/12/2026, chủ dự án xác nhận)**: `.env` thêm `WOPI_DISCOVERY_URL`, `BLUEOFFICE_ORIGIN`,
  `WOPI_SIGNING_KEY_FILE=/app/wopi/signing.key.pem`, `PICKER_ALLOWED_ORIGINS=https://mail.bluestar.com.vn` (bản sao lưu
  `.env.bak-truoc-wopi-*`). Khoá RSA 3072 sinh trên VM trong container dùng một lần (image API, không mạng), chủ root, quyền 400 —
  thư mục `deploy/wopi` do Docker tạo thuộc root nên user `hung` không ghi trực tiếp được. Chỉ tạo lại `api` và `web`.
  Đổi khoá: xoá tệp rồi sinh lại như trên và tạo lại `api` — token cũ hết hiệu lực, BlueOffice đọc khoá mới qua JWKS (`kid` mới).
- **WOPI PostMessage (08/12/2026)**: CheckFileInfo gửi `PostMessageOrigin` (origin của web, `App:PublicBaseUrl` — trang chứa iframe, không
  phải `Wopi:Issuer`), `ClosePostMessage`, `FileSharingPostMessage`, `FileVersionPostMessage`, `FileVersionUrl`; `FileSharingUrl` cũng lấy
  địa chỉ web (trước lấy `Issuer`, ở dev là cổng API). Trang `/files/:id/office` gửi `Host_PostmessageReady` mỗi lần khung tải, chỉ đọc
  tin đến từ đúng origin của `actionUrl` **và** đúng `contentWindow` của iframe: `UI_Close` → đóng, `UI_Sharing` → hộp chia sẻ của
  BlueDrive, `UI_FileVersions` → tab phiên bản. E2E `wopi.spec.ts` dùng trang soạn giả (`page.route`), không cần BlueOffice.
- **Đổi tên từ trình soạn (WOPI `RENAME_FILE`, 08/12/2026)**: `SupportsRename=true`, `UserCanRename` = quyền ghi và tệp không bị khoá.
  `X-WOPI-RequestedName` là phần tên không đuôi, mã UTF-7 (tự giải mã — `Encoding.UTF7` của .NET bị khai tử); đi qua `RenameFileCommand`
  (giữ đuôi, tên trùng thì tự đánh số như mọi lần đổi tên) và trả `{"Name": <phần tên đã dùng>}`. Khoá WOPI của người khác → 409; tên
  bị từ chối → 400 + `X-WOPI-InvalidFileNameError` **tiếng Anh** (giá trị header phải ASCII). Trang chứa nhận `File_Rename` và làm mới dữ liệu.

## Góp ý về sản phẩm cho BlueAdmin (P-DRIVE-14, hợp đồng BlueAdmin 11.1, 08/12/2026)

- Người dùng gửi góp ý từ menu người dùng ("Gửi góp ý"): loại (khen / báo lỗi / đề xuất), điểm 1–5 tuỳ chọn, phần của sản phẩm (9 phần cố
  định: tệp, chia sẻ, soạn thảo, đồng bộ, site, tìm kiếm, di động, quản trị, khác), nội dung ≤ 4.000 ký tự, đồng ý cho quản trị viên liên hệ.
  `POST /api/v1/feedback`; nền tảng `web` (desktop/di động gửi `desktop`/`android`/`ios` khi có giao diện).
- Bảng `analytics.product_feedback` theo tenant. **Người gửi chỉ được lưu khi họ đồng ý liên hệ** (`user_id` null nếu không) — hợp đồng chỉ
  đòi không trả danh tính, BlueDrive không giữ luôn cho chắc. Không tệp đính kèm, ảnh chụp hay nhật ký máy.
- `GET /blueadmin/v1/feedback` (quản trị viên BlueDrive, như `audit`): `from`/`to` bắt buộc tối đa 90 ngày, `kind` (PRAISE/PROBLEM/SUGGESTION,
  sai → `validation_failed`), `top` 1–200 (mặc định 100), mới nhất trước, con trỏ `(submitted_at, id)`; `areaLabel` theo `Accept-Language`.
  Web chưa có số phiên bản nên `appVersion` của web là null.
- Phép thử: `BlueAdminContractTests.Product_feedback_reaches_BlueAdmin_with_the_sender_only_when_they_allowed_contact`, e2e `feedback.spec.ts`.

## Khảo sát mức sẵn lòng giới thiệu (P-DRIVE-25, hợp đồng BlueAdmin 10.5, 31/12/2026)

- Thẻ ở góc màn hình web hỏi "Bạn có muốn giới thiệu BlueDrive cho đồng nghiệp không?" (0–10), kèm phần của sản phẩm và lời bình đều tuỳ chọn; đóng được.
  Hiện sau khi người dùng đã ở trong ứng dụng một phút. Khách không bị hỏi. Ứng dụng máy tính và di động chưa hỏi.
- Máy chủ quyết định (`POST /api/v1/feedback/nps/ask`), trình duyệt chỉ hỏi mỗi ngày một lần: không hỏi trong 14 ngày đầu, mỗi người nhiều nhất một lần trong 90 ngày.
  "Đã hỏi" tính từ lúc máy chủ trả lời có, dù người đó đóng thẻ; nhiều thẻ trình duyệt cùng hỏi thì chỉ một thẻ hiện (một câu `UPDATE` có điều kiện).
- "Ngày đầu" là lần đầu máy chủ thấy người đó gọi `ask`, ghi cả khi khảo sát đang tắt. Không dùng ngày tạo tài khoản hay ổ cá nhân vì vòng đồng bộ danh bạ tạo chúng
  trước khi người đó dùng. Hệ quả: người đã dùng từ trước cũng chờ 14 ngày sau khi nâng cấp.
- **Câu trả lời không nối được với người**: `analytics.nps_answers` chỉ có ngày, điểm, phần (mã ngẫu nhiên, không phải v7 vì v7 mang giờ); `analytics.nps_people` chỉ giữ
  ai được hỏi ngày nào và đã trả lời chưa. Lời bình đi qua `product_feedback` không tên người gửi (9–10 khen, 7–8 đề xuất, 0–6 vấn đề).
- Cài đặt `feedback.nps_survey` (BlueAdmin: `npsSurvey`), **bật sẵn** như Microsoft và BlueMail (Hung chọn 31/12); tổ chức tắt được. Tắt giữa chừng thì thẻ đang mở vẫn gửi được câu trả lời.
- Phép thử: `BlueAdminContractTests.The_recommendation_survey_asks_seldom_and_reports_answers_without_names`, `web/e2e/layout/nps.layout.ts`.

## Người đã mở tệp (như "file viewers" của OneDrive, 08/12/2026)

- Nguồn là `recent_items` (mỗi người một dòng mỗi tệp, lần mở gần nhất) chứ không phải `analytics.file_views`: bảng sau chỉ ghi tệp trong
  site, chia theo tháng và chưa có hạn xoá — ghi mọi lần xem của cả Drive vào đó là phình không giới hạn. Hệ quả có chủ ý: người tự xoá tệp
  khỏi "Gần đây" thì cũng không còn trong danh sách; lần tải lên/sửa cũng tính là "đã mở". Thêm chỉ mục `(item_id, accessed_at)`.
- `GET /api/v1/files/{id}/viewers`: chỉ người có quyền sửa tệp (`EditItems`, người chỉ đọc nhận 403), tối đa 100 người mới nhất + tổng số.
  Cài đặt `share.show_file_viewers` (mặc định bật, như SharePoint) tắt toàn bộ; tệp nằm trong thư viện của site còn phải theo
  `bluesite.track_viewers` (site đã chọn không ghi tên người xem thì ở đây cũng không hiện).
- **Không làm "kiểu liên kết mặc định"** của SharePoint: liên kết "trong tổ chức"/"bất kỳ ai" của BlueDrive cấp quyền ngay khi tạo và tab
  Liên kết tự tạo liên kết lúc mở, nên mặc định rộng hơn "Hạn chế" biến việc mở hộp chia sẻ thành việc cấp quyền.
- Nút ⓘ (thông tin) của trình xem tệp chỉ có biểu tượng, không có tên truy cập được → thêm `aria-label` + `aria-pressed`.

## Khách chia sẻ tiếp mục không do họ tạo (như "Allow guests to share items they don't own" của SharePoint, 11/12/2026)

- Kiểm lại hành vi cũ: vai trò "Khách" không có `doc.share`, nhưng vai trò chỉ giới hạn quyền có được nhờ là thành viên Space; quyền cấp thẳng
  trên mục thì giữ nguyên → khách được chia sẻ "Chỉnh sửa" trở lên đã chia sẻ tiếp được (giống mặc định bật của SharePoint), chỉ là không tắt được.
- Cài đặt `guest.can_share` (mặc định bật, giữ hành vi cũ). Tắt: bộ máy quyền bỏ `ShareInternal | ShareExternal | CreateLinks | ManagePermissions`
  của khách trên mục không do họ tạo (`Restrictions.User.NoResharing`, áp trong `Restrictions.Apply`) → các lối chia sẻ đọc quyền từ bộ máy
  (cấp quyền, tạo/sửa liên kết, quyền truy cập chung, nút Chia sẻ của giao diện) cùng theo, không phải sửa từng handler. Đọc, sửa, tải lên vẫn
  như mức được cấp. Như SharePoint, tắt cài đặt không gỡ những gì khách đã chia sẻ; người tạo liên kết vẫn tự gia hạn được liên kết của mình
  (`RenewalHandlers`, luật chung cho mọi người tạo liên kết) — chủ mục thu hồi ở tab Liên kết nếu cần.
- "Của họ" = tệp/mục danh sách/trang có `CreatedBy` là khách (hoặc nút của Drive họ sở hữu). Thư mục không có người tạo trong facts → không bao giờ
  là của khách; chấp nhận vì khách tạo thư mục trong thư mục được chia sẻ hiếm và chủ thư mục cha vẫn chia sẻ được.
- Là khách hay không được đệm cùng danh sách principal theo `membership_versions` (đổi loại tài khoản chiếu lại membership nên tăng phiên bản),
  không thêm truy vấn cho quyết định đã đệm. `tenant_settings` thêm vào `PermissionGeneration.Tables`: đổi cài đặt của tenant (cả `share.*`)
  xoá quyết định quyền đệm L0 ngay trong tiến trình, trước đây chỉ `system_settings` được tính.
- `ExplainAsync` ghi lý do ("Tổ chức không cho khách chia sẻ tiếp…"). `ReferencePermissionEvaluator.UserContext` có cờ cùng tên (mặc định tắt).
- Chưa đưa lên BlueAdmin: hợp đồng mục 9 chưa có trường này (đề xuất `guestsCanShare`).

## Chỉ nhóm được chỉ định mới chia sẻ ra ngoài (như SharePoint, 12/12/2026)

- Thiết đặt `share.external_groups` (tên nhóm, để trống = mọi người), kiểm thành viên qua `principal_memberships` (đã phẳng, gồm nhóm lồng)
  giống `bluesite.licensed_groups`. Áp cho **người chia sẻ**, không phải một tầng của mục: tầng của mục vẫn tính như cũ.
- "Ra ngoài" = khách (đích `guest` của lệnh cấp quyền, kể cả qua email và qua tin nhắn của sản phẩm khác; liên kết "người cụ thể" có khách),
  liên kết "Bất kỳ ai" (tạo, đổi, gia hạn), gia hạn quyền của khách. Quyền và liên kết đã có từ trước **không** bị thu lại khi thiết đặt đổi —
  quản trị dùng báo cáo chia sẻ ra ngoài để rà.
- Quản trị viên cũng chịu luật (không có ngoại lệ ngầm; muốn chia sẻ ra ngoài thì vào nhóm). Trên web, lựa chọn "Bất kỳ ai có liên kết" bị khoá kèm lý do.
- Phép thử: `SharingModelTests.Only_members_of_the_listed_groups_share_outside_the_organisation`.

## Quyền của khách tự hết hạn (như "Guest access expiration" của SharePoint, 13/12/2026)

- Thiết đặt `guest.access_expire_days` (mặc định 0 = tắt). Hạn tính **từ lúc cấp, đổi hạn hoặc gia hạn** (`SharingPolicy.GuestExpiryAsync`):
  ngày ngắn hơn giữ nguyên, dài hơn hoặc không có hạn bị đưa về hôm nay + N — không từ chối, để chia sẻ cho nhiều người một lần không hỏng
  vì một khách. Chủ mục gia hạn được, mỗi lần tối đa N ngày nữa.
- Chỉ áp cho mục cấp đích `guest`; quyền khách đã có trước khi bật thiết đặt giữ hạn cũ tới lần đổi/gia hạn sau. Hết hạn đi qua đường hết hạn
  sẵn có (`ExpiryReminders`: nhắc trước 3 ngày, báo khi hết).
- Liên kết "người cụ thể" có khách không đổi (liên kết có hạn riêng); BlueID vẫn quyết định tài khoản khách còn hay không.

## Kiểu liên kết mặc định (như "File and folder links" của SharePoint, 13/12/2026)

- Thiết đặt `share.default_link_scope` (`existing` mặc định / `organization` / `anyone`) và `share.default_link_level` (`view` / `edit`).
- Máy chủ hẹp lại cho từng mục và từng người (`SharingPolicyHandlers.DefaultLinkAsync`, trả trong `GET /items/{id}/sharing-policy`):
  `anyone` mà tầng nào cấm hoặc người không được chia sẻ ra ngoài → `organization`; không có quyền chia sẻ, hoặc luật Space
  (`EnsureCanShareAsync`) chặn → `existing`; `edit` chỉ khi người sửa được mục, liên kết "bất kỳ ai" được phép sửa
  (`share.link_allow_edit`) và Space không khoá. Nhờ vậy liên kết tạo theo mặc định không bao giờ bị từ chối.
- Lý do "Khác có chủ ý" ngày 08/12/2026 vẫn đúng: liên kết trong tổ chức / bất kỳ ai cấp quyền ngay khi tạo. Vì vậy tab Liên kết chỉ **tự tạo**
  liên kết khi mặc định là `existing` (như trước); mặc định rộng hơn thì hiện nút "Tạo liên kết" kèm câu "ai mở được, quyền gì" — mở hộp
  thoại không bao giờ tự chia sẻ. Tab cũng luôn ghi liên kết hiện tại mở được cho ai.
- BlueAdmin mục 9: `defaultLinkScope` (`EXISTING`/`ORGANIZATION`/`ANYONE`), `defaultLinkLevel` (`VIEW`/`EDIT`), kiểu `enum`, `tags: ["security"]`.

## Xoá vĩnh viễn site đã xoá (như "Permanently delete" của Deleted sites, 13/12/2026)

- `DELETE /api/v1/sites/{id}/purge`: chỉ quản trị BlueSite (`SiteAccess.DemandAdminAsync`, như khôi phục), chỉ site đang ở thùng rác
  (400 nếu chưa xoá), bị giữ lại theo chính sách lưu giữ → 409. Đi đúng đường xoá hẳn sau 93 ngày: tách `SpaceHandlers.PurgeAsync` thành
  `SpacePurger` dùng chung (Space thủ công, site thủ công, việc nền 93 ngày); dòng `site.sites` đi theo Space qua khoá ngoại cascade, địa chỉ
  site được giải phóng.
- Nhật ký: một dòng `Purge` cho site (ghi trước, vì dòng site mất cùng Space) + dòng `Purge` của Space với lý do `manual_site`.
- Giao diện: ngăn hành động của site đã xoá trong trung tâm quản trị BlueSite có "Xoá vĩnh viễn" (hỏi lại) cạnh "Khôi phục".

## Cài đặt khách trong BlueAdmin mục 9 (13/12/2026)

- Mục 9 của hợp đồng BlueAdmin là danh sách trường tự mô tả, nên thêm trường không cần đổi hợp đồng: `guestAllowedDomains`,
  `guestBlockedDomains` (kiểu `text` — hợp đồng không có kiểu danh sách chuỗi; mỗi dòng một tên miền, nhận cả dấu phẩy, bỏ `@` đầu, chữ thường;
  không giống tên miền → `validation_failed`), `guestAccessExpireDays` (`int` 0–3650), `guestsCanShare` (`bool`); đều `tags: ["security"]`.
- Chưa khai `share.external_groups`: hợp đồng không có kiểu nhóm (chỉ `user`/`users`); tên nhóm gõ tay qua `text` dễ sai — để trong trang
  quản trị BlueDrive (đường `deepLink`). Phép thử: `BlueAdminContractTests.Guest_settings_are_offered_to_BlueAdmin_and_written_back`.
- Đề xuất 7: `siteDefaultQuotaBytes` (`bytes`, nhóm `site`, quản trị BlueSite sửa được như `siteCreation`) ↔ `bluesite.default_quota_gb`;
  0 bị từ chối (site mới phải có dung lượng). Múi giờ mặc định không đưa lên: hợp đồng chưa có kiểu múi giờ.

## BlueAdmin: site đã xoá và khôi phục (mở rộng P-DRIVE-12, 13/12/2026)

- `GET /blueadmin/v1/sites?status=active|deleted` (mặc định `active`, giá trị khác → `validation_failed`); mỗi mục thêm `deletedAt`
  (null với site đang hoạt động). `POST /blueadmin/v1/sites/{id}/restore` → mục site đã khôi phục (+ `ETag`), site không ở thùng rác → 404
  `site_not_found`; quyền ghi như các lệnh ghi khác (phiên hỗ trợ chỉ đọc). Đi qua `RestoreSiteCommand` như trung tâm quản trị BlueSite.
- Chỉ thêm, không đổi gì cũ: GET/PATCH/DELETE một site đã xoá vẫn 404 như trước. "Xoá vĩnh viễn" có từ P-DRIVE-23 (mục sau).

## BlueAdmin: khách, `DRIVE_ADMIN`, `required`, xem trước nghỉ việc, xoá vĩnh viễn site (P-DRIVE-19 → 23, 27/12/2026)

- **P-DRIVE-19.** Tìm người ở bản sao của BlueDrive trước, không có thì hỏi danh bạ BlueID (`BlueAdminPeople`); chỉ người BlueID không có mới 404. Khách và
  người chưa chép về: thẻ chỉ có trạng thái (`groups`, `fields`, `links` rỗng), nghỉ việc `steps: []`, chạy một bước → 404 `step_not_found`. Trạng thái là
  trạng thái thật: khách có giấy phép và đã có ổ là `PROVISIONED`, tài khoản bị khoá là `DISABLED`. Không đọc được danh bạ trong 2,5 giây → 503
  `directory_unavailable`, không phải 404.
- **P-DRIVE-20.** `DRIVE_ADMIN` trong `bid_admin_roles` (hợp đồng BlueID 3.1, 1.27) bằng `Drive.Admin` ở **cả** BlueDrive, không riêng `/blueadmin/v1`: vai trò
  cục bộ được cập nhật từ mọi thẻ, nhận ở một nơi và bỏ ở nơi khác thì quyền sẽ bật tắt theo thẻ dùng sau cùng. `SITE_ADMIN` **không** nhận: hợp đồng BlueID
  không có mã đó.
- **P-DRIVE-21.** `required: true` cho đúng những trường từ chối `null` (suy từ chính hàm ghi của trường); không bắt buộc: `guestAllowedDomains`,
  `guestBlockedDomains`, `logoUrl`. Gửi `null` cho trường bắt buộc → `field_required`.
- **P-DRIVE-22.** `dryRun: true`: bước thiếu/sai tham số → `WOULD_FAIL` kèm lý do, bước khác vẫn thử. Vẫn trả lỗi cả yêu cầu: bước lạ (404), bước lặp lại (400), hai
  bước xung đột (409 `step_conflict`). `dryRun: false` giữ `400`.
- **P-DRIVE-23.** `deletedBy` đọc từ nhật ký kiểm toán (xoá site hoặc xoá Space chứa site) nên có cả với site đã xoá trước đây; `restoreUntil` = ngày xoá + 93
  ngày, `null` khi đang bị giữ. `POST …/sites/{id}/purge`: chỉ site ở thùng rác, đang bị giữ → 409 `site_on_hold`. Chạy ngay trong yêu cầu như nút của trung
  tâm quản trị BlueSite: site rất nhiều tệp có thể lâu hơn 10 giây BlueAdmin chờ; khi đó hỏi lại danh sách đã xoá để biết kết quả.

## BlueAdmin: ô ứng dụng tuỳ chỉnh trong trình chuyển ứng dụng (P-DRIVE-15, 13/12/2026)

- Web có nút trình chuyển ứng dụng ở đầu trang (`components/AppLauncher.tsx`, dùng chung BlueDrive/BlueSite), chỉ hiện khi có ô. Máy chủ
  `GET /api/v1/launcher/tiles` → `{ items: [{ id, name, url, description, iconUrl }] }`, luôn 200: khách, chưa cấu hình, BlueAdmin không trả lời,
  đổi thẻ bị từ chối → danh sách rỗng (ghi cảnh báo, thử lại cho người đó sau 5 phút).
- Lấy thẻ: Token Exchange bằng gói (`IBlueIdTokenExchange`, hợp đồng BlueID 9 + 3.5 bản 1.38) — thẻ của người dùng cho BlueDrive (bearer
  của desktop/di động hoặc thẻ lưu trong phiên web) đổi lấy `launcher.read` của `BlueId:AdminResource`, rồi `GET {BlueId:AdminUrl}/api/launcher/tiles`.
  Ô giống nhau cho cả tổ chức → đệm theo `tid` 1 giờ (đúng `max-age` của hợp đồng BlueAdmin 2.5). Chỉ giữ ô có `url` https, `iconUrl` không https
  thì bỏ biểu tượng, tối đa 24 ô.
- Giới hạn đã biết: phiên web không làm mới thẻ BlueID (refresh token xoay vòng, hai tab làm mới cùng lúc = dùng lại → BlueID thu hồi cả phiên),
  nên khi thẻ trong phiên đã hết hạn và đệm của tổ chức trống thì không có ô cho tới lần đăng nhập sau. Muốn hơn thế phải có cơ chế làm mới
  thẻ một-người-một-lúc cho phiên web — chưa làm.
- Phép thử: `LauncherTilesTests` (BlueID giả có Token Exchange `launcher.read`, BlueAdmin giả trả ô theo `tid`). Gói hiện tại 1.20.0 đã có
  `IBlueIdTokenExchange`; khi BlueID phát hành 1.38.0 thì nâng gói và kiểm thật với BlueAdmin dev.
- **14/12/2026: nâng gói lên 1.38.0.** Hợp đồng BlueID ghi mọi bản 1.21–1.38 "không đổi API, không bỏ, không đổi nghĩa gì sẵn có"; riêng
  1.36.1 phụ thuộc .NET 10.0.16 nên `Microsoft.AspNetCore.Authentication.JwtBearer`/`OpenIdConnect` của API nâng từ 10.0.15 lên 10.0.16
  (không nâng thì NU1605 — hạ phiên bản). Phép thử tích hợp BlueID (`BlueIdPackageContractTests`, `BlueId*`), `LauncherTilesTests`,
  `StorageTests`, `DashboardTests`: 79/79. Chưa kiểm thật đầu cuối: BlueAdmin chưa có bản chạy thật và `id.bluestar.com.vn` chưa công bố
  `launcher.read` — khi có thì đặt `BLUEADMIN_URL`/`BLUEADMIN_RESOURCE` trên VM.

## BlueAdmin: thông điệp của tổ chức (P-DRIVE-16, 24/12/2026)

- Hợp đồng BlueAdmin 2.6. Máy chủ `GET /api/v1/launcher/messages` → `{ items: [{ id, title, body, buttonText, buttonUrl, urgent, endAt }] }`, luôn 200
  (khách, chưa cấu hình, lỗi → danh sách rỗng); `POST /api/v1/launcher/messages/{id}/events` `{ event: SHOWN | CLICKED | DISMISSED }` → 204, gửi hỏng thì bỏ.
  Cùng thẻ `launcher.read` và cùng cấu hình `BLUEADMIN_URL`/`BLUEADMIN_RESOURCE` với ô ứng dụng (P-DRIVE-15).
- BlueAdmin lọc theo người nên đệm theo người và ngôn ngữ, 5 phút, kể cả khi lỗi. Đóng thì gỡ khỏi bản đệm ngay và nhớ thêm ở trình duyệt, vì nút API
  khác còn giữ bản cũ hoặc BlueAdmin có thể chưa nhận được. Quá `endAt` thì máy chủ không trả và màn hình tự đọc lại đúng lúc đó.
- Web hiện ở đầu mọi trang, dưới thông báo của nhà vận hành; chữ thuần, nút mở thẻ mới. `SHOWN` chỉ gửi khi thẻ trình duyệt đang được nhìn, một lần mỗi lượt mở.
- Giới hạn: như ô ứng dụng, phiên web không làm mới thẻ BlueID. Thẻ hết hạn thì không đọc được thông điệp mới cho tới lần đăng nhập sau, và ở đây không có
  bản đệm chung của tổ chức để bù. Ứng dụng desktop chưa hiện thông điệp.
- App di động hiện ở đầu Trang chủ (`components/OrgMessages.tsx`), tính là đã xem khi Trang chủ đang mở, app ở trước và không khoá. App tự làm mới thẻ nên không có giới hạn trên.
- Phép thử: `OrgMessagesTests` (BlueAdmin giả), `orgMessages.layout.ts`, `orgMessagePlan.test.mjs`. Chưa thử với BlueAdmin thật: API của họ chưa có ở bản dev (24/12/2026).

## Tiếng Anh là ngôn ngữ mặc định của mọi màn (14/12/2026)

- Yêu cầu của anh Hung cho mọi app Blue: giao diện mặc định tiếng Anh, tiếng Việt là lựa chọn trong cài đặt (không xoá bản dịch vi).
- Web: các màn BlueDrive trước chỉ có `vi*.json` (tiếng Anh rơi về tiếng Việt) → thêm `en.json`, `en.collab.json`, `en.ops.json`
  (khoảng 2.100 chuỗi). `initialLanguage()` mặc định `en`, `fallbackLng: 'en'`, `<html lang="en">`; ngôn ngữ chỉ đổi qua menu, **không**
  lấy theo trình duyệt. `check-locales.mjs` kiểm đủ khoá ở cả bốn cặp en/vi, khoá viết trong code phải có trong tệp `en`.
- Chính tả tiếng Anh theo `en.sites.json` có sẵn (Anh-Anh: organisation, licence).
- Web và mobile gửi `Accept-Language` là ngôn ngữ đã chọn (không phải của trình duyệt) để máy chủ trả thông báo theo đó.
- Mobile: `src/i18n/en.ts` (cùng khoá với `vi.ts`), `useLanguage` lưu lựa chọn trong SecureStore, đọc trước màn đầu tiên; đổi ngôn ngữ
  ở Cài đặt › Giao diện › Ngôn ngữ dựng lại ngăn xếp màn.
- E2E hiện có chọn phần tử theo nhãn tiếng Việt → trạng thái đăng nhập của E2E đặt `bd.language = vi` (`auth.setup.ts`, `signIn`).
- Máy chủ (14/12/2026): thông báo trả về (ProblemDetails: tiêu đề, nội dung, lỗi từng trường) theo `Accept-Language` của request —
  mặc định tiếng Anh, chỉ `vi…` giữ tiếng Việt. Code vẫn viết thông báo bằng tiếng Việt; `src/BlueDrive.Api/Localization/ServerText.en.json`
  (khoảng 1.000 mục, sinh từ các chuỗi trong dòng `throw`/`…Exception(`/`WithMessage(`/`ProblemFactory.Create(`…) ánh xạ câu hoặc mẫu câu
  (`{0}` cho giá trị chèn) sang tiếng Anh; `ServerText.Localize` dùng ở `ProblemFactory.Create` (một chỗ cho mọi lỗi). Không dịch trong code
  vì nhiều chỗ so khớp nội dung câu tiếng Việt (vd. `PageStore` tìm "dành riêng"). Phép thử: `ServerTextCatalogueTests` (mọi câu thông báo
  trong code phải có bản tiếng Anh — thêm câu mới mà quên là đỏ), `ServerLanguageTests`. Phép thử tích hợp cũ gửi `Accept-Language: vi`
  (`ApiFactory.ConfigureClient`). Còn tiếng Việt: email/thông báo hệ thống, báo cáo xuất, nhật ký kiểm toán (lưu sẵn trong CSDL) — phần sau.
- Bố cục co giãn (14/12/2026): `web/e2e/layout/` đo mọi màn (route của `src/routes.tsx` và route con của `SitePage`, 69 màn) ở
  375×812, 768×1024, 1366×768, 1920×1080, sáng và tối (web chưa có giao diện tối riêng — tối = `prefers-color-scheme: dark`). API giả
  (`mockApi.ts`) trả dữ liệu mẫu sinh từ kiểu TypeScript của các lời gọi `api.get<T>()` với chuỗi dài, tên dài, nhiều dòng — để lộ chỗ
  tràn. Lỗi: trang cuộn ngang, phần tử nằm ngoài cửa sổ (trừ khi nằm trong vùng cuộn/cắt), nút bị cắt chữ, điều khiển trên thanh đầu
  chồng nhau. Chạy trong `ci.ps1` và job Web của CI (`playwright.layout.config.ts`, máy chủ `vite preview` sau `npm run build`);
  `LAYOUT_AUDIT=1` ghi ảnh chụp + `layout-report/report.json` thay vì báo đỏ. Lỗi đã sửa: thanh đầu (tên ứng dụng không cắt, nút người
  dùng quá rộng — điện thoại dùng nút tìm kiếm thay ô tìm), thẻ site trùng tên lớp CSS với thẻ của phần web "Sites", bảng quản trị tìm
  kiếm thiếu cuộn ngang, nút bộ thuật ngữ tên dài, nhãn đếm của ma trận quyền, dòng phiên bản của nhật ký thay đổi.
- **Yêu cầu tệp (OD-051 / SP-183, 15/12/2026).** Là một `share_links` có cờ `file_request` (liên kết *Bất kỳ ai*, không cấp mức quyền,
  `AllowView=false`), không phải bảng riêng: liệt kê, hết hạn, thu hồi, nhắc hết hạn, gỡ khi nghỉ việc đi chung đường với liên kết. Các
  endpoint `/public/s/{token}` không bao giờ nạp liên kết loại này (`PublicLinks.LoadActiveAsync(fileRequest:)`), trang công khai là
  `/r/{token}` → `GET/POST /public/s/{token}/request[/files]` (cùng tiền tố nên vẫn tự tìm tenant theo mã). Tệp lưu **dưới tên người
  yêu cầu** qua `IActingUser.ActAs` rồi đi đủ đường tải lên thường (loại tệp, dung lượng, hạn mức, quét mã độc, phê duyệt), trong quyền
  của người đó lúc tải — mất quyền tải lên/chia sẻ ở đó, bị khoá hay tổ chức tắt liên kết *Bất kỳ ai* là yêu cầu trả 410. Tên người gửi
  ghép đầu tên tệp, trùng tên thì thêm "(1)" (người gửi không ghi đè được gì); người gửi chỉ nhận lại tên tệp đã lưu. Tối đa 512 MB/tệp
  (multipart), giới hạn tốc độ như liên kết công khai.
- **Chế độ tối của web (OD-020, 15/12/2026).** Lựa chọn Theo hệ thống / Sáng / Tối trong menu tài khoản, lưu `localStorage`
  (`bd.appearance`, như ngôn ngữ — không đồng bộ giữa máy). `LocaleRoot` đổi `ConfigProvider` sang `darkTheme` (AntD `darkAlgorithm`, xanh
  thương hiệu sáng hơn cho đủ tương phản); CSS riêng đọc biến `--bd-*`, đặt `data-theme` trên `<html>` ngay khi nạp mô-đun nên không loé
  sáng. Trang PDF giữ nền trắng; trình xem tệp vốn tối; site dùng bảng màu của chủ đề site.
- **Ghim lên đầu (SP-177, 15/12/2026).** Cột `pinned_at` trên `files`/`folders` (không bảng riêng): ghim thuộc về thư mục đang chứa mục,
  tối đa 3, người sửa được thư mục đó (gốc thư viện: quyền sửa thư viện) mới ghim/bỏ ghim. Mỗi người chỉ thấy thẻ của mục mình được xem
  (cắt quyền trong SQL như danh sách). Chuyển mục sang thư mục khác giữ ghim; thư mục nhận hiện 3 mục ghim sớm nhất.
- **"Báo cho tôi" của thư mục/thư viện (SP-182, 15/12/2026).** Bảng `folder_alerts` (người, workspace, thư mục hoặc cả thư viện, ngay /
  hằng ngày, `last_audit_id`). Không thêm luồng sự kiện mới: job `folder-alerts` (5 phút) đọc `audit_logs` sau `last_audit_id` cùng
  workspace (thêm, tải lên, sửa, đổi tên, chuyển, xoá, khôi phục), lọc theo cây thư mục (`folders.path`), bỏ việc của chính người nhận, kiểm
  quyền xem từng tệp lúc gửi (tệp đã xoá: chỉ cần còn xem được thư mục). Một thông báo trong ứng dụng + một email (tiếng Anh như email chia
  sẻ) mỗi lượt, liệt kê tối đa 10 thay đổi; bản hằng ngày gửi khi đã qua ~24 giờ. Đăng ký chỉ tính từ lúc bật.
- **Quy tắc thư viện (SP-181, 15/12/2026).** Bảng `library_rules` riêng (không dùng lại `list_rules`: mục danh sách và tệp khác bảng, khác
  luồng ghi). Bốn điều kiện — tệp mới, tệp được sửa, tệp bị xoá, một cột đổi (tuỳ chọn: thành giá trị) — chỉ một hành động là báo người được
  chọn (ứng dụng + email tuỳ chọn). Job `library-rules` (5 phút) đọc `audit_logs` sau `last_audit_id` như "Báo cho tôi"; để biết cột nào đổi,
  `SetFileColumnsCommand` nay ghi **một dòng kiểm toán cho mỗi tệp** kèm `{ columns: [...] }` (trước là một dòng cho cả lô, chỉ mang id tệp
  đầu). "Tệp được sửa" bỏ các dòng chỉ đổi cột. Chưa làm hành động "đặt giá trị cột" — chạy trễ vài phút thì dễ gây nhầm; giá trị mặc định
  theo thư mục đã thay phần lớn nhu cầu.
- **SP-263 báo cáo tìm kiếm (2026-12-15).** Mỗi lượt tìm (trang đầu, có từ khoá) của tìm kiếm tệp và tìm kiếm site ghi một dòng
  `search_query_logs` (từ khoá đã chuẩn hoá: bỏ khoảng trắng thừa, chữ thường, tối đa 200 ký tự; số kết quả; phạm vi `files`/`sites`).
  Bảng này **không ghi người tìm**, vì báo cáo chỉ cần tổng hợp và từ khoá có thể chứa thông tin cá nhân. Dòng được giữ 90 ngày, job
  `search-log-retention` xoá phần cũ hơn hằng đêm. Báo cáo nằm trên trang tổng quan quản trị (quyền `dashboard.view`). Không có tìm kiếm gợi
  ý (`suggest`), vì gõ từng chữ sẽ làm sai số đếm.
- **SP-149 thư tóm tắt tin tự động (2026-12-16).** Mỗi site có tối đa một lịch (`pages.news_digest_schedules`): hằng ngày hoặc hằng tuần,
  luôn lúc 08:00 giờ Việt Nam (01:00 UTC, Việt Nam không đổi giờ mùa hè). Job `news-digests` chạy hằng giờ, gửi các lịch đã đến hạn với
  tin đăng sau lần gửi trước (lần đầu lùi tối đa 7 ngày để bật lịch không gửi tin cũ hàng tháng; tối đa 30 tin). Người nhận là danh
  sách người cố định như thư gửi tay (S-504), không phải "người chưa đọc" như SharePoint, vì BlueSite không lưu ai đã đọc tin nào; mỗi
  người vẫn chỉ nhận tin mình mở được. Lịch đến hạn luôn được dời sang lần sau trước khi gửi, để một lần gửi lỗi không lặp lại mỗi giờ.
  Gửi tay và gửi tự động dùng chung `NewsDigestMail`.
- **SP-310 giới hạn truy cập và khám phá site (2026-12-22).** `site.sites.access_group_ids` (tối đa 10 nhóm) chặn **trên** quyền đã cấp:
  không thuộc nhóm nào thì không có quyền gì trong site, kể cả mục được chia sẻ trực tiếp. Luật nằm một chỗ ở `SpaceState` (`ShutsOut` cho
  bộ tính quyền, bộ tham chiếu, đồng bộ; `ClosedSitesAsync` cho bộ lọc SQL — đọc trước danh sách vài site bị chặn thay vì thêm truy vấn con
  vào mọi danh sách); chỉ mục tìm kiếm lọc thêm bằng `access_group_ids && principals`. Site khoá "Không truy cập" đi cùng đường này nên tệp
  của nó cũng rời danh sách và tìm kiếm. Liên kết "Bất kỳ ai" vào site bị giới hạn trả 403 vì không biết người mở là ai. Đổi nhóm ghi nhật ký
  thay đổi để máy đồng bộ kiểm lại. `restrict_discovery` chỉ ẩn khỏi tìm kiếm toàn tổ chức và site gợi ý, không đổi quyền: người đã vào site
  trong 30 ngày và chủ tệp vẫn tìm thấy; tìm trong site hay hub không bị ảnh hưởng.
- **SP-297 vị trí mạng (2026-12-22).** Kiểm ở một middleware sau `UseAuthorization` (`NetworkLocation`), lúc đã biết tổ chức của người, của thẻ
  hay của liên kết công khai; cấu hình đọc từ bộ đệm cấu hình nên không thêm truy vấn. Bỏ qua: đăng nhập/đăng xuất, hợp đồng BlueAdmin, và lời gọi
  của máy chủ cạnh API (ONLYOFFICE, WOPI, vé nội dung đã ký, sống ngắn và chỉ phát cho người trong mạng). Kết nối realtime đang mở không bị cắt,
  nhưng kết nối lại thì bị từ chối. Desktop nhận 503 thay 403 vì 403 bị hiểu là máy chủ từ chối từng tệp. Lối thoát cho người vận hành:
  `NetworkLocation:Disabled`.
- **SP-242 từ khoá của tổ chức (2026-12-22).** Giá trị cột thẻ vẫn là chữ (không đổi sang mã thuật ngữ như SharePoint): lọc, nhóm, xuất, công thức
  và dữ liệu cũ không đổi; đổi lại, đổi tên từ khoá chỉ áp cho lần nhập sau. Mỗi từ là một `catalog_items` của tập `enterprise_keywords`
  (nhóm *System*, id cố định theo tenant, tạo ở lần dùng đầu), mã là băm của từ viết thường nên hai người thêm cùng lúc chỉ ra một dòng
  (`ON CONFLICT DO NOTHING`). Gom ở hai nơi ghi duy nhất: `ListItemStore.FinishAsync` và `Libraries.SetValueAsync`. Tập dừng ở 30.000 từ (giá trị vẫn
  lưu, chỉ không gợi ý thêm). Tập này không nằm trong `/catalogs/options` vì mọi biểu mẫu tải danh sách đó. Khách không được gợi ý. Dữ liệu
  thẻ đã có từ trước chỉ vào kho khi được nhập lại.
- **SP-284 điều hướng từ tập thuật ngữ (2026-12-22).** `site.sites.navigation_term_set_id` chọn nguồn; menu dựng từ `catalog_items` mỗi lần đọc site
  (không chép sang `navigation_nodes`) nên sửa kho thuật ngữ là mọi site đổi ngay. `catalog_items.navigation_url` kiểm bằng cùng `CheckUrl` với liên
  kết của site. Chỉ nhận tập của tổ chức hoặc của chính site đó; xoá tập thì khoá ngoại đặt lại NULL và site về liên kết riêng. Chỉ áp cho điều
  hướng của site, không cho chân trang, hub hay điều hướng toàn cục.
- **SP-188 mẫu danh sách (2026-12-22).** Bộ mẫu nay phủ đủ 8 mẫu của Microsoft Lists; tên cột và lựa chọn theo trang hỗ trợ của họ, chế độ xem tự
  thiết kế vì trang đó không nêu. Cột "tệp đính kèm" không tạo riêng: mọi mục đã có đính kèm. Cột tra cứu trong mẫu trỏ về chính danh sách
  (*Vấn đề liên quan*). Mẫu tạo sẵn quy tắc báo người trong cột Người; danh sách đã có không đổi. Từ đây quy tắc báo "người trong cột" không báo
  cho chính người vừa sửa, trừ khi họ được chọn đích danh làm người nhận.
- **SP-231 danh sách cá nhân (2026-12-22).** SharePoint để danh sách cá nhân trong OneDrive; ở đây chúng nằm trong một site ẩn của mỗi người
  (`site.sites.personal_owner_id`, chỉ mục duy nhất theo người), tạo khi lập danh sách đầu tiên, nên quyền, chia sẻ, quy tắc, biểu mẫu và tìm kiếm
  dùng lại nguyên. Không gắn thẳng vào Drive của tôi vì danh sách, cột và quyền đều dựa vào site. Mọi câu liệt kê site/Space phải lọc
  `PersonalOwnerId == null` (kể cả cho quản trị); mở theo id hoặc địa chỉ vẫn được nếu có quyền trên một danh sách trong đó. Không xoá được cả
  site; đổi chủ (bàn giao khi nghỉ việc) thì `PersonalLists.ReleaseAsync` biến nó thành site thường. Ứng dụng có quyền đọc mọi site không đọc
  danh sách cá nhân. Không cần quyền tạo site, chỉ cần giấy phép BlueSite.
- **SP-172 bộ tài liệu (2026-12-23).** Bộ tài liệu là một thư mục có cờ `folders.is_document_set`, không phải kiểu nội dung: quyền, đồng bộ, chia sẻ
  và thùng rác dùng lại nguyên. Cột dùng chung nằm ở `document_set_values` và được chép xuống `file_column_values` của từng tệp (dạng xem, lọc, tìm
  kiếm không phải biết về bộ); mọi đường đưa tệp vào (tải lên, chuyển, chép, khôi phục) gọi `DocumentSets.Apply…`, và `Libraries.SetValueAsync` chặn
  sửa riêng. Cột "không trùng" không dùng chung được. Phiên bản của bộ chỉ ghi id phiên bản từng tệp, không giữ chúng lại: phiên bản đã bị dọn theo
  giới hạn của thư viện thì khôi phục báo bỏ qua. Bộ lồng bộ bị chặn vì tệp sẽ có hai nguồn giá trị.
- **OD-130 mở bằng Office trên máy (2026-12-23).** Office mở tệp theo địa chỉ và lưu lại bằng WebDAV, không gửi phiên đăng nhập, nên địa chỉ tự mang
  bí mật: `desktop_links` (băm token, một người, một tệp; 12 giờ không dùng thì hết hạn, tối đa 3 ngày) và quyền được kiểm lại ở mỗi lần gọi. Token
  hỏng trả 404, không trả 401 (Office sẽ hỏi mật khẩu). Địa chỉ ngắn (token trong CSDL, tên tệp cắt bớt) vì Office từ chối địa chỉ dài quá khoảng 255
  ký tự. Khoá dùng chung bảng `wopi_locks` với BlueOffice (giá trị `dav:{khoá}:{người}`), trình soạn web mở chỉ xem khi có khoá, và Office không lấy
  được khoá khi có người đang soạn trên web. Lưu chỉ được ghi đè đúng phiên bản Office đã đọc (412 nếu khác). GET **phải** trả 304 theo
  `If-None-Match`: nếu trả lại cả tệp, "Enable Editing" ở Protected View lặp vô hạn (thấy khi thử với Word thật; WebDAV mẫu trả 304). Nhãn có dấu
  chìm và quyền *Chỉ xem* không mở được bằng Office vì tệp phải xuống máy.
- **SP-065 phần linh hoạt (2026-12-23).** Kiểu phần `flexible` là một cột mà mỗi khối mang `grid` (x, y, w, h theo ô của lưới 12 cột). Khối chồng nhau
  được xếp lại chứ không bị từ chối: hai người cùng kéo có thể để lại hai khối đè nhau, và từ chối thì trang không tự lưu được nữa. Luật xếp viết hai
  lần (`FlexibleSection.Arrange` và `flexGrid.ts`), phải sửa cùng nhau. Chiều cao là tối thiểu (`grid-auto-rows: minmax(24px, auto)`) nên nội dung dài
  đẩy phần dưới xuống thay vì bị cắt. Máy chủ lưu khối theo thứ tự đọc để tìm kiếm, đọc to và màn hẹp không phải biết về lưới.
- **OD-013 Kho cá nhân (2026-12-23).** Kho là một workspace thứ hai của người dùng (`type = vault`), không phải thư mục có cờ: chuyển vào là đổi
  workspace nên mọi bộ lọc quyền sẵn có loại nó ra ở một chỗ (`AccessFilter`, `ItemPermissionService`, `ReferencePermissionEvaluator`). Kho mở theo
  **phiên** BlueID (`vault_sessions`: `sid`, giờ hết hạn), không theo người: phiên khác, app, máy đồng bộ và sản phẩm dùng thẻ trao đổi vẫn thấy như
  không có. BlueDrive tự kiểm `acr` (mfa/phr) và `auth_time` không quá 5 phút, vì yêu cầu `acr_values` ở lúc đăng nhập không phải bằng chứng; một lần
  đăng nhập chỉ mở được một lần, nên khoá xong phải đăng nhập lại. Quyết định quyền trong kho không đệm (đệm sống lâu hơn lúc khoá). Web hỏi máy chủ
  khi hết giờ chứ không tự khoá theo đồng hồ máy khách. Địa chỉ ký sẵn (tải, ảnh nhỏ, tệp cho máy chủ soạn thảo) mang `sid` của phiên đã xin nó, nên
  khoá kho là chúng tắt theo. Đang soạn mà kho khoá thì vẫn lưu được (ONLYOFFICE gọi lại bằng chữ ký riêng).
  App di động đăng nhập lại qua cùng luồng BlueID và chỉ nhận thẻ mới khi `sub` trùng người đang dùng app. Rời app 3 phút là khoá riêng phiên đó
  (`/vault/lock?here=true`), bấm khoá thì khoá mọi phiên. Lúc khoá, app xoá dữ liệu đã nạp, đệm ảnh và bản tải tạm; dấu `bd.vaultTraces` để lần mở
  sau dọn nốt nếu app bị tắt khi kho đang mở.
- **OD-067 chia sẻ cho email lạ (2026-12-23).** Kiểu liên kết riêng `invited` + bảng `share_link_invites`, không tạo người dùng: quyết định "khách = khách
  BlueID, BlueID là cách đăng nhập duy nhất" giữ nguyên, mã email chỉ mở một liên kết như mật khẩu của liên kết. Người mở là khách vô danh đã chứng minh
  một địa chỉ, nên đi đường của liên kết "Bất kỳ ai" (`RequireLogin = false`) nhưng nhãn `BlockAnyoneLinks` không chặn. Trang không nói địa chỉ có trong
  danh sách hay không. Mã 8 số, 15 phút, 5 lần thử, mỗi phút một mã; lần thử được đếm trước khi so mã. Danh sách liên kết mặc định bỏ kiểu này
  (`invited=true` mới trả) vì mọi màn hình cũ sửa "liên kết mới nhất" và sẽ biến nó thành liên kết khác. Thư của BlueMail (`GrantForMessage`) vẫn từ
  chối email lạ: thư của sản phẩm đó mang liên kết thường, không mở được bằng mã.
- **SP-307 chép từ máy chủ tệp (2026-12-23).** Lệnh `bluedrive-sync import` chạy trên máy đọc được ổ mạng, dùng lại đường tải lên của app đồng bộ (chia
  khúc, làm tiếp khi đứt mạng, kiểm SHA-256) thay vì cho máy chủ đọc thẳng ổ mạng của khách. Tải lên nhận `modifiedAt`: ngày của tệp và phiên bản là ngày ở nguồn,
  nhật ký vẫn ghi ngày chép. Người dùng có thể khai ngày cũ tuỳ ý (như OneDrive), nên việc cần ngày thật phải dựa vào nhật ký. Tệp chuyển từ Microsoft 365 trước đây
  hiện ngày chuyển ở cột Ngày sửa, nay giữ ngày gốc; và việc nền (quét, ảnh thu nhỏ) không còn đổi Ngày sửa của tệp (`AuditableInterceptor.OnlyDerived`).
- **SP-017 mẫu site dựng sẵn (2026-12-23).** Mẫu dựng được cả trang chủ và trang con: hành động `setHomePage`, `createPage` có `sections`, `addListColumn`. Khối trong
  mẫu gọi thứ mẫu đã tạo theo tên (`$list`, `$page`, `$library`…; `SiteTemplatePages`), nên trang chủ luôn là hành động cuối. Mẫu không gắn tệp được: ai đọc trang
  cũng đọc được tệp trên trang. Áp lên site đang dùng: trang chủ cũ được giữ thành trang nháp "… (trước khi áp mẫu)" như SharePoint; áp lại đúng mẫu và phiên bản
  vừa áp thì không đụng trang chủ. Đối chiếu Microsoft → BlueSite: Standard team → `team-standard`; Project management → `team-project`; Event planning →
  `team-event`; IT help desk → `team-helpdesk`; Crisis communication team → `team-crisis`; Employee onboarding team → `team-onboarding`; Retail management →
  `team-retail`; Store collaboration → `team-store`; Training course → `team-course`; Training design → `team-training`; Standard communication → `comm-topic`;
  Organization home → `comm-home`; Department → `comm-department`; Event → `comm-event`; Crisis management → `comm-crisis`; Human resources → `comm-hr`; Leadership
  connection → `comm-leadership`; Learning central → `comm-learning`; New employee onboarding → `comm-onboarding`; Brand central → `comm-brand`; Showcase →
  `comm-showcase`; Volunteer center → `comm-volunteer`; Blank → `blank-*`. Riêng của BlueSite: `team-department`, `comm-internal`. Kèm hai lỗi có sẵn được sửa: khối
  Người kiểu "mô tả" (mặc định) không lưu được vì giới hạn 10 ký tự; ô lớn của khối Hero nhỏ như các ô khác khi các ô là liên kết.
- **SP-092 ô chọn ảnh (2026-12-23).** Ảnh có sẵn do BlueDrive tự vẽ (`web/scripts/stock-images.py` → `web/public/stock`), không ai giữ bản quyền. Tìm trên web dùng
  Wikimedia Commons vì không cần khoá; Openverse cho người gọi ẩn danh 10 lượt tìm mỗi ngày (đo 2026-12-23) nên không dùng được. Chỉ nhận ảnh phạm vi công cộng / CC0 không
  có hạn chế khác, nên trang không phải ghi nguồn; giấy phép được kiểm lại lúc lấy ảnh. Trình duyệt không gọi ra ngoài (CSP `img-src 'self'`): ảnh nhỏ đi qua máy chủ, chỉ từ hai
  máy chủ ảnh của Wikimedia, không theo chuyển hướng. Mặc định tắt vì từ khoá rời tổ chức. Wikimedia hay trả "too busy" → thử lại tối đa hai lần. Ảnh chọn đi qua đường tải tệp thường.
- **OD-142 / OD-152 nhận ra vật thể trong ảnh (2026-12-23).** Mô hình SigLIP 2 (`google/siglip2-base-patch16-224`, Apache-2.0) chạy bằng ONNX Runtime trong Worker, không gọi dịch vụ ngoài. Chỉ
  nửa đọc ảnh nằm trong image (55 MB, bản `q4f16`, tải lúc dựng image, kiểm SHA-256); nửa đọc chữ chỉ dùng một lần để tính véc-tơ của 216 nhãn (`scripts/picture-labels.py` →
  `PictureLabels.bin`), nên thêm nhãn là sửa `PictureLabels.txt` rồi chạy lại. Bản 8 bit bị loại: véc-tơ chỉ giống bản gốc 0,75, còn `q4f16` là 0,96 và nhỏ hơn. Ngưỡng 0,095 và
  không kém nhãn đầu quá 0,04, tối đa 6 nhãn, chọn trên 58 ảnh của Wikimedia Commons: ưu tiên không đoán bừa, nên có ảnh không có nhãn nào. Bảng riêng `picture_labels` thay vì thêm cột
  vào `file_texts` (thêm cột tính sẵn ghi lại cả bảng). Nhãn không đi vào bộ gắn nhãn bảo mật tự động (`AutoLabeler`): máy nhận nhầm thì không được đổi quyền của tệp. Nhãn người dùng đã bỏ
  không quay lại khi có phiên bản mới. Không nhận diện khuôn mặt.
- **SP-307 Google Workspace, Dropbox, Box (2026-12-23).** Một bộ chuyển chung, mỗi dịch vụ chỉ là một bộ đọc (`ICloudReader`), gọi thẳng REST bằng `HttpClient`, không thêm thư viện của
  hãng. Tách khỏi phần Microsoft 365: phần đó xoay quanh site, danh sách, trang; ba nguồn này chỉ có tệp. Mỗi người chỉ chuyển tệp họ sở hữu, nếu không một tệp chia sẻ cho mười người
  thành mười bản (Dropbox: thư mục chia sẻ đi một lần, cùng người đầu tiên có nó). Quyền chia sẻ không chuyển: người ở nguồn thường không có đủ trong BlueDrive, và chuyển thiếu thì khó biết ai còn mở được. Bản ghi từng tệp giữ dấu của nguồn để chạy
  lại không tải lại. Màn hình ở phần quản trị BlueDrive (`workspace.admin`), không ở BlueSite, vì khách không mua BlueSite cũng cần. Chưa thử với dịch vụ thật.
- **OD-013 Kho cá nhân trên máy tính (2026-12-23).** Cửa sổ riêng thay vì một thư mục trong Explorer như OneDrive: đưa kho vào thư mục đồng bộ thì mỗi lần khoá phải gỡ tệp giữ chỗ, và một lỗi ở
  bước đó bị engine hiểu là người dùng xoá tệp (đã từng xảy ra khi gỡ gói MSIX). Kho đăng nhập bằng phiên BlueID riêng, thẻ chỉ ở bộ nhớ; không gọi `enroll` lần nữa vì sẽ đổi bí mật của thiết
  bị. Bản tạm đã sửa mà chưa gửi được thì không bao giờ bị xoá, trừ lệnh xoá từ xa. Đóng cửa sổ không khoá kho vì tài liệu mở từ kho có thể còn đang sửa.
- **SP-307 quyền và phiên bản cũ (2026-12-23).** Quyền được cấp một lần cho mỗi mục rồi thôi, thay vì đồng bộ mỗi lần chạy: BlueDrive là nơi quản lý quyền kể từ khi chuyển, chạy lại
  không được đảo ngược điều quản trị viên đã sửa. Mục chỉ được cấp phần nó có thêm so với thư mục cha, để không ngắt kế thừa vô ích. Không đọc được quyền thì tệp vẫn chuyển
  nhưng thư mục đã biết là kín vẫn kín.
- **Thông báo và email theo ngôn ngữ người đọc (2026-12-23).** Bảng `notifications` vẫn giữ câu tiếng Việt; tiếng Anh tra ở `NotificationText.en.json` lúc trả về, nên thông báo cũ cũng đọc được bằng
  tiếng Anh. Đẩy realtime gửi cả hai bản vì máy chủ không biết trang đang mở dùng ngôn ngữ nào. Email do yêu cầu của một người gây ra (gửi trang, mời khách, mã xác minh) theo ngôn ngữ của yêu
  cầu đó; email do hệ thống tự gửi (tóm tắt, cảnh báo, quy tắc danh sách) viết tiếng Anh, vì chưa có nơi lưu ngôn ngữ của từng người. Điều người dùng gõ không bao giờ bị dịch.
- **OD-172 thông báo đẩy (2026-12-23).** Máy chủ gửi thẳng tới FCM HTTP v1 và APNs, không qua dịch vụ của Expo: tên tệp và tên người không đi thêm qua một bên thứ ba, và không cần tài khoản Expo.
  Không thêm thư viện của Google hay Apple: hai lời gọi REST, thẻ tự ký như phần chuyển Google Workspace. Điện thoại gắn với phiên BlueID (`sid`), nên thu hồi phiên xoá luôn đăng ký; một thẻ
  thiết bị chỉ có một dòng trong cả hệ thống, người đăng nhập sau thay người trước, kể cả khác tổ chức. FCM nhận tin "chỉ dữ liệu" vì `expo-notifications` đọc như vậy. Không gửi khi thông báo đã
  được đọc trên web. Quá 60 ngày không mở ứng dụng thì ngừng gửi. Chưa thử với Google/Apple thật.
- **Nhãn, báo cáo và tệp xuất theo ngôn ngữ người đọc (2026-12-23).** Trường DTO gắn `[property: Localized]` được đổi sang tiếng Anh lúc ghi JSON, tra ở `LabelText.en.json`; CSDL giữ câu tiếng Việt nên
  dữ liệu cũ cũng đọc được. Chỉ gắn lên chữ do hệ thống sinh; điều người dùng đặt tên hoặc gõ giữ nguyên. Báo cáo chạy nền không có yêu cầu nào đi kèm, nên ngôn ngữ được lưu cùng công việc
  (`report_jobs.language`); công việc tạo trước đó ra tiếng Anh. Quốc hiệu và tiêu ngữ chỉ in trên bản tiếng Việt. Thư mục của mẫu Space được tạo theo ngôn ngữ của người tạo và không đổi về sau.
  Drive của người khác hiện bằng tên người đó trong bản tiếng Anh. BlueDrive Desktop chỉ có tiếng Việt nên luôn gửi `Accept-Language: vi`.
- **OD-086 / SP-296 thiết bị không phải của tổ chức (2026-12-23).** Giới hạn phụ thuộc phiên, không phụ thuộc người, nên áp sau mọi quyết định quyền đã đệm và không bao giờ được đệm (`DevicePolicy`).
  Chỉ áp cho chính người gửi yêu cầu; việc nền, liên kết và thẻ ứng dụng không có thiết bị. Mức chặt hơn giữa tổ chức và site thắng, kể cả với người quản lý site. Phiên web giữ claim từ lúc đăng
  nhập (cookie 14 ngày, trượt), nên claim quá 7 ngày kể từ `iat` coi như không có. Ứng dụng desktop nhận 503 như giới hạn mạng: nó chờ và giữ tệp, vì 403 bị hiểu là từ chối từng tệp. Không cho đặt
  khi phiên của quản trị viên không có claim (BlueID chưa kiểm: mọi thiết bị sẽ thành thiết bị lạ), và không cho đặt "chặn" từ thiết bị lạ. Site bị chặn trả lời 403 kèm lý do thay vì 404, chỉ cho
  người vốn có quyền ở đó.
- **Dựng lại mô hình quyền (2026-12-24).** `scope_grants` của mọi gốc được đọc và lưu một lượt. Trước đó mỗi Space / kho cá nhân một lần `SaveChanges`, mỗi lần EF quét lại mọi dòng đang theo dõi, nên
  thời gian tăng theo bình phương: thêm 300 nhóm mất 138 giây, nay 5 giây (máy dev). Việc này giữ khoá phép chiếu, nên trong lúc đó mọi thay đổi thành viên phải chờ. Phép thử đếm số lần lưu, không đo giờ.
- **Chỉ tiếng Anh và tiếng Việt (OD-021, SP-326, 2026-12-24).** Quyết định của chủ sản phẩm: không thêm ngôn ngữ giao diện. Tiếng Anh là mặc định ở mọi nơi. Câu hỏi quyền của điện thoại, tên cơ quan, đơn
  vị và danh mục của máy chủ mới cài là tiếng Anh; máy chủ đang chạy giữ dữ liệu đã có.
- **Không mua ONLYOFFICE bản di động (OD-193, 2026-12-24).** Quyết định của chủ sản phẩm: dùng BlueOffice. ONLYOFFICE miễn phí trên web giữ nguyên cho tới khi BlueOffice mở, sửa, lưu và mở lại tệp mẫu không mất gì.
- **SP-307 tài khoản Google cá nhân (2026-12-24).** Uỷ quyền toàn miền chỉ có ở Google Workspace. Không nhập quản trị viên thì service account đọc với tư cách chính nó, và thư mục được chia sẻ cho nó hiện như ổ
  chung. Quyền và phiên bản cũ không chuyển theo cách này. Phép thử với Google thật chỉ chạy khi có `GOOGLE_LIVE_KEY`, `GOOGLE_LIVE_FOLDER`; khoá nằm ngoài kho.
- **BlueOffice, hợp đồng WOPI 1.2 (2026-12-24).** Công tắc `office.open_in_blueoffice` (Cài đặt, nhóm Lưu trữ, mặc định tắt): bật thì tệp Office mở bằng BlueOffice ở những loại nó mở được; tệp có
  watermark, hoặc BlueOffice không phản hồi, thì dùng trình soạn có sẵn. Một tệp chỉ sửa ở một trình soạn: đang sửa ở ONLYOFFICE thì khoá WOPI bị từ chối (409, `onlyoffice`) cho tới khi ONLYOFFICE
  lưu xong; đang có khoá WOPI thì ONLYOFFICE mở chỉ xem. `PUT_RELATIVE` tạo bản sao cạnh tệp và không ghi đè tên đã có (thay cho 501 trước đây). Thẻ sắp hết hạn: BlueOffice gửi `App_TokenExpiring`,
  trang chứa xin thẻ mới và gửi `Host_AccessToken` (hạn là mili giây từ 1970 UTC). Bật công tắc ở bản thật chỉ sau khi thử tệp mẫu không mất gì và chủ sản phẩm đồng ý.
- **Đăng nhập bị từ chối (2026-12-24).** Tài khoản không có giấy phép từng bị đưa vòng vô hạn giữa BlueDrive và BlueID, vì `/login?error=…` chuyển về trang chủ rồi đăng nhập lại. Nay máy chủ gửi **mã**
  (`not_licensed`, `no_organization`, `signin_failed`), trang `/login` hiện lý do và không tự đăng nhập lại; chữ trên URL không bao giờ được hiện.
- **Ứng dụng máy tính bằng tiếng Anh (OD-021, 2026-12-24).** Chuỗi viết tiếng Việt trong mã và bọc `Tr(…)` (`BlueDrive.Sync.Core/DesktopText.cs`), cửa sổ dùng `{v:Tr '…'}`; bản tiếng Anh ở
  `Localization/DesktopText.en.json`, khoá là câu tiếng Việt (câu có giá trị: mẫu `{0}`; `{0|file|files}` là số ít/số nhiều). Mặc định theo ngôn ngữ Windows (tiếng Việt thì tiếng Việt, còn lại tiếng Anh),
  đổi ở Cài đặt → Chung, có hiệu lực khi mở lại ứng dụng. Tên ghi ra đĩa (bản xung đột, `_Không đồng bộ được`, thư mục `Nhóm`, liên kết "Mở trên web") theo ngôn ngữ nhưng luôn nhận ra tên của ngôn ngữ kia;
  thư mục gốc đã tạo giữ tên cũ. Nhật ký (log) giữ tiếng Việt. Menu Explorer là thư viện riêng nên có hai bản chữ ngay trong mã.
- **OD-172 với Firebase thật (2026-12-24).** Lấy token (`getDevicePushTokenAsync`) cũng gọi trình nghe token, nên bản trước đăng ký lặp vô hạn (khoảng 6 lần mỗi giây); máy chủ giả không lộ lỗi này. Nay trình nghe
  dùng token nó nhận được và mỗi token chỉ gửi một lần (`mobile/src/utils/pushRegistration.ts`). `PushLiveTests` gửi thật, chỉ chạy khi có `FCM_LIVE_KEY`, `FCM_LIVE_TOKEN_FILE`; khoá nằm ngoài kho.
- **Hạn token WOPI (2026-12-24).** `Wopi:TokenMinutes` (mặc định 600) chỉ để thử việc xin thẻ mới; bản thật không đặt.
- **BlueAdmin thử đầu cuối trên dev (2026-12-24).** P-DRIVE-15 và P-DRIVE-16 chạy với BlueAdmin dev và thẻ thật của BlueID dev: ô ứng dụng và thông điệp trả 200, ba sự kiện (hiện, bấm, đóng) trả 204, đóng rồi
  không hiện lại. Bản thật còn chờ cấu hình `BLUEADMIN_URL`, `BLUEADMIN_RESOURCE`.
- **Thử "không mất gì" của BlueOffice (2026-12-24).** `tests/office-roundtrip/roundtrip.py make <thư mục>` tạo tệp mẫu docx, xlsx, pptx; `compare <trước> <sau>` so nội dung và định dạng như người đọc thấy, không
  so byte. Word, Excel, PowerPoint thật mở rồi lưu lại tệp mẫu thì công cụ không báo khác; làm hỏng tệp ở từng mục thì báo. Chạy tay, không nằm trong CI. Bật BlueOffice ở bản thật chỉ khi phép so này sạch.
  Phiên BlueOffice chạy nhân lưu tệp ngoài trình duyệt (24/12): mở rồi lưu docx, xlsx, pptx không mất gì. Tệp ODF thì có mất (ods: ảnh, thang màu, dòng tiêu đề khi in; odp: liên kết, slide ẩn, nhóm hình; odt: kiểu
  đoạn) → trước khi bật công tắc phải quyết định cho odt/ods/odp chỉ mở xem ở BlueOffice hay chờ sửa.
- **Thu hồi sống lâu hơn cookie (2026-12-25, BlueID BUG-177, hợp đồng 1.69 mục 7.5).** Trước đây thu hồi chỉ được nhớ 75 phút (đủ cho thẻ truy cập), trong khi cookie web sống 14 ngày: người bị khoá, bị thu phiên hoặc
  đổi mật khẩu dùng lại cookie cũ sau 75 phút thì vào được. Nay nhớ 31 ngày (`PgBlueIdRevocations.Retention`, luôn dài hơn `BlueIdSettings.WebSessionLifetime`). Bảng lớn hơn nên mỗi nút chỉ đọc phần mới ghi mỗi
  giây (`recorded_at`, theo đồng hồ của CSDL) và đọc lại cả bảng mỗi 10 phút. Migration thu hồi lại phiên cũ của người đang bị khoá hoặc không có giấy phép. Phiên sửa tệp bằng BlueOffice cũng kết thúc khi
  người đó bị thu hồi, không chỉ khi tài khoản bị khoá.
  Hai đường khác cùng loại, cũng đã đóng: vòng đồng bộ danh bạ (và sự kiện `user.updated`) thấy một người bị khoá, bị xoá hoặc hết giấy phép thì ghi thu hồi như khi nhận sự kiện, phòng khi sự kiện bị lỡ; liên kết mở
  tệp bằng ứng dụng Office trên máy ngừng khi người đó bị thu hồi sau lúc tạo liên kết, không chỉ khi tài khoản bị khoá.
  **Sự kiện BlueID chưa từng vào được bản thật (phát hiện 2026-12-25):** `BLUEID_EVENT_BEARER_TOKEN` không đặt thì compose truyền chuỗi rỗng, gói hiểu là "phải có bearer" và trả 400 cho cả 73 sự kiện từ 06/12 (BlueID không gửi lại lỗi
  400). Chuỗi rỗng giờ là không có bearer (SET vẫn được kiểm chữ ký, `iss`, `aud`); phép thử tích hợp chạy với đúng giá trị rỗng như compose.
  Để tự lành khi lại lỡ sự kiện: mỗi vòng đồng bộ danh bạ đọc trạng thái các tổ chức ở BlueID (`/internal/v1/tenants`) và làm theo SUSPENDED / ACTIVE / TRIAL. Tổ chức **vắng mặt** trong danh sách thì giữ nguyên (có thể chỉ là chưa có gói; danh
  sách rỗng do lỗi không được khoá tất cả).
  Địa chỉ có chữ ký (`/api/v1/content/…`, sống 1–24 giờ) ghi lúc cấp và trả 410 khi người được cấp bị thu hồi sau đó (đổi mật khẩu, thu phiên, khoá, tổ chức tạm ngưng).
  Liên kết bắt đăng nhập kiểm quyền của chính người mở ở mỗi lời gọi, với từng tệp và thư mục (trước đó chỉ kiểm mục gốc lúc mở: mục con có quyền riêng vẫn hiện, quyền đã gỡ còn dùng được 4 giờ); vé của nó hết hiệu lực khi phiên bị thu hồi. Bản nháp chỉ hiện với người được xem nháp; liên kết công khai chỉ xem hiện bản đã xuất bản.
  Siết chính sách chia sẻ (hệ thống, Space, thư mục, mục) dừng cả liên kết ẩn danh và liên kết theo email đã tạo, không chỉ chặn liên kết mới; nới lại thì chúng dùng được như trước (như SharePoint).
- **Thử chung BlueDrive với BlueOffice trên máy dev (2026-12-25).** Tệp mẫu docx, xlsx, pptx: mở, sửa một chỗ, lưu, tải về; `roundtrip.py compare`
  chỉ báo đúng chỗ đã sửa, và Word, Excel, PowerPoint thật mở được bản đã lưu. Trang `/files/:id/office` từng gửi `Host_PostmessageReady` một lần lúc
  khung tải xong, trong khi BlueOffice chỉ nghe sau khi mở xong tệp: tin bị lỡ thì nút Đóng, Chia sẻ, Phiên bản của BlueOffice không có tác dụng và thẻ
  không được gia hạn. Nay trang nhắc lại mỗi giây tới tin đầu tiên của trình soạn (E2E `wopi.spec.ts`: trang soạn giả nghe muộn 1,5 giây; bản thật bấm
  nút Đóng của BlueOffice). Thử gia hạn cần `Wopi__TokenMinutes=16` và `App__PublicBaseUrl` đúng địa chỉ web đang mở (`PostMessageOrigin` lấy từ đó).
  Chưa bật công tắc `office.open_in_blueoffice` ở bản thật: còn chờ BlueOffice sửa lỗi hiện "Đã lưu" khi máy chủ từ chối lưu (người bị thu quyền
  giữa chừng) và bảng tính trống khi mở chỉ xem.
- **Trang báo không vào được BlueDrive quay lại đúng chỗ (2026-12-25).** Người điều hành trên bản thật chưa có giấy phép, bấm "Dùng tài khoản khác"
  thì bị đăng xuất (không có `id_token_hint`), đăng nhập lại và nằm ở cổng BlueID. Nay nút đó mở `/api/v1/auth/signin?otherAccount=true`
  (`prompt=select_account`, hợp đồng 1.15): chọn tài khoản khác ngay trong lần đăng nhập ấy rồi về BlueDrive. Trang giữ địa chỉ định mở
  (`returnUrl`, máy chủ chỉ nhận đường dẫn của mình) và khi thiếu giấy phép có liên kết tới BlueID cho quản trị viên.
- **BlueOffice: thử lại đạt, còn chờ bản thật của nó (2026-12-25).** Bản BlueOffice d94e6cda (chưa lên bản thật) với BlueDrive dev, tệp mẫu docx, xlsx, pptx:
  sửa, lưu, mở lại chỉ khác chỗ đã sửa; thu quyền khi đang sửa thì báo chưa lưu, cho tải bản sao, không ghi phiên bản; mở mà không gõ thì không sinh
  phiên bản. Riêng docx để mở 18 phút quá hạn thẻ vẫn lưu được; bị chặn gia hạn thì báo chưa lưu rồi tự lưu khi có thẻ mới. Bản đang chạy ở
  office.bluestar.com.vn (08/12) chưa có các sửa đổi này: phải cập nhật nó trước rồi mới bật `office.open_in_blueoffice`.
- **Bật BlueOffice không làm mất chỗ sửa ODF (2026-12-25).** BlueOffice chỉ mở xem odt, ods, odp (và doc, xls, ppt). `GET /wopi/extensions` thêm `edit`;
  khi bật công tắc, loại BlueOffice không sửa được mà trình soạn có sẵn sửa được thì vẫn mở ở trình soạn có sẵn.
- **BlueSite ở địa chỉ riêng của từng tổ chức (2026-12-25, chủ sản phẩm yêu cầu; công tắc `BLUESITE_URL`, mặc định tắt).** `<tên>.bluesite.…` như
  `<tên>.sharepoint.com`: cùng kho mã, cùng máy chủ, giao diện và menu riêng, BlueDrive chỉ còn một lối sang.
  - **Tên máy chủ chọn tổ chức, thẻ phải cùng tổ chức đó.** Lệch thì 403 `wrong_tenant` trước mọi handler (`UseSiteHostTenant`), kể cả thẻ bearer và hub.
    Người chưa đăng nhập ở địa chỉ của tổ chức A không mở được liên kết công khai của B (404). Tên không có, tên dành riêng, `xn--`: cùng một câu 404.
  - **Tên ngắn là của BlueID** (hợp đồng 1.80, mục 13.53): `tenant_site_names` chỉ là bản sao, theo sự kiện `tenant.slug_changed` và vòng đồng bộ;
    không có màn hình sửa ở BlueDrive. Tên cũ dẫn tới tên mới, không bao giờ cấp cho tổ chức khác.
  - **Đăng nhập**: BlueID chỉ biết một địa chỉ nhận chung. Địa chỉ của tổ chức đặt cookie nonce rồi đi qua địa chỉ chung; phiên về bằng mã dùng một lần
    (60 giây, lưu dạng băm, nội dung mã hoá) đổi được chỉ ở đúng địa chỉ và đúng trình duyệt đã bắt đầu. Địa chỉ chung không giữ phiên. Nó trả trang 200
    tự chuyển vì CSP `form-action` của trang BlueID chặn 302 sang máy chủ khác. Cookie phiên là `__Host-`, không `Domain`: phiên ở tổ chức này không tới
    tổ chức khác, cũng không chung với BlueDrive (đăng nhập BlueID vẫn chung nên không phải gõ lại mật khẩu).
  - **Chỉ `/sites`, `/lists` và xem tệp ở địa chỉ BlueSite**; liên kết chia sẻ, soạn Office và màn hình BlueDrive chuyển về BlueDrive. Link cũ giữ nguyên.
  - Hub SignalR kiểm `Origin` cùng máy chủ: cookie của hai địa chỉ con cùng site nên `SameSite` không ngăn được.
  - Chứng chỉ theo tên: `GET /internal/site-domain` chỉ đồng ý với tên có thật; nginx trả 404 cho đường dẫn này ở mọi tên miền công khai.
- **Gói `BlueID.AspNetCore` 1.38 → 1.80 (2026-12-25).** Lấy `Slug`, `FormerSlugs`, và `includeSuspended` (trước đó tổ chức tạm ngưng không có trong danh sách
  nên vòng đồng bộ không bù được sự kiện tạm ngưng bị lỡ). Dữ liệu thu hồi giữ 31 ngày thay vì 75 phút.
- **APK phát hành ký bằng khoá riêng (2026-12-25).** 1.0.0 ký bằng khoá debug mẫu của React Native, ai cũng có. Từ 1.1.0 `scripts/sign-apk.ps1` ký bằng khoá ở
  `~/.bluedrive-keys` (ngoài kho mã, phải sao lưu). Mã ứng dụng cũng đổi (`vn.gov.danso.bluedrive` → `vn.bluestar.bluedrive`) nên 1.1.0 cài cạnh bản cũ:
  người dùng gỡ bản 1.0.0.
- **Tổ chức nền tảng ở bản thật có giấy phép (2026-12-25, chủ dự án làm).** `drive.standard` và `site.standard` 10 chỗ, 2 người được cấp, vai trò
  `Drive.Admin` / `Site.Admin`.
- **Ngắt kế thừa ở màn hình mới ghi cả cờ của mô hình cũ (2026-12-25).** Trước đó chỉ mô hình mới biết: quyền thật đúng, nhưng lưu quyền qua API cũ
  (`PUT /access`) chép lại quyền của thư mục cha, tức mở lại quyền đã chặn. "Khôi phục kế thừa" cũng xoá các dòng cấp quyền cũ của mục. Ngắt kiểu sao chép
  không ghi cờ: mô hình cũ không có dòng cho bản sao nên cờ sẽ làm mất chúng. Khung chi tiết đọc cùng dữ liệu với hộp Chia sẻ (trước đọc mô hình cũ nên
  thiếu người được cấp ở màn hình mới, thừa người đã bị chặn). Phát hiện nhờ `verify` bốc trúng một cặp trên CI.
- **Site của nhóm cộng tác (2026-12-27, P-DRIVE-24; hợp đồng BlueID 1.84 mục 8.7, B-59).** Như site của nhóm Microsoft 365: mỗi nhóm loại `COLLABORATION`
  có đúng một site (`site.sites.group_id`, chỉ mục duy nhất), dựng ở vòng đồng bộ danh bạ (`GroupSiteKeeper`), làm lại bao nhiêu lần cũng chỉ có một.
  - **BlueID quyết định ai vào, ai là chủ, còn hay mất.** Ở BlueDrive ba việc đó chỉ đọc: đổi chủ, gỡ nhóm khỏi Space, xoá site trả 409 (BlueAdmin nhận mã
    `site_managed_by_group`). Thêm lẻ một người vào site vẫn được, như SharePoint. Tên, chia sẻ ra ngoài và mức riêng tư chỉ theo BlueID khi chúng **đổi** ở
    BlueID, nên mức chặt hơn đặt tại site không bị ghi đè.
  - **Chủ nhóm** đọc ở `GET /directory/v1/groups/{id}/owners` bằng `BlueIdTokenClient` (gói 1.80 chưa có lệnh này; docs/11 mục 7 cho phép gọi riêng). Nhóm
    chưa có chủ là người nội bộ đang hoạt động thì chưa có site; nhóm mất hết chủ thì giữ chủ cũ. Cả hai được đọc lại ở mỗi vòng.
  - **Xoá có thể khôi phục**: nhóm "ngủ" (`user_groups.removed_at`), site vào thùng rác, thành viên không còn được tính ở đâu nhưng danh sách vẫn giữ, vì vòng
    delta chỉ mang kết quả ròng nên có thể không kể lại họ khi nhóm trở lại. Xoá hẳn: site thành site thường trong thùng rác, đủ 93 ngày như mọi site.
    Site đang bị giữ pháp lý vẫn vào thùng rác, nội dung không bị xoá. Site trang chủ và hub không tự vào thùng rác.
  - **Khách** trước nay chỉ thấy thứ chia sẻ trực tiếp cho mình. Nay thêm nhóm cộng tác mà họ là thành viên trực tiếp; nhóm bảo mật, đơn vị, vai trò vẫn không.
    `allowGuests = false` đặt chia sẻ ngoài của site là chỉ nội bộ; khách đang ở trong nhóm vẫn vào được tới khi bị gỡ (D167 của BlueID).
  - **Công tắc khách chung của tổ chức** (P-DRIVE-27; hợp đồng 1.89, `guestAccess`): tắt thì khách vẫn là thành viên nhưng không được tính ở đâu
    (`user_groups.guests_blocked`; mọi chỗ hỏi "ai trong nhóm" đi qua `GroupSites.CountingMembers`), bật lại thì như cũ. Đổi công tắc không đổi nhóm nào nên vòng
    delta không báo: sự kiện `tenant.collaboration_groups_changed` áp dụng ngay, và mỗi vòng đọc lại `guestAccess` của mọi nhóm để bù sự kiện bị lỡ. Thứ được
    chia sẻ hoặc thêm trực tiếp cho riêng một khách không đi qua nhóm nên không bị công tắc này chặn.
  - **Không phải nhóm bảo mật.** Chủ nhóm tự thêm người, nên nhóm này không nhận vai trò, và không khớp với các thiết lập ghi nhóm theo tên (giấy phép
    BlueSite, ai được chia sẻ ra ngoài). Trùng tên thì nhóm bảo mật giữ tên, nhóm cộng tác mang thêm mã ngắn; site vẫn hiện tên ở BlueID.
  - **Cho BlueAdmin** (hợp đồng quản trị 5.4, 10.6): `GET /blueadmin/v1/groups/{id}` và báo cáo `groupActivity` (mỗi nhóm đã có site một dòng, kể cả nhóm không hoạt động).
    `lastActivityDate` là ngày cuối có người hoạt động **trong kỳ**; `activeFiles` đếm mỗi tệp một lần, gồm cả tệp mới tải lên. Nhóm không nhận khách thì không
    nới được chia sẻ ngoài của site và không thêm được khách làm thành viên lẻ.
