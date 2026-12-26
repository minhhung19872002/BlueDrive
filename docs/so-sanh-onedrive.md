# So sánh đầy đủ BlueDrive với OneDrive (web)

Ngày: **2026-12-15**

Nguồn: chỉ tài liệu công khai của Microsoft — `S:` = bài trên support.microsoft.com (ghi theo tên bài, URL có GUID nên không ghi), `L/` = `https://learn.microsoft.com/en-us/`. **Không tải trang nào trong lần lập này**: danh mục lấy theo hiểu biết về OneDrive web (work/school, kèm OneDrive cá nhân khi ghi rõ) tới năm 2026, cột Nguồn là bài hỗ trợ khả dĩ nhất — cần đối chiếu lại trước khi trích dẫn ra ngoài. **Không đăng nhập** vào tenant nào. Phía BlueDrive dựa vào mã nguồn (`web/src/routes.tsx`, `web/src/locales/en*.json`, `src/BlueDrive.Api/Controllers`, `mobile/src`, `desktop/src`), tài liệu `docs/huong-dan-su-dung.md`, `docs/sharing-policies.md`, `desktop/docs/huong-dan-su-dung-desktop.md` và tên phép thử trong `tests/BlueDrive.IntegrationTests`, `web/e2e`.

## Chú giải trạng thái

| Trạng thái | Nghĩa |
|---|---|
| `Có` | BlueDrive đã có — kèm bằng chứng (đường dẫn trang, API, phép thử) |
| `Một phần` | Có một phần — ghi phần còn thiếu hoặc điều chưa xác nhận |
| `Chưa` | Chưa có |
| `Cố ý khác` | Khác có chủ ý — ghi lý do (tài liệu quyết định) |
| `Ngoài phạm vi` | Sản phẩm chỉ có ở Microsoft (Copilot, agents, Loop, OneNote, Forms, Stream, Teams, Microsoft 365 Backup, Purview…) |

Chỉ ghi `Có` khi thấy bằng chứng trong mã; chỗ chưa xác nhận ghi `Một phần` kèm điều chưa xác nhận.

## Tổng hợp

| Khu vực | Có | Một phần | Chưa | Cố ý khác | Ngoài phạm vi | Tổng |
|---|---|---|---|---|---|---|
| 1. Shell / điều hướng | 23 | 0 | 0 | 1 | 3 | 27 |
| 2. Thao tác tệp | 24 | 0 | 0 | 1 | 2 | 27 |
| 3. Chia sẻ | 26 | 0 | 0 | 1 | 0 | 27 |
| 4. Quyền và truy cập | 9 | 0 | 0 | 0 | 0 | 9 |
| 5. Phiên bản và khôi phục | 8 | 0 | 0 | 0 | 0 | 8 |
| 6. Đồng bộ (Desktop) | 18 | 1 | 0 | 0 | 0 | 19 |
| 7. Xem và soạn thảo | 18 | 0 | 0 | 0 | 1 | 19 |
| 8. Bảng chi tiết, hoạt động, thuộc tính, nhãn | 11 | 0 | 0 | 0 | 0 | 11 |
| 9. Tìm kiếm, sắp xếp, lọc, dạng xem | 14 | 0 | 0 | 0 | 0 | 14 |
| 10. Yêu thích, lối tắt, thư viện dùng chung | 6 | 0 | 0 | 0 | 0 | 6 |
| 11. Thông báo, email, hoạt động | 10 | 1 | 0 | 0 | 0 | 11 |
| 12. Liên quan quản trị (người dùng thấy) | 10 | 0 | 0 | 0 | 2 | 12 |
| 13. Di động và máy tính | 13 | 0 | 0 | 1 | 0 | 14 |
| **Tổng** | **190** | **2** | **0** | **4** | **8** | **204** |

## 1. Shell / điều hướng

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-001 | Home (Start) — tệp gần đây, gợi ý, truy cập nhanh | Có | `/` — `HomePage`: dung lượng, truy cập nhanh, khối *Dành cho bạn* (4 tệp được chia sẻ với mình gần nhất, kèm người chia sẻ và ngày), tài liệu gần đây có lọc nhanh *Tất cả / Word / Excel / PowerPoint / PDF*, top thư mục, Nhóm | S: Find your way around OneDrive for work or school |
| OD-002 | My files | Có | `/my-drive` — `MyDrivePage`; API `GET /api/v1/workspaces/{id}/items`, `folder-tree` | S: Find your way around OneDrive for work or school |
| OD-003 | Recent | Có | `/recent` — `RecentPage`; API `GET /api/v1/recent` | S: See your recent files in OneDrive |
| OD-004 | Shared — Shared with you | Có | `/shared` — `SharedPage`; API `GET /api/v1/shares/with-me`, lọc theo người chia sẻ `with-me/sharers`, tab *Tệp đính kèm* | S: See files shared with you in OneDrive |
| OD-005 | Shared — Shared by you | Có | `/shared-by-me` — `SharedByMePage`; API `GET /api/v1/shares/by-me` (quyền trực tiếp + liên kết còn hiệu lực) | S: See files you shared in OneDrive |
| OD-006 | Favorites | Có | `/starred` — `StarredPage`; API `GET/PUT /api/v1/favorites` | S: Mark files and folders as favorites in OneDrive |
| OD-007 | People — duyệt tệp theo người cộng tác | Có | Trang `/people` (*Mọi người*): người đã chia sẻ thẳng cho mình hoặc mình đã chia sẻ cho, mới nhất trước, kèm số mục mỗi chiều; chọn một người thấy *Đã chia sẻ với bạn* và *Bạn đã chia sẻ* (đủ thao tác như các danh sách tệp; `GET /shares/people`, `GET /shares/by-me?with=`, `FileActivityTests.People_lists_who_I_share_with_both_ways`); công tắc *Nhóm theo người chia sẻ* ở `/shared` | S: Browse files by people in OneDrive |
| OD-008 | Meetings — tệp theo cuộc họp (Teams/Outlook) | Ngoài phạm vi | Gắn với lịch Outlook/Teams; BlueDrive không có lịch họp | S: Browse files by meetings in OneDrive |
| OD-009 | Photos — dạng xem ảnh theo dòng thời gian | Có | `/photos` (*Ảnh*): ảnh và video ở mọi thư mục của Drive của tôi, xếp theo ngày chụp (EXIF; không có thì ngày tải lên), nhảy đến tháng, chọn nhiều ảnh rồi thao tác; web (app di động chưa có) (`PhotoTests`, `photos.layout.ts`) | S: View your photos in OneDrive |
| OD-010 | Photos — Albums | Có | *Ảnh* → *Album*: gom ảnh/video của Drive của tôi (tối đa 1000, tệp không chuyển chỗ), đổi tên, ảnh bìa, chia sẻ cho tối đa 20 người; người được chia sẻ xem và tải được cả ảnh thêm sau, bỏ ảnh hoặc bỏ người thì quyền thu hồi (quyền có từ trước giữ nguyên). Chia sẻ theo người, chưa có liên kết cho cả album (`PhotoTests`, `albums.layout.ts`) | S: Create and share an album in OneDrive |
| OD-011 | Photos — On this day / Memories (OneDrive cá nhân) | Có | Đầu màn *Ảnh*: *Ngày này năm xưa*, ảnh có ngày chụp trùng ngày/tháng hôm nay của các năm trước; không ghép video kỷ niệm (`PhotoTests`) | S: OneDrive memories / On this day |
| OD-012 | Recycle bin | Có | `/trash` — `TrashPage`: 2 tầng, 93 ngày, khôi phục về vị trí cũ (tạo lại thư mục cha); API `GET /trash/mine`, `POST /trash/restore`, `POST /trash/purge` | S: Restore deleted files or folders in OneDrive |
| OD-013 | Personal Vault (vùng khoá bằng xác thực bước 2, tự khoá) | Có | *Tài liệu của tôi → Kho cá nhân* (`/vault`): mở sau khi đăng nhập lại bằng hai bước ở BlueID, tự khoá sau 20 phút không dùng, không chia sẻ được, khi khoá không hiện ở tìm kiếm / gần đây / thùng rác. App di động có cùng kho (đầu *Tài liệu của tôi*), khoá thêm khi rời app 3 phút và xoá ảnh, bản tạm trên máy. App máy tính: cửa sổ *Kho cá nhân* (`PersonalVault`, `PersonalVaultTests`) mở, sửa, thêm, xoá tệp; khác OneDrive: kho không nằm trong Explorer và không đồng bộ | S: Protect your OneDrive files in Personal Vault |
| OD-014 | Shared libraries / Quick access trong menu trái | Có | `/workspaces` (Nhóm = Space) + `/workspaces/:id`; BlueSite `/sites` khi có giấy phép | S: Quick access in OneDrive |
| OD-015 | App launcher (waffle) | Có | `components/AppLauncher.tsx` trong `MainLayout` (ô ứng dụng Blue, `launcher.read`) | S: Find your way around OneDrive for work or school |
| OD-016 | OneDrive settings (trang cài đặt của người dùng) | Có | `/profile` gom: hồ sơ, thông báo/email (OD-171), *Tuỳ chọn* (giao diện sáng/tối, ngôn ngữ) và lối tới Dung lượng, Thùng rác, Thiết bị của tôi, Ứng dụng máy tính; khôi phục cả Drive về thời điểm là dòng OD-098 | S: Change OneDrive settings |
| OD-017 | Storage meter | Có | Thanh dung lượng ở menu trái (`sider.storageUsed`), `/storage` — `StoragePage`; API `GET /api/v1/storage/usage` | S: How much storage do I have in OneDrive |
| OD-018 | Notifications (chuông) | Có | `components/NotificationBell.tsx`, thời gian thực qua SignalR (`DbNotificationPublisher`), *Đánh dấu tất cả đã đọc* | S: Find your way around OneDrive for work or school |
| OD-019 | Help & feedback | Có | Nút *?* trên thanh đầu (điện thoại: menu tài khoản): bài hướng dẫn ngắn, bài về màn đang mở đứng đầu, tìm có dấu hay không dấu, *Mở màn này*, gửi yêu cầu hỗ trợ (`/support`) và góp ý (`FeedbackModal`); tên nút trong bài lấy từ tệp ngôn ngữ (`features/help/`, `help.layout.ts`) | S: OneDrive help & learning |
| OD-020 | Dark mode (web) | Có | Menu tài khoản › *Giao diện*: Theo hệ thống (mặc định) / Sáng / Tối, nhớ theo trình duyệt (`stores/appearance.ts`); AntD `darkAlgorithm` + biến `--bd-*` cho CSS riêng; phép đo bố cục đo cả hai chế độ | S: Dark mode in OneDrive |
| OD-021 | Ngôn ngữ giao diện | Cố ý khác | Menu tài khoản → Language (`MainLayout` `rememberLanguage`), API theo `Accept-Language` (`ServerText.en.json`, `NotificationText.en.json`, `LabelText.en.json`; phép thử `LabelLanguageTests`, `language.layout.ts`), ứng dụng máy tính (`DesktopText.en.json`, phép thử `DesktopTextTests`); chỉ có tiếng Anh và tiếng Việt, không thêm ngôn ngữ (quyết định 2026-12-24; OneDrive ~100) | S: Change the language OneDrive uses |
| OD-022 | Keyboard shortcuts | Có | `FileExplorer`: Del, F2, Enter, Esc, Ctrl+A, Ctrl+C/X/V, Alt+↑ (lên thư mục cha); `?` mở bảng phím tắt (`ShortcutHelp`) | S: Keyboard shortcuts in OneDrive |
| OD-023 | Ô tìm kiếm chung trên đầu trang | Có | `header.searchPlaceholder` → `/search` | S: Find your way around OneDrive for work or school |
| OD-024 | Accessibility (trình đọc màn hình, bàn phím) | Có | `a11y/iconNames.ts`, E2E `screenReaderTree`; quy ước trong CLAUDE.md | S: Accessibility support for OneDrive |
| OD-025 | Responsive / trình duyệt điện thoại | Có | Commit `15d06de` (kiểm bố cục mọi màn hình), E2E `web/e2e/layout/`, `mobile.spec.ts` | S: Find your way around OneDrive for work or school |
| OD-026 | Copilot trong OneDrive (tóm tắt, hỏi đáp, so sánh tệp) | Ngoài phạm vi | Sản phẩm AI của Microsoft | S: Copilot in OneDrive |
| OD-027 | Agents trong OneDrive | Ngoài phạm vi | Sản phẩm AI của Microsoft | S: Create an agent in OneDrive |

