# **BlueSite** — SITE, TRANG, TIN TỨC, DANH SÁCH VÀ CỔNG NỘI BỘ TRÊN NỀN BLUEDRIVE (TƯƠNG ĐƯƠNG SHAREPOINT)

> Đặc tả để Claude Code **mở rộng kho BlueDrive** thành BlueSite. Đọc hết, rồi đọc `CLAUDE.md`,
> `PROMPT_BlueDrive_Storage_Permissions.md`, `docs/permissions-model.md` của kho trước khi viết dòng mã đầu tiên. Làm tuần
> tự theo mục 13, không nhảy phase.
>
> **Mục tiêu chức năng: ngang Microsoft SharePoint** (site nhóm, site truyền thông, trang hiện đại và khối nội dung, tin tức,
> hub, điều hướng toàn cục, Microsoft Lists, kiểu nội dung, kho thuật ngữ, tìm kiếm, cổng nội bộ, trung tâm quản trị). Sau
> **mỗi** chức năng làm xong phải đối chiếu với SharePoint theo quy trình ở mục 3.

---

## 0. VAI TRÒ, BỐI CẢNH, NGUYÊN TẮC

Bạn là kỹ sư chính mở rộng BlueDrive. **BlueSite không phải kho mã mới**: nó là một tầng mới trong cùng kho, cùng máy chủ,
cùng CSDL, cùng hệ phân quyền với BlueDrive — đúng như SharePoint và OneDrive là một nền tảng có hai cửa vào. BlueDrive là
cửa "Tệp của tôi / không gian"; BlueSite là cửa "Site / trang / tin tức / danh sách". Bán riêng được bằng **giấy phép riêng**
(`site.*`) trong BlueID.

### 0.1. Những gì đã có trong BlueDrive và BlueSite PHẢI dùng lại (không làm bản thứ hai)

| Đã có (tên trong mã) | BlueSite dùng làm |
|---|---|
| `Space` (+ `SpaceGroup` Chủ sở hữu/Thành viên/Đóng góp/Phê duyệt/Khách xem, `SpaceStatus`, `Policy`, quota, `Template`) | **Mỗi site là một Space** có thêm phần "site" (bảng `site.sites` quan hệ 1-1) |
| `Library`, `LibrarySettings` (phiên bản chính/phụ, check-out, phê duyệt) | Thư viện tài liệu của site; **thư viện "Trang của site"** chứa các trang; thư viện "Tài sản site" chứa ảnh |
| `LibraryColumn` (`ColumnType`), `LibraryView`, `FileColumnValue` | Tổng quát hoá thành **bộ máy lược đồ cột và dạng xem dùng chung** cho cả thư viện lẫn Danh sách (mục 6.4) |
| `Securable` (cây `ltree`), `AclScope`, `AclEntry`, `PermissionLevel`, `ScopeGrant`, `ItemPermissionService`, `Restrictions`, `Labels` | Mọi đối tượng mới (trang, danh sách, mục danh sách) là **nút của cùng cây quyền** — thêm `SecurableKind` mới, không làm hệ quyền thứ hai |
| `AccessRight` (bit 0–7, 16–24, 32–39 đã dùng) | Thêm quyền mới **ở bit còn trống** (8–15, 25–31, 40+), không đánh số lại bit cũ |
| `SensitivityLabel`, `RetentionPolicy`, `LegalHold`, `AccessRequest`, `Guest`, `ShareLink` | Áp nguyên cho site, trang, danh sách |
| `Comment` (có @nhắc tên), `Notification`, `NotificationHub` (SignalR) | Bình luận trang và mục danh sách, thông báo, cập nhật thời gian thực |
| `Catalog`, `CatalogItem` | Nền cho **kho thuật ngữ** (mục 6.6) — mở rộng, không làm bảng mới song song |
| `FileSearchService`, `f_unaccent`, `search_vector` | Mở rộng thành tìm kiếm thống nhất (mục 6.8) |
| ONLYOFFICE, pdf.js, ảnh thu nhỏ SkiaSharp | Khối xem tệp, xem trước trong trang |
| `IAuditLogger` (chuỗi băm), `AuditBehavior`, `Perm` | Nhật ký và quyền chức năng cho mọi thao tác mới |
| `Workspace` (mô hình cũ) | **Không** xây BlueSite trên `Workspace`; chỉ trên `Space` (mô hình mới theo `docs/migration-permissions.md`) |

Trước khi thêm bảng/lớp nào, tìm trong mã xem đã có thứ tương đương chưa. Có thì mở rộng; làm bản song song phải ghi lý do
vào `docs/00-quyet-dinh-ky-thuat-bluesite.md` và hỏi chủ sản phẩm.

### 0.2. Nguyên tắc không thương lượng

1. **BlueDrive chuyển hướng thành sản phẩm thương mại; không còn giữ bản giao thầu.** Kho không còn phục vụ bản chạy cho Cục
   Dân số, nên được phép thay đổi BlueDrive theo hướng mới. Hệ quả:
   - **Các ràng buộc riêng của hồ sơ thầu hết hiệu lực**: "100 % tiếng Việt", bảng truy vết 84 chức năng (`docs/traceability.md`)
     như điều kiện nghiệm thu. Phase 0 cập nhật `CLAUDE.md` của kho cho khớp hướng mới (sản phẩm quốc tế, BlueID, nhiều khách
     hàng, BlueSite) và chuyển `docs/traceability.md` thành tài liệu lịch sử.
   - **Phép thử hiện có vẫn là lưới an toàn**: chúng kiểm chức năng BlueDrive mà BlueSite dựa vào (phân quyền, thư viện, tìm
     kiếm, đồng bộ). Phép thử nào chỉ kiểm một yêu cầu riêng của hồ sơ thầu thì được sửa hoặc bỏ, **ghi lý do trong commit và
     `docs/00-quyet-dinh-ky-thuat-bluesite.md`** — không lặng lẽ xoá phép thử đỏ.
   - **Push `main` vẫn tự triển khai** lên máy chủ `bluedrive.bluestar.com.vn` (`.github/workflows/ci-cd.yml`); máy chủ đó giờ là
     **máy thử nghiệm** của sản phẩm. Chỉ push `main` khi build và toàn bộ phép thử xanh. Nếu chủ sản phẩm muốn đổi đích triển
     khai hay tắt tự triển khai, hỏi trước khi sửa quy trình CI/CD.
   - Migration được phép đổi cấu trúc cũ khi cần cho hướng mới, nhưng **không làm mất dữ liệu** của cơ sở dữ liệu đang có (luôn có
     bước chuyển dữ liệu và phép thử chuyển trên bản sao dữ liệu mẫu).
   - Đổi thứ gì dùng chung (bộ máy cột, cây quyền, tìm kiếm) thì chạy lại toàn bộ phép thử quyền, kể cả property test so
     `ReferencePermissionEvaluator`.
2. **Giống SharePoint về chức năng, không giống về nhận diện.** Không chép tên thương hiệu (SharePoint, Lists, Viva, Fluent…),
   biểu tượng, hình ảnh, bố cục y hệt; không dịch ngược hay đọc mã của SharePoint. Nguồn đối chiếu duy nhất là tài liệu công
   khai của Microsoft và việc dùng thử như người dùng (mục 3).
