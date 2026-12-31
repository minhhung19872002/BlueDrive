# Tiến độ: làm các mục "Chưa / Một phần" của bảng so sánh OneDrive và SharePoint

Cập nhật: 2026-12-26 (mục "Bàn giao" ở cuối).

Việc gốc: so BlueDrive với OneDrive (web) và BlueSite với SharePoint (web), rồi làm các dòng còn "Chưa" hoặc "Một phần". Tính năng
dùng hằng ngày làm trước. Giao diện theo OneDrive/SharePoint, không dùng logo của Microsoft. Mỗi phần commit và push riêng.
Bảng theo dõi: `docs/so-sanh-onedrive.md` và `docs/so-sanh-sharepoint.md`. Khi đổi một dòng, sửa cả dòng tổng của mục và dòng **Tổng**.

## Đã xong (đã lên https://bluedrive.bluestar.com.vn)

| Mã | Tính năng | Commit |
|---|---|---|
| SP-230 | Danh sách yêu thích | 5f8c034 |
| SP-325 | Trình đọc chân thực cho trang và tin | bf0e1dd |
| OD-167 | Ghim nhóm vào "Truy cập nhanh" | 5b297e6 |
| SP-110 | Khối "Thuộc tính danh sách" nối với khối Danh sách | 7f4439f |
| OD-178 | Thông báo và email khi xoá nhiều tệp | 660cec9 |
| OD-168 | Màn Thông báo trong app di động; thông báo và email đọc được bằng tiếng Anh | 805093f, 89641f6 |
| OD-172 | Thông báo đẩy tới app di động (mã và phép thử với máy chủ giả; chờ khoá Firebase/Apple) | 3d322d8 |
| OD-172 | Android với Firebase thật; sửa ứng dụng đăng ký lặp vô hạn | b874b2e |
| OD-021 | Nhãn máy chủ gửi (cấp quyền, nguồn quyền, ghi chú phiên bản), báo cáo và tệp xuất đọc được bằng tiếng Anh; đổi ngôn ngữ thì dữ liệu đổi theo ngay (vẫn "Một phần": hai ngôn ngữ) | 582a8ba |
| OD-086, SP-296 | Thiết bị không phải của tổ chức: chỉ web hoặc chặn, cho cả tổ chức và từng site | `00ae03c` |
| OD-170 | Thông báo và email khi người khác sửa tệp của mình | da8a547 |
| OD-147 | Ngày chụp, máy ảnh, nơi chụp (EXIF) trong Chi tiết | 86cb9d7 |
| SP-202 | Cột "Vị trí" cho danh sách | be5a068 |
| OD-124 | Xem tệp 3D (glb/gltf/stl/obj) | ea036a0 |
| SP-263 | Báo cáo tìm kiếm cho quản trị | a7d2857 |
| OD-125 | Xem mã nguồn có tô màu cú pháp, số dòng | dec5eb4 |
| OD-159 | Nhóm danh sách tệp theo loại, ngày sửa, người tạo | a367bcc |
| SP-149 | Thư tóm tắt tin tự động hằng ngày / hằng tuần | dea625d |
| SP-238 | Nhập tập thuật ngữ từ tệp CSV | 540a92a |
| SP-008 | "Lưu để đọc sau" ở trang bắt đầu site | 3f8426f |
| SP-067 | Xem trước trang cỡ máy tính bảng | f479abe |
| SP-280 | Sửa điều hướng site ngay trên thanh điều hướng | 1f88978 |
| SP-038 | Kiểm tra quyền của một người (chủ site / Space) | 587e7cf |
| OD-001 | Home: khối "Dành cho bạn", lọc nhanh Word/Excel/PowerPoint/PDF | 91c15c4 |
| OD-033 | Mẫu tài liệu trong Tệp của tôi (Lưu làm mẫu, Mới › Từ mẫu) | 1b4f1aa |
| OD-176 | Home: "Hoạt động trên tệp của bạn" | 12f698e |
| OD-007 | Trang "Mọi người" (tệp giữa mình và từng người, hai chiều) | 024d14c |
| SP-262 | Tìm trong nội dung RTF, trang web không lẫn thẻ/script; phép thử PDF | 3119c63 |
| OD-171 | Email tóm tắt thông báo chưa đọc hằng ngày (7:00, tự bật) | fda79d9 |
| SP-040 | Cài đặt site › Chia sẻ (chỉ chủ site được chia sẻ) | 13532b9 |
| SP-246 | Cột site: tạo, thêm vào danh sách/thư viện, đẩy thay đổi | 74f1740 |
| SP-054 | Dung lượng theo thư mục (Bộ nhớ › Thư mục; Nội dung site cho chủ site) | d864e20 |
| SP-240 | Người đóng góp của nhóm thuật ngữ, tách khỏi người quản lý | 110fb46 |
| SP-239 | Nhóm thuật ngữ riêng của site (Cài đặt site › Kho thuật ngữ) | 6784cac |
| SP-170 | Ai thấy bản nháp: người đọc / người sửa / chỉ người duyệt (cài đặt thư viện) | 9d27389 |
| OD-126 (một phần) | Xem nội dung tệp ZIP trong trình xem (PSD/AI còn lại, dòng vẫn Một phần) | 553cd6b |
| OD-145 | Nhãn kèm lưu giữ: ô chọn nhãn ghi thời hạn, Chi tiết hiện "được giữ đến" | d200727 |
| OD-199 | App di động: chia sẻ với người/nhóm/khách, đổi và gỡ quyền | 4070390 |
| OD-121 | Ảnh RAW máy ảnh: ảnh thu nhỏ và xem trước từ JPEG nhúng | 0ce5859 |
| SP-327 | Chế độ tương phản cao của Windows (forced colors) cho web | 7242dfa |
| SP-053 | Chọn nhãn phân loại khi tạo site | 4c12b86 |
| OD-061 | Mức quyền "Xem lại": tài liệu Office chỉ đề xuất sửa (theo dõi thay đổi) | aa898bc |
| SP-181 | Quy tắc thư viện: thêm hành động đặt giá trị cột | e02c8be |
| SP-026 | Thanh ứng dụng: site, tin, tệp, danh sách của tôi | 7ca02e3 |
| SP-047 | Hub: site xin gắn chờ chủ hub duyệt | aa00dde |
| SP-025 | Phông chữ của site: bộ có sẵn hoặc phông của tổ chức | e9d9001 |
| SP-049 | Khách xem của hub xem được các site đồng ý | 22cd8fb |
| OD-126 | Xem trước PSD, AI, INDD | 6081c85 |
| OD-009, OD-011 | Màn Ảnh theo dòng thời gian, Ngày này năm xưa | 9b60cf2 |
| OD-098, SP-271 | Khôi phục Drive hoặc thư viện về một thời điểm trong 30 ngày | 5ef42f9 |
| OD-184 | Phát hiện mã độc tống tiền, dẫn tới khôi phục | ce91cbc |
| SP-256 | Hỏi đáp và từ viết tắt trên đầu kết quả tìm | 6dd6234 |
| SP-310 | Giới hạn truy cập site theo nhóm, ẩn site khỏi tìm kiếm toàn tổ chức | 1278aaf |
| OD-010 | Album ảnh, chia sẻ cả album | 3b8151c |
| SP-297 | Giới hạn truy cập theo địa chỉ mạng | e8cba43 |
| OD-198 | Tệp giữ offline trên di động (đã chạy trên máy ảo Android 16; chưa chạy iOS) | 8b160a5 |
| OD-203 | Nhận tệp chia sẻ từ ứng dụng khác (đã chạy trên máy ảo Android 16; chưa chạy iOS) | c910c90, sửa địa chỉ ứng dụng ở commit app của OD-196 |
| OD-196 | Tự động tải ảnh chụp lên Camera roll (đã chạy trên máy ảo Android 16, cả ở nền; chưa chạy iOS) | 6971172 (máy chủ), 3f9a7d6 (app) |
| OD-136 | Sửa ảnh trong trình xem | 5f9276f |
| OD-052 | Nhúng tệp vào trang web khác | b090884 |
| OD-133 | Chú thích, sửa PDF trong trình duyệt | 9a32a64 |
| SP-242 | Từ khoá tự do gom vào kho chung, gợi ý khi gõ | e4e0170 |
| SP-284 | Điều hướng của site lấy từ tập thuật ngữ | 19103b7 |
| SP-188 | Đủ bộ mẫu danh sách của Microsoft Lists | 26400d7 |
| OD-107 | Sao lưu Desktop, Documents, Pictures vào BlueDrive (chưa chạy trên một máy Windows thật) | 6e4b774 |
| SP-231 | Danh sách cá nhân | 729882d |
| OD-019 | Trợ giúp ngay trong ứng dụng | 4b70ac4 |
| OD-152 (một phần) | Tìm theo chữ trong ảnh và PDF quét | 994c67a |
| OD-187 | Tự gắn nhãn theo nội dung (DLP); nhãn cắt liên kết và khách đã có | 05dc2cd |
| OD-182 | Vụ việc eDiscovery: tìm, giữ, xuất | 50f0a96 |
| SP-172 | Bộ tài liệu: cột dùng chung, phiên bản cả bộ | dff7cf3 |
| OD-130 | Mở và lưu bằng Word, Excel, PowerPoint trên máy | d90be83 |
| OD-039 | Tệp lớn trên app di động: gửi từng phần, tiếp tục khi đứt mạng | 5b0a6dc |
| SP-065 | Phần linh hoạt: đặt khối tự do trên lưới 12 cột | 966bdc2 |
| OD-197 | Quét tài liệu thành PDF trên app di động | 1ec55be |
| OD-013 | Kho cá nhân trên web: mở bằng đăng nhập hai bước, tự khoá | 28e0efd |
| OD-013 | Kho cá nhân trong app di động | 91cc87d |
| OD-067 | Chia sẻ cho email ngoài tổ chức, mở bằng mã gửi qua email | d825734 |
| SP-307 (một phần) | Chép ổ mạng / máy chủ tệp lên BlueDrive bằng dòng lệnh, giữ ngày sửa | ea650ca |
| SP-017 | Mẫu site đủ các mục đích như SharePoint: trang chủ, trang con, danh sách dựng sẵn | 466016e |
| SP-092 | Ô chọn ảnh: ảnh có sẵn, tìm ảnh trên web, tài sản của tổ chức | 9e1bf40 |
| OD-142, OD-152 | Tự nhận ra vật thể và cảnh trong ảnh, tìm ảnh theo đó | 09705e1 |
| SP-307 (một phần) | Chuyển tệp từ Google Workspace, Dropbox, Box; chưa thử với dịch vụ thật | c66c3d5 |
| OD-013 | Kho cá nhân trong app máy tính: mở, sửa, thêm tệp; không để lại gì khi khoá | e4ef76f |
| SP-307 (một phần) | Google Workspace, Dropbox, Box: giữ quyền của người và nhóm, chuyển phiên bản cũ | ac2ad34 |
| SP-307 (một phần) | Ổ mạng: giữ quyền NTFS theo bảng ghép tài khoản | e1977b7 |
| SP-307 (một phần) | Tài khoản Google cá nhân: thư mục chia sẻ cho service account; đã chạy với Google thật | 4d07dc5 |
| OD-021, SP-326 | Đóng: chỉ tiếng Anh và tiếng Việt; câu hỏi quyền trên điện thoại và dữ liệu mặc định bằng tiếng Anh | 9eb6def |
| OD-021 | Ứng dụng máy tính bằng tiếng Anh, chọn được ngôn ngữ trong Cài đặt | fcbfbe0 |
| OD-193 | Đóng: không mua ONLYOFFICE di động, dùng BlueOffice | |