## 2. Thao tác tệp

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-028 | New folder | Có | Menu *Mới* → Thư mục (`header.newFolder`); API `POST /api/v1/folders` | S: Create a folder in OneDrive |
| OD-029 | New Word / Excel / PowerPoint | Có | `header.newWord/newExcel/newPowerPoint`; API `POST /api/v1/office/new`, mở ngay trình soạn | S: Create a document in OneDrive |
| OD-030 | New text document | Có | `header.newText` (.txt) | S: Create a document in OneDrive |
| OD-031 | New OneNote notebook / Visio / Clipchamp / Designer | Ngoài phạm vi | Ứng dụng riêng của Microsoft | S: Create a document in OneDrive |
| OD-032 | New Forms survey / Excel survey | Ngoài phạm vi | Microsoft Forms; BlueSite có biểu mẫu danh sách `/forms/:token` (giấy phép riêng) | S: Create a form in OneDrive |
| OD-033 | Create from template | Có | Tệp của tôi: menu của tệp › *Lưu làm mẫu*, rồi *Mới › Từ mẫu* chọn mẫu, đặt tên, tạo bản sao ở thư mục đang mở (gỡ mẫu ngay trong hộp thoại; `LibraryTests.My_files_have_templates_of_their_own`); thư viện Space: *Mới theo mẫu* (`POST .../libraries/{libraryId}/templates/{templateId}/create`) | S: Create a document from a template |
| OD-034 | Upload files | Có | `drive.uploadFiles`; tus tiếp tục từ chỗ dừng (`/tus`, `POST /api/v1/uploads/{tusId}/complete`), `POST /files/upload` | S: Upload files and photos to OneDrive |
| OD-035 | Upload folder | Có | `drive.uploadFolder` (`filePicker.ts`, giữ cây thư mục) | S: Upload files and photos to OneDrive |
| OD-036 | Drag and drop upload | Có | Kéo thả từ máy vào cửa sổ (`useUploadLauncher`) | S: Upload files and photos to OneDrive |
| OD-037 | Tiến độ tải lên, tạm dừng/tiếp tục, hủy, thử lại | Có | `UploadQueuePanel` (`upload.pause/resume/retry/cancelAll`) | S: Upload files and photos to OneDrive |
| OD-038 | Trùng tên khi tải lên (Replace / Keep both) | Có | Trước khi tải, web hỏi `POST /workspaces/{id}/upload-conflicts`; hộp thoại *Thay thế* (thành phiên bản mới của tệp đó, cần quyền sửa tệp) / *Giữ cả hai* (máy chủ đặt "Tên (1).ext") / *Bỏ qua*; phép thử `UploadConflictTests`, E2E bước tải lại cùng tên trong `flows.spec.ts` | S: Upload files and photos to OneDrive |
| OD-039 | Tệp lớn (tới 250 GB) | Có | Web, desktop và app di động gửi tệp lớn theo từng phần (tus), đứt mạng thì gửi tiếp từ chỗ dừng; app di động dùng cách này từ 32 MB và nhớ bản gửi dở sau khi đóng app (`mobile/tests/tusPlan.test.mjs`). Trần kỹ thuật 250 GB; giới hạn của tổ chức do quản trị đặt (`upload.max_size_mb`, mặc định 5 GB). Chưa thử với tệp hàng trăm GB | L/sharepoint/sharepoint-online-limits |
| OD-040 | Loại tệp bị chặn | Cố ý khác | BlueDrive chặn tệp chương trình (.exe/.bat/.ps1) và tệp giả đuôi, định dạng cho phép do quản trị đặt (an toàn thông tin — `docs/attt-742.md`); OneDrive nhận mọi loại | S: Invalid file names and file types in OneDrive |
| OD-041 | Download one file | Có | API `GET /files/{id}/content`, `GET /files/{id}/download-url`; nút tải khi rê chuột | S: Download files and folders from OneDrive |
| OD-042 | Download nhiều mục thành ZIP | Có | API `POST /api/v1/downloads/zip` (`useDriveActions`) | S: Download files and folders from OneDrive |
| OD-043 | Download folder | Có | Qua ZIP như trên | S: Download files and folders from OneDrive |
| OD-044 | Rename | Có | `PUT /files/{id}/name`, `PUT /folders/{id}`; phím F2; `NameModal` | S: Rename files and folders in OneDrive |
| OD-045 | Move to | Có | `CopyMoveModal`; `POST /items/move` + `POST /items/move-preview` (báo ai mất/được quyền) | S: Move files and folders in OneDrive |
| OD-046 | Copy to | Có | `POST /api/v1/items/copy` | S: Copy files and folders in OneDrive |
| OD-047 | Kéo thả để di chuyển vào thư mục | Có | Kéo tệp vào thư mục trong `FileExplorer` | S: Move files and folders in OneDrive |
| OD-048 | Delete | Có | `POST /api/v1/items/delete`; phím Del | S: Delete files or folders in OneDrive |
| OD-049 | Restore từ Recycle bin | Có | `POST /api/v1/trash/restore`, giữ quyền riêng của mục | S: Restore deleted files or folders in OneDrive |
| OD-050 | Empty recycle bin / xoá vĩnh viễn | Có | `POST /trash/purge`, `POST /workspaces/{id}/trash/empty`; tầng 2 cho quản lý Space | S: Restore deleted files or folders in OneDrive |
| OD-051 | File request (thu tệp từ người khác vào thư mục) | Có | Lệnh *Yêu cầu tệp* trên thư mục (cần quyền tải lên + chia sẻ, chính sách cho liên kết *Bất kỳ ai*): liên kết `/r/{token}` chỉ để tải lên, người gửi nhập tên, tệp lưu là của người yêu cầu với tên người gửi ở đầu, người yêu cầu được báo; dừng = thu hồi liên kết; quyền người yêu cầu mất là yêu cầu đóng. Phép thử `FileRequestTests`, E2E `flows.spec.ts` | S: Create a file request |
| OD-052 | Embed (mã nhúng tệp — OneDrive cá nhân) | Có | Hộp thoại chia sẻ → *Nhúng* (khi liên kết mở cho bất kỳ ai): mã `<iframe>` theo kích thước chọn; trang `/embed/{token}` hiện tệp hoặc thư mục và lối mở trong BlueDrive. Chỉ trang này cho site khác đóng khung; thu hồi hoặc hết hạn liên kết thì phần nhúng ngừng hiện (`embed.layout.ts`, `StorageTests.A_public_link_may_be_framed…`) | S: Embed files directly into your website or blog |
| OD-053 | Quét mã độc khi tải lên | Có | `ScanStatus`, `info.scanPending/infected`; phép thử `ScanGateTests` | S: Virus detection in OneDrive |
| OD-054 | File picker cho ứng dụng khác | Có | `/picker` — `PickerPage` (BlueMail), E2E `picker.spec.ts` | L/onedrive/developer/controls/file-pickers |

