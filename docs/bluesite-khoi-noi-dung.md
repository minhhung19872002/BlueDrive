# BlueSite — khối nội dung (web parts)

Nguồn sự thật: `src/BlueDrive.Application/Features/Pages/WebPartRegistry.cs` (lược đồ JSON Schema + bước lọc) và
`web/src/features/pages/webparts/registry.tsx` (hiển thị + bảng thuộc tính). `PageContentTests.The_browser_registry_lists_the_same_web_parts_as_the_server`
bảo đảm hai sổ có cùng khoá. API trả danh sách lược đồ: `GET /api/v1/pages/web-parts`.

## Nội dung trang

```json
{ "schemaVersion": 1,
  "titleArea": { "style": "image|plain|colorBlock|overlap", "imageFileId": "…", "focalX": 50, "focalY": 50, "alignment": "left|center",
                 "showAuthor": true, "authorName": "…", "showPublishedDate": true, "topicHeader": "≤ 40 ký tự", "showTopicHeader": true, "hidden": false },
  "sections": [ { "id": "…", "layout": "one|two|three|oneThirdLeft|oneThirdRight|fullWidth", "vertical": false,
                  "background": { "kind": "none|neutral|soft|strong|image", "imageFileId": "…", "overlay": 40 },
                  "collapsible": { "enabled": true, "title": "…", "expanded": true }, "audiences": ["principal id"],
                  "columns": [ { "webParts": [ { "id": "…", "type": "text", "props": { }, "audiences": [] } ] } ] } ] }
```

- Tối đa 100 phần, 300 khối; số cột phải khớp bố cục; một phần dọc (bố cục `one`) bên phải; phần toàn chiều rộng chỉ nhận `hero`, `image`,
  `imageGallery`, `banner`, `embed`, `spacer`, `divider`, `text`, `callToAction`.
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
| `pageProperties` | Dữ liệu | **columns** (author, modified, published, description, khoá cột của thư viện Trang), title | |
| `recentDocuments` | Dữ liệu | **count** 1–30, layout (compact, filmstrip), title | `GET /sites/{id}/webpart-data/recent-documents`, lọc quyền trong SQL |

Khối của các phase sau (danh sách, số liệu nhanh, tin, nội dung nổi bật, sự kiện, liên kết nhanh, site, hoạt động, người, sơ đồ tổ chức…) được
thêm vào cả hai sổ cùng lúc.

## Đổi lược đồ

Tăng `schemaVersion` thì thêm bước chuyển trong `PageContent.Upgrade` và một phép thử (như `Older_content_is_upgraded_to_the_current_schema`).
Trang cũ được nâng cấp khi đọc; lưu lại thì ghi theo lược đồ mới.