3. **Một hệ quyền.** Mọi kiểm quyền đi qua `ItemPermissionService`; mọi lọc danh sách theo quyền làm **trong SQL** qua
   `scope_grants` như đang làm — không lọc sau khi lấy dòng.
4. **Nội dung người dùng soạn luôn được lọc** trước khi lưu và trước khi hiển thị (HTML của khối văn bản, URL nhúng, SVG).
5. **Không stub, không mock trong mã bàn giao, không TODO.** Không làm được thì dừng lại hỏi.
6. **Quốc tế.** BlueSite bán quốc tế: giao diện tiếng Anh (gốc) + tiếng Việt, **trang đa ngôn
   ngữ** (mục 6.2.8), RTL, ngày giờ theo múi giờ người dùng, tìm kiếm đa ngôn ngữ (bỏ dấu chữ Latin, bigram cho CJK/Thái).
7. **`tenant_id` có trong mọi bảng mới của BlueSite** ngay từ đầu (BlueDrive sẽ chuyển sang nhiều khách hàng khi đổi sang
   BlueID — xem 0.3).
8. Tuân thủ mọi quy ước và "Lưu ý đã gặp" trong `CLAUDE.md` của kho (MediatR 12.5.0, FluentAssertions 7.2.0, SkiaSharp,
   `/api/v1`, ProblemDetails, `IAuditableRequest`, tên tham số `query`, `UseExceptionHandler` sau Serilog…).

### 0.3. Quan hệ với BlueID

- BlueSite đăng nhập bằng **BlueID** cùng toàn bộ BlueDrive. Việc chuyển BlueDrive từ đăng nhập riêng sang BlueID và sang
  nhiều khách hàng là **đặc tả riêng**, không nằm ở đây.
- Mã BlueSite **không đụng trực tiếp** cơ chế đăng nhập: chỉ dùng người dùng hiện tại qua abstraction đang có của BlueDrive, và
  kiểm giấy phép qua `IProductEntitlements` (cài đặt hiện tại: đọc tham số hệ thống "BlueSite đã bật cho tổ chức"; khi chuyển
  BlueID: đọc claim `lic`). Nhờ vậy BlueSite xây được song song với việc chuyển BlueID.
- Danh bạ người (khối Người, sơ đồ tổ chức, đối tượng mục tiêu) đọc qua abstraction người dùng/nhóm/đơn vị đang có của BlueDrive.

---

## 1. STACK
Giữ nguyên stack BlueDrive: .NET 10, EF Core 10 + PostgreSQL 16, Hangfire, SignalR, React 18 + Vite + TypeScript + Ant Design
5 + TanStack Query + Zustand + react-i18next, ONLYOFFICE, Docker Compose + Caddy. Thêm thư viện nào phải kiểm giấy phép (thương
mại hoá được) và ghi vào `docs/00-quyet-dinh-ky-thuat-bluesite.md`.

**Tự viết** (không thêm thư viện ngoài nếu không được duyệt): trình soạn trang theo khối (khung lưới, kéo thả khối, bảng thuộc
tính), bộ máy công thức cho cột tính toán, bộ định dạng cột khai báo, bộ máy truy vấn "nội dung nổi bật", bộ phân tích truy vấn
tìm kiếm. Soạn văn bản giàu định dạng trong khối Văn bản: dùng trình soạn đang có trong kho nếu có, không thì TipTap (lõi MIT).

---

## 2. KIẾN TRÚC

```
                 ┌──────────────── Giao diện React (một ứng dụng, hai cửa vào) ─────────────────┐
                 │  /drive …  (BlueDrive hiện có)        /sites …  (BlueSite: site, trang, tin,  │
                 │                                        danh sách, trang bắt đầu, quản trị)    │
                 └──────────────────────────────┬──────────────────────────────────────────────┘
                                                │ /api/v1/...   SignalR /hubs/notifications
 BlueDrive.Api ── Features/Sites, Pages, News, Lists, ContentTypes, Navigation, Hubs, Search, SiteAdmin, Analytics
        │                     (MediatR, IAuditableRequest, kiểm quyền qua ItemPermissionService)
 BlueDrive.Worker ── xuất bản theo lịch, thư tóm tắt tin, tổng hợp số liệu xem trang, tính lại nhóm đối tượng, quy tắc danh sách
        │
 PostgreSQL (schema mới `site`, `lists`, `taxonomy`, `analytics` + bảng đang có) · kho tệp đang có · ONLYOFFICE
```

### 2.1. Mô hình cây
```
Space (site)                         SecurableKind.Space
 ├── Library "Tài liệu"              SecurableKind.Library            (đang có)
 ├── Library "Trang của site"        SecurableKind.Library            mỗi trang = SecurableKind.Page
 ├── Library "Tài sản site"          SecurableKind.Library            ảnh, video dùng trong trang
 ├── List "Sự kiện", List "…"        SecurableKind.List               mỗi mục = SecurableKind.ListItem
```
- Thêm `Page`, `List`, `ListItem` vào `SecurableKind`. Mục danh sách và trang **kế thừa quyền** như tệp; ngắt kế thừa theo mục
  được (như SharePoint).
- **Hiệu năng quyền ở danh sách lớn** là rủi ro số một (mục 4, Z3): đo trước khi chốt thiết kế.

### 2.2. Nội dung trang
- Trang lưu dạng **JSON chuẩn tắc có phiên bản lược đồ**: `{ schemaVersion, layout, titleArea, sections: [{ layout, background,
  collapsible, columns: [{ webParts: [{ id, type, props, audiences }] }] }] }`.
- Mỗi loại khối có **lược đồ thuộc tính** (JSON Schema) kiểm ở máy chủ khi lưu; HTML trong khối Văn bản lọc bằng bộ lọc HTML của
  kho; URL nhúng kiểm theo danh sách miền được phép của tenant.
- Trang đã xuất bản được **đệm** (ETag theo phiên bản) để mở trang chủ nhanh; dữ liệu động của khối (tin, danh sách, nội dung nổi
  bật) tải riêng và **lọc theo quyền người xem** — trang được đệm chung, dữ liệu thì không.
- Di chuyển lược đồ: tăng `schemaVersion` thì có bộ chuyển đổi trang cũ lên mới, có phép thử.

---

## 3. QUY TRÌNH ĐỐI CHIẾU VỚI SHAREPOINT (BẮT BUỘC SAU MỖI CHỨC NĂNG)

Duy trì `docs/doi-chieu-sharepoint.md`. Mỗi chức năng ở mục 6–7 có mã `S-xxx`. Mẫu dòng:

| Mã | Chức năng | Hành vi của SharePoint (tóm tắt) | Nguồn (URL + ngày đọc) | BlueSite | Khác biệt | Bằng chứng |
|---|---|---|---|---|---|---|

Trạng thái: `Chưa làm` / `Đang làm` / `Xong` / `Khác có chủ ý` (lý do) / `Ngoài phạm vi` (theo mục 10).

Khi làm xong một chức năng, trước khi đánh dấu `Xong`:
1. **Đọc tài liệu chính thức** của Microsoft về đúng chức năng ấy (support.microsoft.com, learn.microsoft.com — trang cho người
   dùng **và** trang cho quản trị viên, kể cả trang "SharePoint limits"). Ghi URL và ngày đọc. **Không dựa vào trí nhớ.**