## 3. Chia sẻ

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-055 | Share dialog | Có | Hộp thoại Chia sẻ: `PeopleAccessTab` + `LinkShareTab` (`web/src/features/sharing`); E2E `sharing-users.spec.ts` | S: Share OneDrive files and folders |
| OD-056 | Link — Anyone | Có | *Bất kỳ ai có liên kết*: `POST /api/v1/share-links`, trang ẩn danh `/s/:token` (`PublicSharePage`, `GET /public/s/{token}`) | S: Create a shareable link / Change sharing permissions |
| OD-057 | Link — People in your organization | Có | *Tất cả trong tổ chức* kèm cấp quyền (`docs/sharing-policies.md` §3) | S: Create a shareable link / Change sharing permissions |
| OD-058 | Link — Specific people | Có | *Người cụ thể* (`sharing.linkPeople`) | S: Create a shareable link / Change sharing permissions |
| OD-059 | Link — People with existing access | Có | Mặc định `existing` tạo tự động khi mở hộp thoại | S: Create a shareable link / Change sharing permissions |
| OD-060 | Quyền Can view / Can edit | Có | Chỉ xem, Chỉnh sửa (+ Quản lý nội dung, Đóng góp, Duyệt nội dung) | S: Create a shareable link / Change sharing permissions |
| OD-061 | Quyền Can review (Word chỉ đề xuất sửa) | Có | Mức quyền *Xem lại* (`reviewer`, quyền `SuggestEdits`): ONLYOFFICE mở ở chế độ chỉ đề xuất (`edit=false`, `review=true`, mọi thay đổi được theo dõi), bình luận được; *Bình luận* vẫn chỉ bình luận. Phép thử `AdvancedAdminTests.Reviewer_opens_office_documents…` | S: Create a shareable link / Change sharing permissions |
| OD-062 | Can't download / block download | Có | *Chỉ xem (không tải)* + hình mờ tên/tài khoản/giờ (`Watermark.tsx`), chặn đồng bộ desktop | S: Block download for sharing links |
| OD-063 | Link expiration date | Có | Hạn dùng trong `LinkShareTab`; hạn tối đa của liên kết Bất kỳ ai (mặc định 30 ngày) ở cài đặt hệ thống | S: Create a shareable link / Change sharing permissions |
| OD-064 | Link password | Cố ý khác | Quyết định 04/11/2026 (`docs/sharing-policies.md` §3, `migration-permissions.md` giả định 2): không mật khẩu, dùng *Người cụ thể*/*Trong đơn vị*; có thêm số lượt mở tối đa | S: Create a shareable link / Change sharing permissions |
| OD-065 | Mời người cụ thể kèm lời nhắn | Có | `POST /api/v1/shares` (`sharing.message`), người nhận được thông báo | S: Share OneDrive files and folders |
| OD-066 | Chia sẻ cho nhóm | Có | Nhóm người dùng và đơn vị (gồm đơn vị con), thành viên vào sau cũng có quyền | S: Share OneDrive files and folders |
| OD-067 | Chia sẻ ra ngoài (khách) | Có | Hộp thoại *Chia sẻ* → nhập email bất kỳ: khách BlueID thì cấp quyền như người dùng; email lạ nhận liên kết riêng, mở bằng mã 8 số gửi tới hộp thư, không cần tài khoản (`InvitedLinks.cs`, `CodeGate.tsx`; `InvitedLinkTests`, `invited.layout.ts`); theo chính sách chia sẻ, tên miền và hạn của khách | L/sharepoint/external-sharing-overview |
| OD-068 | Manage access (ai có quyền, từ đâu) | Có | Danh sách *Trực tiếp / Kế thừa từ … / Thành viên Space*, đổi cấp/hạn/gỡ tại chỗ; API `GET/PUT /api/v1/access/{type}/{id}` | S: Manage access in OneDrive |
| OD-069 | Stop sharing với một người | Có | `sharing.unshare`; `DELETE /api/v1/shares/{id}` | S: Stop sharing OneDrive files or folders |
| OD-070 | Xoá liên kết | Có | Nút *thu hồi*; `DELETE /api/v1/share-links/{id}` | S: Stop sharing OneDrive files or folders |
| OD-071 | Đổi thiết lập liên kết sau khi tạo | Có | `PUT /api/v1/share-links/{id}` | S: Create a shareable link / Change sharing permissions |
| OD-072 | Copy link (một bấm từ thanh công cụ) | Có | Lệnh *Sao chép liên kết* trên menu chuột phải và thanh lệnh khi chọn một mục (`copyItemLink`: dùng lại liên kết còn hiệu lực, chưa có thì tạo theo `share.default_link_scope`), thông báo ghi ai mở được + nút *Cài đặt liên kết*; E2E `"Sao chép liên kết" trên menu…` | S: Create a shareable link / Change sharing permissions |
| OD-073 | Kiểu liên kết mặc định (quản trị) | Có | `share.default_link_scope` / `share.default_link_level` (`docs/sharing-policies.md` §2) | L/sharepoint/change-default-sharing-link |
| OD-074 | Mức chia sẻ ra ngoài theo tầng (tenant/site/thư mục) | Có | `SharingPolicy` tầng chặt nhất thắng; `GET /items/{id}/sharing-policy` | L/sharepoint/turn-external-sharing-on-or-off |
| OD-075 | Request access | Có | `/request-access/:id` — `RequestAccessPage` | S: Request access to a file |
| OD-076 | Duyệt yêu cầu truy cập | Có | `/access-requests` — `AccessRequestsPage` (Duyệt với cấp khác / Từ chối, hết hạn 30 ngày) | L/sharepoint/set-up-and-manage-access-requests |
| OD-077 | Email thông báo khi được chia sẻ | Có | Người trong tổ chức nhận email (tiếng Anh) qua hàng đợi Worker `IUserEmailQueue` khi bật *Thông báo* lúc chia sẻ, kèm lời nhắn và liên kết; khách nhận thư mời như trước; phép thử `ShareEmailTests` | S: Share OneDrive files and folders |
| OD-078 | Hạn truy cập của khách | Có | `guest.access_expire_days`, nhắc trước 3 ngày, trang `/renew/:kind/:id` | L/sharepoint/turn-external-sharing-on-or-off |
| OD-079 | Liên kết Anyone cho phép sửa | Có | Cấp *Chỉnh sửa* trên liên kết ẩn danh (`GET /office/public-config/{token}`) | S: Create a shareable link / Change sharing permissions |
| OD-080 | Chia sẻ thư mục ẩn danh, duyệt được bên trong | Có | `GET /api/v1/public/s/{token}/items` | S: Create a shareable link / Change sharing permissions |
| OD-081 | Khách không chia sẻ tiếp được | Có | Khách chỉ thấy mục chia sẻ trực tiếp, không chia sẻ tiếp (`huong-dan-su-dung.md` §7) | L/sharepoint/external-sharing-overview |

## 4. Quyền và truy cập

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-082 | Cấp quyền theo vai trò (Owner/Edit/View) | Có | 7 cấp quyền (`/admin/access-levels`), `AccessLevel` lưu int; `PermissionModelTests` | S: Change sharing permissions |
| OD-083 | Kế thừa quyền và ngắt kế thừa | Có | *Ngừng kế thừa* (giữ bản sao / bắt đầu trống), *Khôi phục kế thừa* | S: Customize permissions for a SharePoint list or library |
| OD-084 | Trang quyền nâng cao (mục có quyền riêng) | Có | Tab *Quyền của Space*; API `GET /workspaces/{id}/unique-scopes` | S: Customize permissions for a SharePoint list or library |
| OD-085 | Báo cáo chia sẻ / truy cập | Có | `/admin/access-reports` — `AccessReportsPage` | L/sharepoint/sharing-reports |
| OD-086 | Hạn chế theo thiết bị không quản lý (Conditional Access) | Có | Quản trị › Cấu hình `access.unmanaged_devices`: đầy đủ / chỉ web (không tải, in, sao chép; ứng dụng desktop và di động dừng) / chặn; theo claim `managed_device` của BlueID (`DevicePolicy`, `UnmanagedDevices`; phép thử `UnmanagedDeviceTests`, `unmanagedDevice.layout.ts`); chưa thử với chứng chỉ thiết bị thật | L/sharepoint/control-access-from-unmanaged-devices |
| OD-087 | Chặn đồng bộ theo nhãn / không gian chỉ xem trực tuyến | Có | Nhãn *Hạn chế* chặn đồng bộ; Space bật/tắt đồng bộ máy tính | L/sharepoint/block-download-from-sites |
| OD-088 | Truy cập OneDrive của người nghỉ việc | Có | `/admin/offboarding` — `OffboardingPage` | L/sharepoint/retention-and-deletion |
| OD-089 | Chuyển quyền sở hữu tệp | Có | `/ownership`; API `/api/v1/ownership-transfers` (accept/decline/cancel) | L/sharepoint/retention-and-deletion |
| OD-090 | Thấy quyền của chính mình trên mục | Có | `info.yourRights` trong bảng thông tin | S: Manage access in OneDrive |

## 5. Phiên bản và khôi phục

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-091 | Version history | Có | Tab *Phiên bản* (`VersionsPanel`); API `GET /api/v1/files/{fileId}/versions` | S: Restore a previous version of a file stored in OneDrive |
| OD-092 | Mở/tải phiên bản cũ | Có | Xem/tải từng phiên bản trong `VersionsPanel` | S: Restore a previous version of a file stored in OneDrive |
| OD-093 | Restore phiên bản | Có | `POST /files/{fileId}/versions/{versionId}/restore` (tạo phiên bản mới) | S: Restore a previous version of a file stored in OneDrive |
| OD-094 | Xoá một phiên bản | Có | Lịch sử phiên bản: nút *Xoá phiên bản* trên từng bản cũ (`DELETE /files/{id}/versions/{versionId}`, không xoá bản hiện tại/đang xuất bản, chặn khi lưu giữ/giữ pháp lý, trả dung lượng — `DeleteVersionTests`); *Xóa phiên bản cũ* cả loạt vẫn còn | S: Delete previous versions of a file |
| OD-095 | Giới hạn số phiên bản | Có | Cài đặt thư viện: số phiên bản giữ lại; `PUT /workspaces/{id}/libraries/{libraryId}` | L/sharepoint/document-library-version-history-limits |
| OD-096 | Phiên bản chính/phụ, check-out | Có | Thư viện: bản nháp 1.1…, *Xuất bản* (`POST /files/{id}/publish`), check-out/in (`POST /files/{id}/checkout/{step}`); `LibraryTests` | S: Enable and configure versioning for a list or library |
| OD-097 | Phiên bản cho mọi loại tệp | Có | Mọi lần lưu/tải lên tạo `FileVersion`, kể cả tệp không phải Office | S: Restore a previous version of a file stored in OneDrive |
| OD-098 | Restore your OneDrive (về một thời điểm, 30 ngày) | Có | `/restore` (nút *Khôi phục về thời điểm trước* ở Thùng rác): biểu đồ thay đổi 30 ngày, danh sách thay đổi, xem trước rồi đưa tên, vị trí, nội dung và thùng rác về đúng thời điểm đã chọn; tệp thêm sau vào thùng rác nên chính lần khôi phục cũng hoàn tác được. Mục đã chuyển sang nơi khác hoặc xoá vĩnh viễn không lấy lại (`PointInTimeRestoreTests`, `restore.layout.ts`) | S: Restore your OneDrive |

## 6. Đồng bộ (Desktop)

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-099 | OneDrive sync app cho Windows | Có | `desktop/src/BlueDrive.Desktop` (bộ cài Velopack, khay hệ thống), `/desktop-app` | S: Sync files with OneDrive in Windows |
| OD-100 | Sync app cho macOS | Có | `desktop/macos/FileProvider` (File Provider) — bản không kèm extension thì đồng bộ toàn bộ (`huong-dan-cai-dat-desktop.md`) | S: Sync files with OneDrive on Mac OS X |
| OD-101 | Files On-Demand | Có | Windows Cloud Files API (`BlueDrive.Sync.Windows`, `CloudFiles.cs`), tệp ☁ chỉ trên mạng | S: Save disk space with OneDrive Files On-Demand |
| OD-102 | Always keep on this device / Free up space | Có | Menu chuột phải Explorer (`huong-dan-su-dung-desktop.md` §2) | S: Save disk space with OneDrive Files On-Demand |
| OD-103 | Tự giải phóng tệp không dùng (Storage Sense) | Có | `AppSettings.FreeUpAfterDays` (1/7/14/30/60 ngày), `AppHost.FreeUpUnused` | S: Use OneDrive and Storage Sense in Windows |
| OD-104 | Chọn thư mục đồng bộ | Có | Cài đặt → Đồng bộ → chọn thư mục (`SettingsViewModel`, `SyncEngine`) | S: Choose which OneDrive folders to sync |
| OD-105 | Đồng bộ thư viện dùng chung / mục được chia sẻ | Có | Explorer: *Tài liệu của tôi*, *Nhóm*, *Được chia sẻ với tôi* | S: Sync SharePoint files and folders |
| OD-106 | Nút Sync trên web | Có | Nút *Đồng bộ* trên thanh lệnh của thư mục / nhóm / thư viện site mở `bluedrive-desktop://sync/<kho>/<thư mục>`: ứng dụng Desktop đồng bộ lại thư mục đó nếu đang bỏ chọn (các thư mục khác vẫn bỏ) và mở nó trong Explorer (`SyncLink.cs`, `SyncButton.tsx`, phép thử `PackagingTests`, `syncButton.layout.ts`). Cần Desktop từ 1.0.0-beta.5; nút chỉ hiện khi máy chủ có bản đó | S: Sync SharePoint files and folders |
| OD-107 | Known Folder Move (sao lưu Desktop/Documents/Pictures) | Có | Cài đặt → *Sao lưu* (`FolderBackup`, `WindowsKnownFolders`): chuyển thư mục và trỏ Windows vào *Tài liệu của tôi*; tệp đang mở chuyển sau; dừng, hủy liên kết, gỡ cài đặt đều trả thư mục về chỗ cũ; chính sách `FolderBackup`. Chỉ Windows (`FolderBackupTests`; chưa chạy trên một máy Windows thật) | S: Back up your folders with OneDrive |
| OD-108 | Pause / resume sync | Có | `AccountSession`/`AppHost` (Pause), khay hệ thống | S: How to pause and resume sync in OneDrive |
| OD-109 | Giới hạn băng thông, dừng khi mạng tính phí/pin yếu | Có | Cài đặt → Mạng (`ConditionsMonitor`, `Transfer.cs`) | S: Change the OneDrive sync app upload or download rate |
| OD-110 | Xử lý xung đột (Keep both) | Có | `ConflictWindow` — Giữ cả hai / Giữ bản trên máy / Giữ bản trên BlueDrive | S: Fix OneDrive sync problems |
| OD-111 | Biểu tượng trạng thái & nút trạng thái Explorer | Có | Cột trạng thái, `StatusUiServer` (Windows 11 22H2+) | S: What do the OneDrive icons mean |
| OD-112 | Menu chuột phải: Share / View online / Version history | Có | *Chia sẻ…*, *Xem trên web* (`sync/items/{id}/web-url`), *Lịch sử phiên bản…* (`VersionsWindow`) | S: Sync files with OneDrive in Windows |
| OD-113 | Activity center (bảng khay) | Có | `FlyoutWindow` — tệp đang đồng bộ, vấn đề | S: Sync files with OneDrive in Windows |
| OD-114 | Triển khai hàng loạt (GPO/Intune), cấu hình sẵn | Có | `desktopApp.deployHint` (GPO/Intune/SCCM), `deploy.json` (macOS MDM), chính sách registry | L/sharepoint/use-group-policy |
| OD-115 | Đồng bộ khác biệt (differential sync) | Có | `GET /sync/items/{id}/chunks`, `POST /sync/items/{id}/delta`; `SyncTests` | L/sharepoint/sync-client-update-process |
| OD-116 | Mở tệp Office từ thư mục đồng bộ để cùng soạn | Một phần | Nhấp đúp mở ONLYOFFICE Desktop Editors / trình duyệt (cùng soạn); Microsoft Office desktop chỉ sửa bản trên máy rồi đồng bộ (không cùng soạn) | S: Use Office apps to sync Office files that I open |
| OD-117 | Quản trị: danh sách máy đồng bộ, thu hồi | Có | `/admin/devices` — `AdminDevicesPage`; `POST /devices/{id}/revoke` | L/sharepoint/sync-health |

## 7. Xem và soạn thảo

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-118 | Preview Word/Excel/PowerPoint | Có | `FileViewer` → ONLYOFFICE (`/files/:id/edit`) hoặc BlueOffice WOPI (`/files/:id/office`); `WopiTests` | S: File types that you can preview in OneDrive |
| OD-119 | Preview PDF | Có | PDF mở ở chế độ xem (`officeFiles.ts` `VIEW_ONLY`) | S: File types that you can preview in OneDrive |
| OD-120 | Ảnh: phóng to, xoay | Có | `ImageViewer` (`viewer.zoomIn/rotateLeft`) | S: File types that you can preview in OneDrive |
| OD-121 | Ảnh HEIC / RAW | Có | HEIC/TIFF qua ffmpeg; RAW (CR2, CR3, NEF, NRW, ARW, DNG, ORF, RW2, RAF, PEF, SRW) lấy ảnh JPEG lớn nhất máy ảnh nhúng trong tệp (`RawPhoto`, bỏ dữ liệu cảm biến lossless); trình xem web/app hiện ảnh xem trước của máy chủ (phép thử `CollaborationTests.A_raw_photo_shows…`) | S: File types that you can preview in OneDrive |
| OD-122 | Phát video | Có | `MediaPreview` (tua tự do) | S: Play videos in OneDrive |
| OD-123 | Phát âm thanh | Có | `MediaPreview`; mobile có màn nghe âm thanh | S: File types that you can preview in OneDrive |
| OD-124 | Preview mô hình 3D | Có | Trình xem hiện tệp `.glb`, `.gltf` (tự chứa), `.stl`, `.obj` bằng three.js (MIT, nạp lười khi mở): kéo để xoay, cuộn/chụm để phóng to, tự canh giữa; tệp không đọc được thì báo và gợi ý tải xuống | S: File types that you can preview in OneDrive |
| OD-125 | Preview mã nguồn / văn bản | Có | `TextPreview`: tối đa 1 MB đầu; tệp mã nguồn (khoảng 40 đuôi: ts, js, py, cs, java, go, rs, sql, yaml, xml, Dockerfile…) được tô màu cú pháp bằng highlight.js (BSD-3, nạp lười), có cột số dòng, công tắc *Xuống dòng*, màu riêng cho chế độ tối; trên 300 000 ký tự thì hiện chữ thường | S: File types that you can preview in OneDrive |
| OD-126 | Preview định dạng khác (PSD, AI, ZIP…) | Có | ZIP: trình xem hiện cây tệp/thư mục bên trong (kích thước, ngày sửa; `GET /files/{id}/archive` chỉ đọc mục lục của tệp nén, tối đa 2 000 mục). PSD: ảnh gộp của tệp (ffmpeg, tối đa 100 triệu điểm ảnh; quá thì ảnh nhỏ nhúng sẵn); AI lưu kèm PDF: trang đầu; INDD và AI cũ: ảnh nhỏ trong XMP; trên web và app di động (`DesignPreviewTests`, `design.layout.ts`). Tệp tải lên trước bản này chỉ có ảnh xem trước khi có phiên bản mới; trang liên kết công khai chưa hiện | S: File types that you can preview in OneDrive |
| OD-127 | Tệp trước/sau trong trình xem | Có | `viewer.prev/next` | S: Find your way around OneDrive for work or school |
| OD-128 | Soạn thảo trong trình duyệt | Có | `/files/:id/edit` — `OfficeEditorPage` (ONLYOFFICE), `/files/:id/office` (BlueOffice) | S: Edit documents in OneDrive |
| OD-129 | Real-time co-authoring | Có | ONLYOFFICE cùng soạn; callback `POST /api/office/callback/{fileId}`; `CollaborationTests` | S: Collaborate on Word documents with real-time co-authoring |
| OD-130 | Open in desktop app | Có | *Mở bằng Word/Excel/PowerPoint trên máy* (menu tệp, trình xem, trình soạn ở chế độ xem): `ms-word:ofe\|u\|…/dav/{mã}/{tên}` tới máy chủ WebDAV nhỏ (`WebDavController`, `DesktopLinkTests`; đã thử với Office thật), lưu thành phiên bản, khoá tệp khi đang sửa; ONLYOFFICE Desktop Editors (`/oo-desktop`) | S: Open a file in the desktop app |
| OD-131 | Comments trên tệp | Có | Tab *Thảo luận* (`DiscussionPanel`); API `GET/POST /files/{fileId}/comments`, `PUT/DELETE /comments/{id}`, đính kèm tệp | S: Add comments to files in OneDrive |
| OD-132 | @mentions | Có | `collab.discussion.placeholder` (gõ @), người được nhắc nhận thông báo | S: Use @mentions in comments |
| OD-133 | Chú thích / sửa PDF (annotate) | Có | Trình xem → *Mở bằng trình soạn thảo*: trình PDF của ONLYOFFICE — tô sáng, gạch chân, vẽ tay, con dấu, ghi chú, điền biểu mẫu, sửa chữ, xoay / thêm / xoá trang; lưu thành phiên bản mới, vẫn là PDF. Mức *Bình luận*, *Xem lại* chỉ đánh dấu và điền biểu mẫu (`AdvancedAdminTests.Pdf_opens_to_edit…`; đã sửa và lưu thử với Document Server 9.2) | S: Edit and annotate PDFs in OneDrive |
| OD-134 | In từ trình xem | Có | Nút *In* trên thanh của trình xem cho ảnh và tệp văn bản (in riêng nội dung qua khung ẩn, `printContent`; chỉ khi được tải xuống và tệp không có hình mờ); PDF in từ thanh công cụ PDF của trình duyệt; Office in từ trình soạn ONLYOFFICE | S: Print from OneDrive |
| OD-135 | Bản ghi lời / phụ đề video (Stream) | Ngoài phạm vi | Microsoft Stream | S: View transcripts and captions in OneDrive |
| OD-136 | Sửa ảnh (cắt, lọc) — OneDrive cá nhân | Có | Trình xem → *Sửa ảnh* (JPG, PNG, WebP): xoay, lật, cắt tự do hoặc theo tỷ lệ (chuột, chạm, bàn phím), 6 bộ lọc, độ sáng / tương phản / màu; *Lưu* thành phiên bản mới, *Lưu bản sao* để giữ bản gốc; JPEG giữ ngày chụp và nơi chụp (`web/src/features/drive/imageEditor`, `imageEditor.layout.ts`) | S: Edit photos in OneDrive |

## 8. Bảng chi tiết, hoạt động, thuộc tính, nhãn

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-137 | Details pane | Có | Nút ⓘ (`drive.showInfo`), `InfoPanel`, `FileDetailsTabs` | S: See file details in OneDrive |
| OD-138 | Thuộc tính tệp (kích thước, loại, ngày, vị trí, người tạo) | Có | `info.type/size/createdBy/updatedAt/location`, kích thước ảnh (`info.dimensions`) | S: See file details in OneDrive |
| OD-139 | Hoạt động của tệp trong bảng chi tiết | Có | Tab *Hoạt động* trong chi tiết tệp (`FileActivityPanel`, `GET /files/{id}/activity`): tạo, tải lên, sửa, đổi tên, di chuyển, chia sẻ, bình luận, duyệt, khôi phục — ai, khi nào; không lộ chi tiết nhật ký; phép thử `FileActivityTests` | S: See file details in OneDrive |
| OD-140 | Ai đã xem tệp (Viewers) | Có | `FileViewersSection`; API `GET /files/{id}/viewers`; `FileViewersTests`, E2E `file-viewers.spec.ts` | S: See who has viewed your file |
| OD-141 | Ai có quyền (trong bảng chi tiết) | Có | `info.whoHasAccess`, `AccessSummary` | S: Manage access in OneDrive |
| OD-142 | Tags (OneDrive cá nhân: tự gắn thẻ ảnh) | Có | Thẻ do người dùng gõ (`drive.tags`, sửa hàng loạt); ảnh được tự nhận ra vật thể và cảnh (216 nhãn, tiếng Anh và tiếng Việt, tối đa 6 mỗi ảnh), hiện ở dòng *Trong ảnh* của bảng thông tin: bấm để tìm ảnh cùng nhãn, người sửa được tệp bỏ được nhãn sai. Mô hình SigLIP 2 chạy trong Worker, ảnh không rời máy chủ (`PictureLabelJob`, `picture_labels`; `PictureLabelTests`, `pictureLabels.layout.ts`) | S: Tag photos in OneDrive |
| OD-143 | Mô tả / tiêu đề tệp | Có | `MetadataEditor`; `PUT /files/metadata` | S: See file details in OneDrive |
| OD-144 | Sensitivity labels | Có | Nhãn phân loại của BlueDrive (`/admin/labels`, *Đổi nhãn*, kế thừa thư mục → Space); không phải Purview | L/purview/sensitivity-labels-sharepoint-onedrive-files |
| OD-145 | Retention label trên từng tệp | Có | Quản trị gắn chính sách lưu giữ vào một nhãn (`/admin/retention`, phạm vi *Nhãn*); người sửa được tệp tự gắn nhãn đó (*Đổi nhãn*, ô chọn ghi "lưu giữ N năm", `LabelDto.RetentionYears`), bảng *Chi tiết* hiện *Lưu giữ: được giữ đến …* kèm tên chính sách (`FileDetailDto.RetainUntil`; giữ pháp lý không lộ cho người dùng). Tệp bị xoá trong thời hạn vào kho lưu giữ (`AdvancedAdminTests.A_label_bound_to_retention…`) | L/purview/retention |
| OD-146 | Cột thông tin tùy biến | Có | Cột thư viện (`/libraries/{libraryId}/columns`, `GET /files/{id}/columns`) | S: Create a column in a list or library |
| OD-147 | EXIF / vị trí ảnh | Có | Khi xử lý ảnh, Worker đọc EXIF (MetadataExtractor, Apache-2.0): ngày chụp (giờ của máy ảnh), máy ảnh, toạ độ GPS → bảng *Chi tiết* hiện *Ngày chụp*, *Máy ảnh*, *Nơi chụp* (liên kết mở bản đồ OpenStreetMap) (`PhotoMetadataTests`). Ảnh tải lên trước bản này chưa có (chỉ ảnh mới / phiên bản mới) | S: See file details in OneDrive |

## 9. Tìm kiếm, sắp xếp, lọc, dạng xem

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-148 | Tìm theo tên | Có | `/search` — `SearchPage`; API `GET/POST /api/v1/search`; `SearchTests` | S: Search for files in OneDrive |
| OD-149 | Tìm theo nội dung tài liệu | Có | Toàn văn Word/Excel/PowerPoint/ODF/PDF có lớp chữ, đoạn trích tô sáng, không dấu (`f_unaccent`) | S: Search for files in OneDrive |
| OD-150 | Bộ lọc tìm kiếm (loại, người, ngày) | Có | Loại, định dạng, danh mục, đơn vị, người đăng, thời gian, dung lượng, thẻ, phạm vi | S: Search for files in OneDrive |
| OD-151 | Tìm trong thư mục hiện tại | Có | `drive.searchInFolder` | S: Search for files in OneDrive |
| OD-152 | Tìm ảnh theo nội dung/OCR | Có | Vật thể và cảnh trong ảnh ("bãi biển", "bai bien", "beach"; `PictureLabelTests`). Chữ trong ảnh và PDF quét (50 trang đầu) tìm được, tiếng Việt và tiếng Anh: Tesseract trong Worker, hàng đợi riêng (`Ocr`, `OcrJob`, `file_texts.needs_ocr`; `DocumentTextTests`, `SearchTests`) | S: Search for files in OneDrive |
| OD-153 | Sắp xếp (tên, ngày sửa, kích thước) | Có | `ExplorerToolbar` (`drive.sort.*`) | S: Find your way around OneDrive for work or school |
| OD-154 | List view | Có | `drive.viewList` — `ItemListView` | S: Find your way around OneDrive for work or school |
| OD-155 | Compact list | Có | Dạng xem thứ ba *Danh sách gọn* trên thanh công cụ của thư mục (dòng thấp, biểu tượng nhỏ), nhớ theo trình duyệt cùng lựa chọn danh sách/lưới | S: Find your way around OneDrive for work or school |
| OD-156 | Tiles / grid | Có | `drive.viewGrid` — `ItemGridView` (ảnh thu nhỏ) | S: Find your way around OneDrive for work or school |
| OD-157 | Lọc theo loại tệp | Có | `drive.allTypes` | S: Find your way around OneDrive for work or school |
| OD-158 | Chọn cột hiển thị | Có | Danh sách tệp (Drive của tôi, Space, Gần đây…): nút *Hiện hoặc ẩn cột* cuối hàng tiêu đề — Người tạo, Ngày sửa, Ngày tạo, Kích thước, Loại, Thẻ; lưu trong trình duyệt (`useListColumns`); thư viện Space vẫn có dạng xem với cột siêu dữ liệu | S: Show or hide columns in a list or library |
| OD-159 | Group by | Có | Dạng xem danh sách của Tệp của tôi, nhóm và thư viện: nút cột › *Nhóm theo* Loại / Ngày sửa (Hôm nay, Hôm qua, Đầu tuần này… Cũ hơn) / Người tạo; mỗi nhóm có tiêu đề kèm số mục, thu gọn được, ô chọn cả nhóm; lựa chọn giữ trong trình duyệt. Chỉ nhóm trang đang tải (50 mục), như OneDrive nhóm các mục đã tải. Dạng xem thư viện Space và *Nhóm theo người chia sẻ* ở `/shared` vẫn giữ | S: Group items in a list or library view |
| OD-160 | Lưu dạng xem tùy chỉnh | Có | `/libraries/{libraryId}/views` (cá nhân/công khai) | S: Create, change, or delete a view of a list or library |
| OD-161 | Lưu tìm kiếm | Có | `GET/POST/DELETE /search/saved` (`saveHint`) | S: Search for files in OneDrive |

## 10. Yêu thích, lối tắt, thư viện dùng chung

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-162 | Đánh dấu yêu thích tệp/thư mục | Có | *Đánh dấu quan trọng* trên menu chuột phải; `PUT /favorites` | S: Mark files and folders as favorites in OneDrive |
| OD-163 | Add shortcut to My files | Có | `shortcut.add`; `POST /api/v1/shortcuts`, `ShortcutTag` | S: Add shortcuts to shared folders in OneDrive |
| OD-164 | Xoá lối tắt không ảnh hưởng gốc | Có | `DELETE /api/v1/shortcuts/{id}`; đích bị xoá hiện *Lối tắt (đích đã bị xóa)* | S: Add shortcuts to shared folders in OneDrive |
| OD-165 | Lối tắt khi mất quyền → yêu cầu quyền | Có | `shortcut.requestAccess` → `/request-access/:id` | S: Add shortcuts to shared folders in OneDrive |
| OD-166 | Shared libraries (thư viện hay dùng) | Có | `/workspaces` — Nhóm/Space bạn là thành viên, trang chủ Space (`GET /workspaces/{id}/home`) | S: Quick access in OneDrive |
| OD-167 | Ghim thư viện vào Quick access | Có | Nút ghim (📌) trên thanh công cụ của nhóm/Space ghim nó vào mục *Truy cập nhanh* dưới menu trái (theo người dùng, lưu ở máy chủ `quick_access_pins`, tối đa 30, theo thứ tự ghim); nhóm người đó không còn mở được thì tự ẩn khỏi danh sách | S: Quick access in OneDrive |

## 11. Thông báo, email, hoạt động

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-168 | Thông báo trong ứng dụng | Có | `NotificationBell` + bảng `notifications`, đẩy realtime | S: Find your way around OneDrive for work or school |
| OD-169 | Thông báo khi được @nhắc | Có | Bình luận có @ → thông báo | S: Use @mentions in comments |
| OD-170 | Email khi người khác sửa tệp bạn chia sẻ (cá nhân) | Có | Worker `shared-edit-notices` (mỗi giờ): người khác lưu phiên bản mới hoặc lưu bản sửa Office vào tệp trong *Tệp của tôi* → chủ nhận thông báo + email (gộp các tệp, tối đa một lần mỗi ngày mỗi tệp), tắt email ở Hồ sơ › *Thông báo* (`SharedEditNoticeTests`) | S: Turn off OneDrive notifications |
| OD-171 | Cài đặt thông báo/email (bật/tắt từng loại, tóm tắt) | Có | Hồ sơ › *Thông báo*: tắt email khi được chia sẻ và email khi xoá nhiều tệp (OD-178), email khi người khác sửa tệp của mình (OD-170), bật *bản tóm tắt hằng ngày* (7:00 giờ Việt Nam, một email gồm các thông báo chưa đọc trong ngày qua, không có gì mới thì không gửi, `NotificationDigestJob`) (`GET/PUT /auth/me/notification-preferences`, cột `users.email_opt_outs`, `users.email_daily_digest`), thông báo trong ứng dụng vẫn còn; phép thử `ShareEmailTests.A_person_who_turned_share_emails_off…`, `NotificationDigestTests` | S: Turn off OneDrive notifications |
| OD-172 | Thông báo đẩy trên điện thoại | Một phần | Ứng dụng đăng ký điện thoại theo phiên đăng nhập (`PUT /api/v1/push-devices`), mỗi thông báo ở nút chuông được Worker gửi thẳng qua FCM / APNs bằng ngôn ngữ của ứng dụng, bấm vào mở đúng tệp; ngừng khi đăng xuất hoặc phiên bị thu hồi (`PushTests`). Mặc định tắt: cần khoá Firebase và Apple (hướng dẫn quản trị 8b). Đã thử với Firebase thật trên máy ảo Android 24/12 (nhận khi ứng dụng ở nền hoặc đã đóng, bấm mở đúng màn). Còn thiếu: Apple (chưa có khoá), chưa bật ở máy chủ thật | S: Turn off OneDrive notifications |
| OD-173 | Thông báo Desktop (toast) | Có | `desktop/.../Services/Notifier.cs`, bật/tắt ở Cài đặt → Chung | S: Sync files with OneDrive in Windows |
| OD-174 | Cảnh báo dung lượng gần đầy | Có | Báo ở 80/90/100% (`AlertType.QuotaWarning/QuotaExceeded`) | S: What happens if I exceed my OneDrive storage |
| OD-175 | Nhắc hạn quyền/liên kết | Có | Nhắc trước 3 ngày, trang `/renew/:kind/:id` | L/sharepoint/turn-external-sharing-on-or-off |
| OD-176 | Activity feed cá nhân | Có | Home › thẻ *Hoạt động trên tệp của bạn*: người khác đã sửa, tải lên, đổi tên, chuyển, bình luận, chia sẻ, xoá… tệp và thư mục trong Drive của mình trong 30 ngày (không tính việc mình làm, không tính lượt xem; `GET /me/activity`, `FileActivityTests.My_activity_lists_what_others_did_to_my_files`); tab *Hoạt động* của Space, nhật ký quản trị | S: Find your way around OneDrive for work or school |
| OD-177 | Alert me (theo dõi thư viện/tệp) | Có | Nút chuông *Báo cho tôi* của thư mục/thư viện (SP-182): ngay hoặc tóm tắt hằng ngày, trong ứng dụng + email (`FolderAlertTests`); danh sách BlueSite có quy tắc "báo cho tôi" riêng | S: Create an alert to get notified when a file or folder changes |
| OD-178 | Email khi xoá hàng loạt | Có | Worker `mass-delete-notices` (15 phút): từ 50 mục (đặt `Notifications:MassDeleteThreshold`) rời *Tệp của tôi* trong một giờ — do chính người đó, máy đồng bộ hay người được chia sẻ — thì chủ nhận thông báo + email kèm liên kết Thùng rác, tối đa một lần mỗi ngày; tắt email ở Hồ sơ › *Thông báo* (`MassDeleteNoticeTests`). Đếm theo mục bị xoá (một thư mục là một mục) | S: Restore deleted files or folders in OneDrive |

## 12. Liên quan quản trị (người dùng thấy)

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-179 | Hạn mức dung lượng mỗi người | Có | `PUT /api/v1/quotas/personal`, `PUT /workspaces/{id}/quota` | L/sharepoint/set-default-storage-space |
| OD-180 | Chính sách lưu giữ | Có | `/admin/retention` — `RetentionPage`; `RetentionFeatures` | L/purview/retention |
| OD-181 | Legal hold | Có | `LegalHolds`, tệp bị giữ không bị xoá hẳn | L/purview/ediscovery |
| OD-182 | eDiscovery (vụ việc, tìm, xuất) | Có | `/admin/ediscovery` (quyền riêng `ediscovery.admin`): vụ việc với điều kiện (từ khoá theo dòng, người, Space, ngày, loại tệp), tìm trong tệp của mọi người kể cả thùng rác và kho lưu giữ, giữ pháp lý theo vụ việc, xuất ZIP kèm danh sách SHA-256 và báo cáo; mọi lần tìm/xuất có nhật ký (`OperationsTests.An_eDiscovery_case_*`, `ediscovery.layout.ts`) | L/purview/ediscovery |
| OD-183 | Audit log | Có | `/admin/audit-logs` (append-only, hash chain) | L/purview/audit-solutions-overview |
| OD-184 | Phát hiện & khôi phục ransomware | Có | Worker `mass-encryption` (5 phút): từ 20 tệp (đặt `Notifications:MassEncryptionThreshold`) của một Drive hoặc Space trong một giờ có nội dung không còn đúng định dạng (kể cả khi máy chủ từ chối tải lên) hoặc thêm đuôi lạ → thông báo và email cho chủ (Space: người quản lý), cảnh báo mức nghiêm trọng cho quản trị, liên kết mở `/restore` đúng lúc trước khi bị mã hoá. Phát hiện theo dấu hiệu, không nhận diện tên mã độc (`MassEncryptionTests`, `restore.layout.ts`) | S: Ransomware detection and recovering your files |
| OD-185 | Thùng rác tầng 2 (quản trị khôi phục) | Có | Tầng 2 cho quản lý Space; `/admin/space-trash` | S: Restore deleted files or folders in OneDrive |
| OD-186 | Giữ OneDrive của người đã xoá tài khoản | Có | `/admin/offboarding` | L/sharepoint/retention-and-deletion |
| OD-187 | DLP (quét nội dung nhạy cảm) | Có | Nhãn tự gắn theo nội dung (`/admin/labels`: căn cước, mã số thuế, BHXH, hộ chiếu, thẻ thanh toán, IBAN, SSN, điện thoại, email, từ khoá; cả ảnh và PDF quét), chỉ nâng không hạ; nhãn chặn chia sẻ ngoài cắt luôn liên kết và khách đã có (`ContentDetectors`, `AutoLabeler`; `ContentDetectorTests`, `AdvancedAdminTests.A_label_*`) | L/purview/dlp-learn-about-dlp |
| OD-188 | Microsoft 365 Backup | Ngoài phạm vi | Sản phẩm riêng của Microsoft; BlueDrive có sao lưu hệ thống `/admin/backups` (`BackupRestoreTests`) | L/microsoft-365/backup/backup-overview |
| OD-189 | Information barriers / Multi-Geo | Ngoài phạm vi | Tính năng Purview/Multi-Geo | L/purview/information-barriers-sharepoint |
| OD-190 | Chuyển dữ liệu từ OneDrive/SharePoint | Có | `M365MigrationController`, `docs/chuyen-tu-microsoft365.md`; `M365MigrationTests` | L/sharepointmigration/introducing-the-sharepoint-migration-tool |

## 13. Di động và máy tính

| # | Chức năng OneDrive | BlueDrive | Bằng chứng / còn thiếu | Nguồn |
|---|---|---|---|---|
| OD-191 | App Android/iOS | Có | `mobile/` (Expo SDK 58): Trang chủ, Tệp, Được chia sẻ, Nhóm, Gần đây, Quan trọng, Tìm kiếm | S: Use OneDrive on Android / iOS |
| OD-192 | Xem tệp trên di động | Có | `mobile/src/app/viewer/[id].tsx` — ảnh, video, âm thanh, PDF, Office | S: Use OneDrive on Android / iOS |
| OD-193 | Sửa Office trên di động | Cố ý khác | App xem được Office, không sửa. Không mua giấy phép di động của ONLYOFFICE (quyết định 2026-12-24); việc sửa sẽ đi qua BlueOffice khi hai bên nối xong | S: Use OneDrive on Android / iOS |
| OD-194 | Tải lên từ di động (tệp, thư viện ảnh) | Có | `AddMenu.tsx` (`expo-document-picker`, `expo-image-picker`), tạo thư mục | S: Upload files and photos to OneDrive |
| OD-195 | Chụp ảnh/quay video rồi tải lên | Có | `upload.camera` (`launchCameraAsync`) | S: Upload files and photos to OneDrive |
| OD-196 | Camera upload tự động (sao lưu ảnh) | Có | *Thêm → Tự động tải ảnh*: ảnh và video máy chụp vào `Camera roll/năm/tháng` của Drive của tôi, từ bây giờ hoặc cả ảnh đã có, chỉ Wi-Fi (mặc định) hoặc cả dữ liệu di động; tên có giờ chụp nên cài lại app không tải trùng; chạy khi mở app và ở nền theo lịch của hệ điều hành (`mobile/tests/cameraPlan.test.mjs`, `StorageTests.The_phone_uploads_photos…`) | S: Automatically save photos and videos with OneDrive |
| OD-197 | Scan documents | Có | App: nút *+* → *Quét tài liệu*: tự nhận mép giấy, cắt góc, bộ lọc, nhiều trang; lưu thành một PDF vào thư mục đang mở (`mobile/src/features/scan.ts`, `scanPdf.ts`); phép thử `mobile/tests/scanPdf.test.mjs`, đã quét 2 trang trên máy ảo Android; chưa thử trên iPhone | S: Scan a document, whiteboard, or business card with OneDrive |
| OD-198 | Tệp offline trên di động | Có | Menu của tệp → *Giữ trên thiết bị*; màn *Tệp trên thiết bị* mở được khi không có mạng (kể cả lúc khởi động app): ảnh, video, âm thanh, văn bản trong app, Office/PDF bằng app của máy. Có phiên bản mới thì tải lại, mất quyền hoặc tệp bị xoá thì bản lưu bị xoá, đăng xuất xoá hết. Từng tệp, chưa giữ cả thư mục (`mobile/tests/offlinePlan.test.mjs`) | S: Read OneDrive files offline |
| OD-199 | Chia sẻ từ di động | Có | Liên kết chia sẻ (`share.create`) và *Chia sẻ với mọi người* (`ShareAccessSheet`): mời người/nhóm theo tên, khách theo email, chọn quyền, thông báo kèm lời nhắn; danh sách người có quyền, đổi/gỡ (`/items/{id}/permissions`, phép thử `SharingModelTests.The_phone_share_sheet…`) | S: Share OneDrive files and folders |
| OD-200 | Thao tác tệp trên di động (đổi tên, di chuyển, xoá, yêu thích) | Có | `file/[id].tsx`, cây thư mục `tree/[workspaceId].tsx` | S: Use OneDrive on Android / iOS |
| OD-201 | Khoá app bằng vân tay/Face ID | Có | `settings.biometric` | S: Use OneDrive on Android / iOS |
| OD-202 | Dark mode trên di động | Có | `settings.darkMode` | S: Use OneDrive on Android / iOS |
| OD-203 | Chia sẻ vào OneDrive từ app khác (share extension) | Có | Chọn BlueDrive ở bảng chia sẻ của app khác (Android: mọi loại tệp; iOS: ảnh, video, tệp, văn bản, liên kết) → màn *Lưu vào BlueDrive* chọn thư mục rồi tải lên; văn bản và liên kết thành tệp `.txt`; chưa đăng nhập thì lưu tiếp sau khi đăng nhập (`share-in.tsx`, `mobile/tests/nativeIntent.test.mjs`) | S: Use OneDrive on Android / iOS |
| OD-204 | Ứng dụng máy Mac/Windows (cài đơn lẻ, tự cập nhật) | Có | Velopack (Windows), `BlueDrive.pkg` (macOS), kênh beta; Linux .deb/AppImage (ngoài OneDrive) | S: Sync files with OneDrive in Windows |

## Ưu tiên làm tiếp

Các dòng `Chưa`/`Một phần` người dùng thường gặp hằng ngày, xếp theo mức gặp × tác động:

| Thứ tự | # | Chức năng | Cách làm (phác) |
|---|---|---|---|
| 1 | OD-038 | Trùng tên khi tải lên (Replace / Keep both) — **xong 15/12** | Hộp thoại khi trùng tên: *Thay thế* (gọi tải lên phiên bản mới) / *Giữ cả hai* / *Bỏ qua*; web gửi `FailOnConflict=true` rồi hỏi khi nhận 409. |
| 2 | OD-072 | Copy link (một bấm từ thanh công cụ) — **xong 15/12** | Lệnh *Sao chép liên kết* trên thanh công cụ/menu chuột phải: tạo liên kết theo `defaultLinkScope` (`POST /share-links`) và chép ngay, kèm toast "Cài đặt liên kết". |
| 3 | OD-077 | Email thông báo khi được chia sẻ — **xong 15/12** | Gửi email (SmtpEmailSender, hàng đợi Hangfire) cho người nội bộ khi `POST /shares` có tích "Thông báo qua email"; tôn trọng tuỳ chọn thông báo. |
| 4 | OD-171 | Cài đặt thông báo/email (bật/tắt từng loại, tóm tắt) | Trang `/settings/notifications` + bảng `notification_preferences`; API `GET/PUT /me/notification-preferences`, email tóm tắt hằng ngày ở Worker. |
| 5 | OD-139 | Hoạt động của tệp trong bảng chi tiết — **xong 15/12** | Tab *Hoạt động* trong `FileDetailsTabs`, API `GET /files/{id}/activity` lọc nhật ký audit theo tệp (đổi tên, di chuyển, chia sẻ, sửa). |
| 6 | OD-198 | Tệp offline trên di động — **xong 22/12** | Nút *Giữ offline* trong `file/[id].tsx`: lưu vào `FileSystem.documentDirectory`, đồng bộ lại theo `sync/changes`, màn *Offline*. |
| 7 | OD-172 | Thông báo đẩy trên điện thoại | **Mã xong 23/12**, Android thử với Firebase thật 24/12; chờ khoá Apple. `expo-notifications` + bảng `push_devices`; `DbNotificationPublisher` xếp việc cho Worker, gửi thẳng FCM/APNs. |
| 8 | OD-107 | Known Folder Move (sao lưu Desktop/Documents/Pictures) | Desktop: bước *Sao lưu thư mục máy tính* trong Cài đặt → chuyển thư mục đặc biệt (SHSetKnownFolderPath) vào `Tài liệu của tôi/Desktop…`. |
| 9 | OD-196 | Camera upload tự động (sao lưu ảnh) — **xong 22/12** | App: bật *Tải ảnh tự động* → `expo-media-library` + `expo-background-task`, tải tus vào thư mục `Pictures/Camera Roll` (`me/special-folders/camera-roll`). |
| 10 | OD-133 | Chú thích / sửa PDF (annotate) — **xong 22/12** | Mở PDF ở chế độ sửa của ONLYOFFICE (bỏ `pdf` khỏi `VIEW_ONLY`, ONLYOFFICE ≥8 có PDF editor) để đánh dấu, ký, điền biểu mẫu. |
| 11 | OD-009 | Photos — dạng xem ảnh theo dòng thời gian — **xong 22/12** | Trang `/photos`: API `GET /me/photos?cursor=` (ảnh/video mọi thư mục, theo ngày chụp/tải), lưới ảo `Listy` nhóm theo tháng. |
| 12 | OD-051 | File request (thu tệp từ người khác vào thư mục) — **xong 15/12** | Loại liên kết *Chỉ tải lên* trên thư mục (`POST /share-links` `kind=request`), trang ẩn danh `/r/:token` nhập tên + kéo thả, tệp vào thư mục, báo chủ. |
| 13 | OD-020 | Dark mode (web) — **xong 15/12** | Công tắc giao diện ở menu tài khoản; `ConfigProvider` `theme.darkAlgorithm` + biến CSS, nhớ lựa chọn, theo hệ thống mặc định. |
| 14 | OD-098 | Restore your OneDrive (về một thời điểm, 30 ngày) — **xong 22/12** | Trang `/settings/restore`: biểu đồ thay đổi theo ngày từ audit, chọn thời điểm → lệnh nền khôi phục phiên bản/thùng rác/đổi tên của Drive của tôi. |
| 15 | OD-130 | Open in desktop app | Nút *Mở trong ứng dụng* gọi `ms-word:ofe|u|<WOPI/WebDAV URL>` hoặc mở ONLYOFFICE Desktop/BlueDrive Desktop cho tệp đã đồng bộ. — **xong 23/12** (WebDAV) |
| 16 | OD-199 | Chia sẻ từ di động — **xong 21/12** | Màn chia sẻ đầy đủ trên app: mời người/nhóm (`POST /shares`), danh sách quyền (`GET /access/file/{id}`), đổi/gỡ. |
| 17 | OD-197 | Scan documents — **xong 23/12** | App: `react-native-document-scanner-plugin` → ghép ảnh thành PDF và tải lên thư mục hiện tại. |
| 18 | OD-094 | Xoá một phiên bản | Nút *Xoá* trên từng dòng `VersionsPanel`, API `DELETE /files/{id}/versions/{versionId}` (không xoá bản hiện tại/đã xuất bản, kiểm giữ pháp lý). |
| 19 | OD-007 | People — duyệt tệp theo người cộng tác | Trang `/people`: API `GET /me/people` (người hay chia sẻ/cộng tác) và `GET /me/people/{id}/files` (tệp qua lại hai chiều). |
| 20 | OD-155 | Compact list — **xong 15/12** | Thêm mật độ *Gọn* cho `ItemListView` (dòng thấp, bỏ ảnh thu nhỏ), nhớ theo người dùng. |
