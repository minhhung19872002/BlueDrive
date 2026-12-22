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
| Khôi phục (giữ 93 ngày) | Khôi phục site (S-114) | Có | BlueSite + BlueAdmin (`GET /blueadmin/v1/sites?status=deleted`, `POST …/sites/{id}/restore`, 13/12/2026) |
| Xoá vĩnh viễn | Nút "Xoá vĩnh viễn" của site đã xoá (quản trị BlueSite, `DELETE /sites/{id}/purge`); không bấm thì tự xoá hẳn sau 93 ngày cùng thùng rác của Space | Có (13/12/2026) | BlueSite; `SiteTests.A_deleted_site_is_deleted_for_good_by_an_administrator` |

## 3. Policies › Sharing [SH]

| SharePoint | BlueDrive | Trạng thái | Đặt ở đâu |
|---|---|---|---|
| Mức chia sẻ ngoài: Anyone / New and existing guests / Existing guests / Only org | `share.external` (4 mức giống nhau) | Có | BlueDrive + BlueAdmin (mục 9 `externalSharing`) |
| Giới hạn theo tên miền (cho phép / chặn) | `guest.allowed_domains`, `guest.blocked_domains` | Có | BlueDrive + BlueAdmin mục 9 (`guestAllowedDomains`, `guestBlockedDomains`, kiểu `text` mỗi dòng một tên miền) |
| Chỉ nhóm bảo mật chỉ định được chia sẻ ra ngoài | `share.external_groups` (tên nhóm, gồm nhóm lồng): ngoài các nhóm thì không chia sẻ cho khách, không tạo/gia hạn liên kết "bất kỳ ai", không gia hạn quyền của khách | Có (12/12/2026) | BlueDrive; `SharingModelTests.Only_members_of_the_listed_groups_share_outside_the_organisation` |
| Khách được chia sẻ mục không phải của họ | `guest.can_share` (mặc định bật như SharePoint): tắt thì khách không chia sẻ, tạo liên kết, quản lý quyền trên mục không do họ tạo | Có (11/12/2026) | BlueDrive + BlueAdmin mục 9 (`guestsCanShare`); `SharingModelTests.Guests_share_on_only_while_the_organisation_lets_them`, `GuestResharingTests` |
| Quyền khách tự hết hạn sau N ngày | `guest.access_expire_days`: quyền của khách cấp / đổi / gia hạn hết hạn tối đa N ngày kể từ lúc đó (không ghi hạn = N ngày); nhắc trước 3 ngày như mọi quyền có hạn | Có (13/12/2026) | BlueDrive + BlueAdmin mục 9 (`guestAccessExpireDays`); `SharingModelTests.A_guests_access_ends_within_the_organisations_limit` |
| Mã xác minh phải xác thực lại sau N ngày | — (khách đăng nhập qua BlueID) | Khác có chủ ý | — |
| Kiểu liên kết mặc định (người cụ thể / trong tổ chức / bất kỳ ai) + quyền mặc định (xem / sửa) | `share.default_link_scope` (existing / organization / anyone) + `share.default_link_level` (view / edit), hẹp lại theo chính sách của mục và quyền người chia sẻ (`sharing-policy` trả `defaultLinkScope`/`defaultLinkLevel`). Mặc định rộng hơn "người đã có quyền" **không tự tạo** khi mở tab Liên kết — người dùng bấm "Tạo liên kết" (lý do "Khác có chủ ý" ngày 08/12/2026 vẫn giữ) | Có (13/12/2026) | BlueDrive + BlueAdmin mục 9 (`defaultLinkScope`, `defaultLinkLevel`); `SharingModelTests.The_default_link_is_narrowed_to_what_the_person_may_make` |
| Cho chủ OneDrive xem tên người đã xem tệp | Ngăn thông tin tệp "Người đã mở tệp" (người sửa được tệp), tắt bằng `share.show_file_viewers`; tệp trong site còn theo `bluesite.track_viewers` | Có (08/12/2026) | BlueDrive; `FileViewersTests`, e2e `file-viewers.spec.ts` |
| Cho chủ site hiện tên người xem trang | `bluesite.track_viewers` | Có | BlueSite |
| Liên kết ngắn | Mọi liên kết chia sẻ đã ở dạng ngắn `<địa chỉ>/s/<mã>` (mã ngẫu nhiên 32 byte, không chứa đường dẫn tệp) — không cần thiết đặt bật/tắt | Có | BlueDrive |
| Liên kết "bất kỳ ai": bắt buộc hết hạn, số ngày tối đa | `share.anyone_link_max_days` | Có | BlueDrive + BlueAdmin (`anyoneLinkMaxDays`) |
| Liên kết "bất kỳ ai": chỉ cho xem | `share.link_allow_edit` | Có | BlueDrive + BlueAdmin (`linkAllowEdit`) |

## 4. Policies › Access control [AC]

| SharePoint | BlueDrive | Trạng thái | Đặt ở đâu |
|---|---|---|---|
| Thiết bị không được quản lý: chặn / chỉ web giới hạn | — (cần Conditional Access của Entra) | Thiếu; phụ thuộc BlueID (thiết bị được quản lý là thông tin của nhà cung cấp danh tính) | Yêu cầu BlueID trước |
| Chặn ứng dụng không dùng xác thực hiện đại | Mọi máy khách đi qua BlueID (OIDC) | Khác có chủ ý | — |
| Hết phiên khi không hoạt động (trang thật — kiểm lại) | `session.idle_timeout_minutes` | Có | BlueDrive |
| Vị trí mạng (giới hạn IP) (trang thật — kiểm lại) | `access.allowed_networks` | Có (22/12/2026) | BlueDrive |