2. Liệt kê mọi hành vi: bước thao tác, tuỳ chọn, vai trò được làm, giới hạn số lượng, cài đặt quản trị liên quan, thông báo sinh
   ra, cách hiển thị trên điện thoại.
3. So từng dòng; thiếu thì làm cho đủ, hoặc ghi `Khác có chủ ý` kèm lý do, hoặc hỏi chủ sản phẩm. Giới hạn số lượng: BlueSite
   **bằng hoặc hơn** SharePoint (không bắt chước các ngưỡng sinh ra từ giới hạn kỹ thuật riêng của SharePoint, ví dụ ngưỡng xem
   danh sách — ghi `Khác có chủ ý`).
4. **Dùng thử trên SharePoint thật** bằng tenant thử nghiệm của chủ sản phẩm (cùng tenant Microsoft 365 dùng để so Teams), qua
   trình duyệt đã đăng nhập sẵn trên máy chủ sản phẩm (điều khiển máy tính hoặc Chrome): chỉ thao tác trong **site thử nghiệm**
   chủ sản phẩm chỉ định; chỉ quan sát như người dùng (không đọc mã, không chặn lưu lượng mạng, không gọi API nội bộ); ảnh chụp
   đưa vào kho chỉ còn phần chức năng đang so. Không xem được thì ghi "chỉ đối chiếu theo tài liệu" kèm lý do, không đoán.
5. Viết **phép thử chấp nhận** cho các hành vi đã liệt kê, chạy xanh, rồi mới `Xong`.
6. Cuối mỗi phase rà lại các dòng của phase; còn `Chưa làm`/`Đang làm` thì phase chưa xong (trừ dòng chủ sản phẩm cho để sau).

---

## 4. PHASE 0 — KHẢO SÁT MÃ, ĐO RỦI RO, CHỐT QUYẾT ĐỊNH

| # | Việc | Kết quả |
|---|---|---|
| Z1 | Đọc kỹ mã: `Space`, `Library*`, `LibraryColumn/View`, `Securable`, `ItemPermissionService`, `scope_grants`, `FileSearchService`, `Catalog`, `Comment`, `NotificationHub`, `IAuditLogger`, công tắc tính năng hiện có (nếu có), cấu trúc `web/src` | `docs/00-…-bluesite.md`: bản đồ chỗ mở rộng, danh sách thứ dùng lại |
| Z2 | Thiết kế **bộ máy lược đồ cột/dạng xem dùng chung** cho thư viện và danh sách: tách phần chung khỏi `LibraryColumn`/`LibraryView` mà không đổi hành vi thư viện đang có | Bản thiết kế + kế hoạch migration không phá dữ liệu; phép thử hồi quy thư viện |
| Z3 | **Đo hiệu năng quyền với danh sách lớn**: dựng danh sách 1.000.000 mục, 1 % mục có quyền riêng, người dùng thuộc 50 nhóm; đo dạng xem 100 dòng có lọc/sắp/nhóm trên cột tự tạo. Chọn cách lưu giá trị cột (jsonb + chỉ mục biểu thức theo cột được đánh chỉ mục, hay bảng giá trị theo kiểu) theo số đo | Số đo + quyết định ghi `docs/00`; mục tiêu ở mục 8 |
| Z4 | `IProductEntitlements` (mục 0.3): tổ chức/người dùng không có giấy phép BlueSite thì không thấy cửa vào `/sites` và mọi endpoint BlueSite trả 404; một chỗ đọc | Phép thử xanh |
| Z5 | Dựng `docs/doi-chieu-sharepoint.md` với toàn bộ mã `S-xxx` của mục 6–7; đọc trang giới hạn của SharePoint, ghi bảng giới hạn mục tiêu | Bảng có đủ dòng |
| Z6 | Kiểm truy cập tenant SharePoint thử nghiệm (mục 3 bước 4): mở site thử nghiệm, xác nhận đúng tài khoản thử nghiệm | Ghi kết quả (không ghi thông tin đăng nhập) |
| Z7 | Chọn cách soạn trang đồng thời cho bản đầu: **khoá khi sửa + hiện người đang sửa** (đề xuất), hay soạn chung thời gian thực ngay (cần bộ đồng bộ CRDT/OT tự viết — lớn). Hỏi chủ sản phẩm | Quyết định ghi `docs/00` |

---

## 5. MÔ HÌNH DỮ LIỆU (BẢNG MỚI)

Mọi bảng mới: `id uuid` (v7), `tenant_id`, `created_at`, `created_by`, `updated_at`, `updated_by`, `deleted_at`. Chỉ mục duy nhất
có `WHERE deleted_at IS NULL`. Luật "chỉ một …" là ràng buộc duy nhất ở CSDL.