Tổng còn lại sau đợt này:
- OneDrive: 188 Có, 6 Một phần, 0 Chưa.
- SharePoint: 285 Có, 3 Một phần, 1 Chưa.

## Đang dở

Không có. Cây làm việc sạch, không có thay đổi chưa commit.

## Việc tiếp theo

1. Rà các dòng "Một phần" dùng hằng ngày còn lại trong hai bảng.
2. Bỏ qua SP-130 (nhập dữ liệu thủ công cho biểu đồ) vì đã quyết định không làm (S-317).
3. Các mục "Chưa" còn lại phần lớn là việc lớn, cần chia nhỏ trước khi làm:
   - Personal Vault trong app máy tính.
   - Thông báo đẩy của app di động (cần khoá Firebase).
4. Bỏ qua OD-106 vì thuộc phần Desktop của phiên khác.

## Hạn chế đã biết

- EXIF chỉ có cho ảnh tải lên từ bản 86cb9d7 trở đi (hoặc phiên bản mới của ảnh cũ).
- Ngưỡng 50 mục của OD-178 đếm mỗi thư mục bị xoá là một mục, không đếm tệp bên trong.
- Cột Vị trí không có ô chọn điểm trên bản đồ.
- Khối Thuộc tính danh sách nối theo danh sách, không chọn khối nguồn như "dynamic data" của SharePoint.
- Thư tóm tắt tin tự động (SP-149) gửi cho người được chọn cố định, không gửi theo nhóm động.
- "Mọi người" (OD-007) chỉ tính chia sẻ thẳng cho từng người, không tính chia sẻ qua nhóm, đơn vị hay cả tổ chức.
- Kiểm tra quyền (SP-038) hiện tên cấp quyền và câu giới hạn theo dữ liệu máy chủ; câu giới hạn có liệt kê quyền chỉ dịch phần cố định.
- Ngày 2026-12-16 khoảng 04:11–04:24 UTC máy thử nghiệm không trả lời; lượt triển khai dec5eb4 bị huỷ, a367bcc triển khai lại cả hai.

