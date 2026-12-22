# BlueSite — khối nội dung (web parts)

Nguồn sự thật: `src/BlueDrive.Application/Features/Pages/WebPartRegistry.cs` (lược đồ JSON Schema + bước lọc) và
`web/src/features/pages/webparts/registry.tsx` (hiển thị + bảng thuộc tính). `PageContentTests.The_browser_registry_lists_the_same_web_parts_as_the_server`
bảo đảm hai sổ có cùng khoá. API trả danh sách lược đồ: `GET /api/v1/pages/web-parts`.

## Nội dung trang

```json
{ "schemaVersion": 1,
  "titleArea": { "style": "image|plain|colorBlock|overlap", "imageFileId": "…", "focalX": 50, "focalY": 50, "alignment": "left|center",
                 "showAuthor": true, "authorName": "…", "showPublishedDate": true, "topicHeader": "≤ 40 ký tự", "showTopicHeader": true, "hidden": false },
  "sections": [ { "id": "…", "layout": "one|two|three|oneThirdLeft|oneThirdRight|fullWidth|flexible", "vertical": false,
                  "background": { "kind": "none|neutral|soft|strong|image", "imageFileId": "…", "overlay": 40 },
                  "collapsible": { "enabled": true, "title": "…", "expanded": true }, "audiences": ["principal id"],
                  "columns": [ { "webParts": [ { "id": "…", "type": "text", "props": { }, "audiences": [], "grid": { "x": 0, "y": 0, "w": 6, "h": 6 } } ] } ] } ] }
```

- Tối đa 100 phần, 300 khối; số cột phải khớp bố cục; một phần dọc (bố cục `one`) bên phải; phần toàn chiều rộng chỉ nhận `hero`, `image`,
  `imageGallery`, `banner`, `embed`, `spacer`, `divider`, `text`, `callToAction`.
- `grid`: chỉ có trong phần `flexible` (một cột); vị trí và cỡ của khối theo ô của lưới 12 cột. Máy chủ xếp lại khi lưu: khối đè lên khối khác bị đẩy xuống dưới,
  khối thiếu `grid` xuống cuối, và mảng được sắp theo thứ tự đọc.
- `audiences`: phần/khối chỉ gửi cho người thuộc một trong các đối tượng (lọc ở máy chủ, người soạn thấy tất cả).
- Thuộc tính lạ bị từ chối (`additionalProperties: false`); văn bản thuần (tiêu đề, chú thích, nhãn) bị bỏ thẻ; liên kết chỉ http(s), mailto,
  đường dẫn bắt đầu bằng `/` hoặc neo `#`.

## Các khối