```
site.sites                -- space_id (UNIQUE, 1-1 với spaces), type(TEAM|COMMUNICATION), url_alias (UNIQUE theo tenant),
                          -- previous_aliases(jsonb, chuyển hướng khi đổi), privacy(PUBLIC|PRIVATE) cho site nhóm,
                          -- hub_id null, is_hub, is_home_site, is_org_news_site, home_page_id, theme_id,
                          -- header(jsonb: layout, logo, nền, ẩn tiêu đề), footer(jsonb), languages(jsonb: mặc định +
                          -- các ngôn ngữ dịch), regional(jsonb: múi giờ, định dạng), template_id, lock_state(NONE|READ_ONLY|
                          -- NO_ACCESS), classification_label_id, created_from_request_id
site.site_requests        -- người yêu cầu, loại, tên, alias, lý do, trạng thái, người duyệt (khi chính sách bắt duyệt tạo site)
site.navigation_nodes     -- site_id | hub_id | tenant_global, parent_id, title, title_translations(jsonb), url | target_id,
                          -- target_kind, open_in_new_tab, audiences(jsonb), sort_order, menu_style(CASCADING|MEGA)
site.hub_associations     -- hub_site_id, site_id (UNIQUE site_id), requested_by, approved_at
site.hub_permissions      -- hub_site_id, principal_id   (ai được gắn site vào hub)
site.themes               -- tenant_id null (hệ thống), name, palette(jsonb), is_dark, hidden
site.site_templates       -- tenant_id null, name, description, type, thumbnail, actions(jsonb: tạo thư viện/danh sách/trang,
                          -- áp chủ đề, đặt điều hướng, gắn hub, thêm cột…), version
site.template_applications-- site_id, template_id, version, status, log(jsonb)
site.follows              -- user_id, target_kind(SITE|PAGE|NEWS), target_id   UNIQUE(user_id, target_kind, target_id)
site.saved_for_later      -- user_id, page_id   UNIQUE(user_id, page_id)
site.org_assets_libraries -- library_id, kind(IMAGES|TEMPLATES|FONTS)

pages.pages               -- securable_id (= id), site_id, library_id (Trang của site), slug, title, description,
                          -- layout(ARTICLE|HOME|BLANK|APP), content(jsonb),
                          -- status(DRAFT|PUBLISHED|SCHEDULED|PENDING_APPROVAL), major, minor, published_at, scheduled_at,
                          -- is_news, news_kind(PAGE|LINK), news_link_url, boost_order, boost_until, is_template,
                          -- language, translation_of_id, translation_status, thumbnail_file_id, author_byline(jsonb),
                          -- topic_header, comments_enabled, checked_out_by, checked_out_at
                          -- UNIQUE(site_id, slug, language)
pages.page_versions       -- page_id, major, minor, content(jsonb), title, created_by, created_at, comment
pages.page_likes          -- page_id, user_id   UNIQUE(page_id, user_id)
pages.web_part_types      -- key, version, is_builtin, manifest(jsonb: tên, biểu tượng, lược đồ thuộc tính, quyền cần),
                          -- package_file_id (khối tuỳ chỉnh), enabled, tenant_id null
pages.news_digests        -- site_id, created_by, subject, intro, page_ids(jsonb), recipients(jsonb), sent_at, status

lists.lists               -- securable_id (= id), site_id, title, description, template(CUSTOM|EVENTS|ISSUES|ASSETS|…),
                          -- schema_id (bộ máy lược đồ dùng chung), settings(jsonb: phiên bản, đính kèm, phê duyệt,
                          -- bình luận, tiêu đề cột bắt buộc, hiển thị trên điều hướng), item_count (TÍNH LẠI, không cộng dồn)
lists.list_items          -- securable_id (= id), list_id, values(jsonb) hoặc theo quyết định Z3, content_type_id,
                          -- version_major, version_minor, approval_status, created_by, modified_by, modified_at
lists.list_item_versions  -- item_id, version, values(jsonb), modified_by, modified_at
lists.attachments         -- item_id, stored_file_id
lists.rules               -- list_id, trigger(ITEM_CREATED|COLUMN_CHANGED|ITEM_DELETED|DATE_REACHED), condition(jsonb),
                          -- action(NOTIFY|SET_VALUE), recipients(jsonb), enabled
lists.forms               -- list_id, content_type_id null, layout(jsonb: thứ tự, nhóm, công thức hiện/ẩn cột)
lists.view_formats        -- view_id, format(jsonb) (định dạng dạng xem theo điều kiện)

schema.column_sets        -- (bộ máy dùng chung — tên bảng chốt ở Z2) owner_kind(LIBRARY|LIST|CONTENT_TYPE|SITE|HUB|TENANT)
schema.columns            -- … mở rộng `LibraryColumn`: thêm kiểu CURRENCY, IMAGE, LOOKUP(list_id, column), CALCULATED
                          -- (formula, result_type), TERM (term_set_id, multi), RATING; định dạng cột(jsonb);
                          -- is_indexed; title_translations(jsonb)
schema.views              -- … mở rộng `LibraryView`: kind(LIST|COMPACT|GALLERY|BOARD|CALENDAR), board_column, calendar
                          -- start/end columns, card layout, totals(jsonb), audiences null
schema.content_types      -- scope(TENANT|HUB|SITE), parent_id, name, description, columns(jsonb thứ tự, bắt buộc),
                          -- document_template_file_id, published_version   (kế thừa theo cây như SharePoint)

taxonomy.term_groups / term_sets / terms   -- mở rộng `Catalog`/`CatalogItem`: nhãn đa ngôn ngữ, từ đồng nghĩa, thuật ngữ
                          -- dùng lại, gim, đánh dấu không dùng nữa, sắp xếp tuỳ chỉnh, quyền quản trị nhóm thuật ngữ

audience.targets          -- (không bảng riêng nếu dùng lại Principal) — đối tượng mục tiêu là principal đang có
search.bookmarks          -- tenant_id, title, url, keywords(jsonb), audiences, valid_from, valid_to
search.verticals          -- tenant_id | site_id, name, query_template, order
analytics.page_views      -- (phân vùng theo tháng) page_id, site_id, user_id null (theo chính sách riêng tư), viewed_at,
                          -- device(DESKTOP|MOBILE), referrer_kind, duration_bucket
analytics.daily_site_stats / daily_page_stats   -- tổng hợp hằng ngày do Worker tính lại từ page_views
```

`SecurableKind` thêm `Page`, `List`, `ListItem`. `AccessRight` thêm (bit còn trống, tên chốt ở Z1): **AddAndCustomizePages**,
**ManageSiteDesign** (điều hướng, chủ đề, đầu/chân trang), **ManageLists**, **ManageHub**, **ApprovePages** (nếu tách khỏi
`ApproveItems`), **ViewPageAnalytics**. Cập nhật 8 cấp quyền có sẵn và `docs/permission-matrix.md` cho khớp SharePoint (Toàn quyền,
Thiết kế, Sửa, Đóng góp, Đọc, Chỉ xem, Phê duyệt, Quản lý cấu trúc phân cấp) — đối chiếu S-xxx.

---

## 6. CHỨC NĂNG

Mỗi gạch đầu dòng là một hoặc nhiều mã `S-xxx`.

### 6.1. Site
1. **Hai loại site**: site nhóm (làm việc chung, công khai/riêng tư trong tổ chức) và site truyền thông (ít người soạn, nhiều
   người đọc). Đổi được tên, mô tả, logo, chủ đề, đầu trang (bố cục tối giản/gọn/chuẩn/mở rộng), chân trang (site truyền thông).
2. **Tạo site**: tự phục vụ theo chính sách (ai được tạo, có cần duyệt), từ **mẫu site** (có sẵn: Dự án, Phòng ban, Sự kiện,
   Đào tạo, Truyền thông nội bộ, Khủng hoảng… — tự thiết kế, không chép mẫu của Microsoft) hoặc trống; địa chỉ `/sites/{alias}`
   kiểm trùng ngay khi gõ; chọn ngôn ngữ mặc định, múi giờ, nhãn phân loại, chủ sở hữu; tạo xong có thư viện Tài liệu, Trang của
   site, Tài sản site, trang chủ theo mẫu.
3. **Mẫu site** (site template / site script): danh sách hành động khai báo (tạo thư viện, danh sách, cột, trang, điều hướng, chủ
   đề, gắn hub); áp lên site có sẵn; xem nhật ký áp mẫu; quản trị viên thêm mẫu riêng của tổ chức.
4. **Nội dung site**: mọi thư viện, danh sách, trang; dung lượng; thùng rác (hai tầng, đang có).
5. **Thành viên và quyền**: ba nhóm Chủ sở hữu / Thành viên / Khách xem (ánh xạ `SpaceGroup`), quyền nâng cao (cấp quyền, ngắt kế
   thừa), yêu cầu truy cập (đang có), chia sẻ site, khách ngoài theo chính sách.
6. **Đổi địa chỉ site** có chuyển hướng từ địa chỉ cũ; **khoá site** (chỉ đọc / không truy cập); lưu trữ, xoá, khôi phục trong
   thời hạn (đối chiếu số ngày của SharePoint).
7. **Cài đặt vùng**: múi giờ, định dạng ngày, ngôn ngữ, lịch làm việc.
8. **Theo dõi site**, danh sách site tôi theo dõi / hay vào.
9. **Không có site con** (SharePoint khuyến nghị cấu trúc phẳng + hub): ghi `Khác có chủ ý`.