## Chờ người dùng

- Chưa có quyết định nào đang chờ.
- Máy dev thiếu RAM khi nhiều stack Docker cùng chạy. Trước khi chạy lại phép thử bố cục hoặc phép thử tích hợp, cần còn ít nhất 4 GB RAM trống.

## Cách kiểm trước khi commit (đã dùng cho mọi mục trên)

- Máy chủ: `scripts/ci.ps1 -SkipIntegration -SkipWeb -SkipMobile`, kèm phép thử tích hợp theo nhóm lớp (`--filter FullyQualifiedName~…`).
- Web: `npm run lint`, `npm run build`, rồi `npx playwright test -c playwright.layout.config.ts --workers=3` (71 màn).
- Chưa chạy E2E thật qua BlueID dev cho các mục trên.

## Trạng thái 2026-12-20

Đợt 3119c63 (SP-262), fda79d9 (OD-171), 13532b9 (SP-040), f555709, 74f1740 (SP-246) đã push sau khi Hung gõ OK trong cửa sổ Drive và
triển khai xanh (gitSha 74f1740 trên bluedrive.bluestar.com.vn). SP-054 (d864e20) và SP-240 (110fb46, migration `TermGroupContributors`)
đã push sau khi Hung gõ OK lần hai. SP-054 và SP-240 triển khai xanh, máy thử nghiệm chạy gitSha 110fb46. SP-239 là 6784cac trên `main`, **chưa push** (migration
`SiteTermGroups`; push/triển khai vẫn chờ Hung gõ OK trong cửa sổ Drive). Sau khi máy khởi động lại: SP-170 commit tiếp trên `main`,
**chưa push** (migration `LibraryDraftVisibility`). 2026-12-21 Hung gõ OK: 6784cac, 7906189, 9d27389 đã push (CI/CD run 50708918020).
OD-126 phần ZIP (553cd6b) push sau khi Hung gõ OK lần nữa. OD-145 (d200727) push sau khi Hung gõ "ok, lần sau ko cần hỏi tui cứ push bình thường": từ đây phiên Drive tự push khi CI xanh
(vẫn hỏi trước việc xoá dữ liệu production, tốn tiền, DNS gốc, ghi vào M365 thật, mật khẩu/MFA). OD-199 (4070390) và OD-121 (0ce5859) đã lên, SP-327 (7242dfa) đã lên, SP-053 và OD-061 (aa898bc) đã lên, SP-181 (e02c8be) và SP-026 (7ca02e3) đã push, SP-047 (aa00dde) đã lên, SP-025 (e9d9001) đã lên, SP-049 (22cd8fb) đã lên, OD-126 (6081c85) đã lên, OD-009 và OD-011 (9b60cf2) đã lên, OD-098 và SP-271 (5ef42f9) đã lên, OD-184 (ce91cbc) và SP-256 (6dd6234) đã lên, SP-310 (1278aaf) đã push, OD-010 (3b8151c) và SP-297 commit tiếp. Việc kế tiếp là các
dòng "Một phần" còn lại (SharePoint 10, OneDrive 13), bỏ qua OD-106 và SP-130.

