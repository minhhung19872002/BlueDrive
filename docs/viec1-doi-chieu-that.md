# Việc 1 — đối chiếu BlueSite với SharePoint thật

Chuẩn bị ngày 07/12/2026, **chờ chủ sản phẩm gửi địa chỉ site thử nghiệm**. Bảng gốc: `docs/doi-chieu-sharepoint.md` — mỗi dòng đã đối chiếu
thật ghi thêm cột Bằng chứng: `đối chiếu thật, ngày …` + tên ảnh.

## 1. Giới hạn (theo yêu cầu của chủ sản phẩm)

- Chỉ làm **trong site thử nghiệm được chỉ định**. Không mở, sửa, chia sẻ bất cứ thứ gì khác trong tenant của công ty; không vào trung tâm
  quản trị SharePoint / Microsoft 365, không đổi cấu hình tenant.
- Dùng trình duyệt đã đăng nhập của người dùng **như một người dùng**: không đọc mã trang, không chặn mạng, không gọi API nội bộ, không dùng
  DevTools để lấy dữ liệu.
- Ảnh chụp lưu trong kho (`docs/doi-chieu-that/`) **sau khi che** tên người, email, tên công ty, ảnh đại diện, địa chỉ tenant
  (`*.sharepoint.com`) — xem mục 5.
- Mọi thứ tạo ra trong site ghi vào sổ dọn dẹp (mục 6) và xoá hết khi xong (kể cả trong thùng rác cấp site, nếu người dùng có quyền).
- Phần cần người thứ hai: không tự đăng nhập bằng tài khoản khác; viết kịch bản (mục 4) để người thật làm, rồi ghi kết quả họ báo lại.

## 1b. Đã làm trước (phía BlueSite, chưa cần site thử nghiệm)

Ảnh phía BlueSite của đợt 1–3 chụp bằng `web/e2e/viec1-capture.spec.ts` (`CAPTURE_DIR=<thư mục> npx playwright test e2e/viec1-capture.spec.ts
--project=desktop`); ảnh nằm ngoài kho tới khi có ảnh SharePoint tương ứng. Lỗi tìm được và đã sửa (07/12/2026):

| Dòng | Lỗi | Commit |
|---|---|---|
| S-204 | Thanh trạng thái trình soạn in khoá `pages.editor.status.idle` | `95c669f` |
| S-205 | Lịch sử phiên bản: nhãn "Đã xuất bản" đè tên người, ngày ngắt giữa số năm; phiên bản 0.1 không có người tạo | `95c669f` |
| S-321, S-322, S-326, S-501 | Ô địa chỉ in khoá `pages.pane.url`; `npm run lint` giờ bắt mọi khoá viết thẳng trong mã mà thiếu chuỗi | `15291bc` |
| S-401, S-402 | Danh sách tạo kèm "hiện trên điều hướng" nhưng trang Cài đặt đọc ra tắt — lưu trang Cài đặt là danh sách mất khỏi điều hướng | commit kế tiếp |

## 2. Thứ tự ưu tiên

Ưu tiên những gì người dùng chạm hằng ngày và khác biệt dễ lộ, rồi đến phần ít dùng. Dòng cần trung tâm quản trị **không kiểm thật**
(ghi "không kiểm được trong giới hạn Việc 1").

| Đợt | Dòng | Lý do |
|---|---|---|
| 1 | S-201, S-202, S-203, S-204, S-205, S-207 | Soạn trang — dùng nhiều nhất, nhiều chi tiết giao diện |
| 2 | S-301 … S-313, S-318, S-321 | Khối hay dùng: văn bản, ảnh, hero, nhúng, thư viện tài liệu, tin tức, liên kết nhanh |
| 3 | S-401, S-402, S-403, S-404, S-405, S-406, S-408 | Danh sách: tạo, cột, dạng xem, sửa lưới, biểu mẫu, mục, xuất nhập |
| 4 | S-501, S-503, S-506 | Tin tức, sự kiện |
| 5 | S-102, S-103, S-104, S-110, S-111, S-115, S-704 | Thiết đặt site mà chủ site làm được (giao diện, nội dung site, quyền, vùng, điều hướng) |
| 6 | S-206, S-210, S-407 | Cần người thứ hai (mục 4) |
| 7 | S-314 … S-329 còn lại, S-208, S-209, S-211, S-801, S-802 | Ít dùng hơn hoặc phụ thuộc chỉ mục tìm kiếm / số liệu tích luỹ |
| — | S-106, S-112, S-113, S-114, S-701, S-702, S-1001 … S-1007, S-601 … S-604 (phần tổ chức) | Cần quyền quản trị tenant → không kiểm |

## 3. Cách làm một dòng

1. Đọc lại dòng trong `docs/doi-chieu-sharepoint.md` (hành vi đã ghi theo tài liệu).
2. Trên SharePoint: làm đúng thao tác của người dùng, chụp màn hình các bước khác biệt (`S-xxx-sp-N.png`).
3. Trên BlueSite (máy dev hoặc máy thử nghiệm, tài khoản thử): làm cùng thao tác, chụp `S-xxx-bs-N.png`.
4. Ghi khác biệt: **thiếu** (SharePoint có, BlueSite không), **khác** (cùng việc, hành vi khác), **thừa có chủ ý**.
5. Khác biệt cần sửa → sửa kèm phép thử (đơn vị/tích hợp/E2E), commit `bluesite-compare: S-xxx …`; khác có chủ ý → ghi lý do vào
   `docs/00-quyet-dinh-ky-thuat-bluesite.md`.
