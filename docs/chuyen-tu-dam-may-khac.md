# Chuyển dữ liệu từ Google Workspace, Dropbox, Box

Dành cho quản trị viên có quyền `workspace.admin`. Màn hình: *Quản trị > Chuyển dữ liệu* (`/admin/migration`). Microsoft 365 có màn riêng
(`docs/chuyen-tu-microsoft365.md`), ổ mạng dùng `bluedrive-sync import` (`docs/huong-dan-quan-tri.md` mục 6a).

> **Chưa chạy với dịch vụ thật.** Phần này viết theo tài liệu công khai của ba hãng (đọc ngày 23/12/2026) và chỉ được thử với máy chủ giả trong phép thử
> (`CloudMigrationTests`). Lần đầu dùng với dữ liệu thật: chuyển một người trước, đối chiếu báo cáo rồi mới làm cả tổ chức.

## 1. Những gì được chuyển

- Tệp và thư mục của từng người → Drive của người đó. Ổ chung (Google) và thư mục nhóm (Dropbox) → một Space đã có. Box không có ổ chung.
- Ngày sửa của tệp được giữ. Nội dung được so mã băm với nguồn (MD5, SHA-1 hoặc mã của Dropbox); lệch thì tải lại một lần rồi mới báo lỗi. Tài liệu Google không có mã
  băm, nên không so được.
- Tài liệu Google thành Word, Excel, PowerPoint. Google chỉ cho xuất tối đa 10 MB một tệp; tệp lớn hơn nằm trong phần lỗi của báo cáo, tải tay.
- Tên có ký tự không dùng được (`: ? * …`) được đổi, và báo cáo ghi lại.

**Không chuyển**: quyền chia sẻ, bình luận, phiên bản cũ, thùng rác, Google Forms / Sites / lối tắt, Box Notes, liên kết web của Box, tài liệu trực tuyến trong Dropbox, tệp
bị chủ sở hữu chặn tải. Những tệp này có tên và lý do trong báo cáo. Với mỗi người chỉ chuyển tệp **họ sở hữu**; tệp được người khác chia sẻ đi cùng chủ của nó.
Riêng Dropbox không cho biết chủ theo cách này: thư mục chia sẻ được chuyển một lần, cùng người đầu tiên trong danh sách có nó.
Người nhận phải có sẵn trong BlueDrive.

BlueDrive chỉ đọc ở nguồn, không sửa hay xoá gì ở đó.

## 2. Chuẩn bị ở nguồn

### Google Workspace
1. Google Cloud Console: tạo dự án, bật **Google Drive API**, tạo service account, tạo khoá JSON.
2. Google Admin console: *Security > Access and data control > API controls > Domain-wide delegation*, thêm client ID của service account với đúng một phạm vi
   `https://www.googleapis.com/auth/drive.readonly`.
3. Trong BlueDrive nhập nội dung tệp JSON và email một quản trị viên. Người này phải là thành viên của các ổ chung cần chuyển.

BlueDrive chỉ giữ `client_email` và `private_key` của tệp JSON.

### Dropbox (gói cho nhóm)
1. App Console: tạo ứng dụng *scoped access* cho cả nhóm với `files.metadata.read`, `files.content.read`, `members.read`, `team_data.member`.
2. Quản trị viên của nhóm chấp thuận ứng dụng bằng đường dẫn cấp quyền có `token_access_type=offline`, đổi mã nhận được lấy **refresh token**.
3. Nhập App key, App secret, refresh token và email quản trị viên. Nếu *Kiểm tra* báo `missing_scope`, thêm quyền được nêu rồi chấp thuận lại để có refresh token mới.

### Box
1. Developer Console: tạo Custom App dùng *Server Authentication (Client Credentials Grant)*.
2. Chọn **App + Enterprise Access**, bật quyền đọc tệp, quản lý người dùng và gọi với header `as-user`.
3. Quản trị viên Box cấp phép cho ứng dụng trong Admin Console. Nhập Client ID, Client secret, Enterprise ID.

## 3. Các bước

1. **Thêm kết nối**, bấm **Kiểm tra**.
2. **Lượt chuyển mới**: mỗi dòng một người. Cùng email thì ghi một địa chỉ, khác thì ghi `email cũ = email mới`. Thêm ổ chung và chọn Space nhận.
3. **Chạy thử**: đếm tệp, nêu tên sẽ đổi và tệp sẽ bỏ qua; không ghi gì vào BlueDrive.
4. **Chuyển**: chạy nền ở máy chủ, có thể rời trang. Nguồn báo quá nhiều lượt gọi thì chờ rồi làm tiếp; đứt giữa một tệp thì tải tiếp từ chỗ dở.
5. **Báo cáo**: số liệu theo từng người; *Xuất Excel* có từng tệp với kết quả và lý do.
6. **Chuyển phần thay đổi** trước ngày ngừng dùng nguồn: tệp mới được thêm, tệp đã đổi thành phiên bản mới, tệp không đổi không tải lại, tệp đã xoá ở nguồn vẫn còn ở BlueDrive.
7. Xong thì **Xoá khoá** trong BlueDrive và thu hồi ứng dụng / service account ở nguồn. Báo cáo vẫn xem được.

Kiểm trước: dung lượng còn lại của người nhận và của Space; chính sách lưu giữ của nơi đến (tệp giữ ngày cũ).

## 4. Kỹ thuật

- Mã: `Features/CloudImport` (bộ chuyển dùng chung `RunCloudMigration`), `Infrastructure/CloudImport` (ba bộ đọc), bảng `cloud_connections`, `cloud_migrations`, `cloud_migration_items`.
- Khoá đăng nhập mã hoá bằng `ISensitiveDataProtector`, không bao giờ trả về trình duyệt.
- Điều tài liệu của hãng không nói rõ, cần xem khi chạy thật: Dropbox có nhận `Range` khi tải không (mã xử lý được cả hai cách trả lời); Box có cho `As-User` với thẻ client credentials không.
- Địa chỉ của ba dịch vụ và số lần thử lại đổi được ở `Migration:Cloud`.