## Bàn giao 2026-12-28 (dừng theo lời Hung)

- Mã: `12b8ac8` là commit mã cuối, CI xanh, production chạy đúng bản này từ 01:01 ngày 28/12. Không có phần dở, không có nhánh wip, không có gì chưa push.
- Lên production sau bàn giao trước:
  - PR 87 (`8a168a6`): đổi quyền của một người chỉ ghi lại đúng dòng `principals` thay đổi (đo với 10.000 người trên máy dev: khoảng 3 giây còn khoảng 0,5 giây).
  - PR 85 (`41bb1c3`, P-DRIVE-19 đến 23): quản trị khách, tài khoản nghỉ việc, xoá vĩnh viễn site từ BlueAdmin.
  - PR 86 (`12b8ac8`, P-DRIVE-24 và 27): site của nhóm cộng tác BlueID, công tắc chặn khách (hai migration chỉ thêm cột và chỉ mục).
- Đã kiểm sau khi lên: trang chủ, API, chuyển sang BlueID, đồng bộ danh bạ, log không lỗi, migration đã áp. **Chưa thử trên production**: đăng nhập, các chức năng mới,
  `/blueadmin/v1` với token thật (phiên Admin đã thử đạt trên dev).
- Đính chính 31/12: bản trước `12b8ac8` **bỏ hẳn** nhóm cộng tác (không lưu như nhóm thường) và token delta đã đi qua, nên nhóm tạo ở BlueID trước 01:01 ngày 28/12
  không có site; 7 nhóm trong CSDL production không nói lên điều này. Sửa bằng migration `ReadGroupsAgain` (đọc lại toàn bộ nhóm một lần khi nâng cấp).
  Chưa thử với BlueID thật: đổi chủ của nhóm đã có site (chỉ có phép thử tự động).