6. Cập nhật dòng: Bằng chứng thêm `đối chiếu thật, ngày dd/mm/yyyy` + tên ảnh.

Kịch bản thao tác đợt 1–3 (làm giống nhau ở hai bên):

- **S-201/202/203:** Tạo trang mới từ trống → đổi bố cục vùng tiêu đề (4 kiểu), căn giữa, ẩn tác giả → thêm phần 2 cột, 3 cột, 1/3 trái,
  toàn chiều rộng, phần dọc → đặt nền phần (4 mức) → bật thu gọn phần → kéo đổi thứ tự phần.
- **S-204:** Thêm khối bằng dấu `+`, sao chép khối, kéo khối sang cột khác, xoá, Ctrl+Z, đợi tự lưu (đóng tab, mở lại), xem trước thiết bị,
  công cụ kiểm tra truy cập.
- **S-205:** Lưu nháp → xuất bản → sửa lần 2 → lịch sử phiên bản, so sánh, khôi phục; hẹn giờ xuất bản; bỏ xuất bản.
- **S-207:** Sao chép trang, đặt làm trang chủ (rồi trả lại), lưu thành mẫu, đổi tên/địa chỉ, chuyển thành tin, gửi email (không gửi thật
  ra ngoài — chỉ chụp hộp thoại), thuộc tính trang.
- **S-301 … S-313:** Mỗi khối: thêm, mở ngăn thuộc tính, đổi từng tuỳ chọn một lần, chụp ngăn thuộc tính và kết quả.
- **S-401:** Tạo danh sách trống, từ mẫu (Theo dõi vấn đề), từ CSV nhỏ do em chuẩn bị (không dữ liệu thật), từ danh sách có sẵn.
- **S-402:** Thêm mỗi kiểu cột; bật bắt buộc, không trùng, giá trị mặc định, kiểm hợp lệ cột và danh sách; nhập giá trị sai để xem thông báo.
- **S-403:** Tạo dạng xem danh sách/gọn/thẻ/Kanban/lịch; lọc, sắp, nhóm 2 cấp, tổng; dạng xem cá nhân; định dạng có điều kiện.
- **S-404/405/406/408:** Sửa trong lưới (dán nhiều ô), sửa hàng loạt; tuỳ biến biểu mẫu (ẩn/hiện theo điều kiện); đính kèm, bình luận,
  phiên bản, phê duyệt mục; xuất CSV/Excel, nhập lại.

## 4. Kịch bản cho người thứ hai (gửi kèm khi cần)

Người thứ hai (đồng nghiệp đã là thành viên của site thử nghiệm, **không** cấp thêm người ngoài) làm theo từng bước và chụp màn hình phần
của họ (đã che tên). Em chỉ ghi lại kết quả.

- **S-206 soạn đồng thời:** A mở trang "Thử soạn chung" ở chế độ sửa. B mở cùng trang trong 2 phút: (1) B có thấy A đang sửa không, ở
  đâu; (2) B gõ vào khối văn bản khác khối của A — chữ của B có hiện bên A ngay không; (3) cả hai gõ cùng một khối; (4) A xuất bản khi B
  vẫn đang sửa — B thấy gì.
- **S-111 yêu cầu truy cập:** B (chưa có quyền ở trang/danh sách riêng do A tạo, quyền riêng) mở liên kết → gửi yêu cầu truy cập kèm lời
  nhắn. A nhận thông báo ở đâu, duyệt ra sao. B thấy gì sau khi được duyệt.
- **S-210 tương tác:** B thích, bình luận (có @nhắc A), lưu để đọc sau trang của A. A nhận thông báo gì.
- **S-406/S-205 phê duyệt:** Bật phê duyệt trên danh sách/thư viện trang thử. B (quyền Đóng góp) thêm mục/sửa trang → A duyệt/từ chối kèm
  lời nhắn. B thấy trạng thái gì, nhận thông báo gì.
- **S-407 quy tắc:** A tạo quy tắc "khi cột Trạng thái đổi thành Xong thì báo B". A đổi trạng thái một mục. B nhận email/thông báo nào,
  sau bao lâu.

## 5. Che thông tin trên ảnh

`python scripts/redact-screenshot.py <ảnh> <ảnh-ra> --box x,y,w,h [--box …] [--label "Người A"]`: tô kín từng vùng (tên, email, ảnh đại
diện, tên công ty, địa chỉ tenant), có thể ghi nhãn thay thế. Xem lại ảnh ra trước khi commit; ảnh gốc chưa che **không** lưu trong kho
(để trong thư mục tạm của phiên, xoá khi xong).

## 6. Sổ dọn dẹp

Ghi mỗi thứ tạo ra trong site thử nghiệm, xoá theo thứ tự ngược lại khi xong việc, đánh dấu đã xoá.

| Lúc | Loại | Tên | Tạo bởi | Đã xoá |
|---|---|---|---|---|
| | | | | |