### 6.2. Trang
1. **Tạo trang** từ trống hoặc từ **mẫu trang** của site; bố cục: Bài viết, Trang chủ, Trống, Ứng dụng (một khối toàn trang).
2. **Vùng tiêu đề**: kiểu (ảnh nền, đơn giản, khối màu, chồng lên), ảnh và điểm lấy nét, căn chữ, tên tác giả, ngày đăng, tiêu đề
   chủ đề; ẩn/hiện.
3. **Phần (section)**: một cột, hai cột, ba cột, một-phần-ba trái/phải, phần dọc bên phải, toàn chiều rộng; nền phần (màu chủ đề,
   ảnh), phần thu gọn được (mặc định mở/đóng, có tiêu đề), sắp xếp lại bằng kéo thả và bàn phím.
4. **Trình soạn**: chế độ sửa/xem; thêm khối bằng nút "+" giữa các khối và trong hộp tìm khối; bảng thuộc tính bên phải; sao chép,
   di chuyển, xoá khối; hoàn tác/làm lại; **tự lưu bản nháp**; xem trước trên máy tính/điện thoại; kiểm tra truy cập cơ bản (ảnh
   thiếu chữ thay thế, tiêu đề nhảy cấp, tương phản chữ trên nền phần).
5. **Phiên bản và xuất bản**: lưu nháp (bản phụ) → xuất bản (bản chính) → **hẹn giờ xuất bản**; phê duyệt trước khi xuất bản theo
   cài đặt thư viện (đang có) hoặc **luồng duyệt trang nhiều bước** (người duyệt chỉ định, lý do từ chối, thông báo); lịch sử phiên
   bản, so sánh hai phiên bản, khôi phục; bỏ xuất bản.
6. **Soạn đồng thời**: theo quyết định Z7 (bản đầu: khoá khi sửa, hiện người đang sửa, quản trị viên mở khoá).
7. **Thao tác trang**: sao chép trang (trong site, sang site khác), đặt làm trang chủ, lưu thành mẫu, đổi tên, chuyển trang thành tin,
   gửi trang qua email, chia sẻ, xem thuộc tính trang (cột siêu dữ liệu của thư viện Trang), liên kết neo tới tiêu đề trong trang.
8. **Trang đa ngôn ngữ**: bật ngôn ngữ cho site → tạo bản dịch của từng trang (sao chép làm điểm bắt đầu), trạng thái dịch, giao cho
   người dịch, báo khi bản gốc đổi; người xem thấy bản theo ngôn ngữ của họ, có nút chuyển; điều hướng và tiêu đề site dịch được.
9. **Đối tượng mục tiêu**: bật cho thư viện Trang; đặt đối tượng (nhóm, đơn vị) cho trang, phần, khối, mục điều hướng; người không
   thuộc đối tượng không thấy (lọc ở máy chủ, không chỉ ẩn ở giao diện).
10. **Tương tác**: thích, bình luận (bật/tắt theo trang và theo tenant, @nhắc tên — dùng `Comment`), lượt xem, lưu để đọc sau.
11. **Phân tích trang**: lượt xem, người xem duy nhất, thời gian đọc trung bình, xu hướng theo ngày, thiết bị (quyền
    `ViewPageAnalytics`).

### 6.3. Khối nội dung (web parts)
Khối có sẵn — mỗi khối có lược đồ thuộc tính, chế độ hiển thị, hành vi trên điện thoại, và phép thử lọc nội dung:

| Nhóm | Khối |
|---|---|
| Văn bản, bố cục | Văn bản giàu định dạng (bảng, tiêu đề, danh sách, màu theo chủ đề), Markdown, Mã nguồn (tô màu cú pháp), Ngăn cách, Khoảng trống, Mục lục trang (tự sinh từ tiêu đề), Biểu ngữ, Nút, Kêu gọi hành động |
| Hình ảnh, phương tiện | Ảnh (cắt, chữ thay thế, liên kết), Bộ sưu tập ảnh (lưới/băng chuyền/xếp gạch), Hero (1–5 ô, lớp chồng, nút), Video (từ thư viện, phát luồng), Nhúng (iframe theo danh sách miền được phép, không cho script) |
| Tài liệu, dữ liệu | Xem tệp (PDF/Office qua ONLYOFFICE/pdf.js), Thư viện tài liệu (chọn thư viện + dạng xem), Danh sách (chọn danh sách + dạng xem), Thuộc tính trang, Tài liệu gần đây, Bảng số liệu nhanh (đếm từ danh sách) |
| Tin, sự kiện, liên kết | Tin tức (6.5), Nội dung nổi bật (6.5), Sự kiện (lịch từ danh sách Sự kiện, đăng ký tham dự), Liên kết nhanh (gọn, băng phim, lưới, nút, danh sách, ô), Liên kết (xem trước), Site (theo dõi/hay vào/hub), Hoạt động site, Lưu để đọc sau, Đếm ngược, Đồng hồ thế giới |
| Con người | Người (thẻ hồ sơ), Sơ đồ tổ chức (từ quan hệ quản lý trong danh bạ) |
| Tuỳ chỉnh | Khối của bên thứ ba (Phase 10) |

Khối gắn với dịch vụ ngoài (thời tiết, bản đồ, mạng xã hội, Forms, Planner, Power BI, Viva Engage): **ngoài phạm vi** (khối Nhúng
thay thế khi cần).

### 6.4. Danh sách (tương đương Microsoft Lists)
1. **Tạo danh sách**: trống, từ mẫu (Sự kiện, Theo dõi vấn đề, Tài sản, Nhân sự mới, Yêu cầu, Tiến độ công việc — tự thiết kế), từ
   **Excel/CSV** (đoán kiểu cột, xem trước, chọn cột), từ danh sách khác (sao chép cấu trúc).
2. **Cột**: kiểu đang có (`ColumnType`) + Tiền tệ, Ảnh, **Tra cứu** (sang danh sách khác, hiện thêm cột của danh sách đích, giữ toàn
   vẹn khi xoá: chặn hoặc xoá dây chuyền theo cấu hình), **Tính toán** (bộ máy công thức tự viết: số học, chuỗi, ngày, logic, tập
   con hàm tương thích cú pháp công thức SharePoint thông dụng — danh sách hàm hỗ trợ ghi `docs/`), Thuật ngữ (kho thuật ngữ), Đánh
   giá; bắt buộc, duy nhất, mặc định, kiểm hợp lệ cột và **kiểm hợp lệ mục** (công thức trên nhiều cột), đánh chỉ mục cột.
3. **Dạng xem**: danh sách, gọn, **thư viện ảnh/thẻ**, **bảng Kanban** (theo cột lựa chọn, kéo thả đổi giá trị), **lịch** (theo cột
   ngày bắt đầu/kết thúc); lọc, sắp, nhóm (lồng 2 cấp), tổng (đếm, tổng, trung bình, nhỏ/lớn nhất); dạng xem cá nhân/chung; định
   dạng có điều kiện (màu dòng, nhãn màu cho lựa chọn, biểu tượng, thanh dữ liệu) bằng **bộ định dạng khai báo tự viết**.
4. **Sửa trong lưới** như bảng tính (dán nhiều ô, điền xuống, hoàn tác), sửa hàng loạt nhiều mục.
5. **Biểu mẫu**: thứ tự cột, nhóm thành phần, công thức hiện/ẩn cột theo giá trị cột khác, đầu/chân biểu mẫu; **chia sẻ biểu mẫu**
   để người khác chỉ thêm mục.
