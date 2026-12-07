# Đối chiếu trung tâm quản trị SharePoint với quản trị BlueSite / BlueDrive

Việc do chủ sản phẩm giao qua phiên tổng hợp (07/12/2026): kiểm kê trung tâm quản trị SharePoint (`<tenant>-admin.sharepoint.com`), đối
chiếu với quản trị BlueSite/BlueDrive, đề xuất việc cần làm. Cách làm giống `blueadmin/docs/doi-chieu-m365-admin.md`.

**Trạng thái:** bản này **chỉ theo tài liệu** learn.microsoft.com (đọc 07/12/2026). Chưa mở trang thật — chờ chủ sản phẩm xác nhận trực tiếp
việc dùng trình duyệt đã đăng nhập tenant (chỉ xem, không bấm Lưu). Mỗi dòng sẽ được kiểm lại trên trang thật; cột "Nguồn" ghi `[tài liệu]`
hay `[trang thật dd/mm]`.

Nguồn (đọc 07/12/2026):
- [AS] https://learn.microsoft.com/en-us/sharepoint/manage-sites-in-new-admin-center
- [SH] https://learn.microsoft.com/en-us/sharepoint/turn-external-sharing-on-or-off
- [AC] https://learn.microsoft.com/en-us/sharepoint/control-access-from-unmanaged-devices
- [TS] https://learn.microsoft.com/en-us/sharepoint/managed-metadata
- [DS] https://learn.microsoft.com/en-us/sharepoint/restore-deleted-site-collection
- Không đọc được: trang "Settings" của trung tâm quản trị (`sharepoint-admin-settings` trả 404), trang tổng quan điều hướng
  (`get-started-new-admin-center` chuyển sang [AS]) → mục Settings, Migration, Reports, Advanced chờ trang thật.

Ký hiệu cột BlueSite/BlueDrive: **Có** / **Thiếu** / **Khác có chủ ý**. Cột "Đặt ở đâu": **BlueSite** (trang quản trị riêng `/sites/admin/…`),
**BlueDrive** (`/admin/…`), **BlueAdmin** (qua hợp đồng `/blueadmin/v1`, như P-DRIVE-12).

## 1. Sites › Active sites [AS]

| SharePoint | BlueSite / BlueDrive | Trạng thái | Đặt ở đâu |
|---|---|---|---|
| Danh sách site (mọi loại), sắp, lọc, tìm | Trung tâm quản trị BlueSite › Site đang hoạt động (lọc loại, hub, trạng thái, sắp, tìm, xuất) | Có | BlueSite + BlueAdmin (P-DRIVE-12) |
| Tạo site | Tạo site (BlueSite), `POST /blueadmin/v1/sites` | Có | BlueSite + BlueAdmin |
| Membership: thêm/bỏ quản trị, đổi quản trị chính, đổi vai trò | Đặt chủ sở hữu (chủ chính + đồng chủ) | Có | BlueSite + BlueAdmin (`owners`) |
| Hub: đăng ký, gắn, đổi, gỡ | Hub (S-701) | Có | BlueSite |
| Ngăn chi tiết: General, Activity (tệp, dung lượng), Membership | Ngăn chi tiết site trong trung tâm quản trị | Có (kiểm lại cột khi xem trang thật) | BlueSite |
| Đổi chia sẻ của một site | Chia sẻ ngoài theo site (chặt hơn tổ chức) | Có | BlueSite + BlueAdmin (`externalSharing`) |
| Hạn mức dung lượng site | Hạn mức site | Có | BlueSite + BlueAdmin (`storageQuotaBytes`) |
| Xoá site | Xoá mềm | Có | BlueSite + BlueAdmin |

## 2. Sites › Deleted sites [DS]

| SharePoint | BlueSite / BlueDrive | Trạng thái | Đặt ở đâu |
|---|---|---|---|
| Danh sách site đã xoá, lọc theo thời điểm xoá | Bộ lọc "Đã xoá" của danh sách site | Có | BlueSite |
| Khôi phục (giữ 93 ngày) | Khôi phục site (S-114) | Có | BlueSite; **đề xuất** thêm `POST /blueadmin/v1/sites/{id}/restore` + `GET …?status=deleted` |
| Xoá vĩnh viễn | Tự xoá hẳn sau 93 ngày cùng thùng rác của Space; không có nút xoá vĩnh viễn ngay | Thiếu (nút xoá ngay) | Đề xuất BlueSite |

## 3. Policies › Sharing [SH]