## 5. Content services [TS]

| SharePoint | BlueSite | Trạng thái | Đặt ở đâu |
|---|---|---|---|
| Kho thuật ngữ: nhóm, bộ, thuật ngữ, nhập, quyền đóng góp, mục đích (gắn thẻ / điều hướng) | Kho thuật ngữ `/sites/admin/term-store` (S-603) | Có | BlueSite |
| Thư viện kiểu nội dung | `/sites/admin/content-types` (S-601) | Có | BlueSite |

## 6. Settings, Migration, Reports, Advanced

Nguồn thêm (đọc 07/12/2026): [SC] https://learn.microsoft.com/en-us/sharepoint/manage-site-creation, [NL]
https://learn.microsoft.com/en-us/sharepoint/control-access-based-on-network-location, [MM] https://learn.microsoft.com/en-us/sharepointmigration/mm-get-started,
[DAG] https://learn.microsoft.com/en-us/sharepoint/data-access-governance-reports, [API] https://learn.microsoft.com/en-us/sharepoint/api-access.
Trả 404 (chờ trang thật): trang Settings tổng, giới hạn dung lượng site, hết phiên khi không hoạt động, báo cáo lượt dùng, quản lý hub.

| SharePoint | BlueSite / BlueDrive | Trạng thái | Đặt ở đâu |
|---|---|---|---|
| Settings › Site creation: cho phép tạo từ các công cụ; chuyển người dùng sang trang yêu cầu riêng hoặc tắt tự tạo [SC] | `bluesite.site_creation` = everyone / approval (yêu cầu, quản trị duyệt) / admins | Có (duyệt nằm trong sản phẩm, không chuyển sang trang ngoài) | BlueSite; **đề xuất** đưa lên BlueAdmin |
| Settings › Site creation: múi giờ mặc định, hạn mức mặc định của site mới [SC] | `bluesite.default_time_zone`, `bluesite.default_quota_gb` | Có | BlueSite; hạn mức cả ở BlueAdmin mục 9 (`siteDefaultQuotaBytes`) |
| Settings › Site creation: site nhóm ở `/sites` hay `/teams` [SC] | Đường dẫn site cố định `/sites/<alias>` | Khác có chủ ý | — |
| Trang thiết đặt cổ điển: bật/tắt site con [SC] | Không có site con (site phẳng + hub) | Khác có chủ ý | — |
| Access control › Network location: chỉ cho phép dải IP [NL] | `access.allowed_networks` (kiểm ở API sau khi biết tổ chức; áp cho cả liên kết công khai) | Có (22/12/2026) | BlueDrive |
| Migration (Migration Manager): nguồn file share, Google Workspace, Box, Dropbox, Egnyte; agent, quét trước, loại tệp, báo cáo theo việc; tệp ≤ 250 GB [MM] | Thẻ "Chuyển dữ liệu từ Microsoft 365" (S-X07): kết nối, quét, chạy thử, chạy/chạy bù, báo cáo xlsx | Có một phần (nguồn chỉ Microsoft 365; chưa có file share/Google/Box/Dropbox) | BlueSite; nguồn mới theo yêu cầu thị trường |
| Reports › Data access governance: quyền site toàn tổ chức, quyền theo người/nhóm, nhãn trên tệp; liên kết chia sẻ, "Everyone except external users" (28 ngày) [DAG] | Báo cáo quản trị dữ liệu + rà soát quyền (S-1006) | Có | BlueSite |
| Reports › usage | Lượt dùng (S-901) | Có (kiểm lại trên trang thật) | BlueSite |
| Advanced › API access: duyệt / từ chối / gỡ quyền API của ứng dụng [API] | Ứng dụng BlueID (B6): quyền là vai trò ứng dụng gán ở BlueID | Khác có chủ ý (duyệt quyền ứng dụng ở BlueID) | BlueID |

## 7. Đề xuất (theo thứ tự ưu tiên — chờ chủ sản phẩm duyệt trước khi code)

1. ~~**BlueAdmin: site đã xoá**~~ — đã làm (13/12/2026): `status=deleted` + `deletedAt`, `POST /sites/{id}/restore`.
2. ~~**BlueAdmin mục 9: tên miền khách**~~ — đã khai (13/12/2026), cùng `guestAccessExpireDays`, `guestsCanShare`.
3. ~~**Kiểu liên kết mặc định**~~ — đã làm (`share.default_link_scope` / `share.default_link_level`, BlueAdmin mục 9, 13/12/2026).
4. ~~**Chỉ nhóm được chỉ định mới chia sẻ ra ngoài**~~ — đã làm (`share.external_groups`, 12/12/2026).
5. ~~**Hạn chung cho quyền của khách**~~ — đã làm (`guest.access_expire_days`, 13/12/2026).
6. Thiết bị không được quản lý / vị trí mạng — cần yêu cầu gửi BlueID trước (R-mới), không làm riêng ở BlueDrive.
7. ~~**BlueAdmin: thiết đặt tạo site**~~ — `siteCreation` đã có; thêm `siteDefaultQuotaBytes` (13/12/2026).
8. Nguồn chuyển dữ liệu ngoài Microsoft 365 (file share, Google Drive, Box, Dropbox) — chỉ khi có khách cần.