6. **Mục**: đính kèm tệp, bình luận (@nhắc tên), lịch sử phiên bản (xem, khôi phục), phê duyệt nội dung, quyền theo mục, chia sẻ
   một mục, sao chép liên kết.
7. **Quy tắc**: khi mục được tạo / cột đổi thành giá trị / mục bị xoá / tới ngày → gửi thông báo (trong ứng dụng, email) hoặc đặt
   giá trị cột; mỗi người tự đặt "báo cho tôi khi có thay đổi".
8. **Xuất** Excel/CSV theo dạng xem (giữ đúng bộ lọc, ghi rõ nếu chạm trần); **nhập** thêm mục từ Excel/CSV vào danh sách có sẵn.
9. Không bắt chước **ngưỡng xem danh sách** của SharePoint: danh sách lớn chạy nhanh nhờ chỉ mục (mục 8) — ghi `Khác có chủ ý`.

### 6.5. Tin tức và nội dung nổi bật
1. **Tin** là trang có cờ tin; tạo từ site (nút "Thêm tin"), từ mẫu tin, hoặc **tin liên kết** (trỏ tới URL ngoài, lấy tiêu đề/ảnh).
2. **Đẩy tin lên đầu (boost)** có thứ tự và hạn; **site tin tức chính thức của tổ chức** (tin từ đây được đánh dấu và ưu tiên).
3. **Khối Tin tức**: nguồn (site này, hub, site chọn, tin cho tôi), bố cục (tin chính, danh sách, cạnh nhau, băng chuyền, xếp gạch,
   tin hub), lọc theo thuộc tính trang/tác giả/nhãn, số lượng, sắp xếp; chỉ hiện tin người xem có quyền và thuộc đối tượng.
4. **Thư tóm tắt tin**: chọn các tin → soạn lời dẫn → gửi email tới người/nhóm (dùng bộ gửi thư hiện có của BlueDrive), xem trước.
5. **Nội dung nổi bật**: truy vấn động trên site/hub/toàn tổ chức theo loại (trang, tin, tệp, mục danh sách, video), lọc theo
   thuộc tính/tác giả/ngày/nhãn thuật ngữ, sắp xếp, bố cục thẻ/danh sách/băng chuyền; luôn cắt theo quyền trong SQL.
6. **Sự kiện**: danh sách Sự kiện chuẩn (thời gian, địa điểm, danh mục, trực tuyến), khối Sự kiện (lịch/thẻ), thêm vào lịch (tệp
   `.ics`), đăng ký tham dự.

### 6.6. Kiểu nội dung và kho thuật ngữ
- **Kiểu nội dung** ở cấp tổ chức/hub/site, kế thừa (con thêm cột), có mẫu tài liệu; gắn vào thư viện/danh sách; một thư viện nhiều
  kiểu nội dung; **xuất bản** kiểu nội dung cấp tổ chức xuống các site đang dùng (có phiên bản, đồng bộ bằng Worker).
- **Kho thuật ngữ** (mở rộng `Catalog`): nhóm → bộ thuật ngữ → thuật ngữ lồng nhau; nhãn đa ngôn ngữ, từ đồng nghĩa, dùng lại thuật
  ngữ ở nhiều bộ, đánh dấu không dùng nữa, sắp xếp tuỳ chỉnh; cột Thuật ngữ chọn một/nhiều; **điều hướng theo siêu dữ liệu** trong
  thư viện (cây thuật ngữ bên trái lọc tài liệu).

### 6.7. Hub, trang chủ tổ chức, điều hướng toàn cục
1. **Hub**: quản trị viên biến site thành hub; chủ site gắn site vào hub (theo quyền hub); hub có **điều hướng chung** hiện trên mọi
   site con của hub, **chủ đề chung**, tin và sự kiện gộp từ các site trong hub, phạm vi tìm kiếm theo hub; hub lồng hub (đối chiếu
   giới hạn của SharePoint).
2. **Site trang chủ tổ chức** (home site): đặt một site truyền thông làm cổng nội bộ; **điều hướng toàn cục** (thanh ứng dụng bên
   trái, xuất hiện ở mọi site và trong BlueDrive), có đối tượng mục tiêu.
3. **Trang bắt đầu** của BlueSite: site tôi theo dõi, site hay vào, tin từ các site của tôi (cá nhân hoá theo theo dõi và hoạt động),
   tệp gần đây, nút tạo site.
4. **Điều hướng site**: ngang/dọc, menu xếp tầng hoặc **menu lớn**, tối đa 3 cấp, liên kết tới trang/site/ngoài, đối tượng mục tiêu,
   dịch nhãn; liên kết "Chỉnh sửa" ngay trên thanh điều hướng.
5. **Thư mục site**: duyệt mọi site tôi có quyền, lọc theo hub/loại/nhãn.

### 6.8. Tìm kiếm thống nhất
- Một ô tìm kiếm ở đầu mọi trang BlueSite: phạm vi **site này / hub / toàn tổ chức**; kết quả gồm **trang, tin, tệp, mục danh sách,
  site, người**; **dọc** (Tất cả, Tệp, Site, Tin, Người, Hình ảnh, dọc tuỳ chỉnh), **bộ lọc tinh** (loại, site, tác giả, ngày sửa,
  cột siêu dữ liệu, thuật ngữ), gợi ý khi gõ, đoạn trích có tô sáng.
- **Đánh dấu kết quả** (bookmark/kết quả ưu tiên) do quản trị viên đặt theo từ khoá, có hạn và đối tượng.
- **Cắt theo quyền trong SQL** (`scope_grants`) — không lấy kết quả rồi lọc; đếm số kết quả là đếm sau khi cắt quyền.
- Đa ngôn ngữ (bỏ dấu chữ Latin, gập hoa thường, bigram cho chữ không khoảng trắng); không tách gốc từ theo một ngôn ngữ.
- Lập chỉ mục: nội dung khối Văn bản, tiêu đề, mô tả, thuộc tính trang, giá trị cột mục danh sách, nội dung tệp (đang có
  `FileText`), hồ sơ người.

### 6.9. Phân tích
Lượt dùng site (lượt xem, người xem duy nhất, trang phổ biến, lưu lượng theo giờ/ngày trong tuần, thiết bị, tệp được xem nhiều), lượt
đọc tin, phân tích từng trang (6.2.11). Số liệu tổng hợp hằng ngày được **tính lại từ dữ liệu gốc**, không cộng dồn; tôn trọng chính
sách riêng tư (tenant có thể tắt ghi tên người xem, chỉ giữ số đếm).

---

## 7. QUẢN TRỊ (TƯƠNG ĐƯƠNG TRUNG TÂM QUẢN TRỊ SHAREPOINT)

1. **Site đang hoạt động**: danh sách mọi site (loại, hub, dung lượng, hoạt động gần nhất, chủ sở hữu, nhãn, mức chia sẻ ngoài), lọc,
   xuất; đổi chủ sở hữu, đặt hạn mức, khoá, đổi địa chỉ, xoá, khôi phục, đăng ký/huỷ hub, gắn hub.