| Khóa | Nhóm | Thuộc tính (bắt buộc **đậm**) | Lọc / ghi chú |
|---|---|---|---|
| `text` | Văn bản | **html** (≤ 200 000) | HTML danh sách trắng: đoạn, tiêu đề h1–h4, danh sách, trích dẫn, mã, liên kết, bảng, màu/căn lề; tiêu đề h1–h3 có neo cho mục lục |
| `markdown` | Văn bản | **source** (≤ 100 000); html do máy chủ sinh | Markdig, không HTML thô, rồi lọc như `text` |
| `code` | Văn bản | **code**, **language** (18 ngôn ngữ), wrap, lineNumbers | Hiển thị bằng highlight.js (tự thoát ký tự) |
| `divider` | Văn bản | width 10–100 (%) | |
| `spacer` | Văn bản | **height** 8–400 (px) | |
| `toc` | Văn bản | title, **levels** 1–3 | Tự sinh từ tiêu đề của các khối Văn bản/Markdown |
| `banner` | Văn bản | **title**, subtitle, imageFileId, background, alignment, overlay | |
| `button` | Văn bản | **label**, **url**, alignment, style | |
| `callToAction` | Văn bản | **text**, **buttonLabel**, **url**, background, imageFileId, alignment | |
| `image` | Phương tiện | **fileId**, alt, caption, link, aspect (original, 16:9, 4:3, 3:2, 1:1), focalX, focalY | Kiểm tra truy cập cảnh báo khi thiếu alt |
| `imageGallery` | Phương tiện | **layout** (grid, carousel, tiles), **images** (≤ 100: fileId, alt, caption, link) | |
| `hero` | Phương tiện | **layout** (tiles, layers), **items** 1–5 (title, description, fileId, link, buttonLabel) | |
| `video` | Phương tiện | **fileId**, title, showTitle | Phát từ thư viện (HTTP Range) |
| `embed` | Phương tiện | **source** (địa chỉ hoặc mã `<iframe>`), **title**, height 100–2000 | Chỉ giữ `src` https thuộc `bluesite.embed_hosts` (gồm miền con); `<script>` bị từ chối; iframe `sandbox` |
| `fileViewer` | Dữ liệu | **fileId**, height | |
| `documentLibrary` | Dữ liệu | **libraryId**, viewId, title, itemCount 5–100 | Dữ liệu tải riêng, cắt theo quyền người xem |
| `listProperties` | Dữ liệu | **listId**, columns (mã cột; trống = mọi cột không ẩn), title — hiện mục được chọn ở khối `list` cùng danh sách trên trang (khối `list` có nút chọn khi trang có khối này) | |
| `pageProperties` | Dữ liệu | **columns** (author, modified, published, description, khoá cột của thư viện Trang), title | |
| `recentDocuments` | Dữ liệu | **count** 1–30, layout (compact, filmstrip), title | `GET /sites/{id}/webpart-data/recent-documents`, lọc quyền trong SQL |

Khối của các phase sau (danh sách, số liệu nhanh, tin, nội dung nổi bật, sự kiện, liên kết nhanh, site, hoạt động, người, sơ đồ tổ chức…) được
thêm vào cả hai sổ cùng lúc.

## Đổi lược đồ

Tăng `schemaVersion` thì thêm bước chuyển trong `PageContent.Upgrade` và một phép thử (như `Older_content_is_upgraded_to_the_current_schema`).
Trang cũ được nâng cấp khi đọc; lưu lại thì ghi theo lược đồ mới.

## Khối Phase 3–4 (dữ liệu lấy từ API đã cắt quyền; trang chỉ lưu tham số)

| Khóa | Thuộc tính (bắt buộc in đậm) | Dữ liệu |
|---|---|---|
| `list` | **listId**, viewId, title, itemCount 5–100 | `POST /lists/{id}/items/query` |
| `quickStats` | **listId**, groupBy (mã cột), label, title | `POST /lists/{id}/stats` (đếm chính xác) |
| `news` | **source** site/sites/all/forMe, siteIds ≤ 50, **layout** topStory/list/sideBySide/carousel/tiles, **count** 1–30, authorId, showAddNews, title | `GET /news` |
| `highlightedContent` | **scope** site/all, **kinds** page/news/file/video/listItem, **layout** cards/list/carousel, **count** 1–50, sort, withinDays, search, title | `POST /highlighted-content` |
| `events` | **listId** (danh sách mẫu Sự kiện), **layout** cards/compact, **count** 1–30, title | `GET /lists/{id}/events`, `.ics`, đăng ký |
| `quickLinks` | **layout** compact/filmstrip/grid/button/list/tiles, **items** 1–50 (title, url, description, icon, fileId), title | — (URL qua bộ lọc liên kết) |
| `link` | **url**, title, description | — (không tải ảnh bên thứ ba) |
| `sites` | **source** following/frequent/selected, siteIds, **count**, **layout** cards/compact, title | `GET /sites?kind=` |
| `siteActivity` | **count** 1–50, title | `GET /sites/{id}/activity` |
| `savedForLater` | **count** 1–30, title | `GET /me/saved-pages` |
| `countdown` | **target** (ISO), title, completedText, url | — |
| `worldClock` | **zones** 1–12 (zone IANA, label), title | — (giờ tính ở trình duyệt) |
| `people` | **userIds** 1–50, **layout** compact/descriptive, title | `GET /people` |
| `orgChart` | **userId**, showReports, title | `GET /people/{id}/org-chart` |