- Chờ Hung (cùng danh sách của bàn giao 26/12 bên dưới, chưa việc nào được duyệt thêm), và thêm:
  1. "làm khảo sát" hoặc "bỏ khảo sát": P-DRIVE-25 (NPS), tắt sẵn nếu làm.
  2. P-DRIVE-26 (`releaseTrack`): làm cùng tính năng chạy thử đầu tiên của BlueDrive.
- Mở lại: đọc mục này, `git pull`, kiểm `/api/v1/system/info`.

## Bàn giao 2026-12-26 (tối)

- Mã: `fd76627` là commit mã cuối, CI xanh, production chạy đúng bản này. Không có nhánh hay phần dở nào chưa push.
- Đã làm sau khi Hung gõ "1 ok" và "3 ok" trong cửa sổ Drive:
  - Đổi khoá chủ kho tệp: sao lưu đầy đủ và phục hồi thử đạt, `rotate-master-key.sh`, mọi tệp mở được bằng khoá mới (`verify-files`), khoá cũ không mở được
    gì, sao lưu đầy đủ mới và phục hồi thử đạt.
  - Android 1.1.0 (`mobile-v1.1.0`) và Desktop 1.0.0-beta.5 (`desktop-v1.0.0-beta.5`, commit `d4c63bc`) đã phát hành; máy chủ đang phát beta.5.
- Engine đồng bộ: hai lỗi hội tụ hiếm (khoảng 1/100.000 chuỗi ngẫu nhiên) đã sửa, chuỗi lỗi giữ trong `SimulationTests`; 576.000 chuỗi sau khi sửa đều đạt.
  Phát lại một ca: `SYNC_SIM_REPLAY="seed,gamma,size"` hoặc `SYNC_SIM_REPRO="…"`.
- `fd76627`: máy đã cài bản beta trước đó không nhận được bản cập nhật (kênh stable trống, feed Linux/macOS kẹt ở beta.2), đã sửa phía máy chủ; kiểm bằng
  thư viện Velopack: beta.4 nhận beta.5 (Windows). Chưa thử cập nhật thật trên máy Linux/macOS. Máy dev cài bản thử nội bộ 1.0.10, phải cài lại bằng tay.
- Chưa thử: bấm nút Đồng bộ trên web với ứng dụng đã cài (Windows, macOS, Linux); APK ARM trên điện thoại thật; video lớn thật; thông báo đẩy của bản 1.1.0.
- Chờ Hung:
  1. Chép `deploy/.env` của máy chủ (khoá mới) và thư mục khoá ký Android ra nơi an toàn.
  2. "xoá sao lưu cũ": xoá các bản sao lưu trước lần đổi khoá và các tệp cấu hình còn khoá cũ (khuyên giữ khoảng một tuần).
  3. "bật bluesite": đặt `BLUESITE_URL`, BlueID thêm địa chỉ chuyển hướng, sửa Caddy dùng chung theo `deploy/examples/bluesite.caddy` (sao lưu, validate, reload).
  4. "xoá tệp mồ côi": khoảng 560 MB tệp cũ trong kho (tháng 11, trước BlueID, và 5/12) không dòng nào trong CSDL trỏ tới; đối chiếu lại ngay trước khi xoá.
- Còn "Một phần": OD-116, OD-172 (Apple/production), SP-130, SP-307 (bỏ qua hoặc bị chặn).
- Mở lại: đọc mục này, `git pull`, kiểm `/api/v1/system/info`.