2. **Chính sách**: ai được tạo site và có cần duyệt; mẫu mặc định; hạn mức mặc định; mức chia sẻ ngoài tổ chức (tổ chức → site, site
   chỉ được chặt hơn — dùng chính sách chia sẻ nhiều tầng đang có); site không có chủ sở hữu (tự báo, gợi ý người thay); site không
   hoạt động N tháng (báo chủ, lưu trữ theo chính sách).
3. **Trang chủ tổ chức, điều hướng toàn cục, site tin tức chính thức, chủ đề của tổ chức, thư viện tài sản của tổ chức** (ảnh, mẫu
   tài liệu, phông được duyệt).
4. **Mẫu site** và kiểu nội dung cấp tổ chức, **kho thuật ngữ**, **đánh dấu tìm kiếm**, **khối tuỳ chỉnh** được phép.
5. **Báo cáo quản trị dữ liệu**: site chia sẻ ra ngoài nhiều, liên kết "Bất kỳ ai" đang mở, site có quyền riêng nhiều, nội dung nhạy cảm
   (theo nhãn); **rà soát quyền truy cập site** (gửi chủ site danh sách ai có quyền để xác nhận).
6. **Nhật ký kiểm toán** mọi thao tác quản trị và nội dung (dùng `IAuditLogger`).

---

## 8. YÊU CẦU PHI CHỨC NĂNG

- **Hiệu năng** (máy 8 nhân/16 GB như BlueDrive): mở trang chủ site đã đệm: phản hồi máy chủ p95 < 200 ms, trang hiển thị nội dung
  chính < 1,5 s trên mạng văn phòng; khối Tin/Nội dung nổi bật p95 < 400 ms; dạng xem danh sách 100 dòng trên danh sách 1.000.000 mục
  có lọc/sắp trên cột đã đánh chỉ mục p95 < 400 ms; tìm kiếm p95 < 1 s trên 5.000.000 đối tượng; 500 người dùng đồng thời (k6).
- **Bảo mật**: lọc HTML/SVG/URL nhúng; CSP chặt; khối tuỳ chỉnh chạy trong iframe cách ly (khác nguồn gốc), không đọc được cookie hay
  thẻ của BlueSite; mọi đối tượng mới đi qua cây quyền; người không có quyền nhận 404 (không lộ sự tồn tại) như quy tắc đang có.
- **Truy cập**: WCAG 2.1 AA cho cả trang người dùng soạn (trình soạn cảnh báo lỗi truy cập), thao tác bàn phím trong trình soạn (di
  chuyển khối, phần).
- **Khổ màn hình**: soạn trang từ 1366×768; đọc trang ở 375×812 (khối xếp một cột, ảnh co giãn, bảng cuộn trong khối) — không trang nào
  cuộn ngang.
- **Đa ngôn ngữ, múi giờ**: như 0.2.
- **Sao lưu/phục hồi**: dữ liệu BlueSite nằm trong quy trình sao lưu đang có của BlueDrive; thử phục hồi một site đầy đủ.

---

## 9. KIỂM THỬ
- **Mỗi lỗi sửa kèm phép thử đỏ trước, xanh sau.**
- **Hồi quy BlueDrive**: toàn bộ phép thử hiện có xanh ở mỗi commit (trừ phép thử của yêu cầu hồ sơ thầu đã bỏ có ghi lý do); có phép
  thử khẳng định không có giấy phép thì BlueSite vô hình.
- **Quyền**: mở rộng property test so `ItemPermissionService` với `ReferencePermissionEvaluator` cho cây có Page/List/ListItem; truy
  cập chéo (người ngoài site, khách, đối tượng mục tiêu) trên mọi endpoint; tìm kiếm và nội dung nổi bật không bao giờ trả mục người
  xem không có quyền (kể cả số đếm).
- **Bộ máy lược đồ dùng chung**: mọi phép thử thư viện cũ xanh sau khi tổng quát hoá.
- **Bộ máy công thức**: bảng ví dụ đầu vào/kết quả cho từng hàm (kể cả ngày theo múi giờ, ô rỗng, chia cho 0), fuzz bộ phân tích.
- **Lọc nội dung**: bộ mẫu XSS cho khối Văn bản, Markdown, Nhúng, SVG, tên trang, giá trị cột.
- **Đồng thời**: hai người cùng tạo alias site / cùng slug trang / cùng thích một trang (ba yêu cầu **thật sự song song**) → đúng một
  thành công; hai người sửa cùng trang theo quyết định Z7.
- **Danh sách lớn**: dữ liệu 1.000.000 mục dựng trong kiểm thử hiệu năng; đo các mục tiêu ở mục 8.
- **Phân trang**: đi hết các trang gặp đúng `total` dòng khác nhau; sắp xếp kết thúc bằng khoá duy nhất; **ô trống xếp cuối khi sắp
  giảm dần** trên cột có thể rỗng.
- **E2E Playwright**: tạo site từ mẫu, soạn và xuất bản trang có đủ loại khối, hẹn giờ xuất bản, tin + thư tóm tắt, danh sách nhập từ
  Excel + Kanban + quy tắc thông báo, hub + điều hướng chung, tìm kiếm có bộ lọc tinh, trang đa ngôn ngữ, đối tượng mục tiêu; ở
  1366×768 và 375×812; tiếng Anh, tiếng Việt, RTL.
- **Phép thử chấp nhận theo bảng đối chiếu**: mỗi dòng `Xong` trỏ tới phép thử.

---

## 10. NGOÀI PHẠM VI BẢN NÀY (ghi `Ngoài phạm vi` trong bảng đối chiếu)
Power Automate / Power Apps / luồng tự động tuỳ ý (chỉ có quy tắc danh sách và luồng duyệt trang); tương thích SPFx và mã tuỳ chỉnh của
SharePoint; InfoPath; trang và site kiểu cũ (classic), site con; site công khai cho người ngoài Internet; Viva (Connections, Topics,
Amplify, Learning), Copilot/AI; Loop; khối gắn dịch vụ ngoài (thời tiết, bản đồ, mạng xã hội, Forms, Planner, Power BI, Viva Engage);
nhiều vùng địa lý ngoài cột `data_region`; công cụ chuyển dữ liệu từ SharePoint sang (ứng viên cho đặc tả sau); ứng dụng di động gốc
cho site (bản này: web chạy tốt trên điện thoại); tích hợp BlueChat (nhóm ↔ site) — để khi BlueChat xong. **Không viết interface, bảng
hay nút chờ sẵn cho những thứ này.**

---

## 11. QUY ƯỚC CODE
- Theo đúng `CLAUDE.md` của kho. Mỗi tính năng một thư mục `Application/Features/<Tên>/`; frontend `web/src/features/sites|pages|
  news|lists|hubs|search|siteadmin`, trang ở `web/src/pages/sites/…`.
- Mọi ghi vào cây quyền qua dịch vụ đang có; mọi ghi trang qua **một** dịch vụ `IPageStore` (phiên bản, xuất bản, sự kiện), mọi ghi mục
  danh sách qua **một** `IListItemStore` (kiểm hợp lệ, phiên bản, quy tắc, chỉ mục tìm kiếm). Phép thử quét cấm ghi thẳng bảng ở chỗ khác.