| SharePoint | BlueDrive | Trạng thái | Đặt ở đâu |
|---|---|---|---|
| Mức chia sẻ ngoài: Anyone / New and existing guests / Existing guests / Only org | `share.external` (4 mức giống nhau) | Có | BlueDrive + BlueAdmin (mục 9 `externalSharing`) |
| Giới hạn theo tên miền (cho phép / chặn) | `guest.allowed_domains`, `guest.blocked_domains` | Có | BlueDrive; **đề xuất** đưa lên BlueAdmin mục 9 |
| Chỉ nhóm bảo mật chỉ định được chia sẻ ra ngoài | — | Thiếu | Đề xuất BlueDrive |
| Khách được chia sẻ mục không phải của họ | — | Thiếu (kiểm lại hành vi hiện tại) | Đề xuất BlueDrive |
| Quyền khách tự hết hạn sau N ngày | Hạn của quyền được cấp (theo từng lần chia sẻ) | Khác (không có hạn chung cho khách) | Đề xuất BlueDrive |
| Mã xác minh phải xác thực lại sau N ngày | — (khách đăng nhập qua BlueID) | Khác có chủ ý | — |
| Kiểu liên kết mặc định (người cụ thể / trong tổ chức / bất kỳ ai) | — | Thiếu | Đề xuất BlueDrive + BlueAdmin |
| Cho chủ OneDrive xem tên người đã xem tệp | — | Thiếu | Đề xuất BlueDrive |
| Cho chủ site hiện tên người xem trang | `bluesite.track_viewers` | Có | BlueSite |
| Liên kết ngắn | — | Thiếu (ưu tiên thấp) | — |
| Liên kết "bất kỳ ai": bắt buộc hết hạn, số ngày tối đa | `share.anyone_link_max_days` | Có | BlueDrive + BlueAdmin (`anyoneLinkMaxDays`) |
| Liên kết "bất kỳ ai": chỉ cho xem | `share.link_allow_edit` | Có | BlueDrive + BlueAdmin (`linkAllowEdit`) |

## 4. Policies › Access control [AC]

| SharePoint | BlueDrive | Trạng thái | Đặt ở đâu |
|---|---|---|---|
| Thiết bị không được quản lý: chặn / chỉ web giới hạn | — (cần Conditional Access của Entra) | Thiếu; phụ thuộc BlueID (thiết bị được quản lý là thông tin của nhà cung cấp danh tính) | Yêu cầu BlueID trước |
| Chặn ứng dụng không dùng xác thực hiện đại | Mọi máy khách đi qua BlueID (OIDC) | Khác có chủ ý | — |
| Hết phiên khi không hoạt động (trang thật — kiểm lại) | `session.idle_timeout_minutes` | Có | BlueDrive |
| Vị trí mạng (giới hạn IP) (trang thật — kiểm lại) | — | Thiếu | Đề xuất BlueDrive / BlueID |

## 5. Content services [TS]

| SharePoint | BlueSite | Trạng thái | Đặt ở đâu |
|---|---|---|---|
| Kho thuật ngữ: nhóm, bộ, thuật ngữ, nhập, quyền đóng góp, mục đích (gắn thẻ / điều hướng) | Kho thuật ngữ `/sites/admin/term-store` (S-603) | Có | BlueSite |
| Thư viện kiểu nội dung | `/sites/admin/content-types` (S-601) | Có | BlueSite |

## 6. Settings, Migration, Reports, Advanced

Chưa có tài liệu đọc được — điền khi xem trang thật. Đã biết trước: Migration tương ứng công cụ chuyển dữ liệu Microsoft 365 (S-X07, thẻ
"Chuyển dữ liệu từ Microsoft 365"); Reports tương ứng báo cáo quản trị dữ liệu (S-1006) và lượt dùng (S-901).

## 7. Đề xuất (theo thứ tự ưu tiên — chờ chủ sản phẩm duyệt trước khi code)

1. **BlueAdmin: site đã xoá** — `GET /blueadmin/v1/sites?status=deleted`, `POST /blueadmin/v1/sites/{id}/restore` (nhỏ, cùng khuôn P-DRIVE-12).
2. **BlueAdmin mục 9: tên miền khách** — `guestAllowedDomains`, `guestBlockedDomains` (thiết đặt đã có, chỉ thêm trường).
3. **Kiểu liên kết mặc định** khi chia sẻ (người cụ thể / trong tổ chức / bất kỳ ai) — thiết đặt mới + BlueAdmin mục 9.
4. **Chỉ nhóm được chỉ định mới chia sẻ ra ngoài** — thiết đặt mới, kiểm trong luật chia sẻ.
5. **Hạn chung cho quyền của khách** (tự hết hạn sau N ngày).
6. Thiết bị không được quản lý / vị trí mạng — cần yêu cầu gửi BlueID trước (R-mới), không làm riêng ở BlueDrive.