- Mọi khối nội dung đăng ký ở **một** sổ đăng ký (máy chủ: lược đồ + quyền cần; trình duyệt: thành phần hiển thị + bảng thuộc tính);
  phép thử bảo đảm hai sổ khớp nhau.
- Chuỗi giao diện ở `web/src/locales/vi.json` và **`en.json`** (thêm mới cho BlueSite); phép thử đủ khoá ở cả hai.
- Cột chép sẵn (số mục, số lượt xem, số lượt thích) **tính lại từ nguồn**, không cộng dồn.
- Migration tên có nghĩa, chỉ thêm, không sửa migration đã commit.
- Sau mỗi phase: build sạch, mọi phép thử xanh (kể cả BlueDrive cũ), cập nhật `README.md`, `CLAUDE.md`, `docs/`, **bảng đối chiếu**,
  commit `bluesite-phase-N: …`.

---

## 12. DỮ LIỆU MẪU
Chỉ nạp khi bật `Seed__Demo`: trang chủ tổ chức có điều hướng toàn cục, 2 hub, 8–10 site (nhóm và truyền
thông, tạo từ các mẫu), trang với đủ loại khối, 30 tin (có tin boost, tin liên kết, tin đa ngôn ngữ), danh sách Sự kiện/Vấn đề/Tài
sản có dữ liệu, kiểu nội dung và kho thuật ngữ mẫu, số liệu xem trang 90 ngày. Tên người, nội dung bằng nhiều ngôn ngữ; mốc thời gian
tính từ ngày nạp; không xoá hay sửa dữ liệu đã có trong cơ sở dữ liệu.

---

## 13. THỨ TỰ THỰC HIỆN

| Phase | Nội dung | Nghiệm thu |
|---|---|---|
| **0** | Z1–Z7 | Bản đồ mã, `CLAUDE.md` cập nhật theo hướng mới, số đo danh sách lớn, quyết định lưu trữ cột, giấy phép, bảng đối chiếu, truy cập tenant thử nghiệm |
| **1** | Site (6.1): loại site, tạo site + duyệt, mẫu site (hành động khai báo), đầu/chân trang, chủ đề, logo, điều hướng site, nội dung site, thành viên/quyền, đổi địa chỉ, khoá, xoá/khôi phục; cửa vào `/sites`; giấy phép | Tạo site từ mẫu chạy đủ hành động; BlueDrive cũ không đổi |
| **2** | Trang (6.2 bước 1–7, 10) + khối nhóm Văn bản/bố cục, Hình ảnh/phương tiện, Tài liệu/dữ liệu (6.3) | Trang có đủ khối xuất bản/hẹn giờ/duyệt/khôi phục phiên bản |
| **3** | Bộ máy lược đồ dùng chung (Z2) + Danh sách (6.4) + khối Danh sách | 1.000.000 mục đạt mục tiêu hiệu năng; thư viện cũ không đổi hành vi |
| **4** | Tin tức, nội dung nổi bật, sự kiện, thư tóm tắt tin; khối Tin, Nội dung nổi bật, Sự kiện, Liên kết nhanh, Site, Hoạt động, Lưu để đọc sau, Người, Sơ đồ tổ chức (6.5, phần còn lại 6.3) | |
| **5** | Hub, trang chủ tổ chức, điều hướng toàn cục, trang bắt đầu, thư mục site (6.7) | |
| **6** | Kiểu nội dung, kho thuật ngữ, điều hướng theo siêu dữ liệu (6.6); trang đa ngôn ngữ, đối tượng mục tiêu (6.2 bước 8–9) | |
| **7** | Tìm kiếm thống nhất (6.8) | Không rò kết quả theo quyền; đạt mục tiêu hiệu năng |
| **8** | Phân tích (6.9, 6.2 bước 11) | |
| **9** | Quản trị (7) | |
| **10** | Khả năng mở rộng: khối tuỳ chỉnh của bên thứ ba (gói có manifest, chạy trong iframe cách ly, nhận thẻ ngắn hạn qua `postMessage`, danh sách quyền khai báo, quản trị viên duyệt), API công khai cho site/trang/danh sách, webhook khi mục danh sách đổi | |
| **11** | Soạn trang đồng thời thời gian thực — chỉ khi chủ sản phẩm chọn ở Z7 | |
| **12** | Hoàn thiện: hiệu năng, truy cập, rà bảo mật, sao lưu/phục hồi site, tài liệu, **rà toàn bộ bảng đối chiếu lần cuối**, kế hoạch phát hành | Chủ sản phẩm duyệt phát hành |

### 13.1. Tài liệu `docs/`
`00-quyet-dinh-ky-thuat-bluesite.md` · `bluesite-huong-dan-su-dung.md` · `bluesite-huong-dan-quan-tri.md` · `bluesite-api.md` ·
`bluesite-ham-cong-thuc.md` (hàm của cột tính toán) · `bluesite-khoi-noi-dung.md` (lược đồ từng khối) · **`doi-chieu-sharepoint.md`** ·
cập nhật `permission-matrix.md`, `permissions-model.md`, `08`-sổ lỗi đang dùng của kho.

---

## 14. BÀI HỌC — ĐỪNG LẶP LẠI
1. **Luật "một … một" là ràng buộc duy nhất ở CSDL**, phép thử đồng thời gửi yêu cầu thật sự song song.
2. **Ẩn ở giao diện không phải là chặn** — đối tượng mục tiêu, quyền trang, quyền mục danh sách đều lọc ở máy chủ.
3. **Cắt trước, lọc sau là sai** — mọi danh sách, tìm kiếm, nội dung nổi bật lọc quyền trong SQL; đếm là đếm sau khi lọc.
4. **Bộ đếm và danh sách chạy trên cùng một tập dòng.**
5. **Cột chép sẵn tính lại từ nguồn.**
6. **Công tắc được lưu không có nghĩa là có ai đọc nó** — mọi cài đặt site/tenant có chỗ đọc; phép thử quét.
7. **Hai lối tới cùng một luật cho cùng một câu trả lời** — thư viện cũ và danh sách mới dùng chung bộ máy cột, không tách đôi.
8. **"Đã lưu" chưa phải "hiện ra được"** — kiểm tới trang người đọc nhìn thấy, ở cả hai khổ màn hình và hai ngôn ngữ.
9. **Màu viết thẳng không đi qua token** — chủ đề site đổi được mọi màu; tương phản đo bằng máy trên từng chủ đề.
10. **Push `main` là triển khai** lên máy thử nghiệm — chỉ push khi mọi phép thử xanh.
11. **Đối chiếu SharePoint bằng tài liệu hiện hành, không bằng trí nhớ** — ghi URL và ngày đọc.

## 15. LƯU Ý CUỐI
1. **Không stub.** Không làm được thì dừng lại hỏi.
2. **Dùng lại trước, viết mới sau** — mỗi thứ viết song song với cái đã có phải có lý do ghi lại.
3. **Không làm mất dữ liệu** đang có khi đổi cấu trúc.
4. **Giống SharePoint ở chức năng, khác SharePoint ở nhận diện.**
5. Mỗi phase xong: đối chiếu với tài liệu này **và** `docs/doi-chieu-sharepoint.md`.
