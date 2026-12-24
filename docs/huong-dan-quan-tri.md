# Hướng dẫn quản trị BlueDrive

Dành cho cán bộ quản trị hệ thống (vai trò **Quản trị hệ thống**). Các màn hình quản trị nằm ở nhóm menu *Quản trị* bên trái và chỉ hiển thị theo quyền.

## 1. Cơ cấu tổ chức

*Quản trị > Cơ cấu tổ chức*: đơn vị, phòng ban **lấy từ danh bạ BlueID** của tổ chức (đồng bộ khi khởi động và mỗi 15 phút, ngay khi
BlueID báo thay đổi); thêm, sửa, chuyển, xoá đơn vị ở cổng quản trị BlueID.
- **Dạng cây** và **dạng bảng**: tìm theo mã/tên (gõ có dấu hoặc không dấu), lọc trạng thái, loại, đơn vị cha; xem chi tiết đơn vị.
- **Xuất Excel / PDF / In**: theo bộ lọc hiện tại, có tiêu đề, ngày xuất, người xuất (bản in có Quốc hiệu). Tệp xuất theo ngôn ngữ giao diện của người xuất; bản tiếng Anh không có Quốc hiệu.

## 2. Người dùng, nhóm và khách (BlueID)

Người dùng, nhóm, khách mời, giấy phép và tài khoản (mật khẩu, khoá, phiên đăng nhập) là của **BlueID**; BlueDrive nhận qua đồng bộ danh
bạ và thẻ đăng nhập. Màn hình quản trị của BlueDrive chỉ xem và quyết định **vai trò BlueDrive** (nút *Mở BlueID* dẫn tới cổng quản trị).
- *Quản trị > Người dùng*: tra cứu, lọc theo đơn vị/vai trò/nhóm/trạng thái, xuất Excel/PDF/In; **Vai trò BlueDrive** của từng người.
  Người mới nhận vai trò *Chỉnh sửa* (khách: *Khách bên ngoài*); quản trị viên là người có vai trò ứng dụng **Drive.Admin** ở BlueID
  (BlueSite: **Site.Admin**) — vai trò *Quản trị hệ thống* / *Quản trị site* theo đó tự thêm hoặc gỡ.
- *Quản trị > Nhóm người dùng*: nhóm và thành viên (kể cả nhóm lồng) từ BlueID; chọn **vai trò BlueDrive** mà mọi thành viên của nhóm có.
- *Quản trị > Khách bên ngoài*: khách mời BlueID và số quyền đã được cấp; mời, tạm dừng, gỡ khách ở BlueID.
- Email chưa có trong danh bạ thì người chia sẻ gửi được **liên kết mở bằng mã** (không tạo tài khoản). Cần mức *Khách mới và khách đã có* trở lên và *Khách bên ngoài* đang bật; tên miền cho phép/chặn, nhóm được chia sẻ ra ngoài và hạn quyền của khách cũng áp dụng. Hạ mức hoặc tắt khách thì liên kết đã gửi không mở mới được nữa (trang đang mở còn dùng tối đa 4 giờ; gỡ người hoặc thu hồi liên kết thì tắt ngay). Xem ở *Báo cáo quyền → Chia sẻ ra ngoài*.
- *Cấu hình hệ thống*, nhóm **Chia sẻ** / **Khách bên ngoài**: `share.external_groups` — chỉ thành viên các nhóm liệt kê (tên nhóm, gồm nhóm lồng)
  được chia sẻ cho khách và dùng liên kết "Bất kỳ ai" (để trống = mọi người; quản trị viên cũng phải ở trong nhóm);
  `guest.access_expire_days` — quyền của khách hết hạn tối đa N ngày sau khi cấp hoặc gia hạn (0 = không bắt buộc). Đổi hai thiết đặt này không
  thu lại quyền, liên kết đã có: rà bằng báo cáo chia sẻ ra ngoài.
- *Cấu hình hệ thống*, nhóm **Chia sẻ**: *Kiểu liên kết mặc định* (chỉ người đã có quyền / mọi người trong tổ chức / bất kỳ ai) và *Quyền mặc
  định của liên kết* (xem / chỉnh sửa) — liên kết đề xuất khi người dùng bấm "Tạo liên kết"; tự hẹp lại khi mục hoặc người chia sẻ không được
  phép mức đó. Cũng sửa được ở BlueAdmin mục 9.
- *Cấu hình hệ thống*, nhóm **Lưu trữ**: tải nhiều mục thành một tệp zip tối đa `download.zip_max_files` tệp (mặc định 10 000) và
  `download.zip_max_gb` GB (mặc định 20); vượt thì người dùng được báo chọn ít mục hơn hoặc dùng BlueDrive Desktop.
- Chỗ trống dự trữ trên đĩa: tải lên bị từ chối (507, "Máy chủ sắp hết chỗ trống…") khi nhận tệp sẽ để lại ít hơn `Storage__MinFreeGb` GB
  (mặc định 5) trên ổ lưu trữ; sao lưu không chạy (báo lỗi trong lịch sử sao lưu) khi ổ sao lưu không đủ ước tính + `Backup__MinFreeGb` GB.
  Nên đặt đích sao lưu ở ổ khác hoặc bật sao chép S3.
- Người được cấp giấy phép **drive.standard** có Drive cá nhân; thu hồi giấy phép ở BlueID là mất quyền dùng BlueDrive.

## 3. Vai trò và phân quyền chức năng (#7–9, #54)
- 4 vai trò hệ thống (không xóa được): **Quản trị hệ thống**, **Chỉnh sửa**, **Phê duyệt**, **Chỉ xem** (cùng *Khách bên ngoài* cho khách mời). Mỗi tài khoản phải có ít nhất một vai trò.
- Vai trò hệ thống quyết định quyền với **tư liệu dùng chung của nhóm/đơn vị** (qua thành viên nhóm): ví dụ *Chỉ xem* thì chỉ xem, tải xuống tư liệu của nhóm dù vai trò trong nhóm là Chỉnh sửa. Vai trò **không** giới hạn *Tài liệu của tôi* (ai cũng toàn quyền trong kho riêng, chỉ giới hạn dung lượng) và **không** giới hạn quyền được chia sẻ trực tiếp trên tư liệu (tài khoản *Chỉ xem* được chia sẻ *Chỉnh sửa* thì sửa được tư liệu đó). Chi tiết: `docs/permission-matrix.md`.
- *Vai trò & phân quyền*: tạo vai trò mới (có thể sao chép quyền từ vai trò khác). Ma trận: dòng là chức năng theo phân hệ, cột là hành động (Xem, Tải lên/Thêm mới, Chỉnh sửa, Xóa, Chia sẻ, Phê duyệt, Quản trị); chọn cả dòng/cột. Mỗi lần lưu được ghi nhật ký *Đổi quyền*.
- *Bảng đối chiếu quyền*: toàn bộ chức năng × vai trò để rà soát, lọc theo phân hệ/từ khóa, xuất Excel/PDF.
- *Nhãn phân loại* (quyền *Cấu hình hệ thống*): thêm / sửa nhãn, màu, mức độ (số lớn hơn là nhạy cảm hơn) và quy tắc của nhãn. Thay đổi quy tắc áp dụng ngay cho mọi tệp mang nhãn. Không đặt các tên "Mật", "Tối mật", "Tuyệt mật" — hệ thống không phục vụ lưu trữ bí mật nhà nước.
  **Tự gắn nhãn** (chống lộ dữ liệu): trong nhãn, chọn *Loại nội dung* (số căn cước, mã số thuế, số BHXH, hộ chiếu, thẻ thanh toán, IBAN, điện thoại, email…), số giá trị khác nhau tối thiểu và/hoặc từ khoá. Tệp có chữ khớp (kể cả ảnh, PDF quét) tự nhận nhãn: tệp mới trong ít phút sau khi tải lên, tệp cũ được rà lại trong nền sau mỗi lần lưu luật. Chỉ nâng nhãn, không hạ; nhãn đã có người gỡ thì không gắn lại. Nên thử với nhãn chưa chặn gì trước, xem *Nhật ký* (*Đổi nhãn phân loại*, `automatic`) rồi mới bật chặn.
  Nhãn *Chặn chia sẻ ngoài tổ chức* có tác dụng ngay với cả quyền đã cấp: khách không mở được nữa, liên kết *Bất kỳ ai* ngừng hoạt động (gỡ nhãn thì hoạt động lại); người trong tổ chức không bị ảnh hưởng.
- *Lưu giữ & giữ pháp lý* (quyền *Lưu giữ & giữ pháp lý*): **Chính sách lưu giữ** — chọn phạm vi (Space, thư viện, nhãn, giá trị danh mục), số năm tính từ ngày tạo hoặc ngày sửa cuối và việc làm khi hết hạn (không làm gì / đưa vào *Chờ duyệt xóa* / tự chuyển vào thùng rác). Trong thời gian lưu giữ, tệp người dùng xóa vĩnh viễn được chuyển vào **Kho lưu giữ** (người dùng không thấy): *Trả về thùng rác* hoặc *Xóa vĩnh viễn* khi đã hết hạn. **Giữ pháp lý** — đặt cho một Space/Drive, một thư mục hoặc toàn bộ tệp của một người dùng, có tên và lý do; trong phạm vi giữ, không ai (kể cả quản trị, kể cả job dọn thùng rác) xóa vĩnh viễn được tệp hay phiên bản nào; *Gỡ giữ* bắt buộc ghi lý do. Space đang có chính sách lưu giữ hoặc giữ pháp lý không xóa được.
- *Nghỉ việc / chuyển đơn vị* (quyền *Người dùng – Quản trị*): chọn người nghỉ việc → xem dữ liệu, liên kết, nhóm, Space (cảnh báo đỏ nếu là chủ sở hữu duy nhất) → chọn người nhận, chọn thu hồi hay giữ liên kết → **Bàn giao và vô hiệu hóa**. Toàn bộ Drive chuyển vào thư mục "Dữ liệu từ <tên>" trong Drive người nhận, mọi chia sẻ giữ nguyên; Space người đó sở hữu chuyển cho người nhận; người đó bị vô hiệu hóa trong BlueDrive — **khoá tài khoản ở BlueID** để chặn đăng nhập (lần đăng nhập BlueID kế tiếp của tài khoản còn hiệu lực sẽ bật lại người đó). Xuất **biên bản bàn giao** Excel/PDF (tab *Biên bản đã lập*). Tab *Chuyển đơn vị*: đổi đơn vị và xem quyền mất / có thêm theo đơn vị mới.
- *Vụ việc eDiscovery* (quyền *Vụ việc eDiscovery*, mặc định chỉ Quản trị hệ thống; nên tách thành vai trò riêng cho pháp chế): tìm trong tệp của **mọi người**, kể cả thùng rác và kho lưu giữ, khi có tranh chấp hoặc điều tra. Tạo vụ việc → nhập điều kiện (từ khoá: mỗi dòng một khả năng, thêm `*` để tìm phần đầu của từ; người; Space; ngày sửa; loại tệp) → **Tìm**. **Giữ những người và Space này** chặn xoá vĩnh viễn cho tới khi đóng vụ việc. **Xuất** tạo gói ZIP: tệp gốc, `manifest.csv` (mã SHA-256 từng tệp) và `report.txt` (ai tìm gì, lúc nào, SHA-256 của danh sách); chỉ người yêu cầu tải được, sau 7 ngày gói tự xoá. Tệp bị báo mã độc hoặc không đọc được vẫn có dòng trong danh sách nhưng không nằm trong gói. Mọi lần tìm, giữ, xuất đều ghi *Nhật ký*.
- *Truy cập khẩn cấp* (quyền *Truy cập khẩn cấp*): quản trị không tự xem được nội dung của người khác. Khi cần (sự cố, yêu cầu pháp lý), chọn Drive/Space, thời hạn (tối đa 24 giờ) và lý do; quyền tự hết hạn, *Kết thúc ngay* được. Mọi lượt được ghi nhật ký mức cao và báo cho chủ Drive / Quản lý Space, trừ chế độ *Điều tra* (cần quyền *Điều tra*).
- *Báo cáo quyền truy cập* (quyền *Báo cáo quyền truy cập*; Quản lý Space mở được cho Space của mình): chọn loại báo cáo — *Kiểm tra quyền* (tư liệu + người dùng hoặc nhóm: quyền hiệu lực và vì sao), *Người này truy cập được gì?*, *Chia sẻ ra ngoài*, *Liên kết*, *Quyền riêng*, *Sắp / đã hết hạn* — lọc theo Space, **Xem báo cáo**, rồi *Xuất Excel / PDF*. Phần **Thao tác hàng loạt**: thu hồi mọi liên kết "Bất kỳ ai" (một Space hoặc toàn hệ thống), gỡ toàn bộ quyền đã cấp cho một người dùng / khách, xóa khách không đăng nhập N ngày. Mọi thao tác được ghi nhật ký.

## 4. Danh mục dùng chung (#10)
Loại danh mục (loại sản phẩm truyền thông, chủ đề, chiến dịch, đối tượng, nguồn, năm...) và các mục (phân cấp, thứ tự, bật/tắt). Danh mục dùng làm thuộc tính gắn cho tư liệu và bộ lọc tìm kiếm. Nhập/xuất Excel (cột: Mã, Tên, Mã mục cha, Thứ tự, Trạng thái).

## 5. Giám sát (#11–15)
- **Nhật ký hoạt động**: mọi thao tác đăng nhập/đăng xuất/đăng nhập sai, tải lên/xuống, xem, sửa, chia sẻ, hủy chia sẻ, đổi tên, di chuyển, sao chép, xóa, khôi phục, xóa vĩnh viễn, đổi quyền, đổi cấu hình. Lọc theo người dùng, đơn vị, thời gian, hành động, loại tài nguyên, tên tư liệu, IP; xem chi tiết JSON. Nút *Kiểm tra toàn vẹn nhật ký* xác minh chuỗi băm (phát hiện sửa đổi trái phép). Nhật ký không thể sửa/xóa.
- **Thống kê dung lượng**: theo tài khoản, đơn vị (cộng dồn đơn vị con), nhóm tài nguyên; tô màu khi ≥ 80% (cam) và ≥ 100% (đỏ).
- **Cảnh báo**: đăng nhập sai nhiều lần (một tài khoản sai liên tiếp → khóa tạm tài khoản; một địa chỉ IP sai nhiều lần trên nhiều tài khoản → chặn tạm địa chỉ đó, ngưỡng và thời gian đặt ở *Cấu hình → Đăng nhập & phiên*), dung lượng vượt ngưỡng/hạn mức, tải xuống bất thường (ngưỡng tệp/giờ cấu hình được), sao lưu thất bại, phát hiện mã độc. Cảnh báo hiển thị ở chuông thông báo (thời gian thực), gửi email cho quản trị (nếu cấu hình SMTP). Chọn và bấm *Xác nhận đã xử lý*.
- **Sự cố an toàn thông tin** (HSMT 3.4, quyền `incident.view/upload/edit/admin`): ở trang *Cảnh báo* bấm *Lập hồ sơ sự cố* để mở hồ sơ điền sẵn từ cảnh báo (cảnh báo được đánh dấu đã xử lý và hiện mã hồ sơ `SC-…`), hoặc tạo trực tiếp ở *Quản trị > Sự cố an toàn thông tin*. Trong hồ sơ: cập nhật trạng thái (Mới phát hiện → Đang điều tra → Đang ngăn chặn → Đang khắc phục → Đã khắc phục → Đã đóng), nguyên nhân, các bên phối hợp, biện pháp khắc phục, kết luận; dòng thời gian ghi mọi thay đổi. Chỉ `incident.admin` giao người xử lý, đóng và sửa hồ sơ đã đóng. Xuất hồ sơ PDF/Excel, xuất sổ theo dõi theo bộ lọc. Quy trình chi tiết, mức độ, thời hạn báo cáo cơ quan chức năng: `docs/quy-trinh-ung-pho-su-co.md`.
- **Báo cáo**: các nút Xuất Excel/PDF chạy nền; hệ thống báo "Đang xử lý báo cáo..." và gửi thông báo khi xong; tải tại *Báo cáo của tôi*.

## 6. Phiên đăng nhập

Phiên đăng nhập là của BlueID: xem và thu hồi ở cổng quản trị BlueID (khoá tài khoản ở BlueID đăng xuất người đó khỏi BlueDrive trong
vài giây). Bảng điều khiển quản trị của BlueDrive hiện số **người đang hoạt động** (30 phút).

## 6a. Thiết bị đồng bộ (BlueDrive Desktop)

- **Quản trị → Thiết bị đồng bộ** (`/admin/devices`, quyền `device.view` / `device.admin`): danh sách mọi máy tính cài BlueDrive
  Desktop (người dùng, hệ điều hành, phiên bản, lần hoạt động cuối, IP). **Thu hồi** để đăng xuất và dừng đồng bộ trên máy;
  **Xóa dữ liệu từ xa** khi máy bị mất (ứng dụng xóa thư mục đồng bộ và thông tin đăng nhập ở lần kết nối tới).
- Người dùng tự quản lý máy của mình tại **Thiết bị đã kết nối** (menu tài khoản, `/devices`).
- Chính sách ở **Cấu hình hệ thống → Đồng bộ máy tính**: bật/tắt, chỉ cho phép một số vai trò/đơn vị, kích thước tệp tối đa,
  đuôi tệp không đồng bộ, nhóm bắt buộc chỉ trực tuyến, phiên bản ứng dụng tối thiểu, thời hạn đăng nhập thiết bị.

### Chuyển dữ liệu từ ổ mạng / máy chủ tệp
Dùng `bluedrive-sync.exe` (cài cùng BlueDrive Desktop) trên một máy Windows đọc được ổ mạng đó. Thoát BlueDrive Desktop trước khi chạy.

```powershell
bluedrive-sync login https://bluedrive.bluestar.com.vn                                   # một lần, đăng nhập trong trình duyệt
bluedrive-sync import "\\maychu\KeToan" --to "Phòng Kế toán/Lưu trữ" --scan --report kiem-tra.csv   # chỉ kiểm tra
bluedrive-sync import "\\maychu\KeToan" --to "Phòng Kế toán/Lưu trữ" --report ket-qua.csv           # chép thật
```

- `--to`: tên Space (hoặc Drive cá nhân) rồi tới thư mục; thư mục chưa có thì được tạo. Người chạy cần quyền thêm tệp ở đó.
- `--scan` nêu trước: loại tệp bị chặn, tệp quá lớn, tệp không đọc được, thiếu dung lượng.
- Chạy lại cùng lệnh để làm tiếp hoặc chép phần mới: tệp đã có thì không gửi lại, tệp đã sửa ở nguồn thành phiên bản mới, tệp đã sửa trên BlueDrive thì giữ nguyên.
- Ngày sửa của tệp được giữ. Vì vậy chính sách lưu giữ tính theo ngày tạo áp dụng ngay cho tệp cũ: kiểm chính sách của nơi đến trước khi chép.
- **Quyền của thư mục (NTFS)** chỉ được chuyển khi có `--permissions` (xem dưới). Không có thì mọi thứ theo quyền của nơi đến, kể cả thư mục vốn kín ở ổ mạng. Tệp tạm, tệp hệ thống và liên kết (symlink) bị bỏ qua.

#### Giữ quyền của ổ mạng
```powershell
bluedrive-sync import "\\maychu\KeToan" --to "Phòng Kế toán/Lưu trữ" --scan --permissions nguoi.csv --report kiem-tra.csv
# mở nguoi.csv bằng Excel, điền cột thứ hai: email của người, hoặc tên nhóm trong BlueDrive
bluedrive-sync import "\\maychu\KeToan" --to "Phòng Kế toán/Lưu trữ" --permissions nguoi.csv --report ket-qua.csv
```
- Người chạy phải là chủ sở hữu của Space, và máy phải là Windows. Ô để trống nghĩa là tài khoản đó không được cấp quyền; báo cáo nêu tên ở dòng *Quyền riêng*.
- Chỉ mục có quyền khác thư mục cha mới được đặt quyền. Thư mục mà ai đó ở ngoài không vào được thì ở BlueDrive cũng ngừng kế thừa, chỉ còn chủ Space và những người đã ghép.
- Quyền của chính thư mục nguồn không được chuyển: đặt thành viên của Space trước. Quyền *từ chối* (Deny) được hiểu là không cấp quyền.
- Mỗi mục đặt quyền một lần, lúc được tạo. Sửa quyền trong BlueDrive rồi chạy lại thì không bị ghi đè. Không gửi thông báo cho ai.
- Không đặt được quyền của một thư mục thì những gì ở trong không được chép, để không lộ ra; sửa nguyên nhân rồi chạy lại.

### Chuyển dữ liệu từ Google Workspace, Dropbox, Box
*Quản trị > Chuyển dữ liệu*: tạo kết nối, chọn người và ổ chung, **Chạy thử**, rồi **Chuyển**. Chạy lại chỉ lấy tệp mới hoặc đã đổi. BlueDrive chỉ đọc ở nguồn. Quyền của người
và nhóm có trong BlueDrive được giữ, phiên bản cũ chuyển theo số bạn chọn; liên kết chia sẻ và bình luận không chuyển. Chuẩn bị ở từng dịch vụ và các giới hạn: `docs/chuyen-tu-dam-may-khac.md`. Tính năng chưa được chạy với dịch vụ thật: hãy chuyển một người trước.

## 7. Nhóm tài nguyên và dung lượng (#57–60)
- *Quản trị > Nhóm tài nguyên*: danh sách tất cả nhóm, mức sử dụng; đặt hạn mức nhóm; khóa/mở khóa (khóa = chỉ xem, không ghi).
- *Cấu hình dung lượng cá nhân*: đặt dung lượng cho người dùng cụ thể, cả đơn vị (có/không gồm đơn vị con) hoặc theo vai trò; tích *Đặt làm dung lượng mặc định* để người dùng mới của đơn vị / vai trò đó nhận mức này (vai trò ưu tiên hơn đơn vị, rồi đến mặc định ở *Cấu hình hệ thống*).
- **Kho cá nhân** của người dùng không hiện trong danh sách và không mở được bằng truy cập khẩn cấp; dung lượng tính vào Drive của người đó. Chính sách lưu giữ vẫn áp dụng và vụ việc eDiscovery vẫn tìm, giữ, xuất được tệp trong kho. Khi bàn giao người nghỉ việc, nội dung kho được chuyển cùng Drive, vào thư mục con *Kho cá nhân*. Nhật ký ghi mỗi lần mở và khoá.
- Dung lượng 3 tầng: **toàn hệ thống** (*Cấu hình hệ thống → Dung lượng toàn hệ thống*, 0 = không giới hạn) → **Space** → **Drive của từng người**. Cảnh báo ở 80% (cấu hình được), 90% và 100% cho chủ Drive / chủ Space (thông báo) và quản trị (cảnh báo bất thường). Khi đầy: không tải lên, không tạo phiên bản mới (trình soạn thảo trực tuyến mở chế độ chỉ xem), vẫn xem và tải xuống được. Người dùng và Quản lý Space dọn chỗ ở trang **Bộ nhớ** (*Xóa phiên bản cũ*).
- Dung lượng chỉ được trả lại khi tệp bị **xóa vĩnh viễn** (cả hai tầng thùng rác tính vào dung lượng của Drive/Space). Thùng rác 2 tầng tự xóa vĩnh viễn sau 93 ngày kể từ lúc xóa (cấu hình được; Space có thể đặt riêng), trừ mục đang lưu giữ hoặc giữ pháp lý. Quản trị (quyền *Quản trị nhóm tài nguyên*) xem và khôi phục được thùng rác tầng 2 của mọi Space.

## 8. Cấu hình hệ thống
**Giới hạn theo mạng** (nhóm *Đăng nhập & phiên*, `access.allowed_networks`): liệt kê địa chỉ IP công cộng hoặc dải CIDR của tổ chức; người ở ngoài không mở được
gì, kể cả liên kết công khai; ứng dụng desktop tạm dừng và tự chạy tiếp khi về đúng mạng. Danh sách phải có địa chỉ bạn đang dùng. Lỡ tự khoá (đổi đường truyền):
đặt `NETWORK_LOCATION_DISABLED=true` trong `deploy/.env`, `docker compose up -d`, sửa danh sách rồi đặt lại `false`. Địa chỉ người dùng chỉ đúng khi
`TRUSTED_PROXIES` khai đủ proxy phía trước. Đăng nhập ở BlueID không bị giới hạn này.

**Thiết bị không phải của tổ chức** (nhóm *Đăng nhập & phiên*, `access.unmanaged_devices`): *Truy cập đầy đủ*; *Chỉ trên web* (xem và sửa trong trình duyệt, không tải
xuống, in hay sao chép; ứng dụng desktop tạm dừng, ứng dụng di động không vào được); *Chặn*. Từng site đặt chặt hơn được ở *Quản trị site → chọn site*. Ở mức của site,
ứng dụng desktop vẫn giữ các tệp đã có trên máy nhưng không tải thêm.
Trước hết phải bật kiểm tra thiết bị ở BlueID (chứng chỉ do CA của tổ chức cấp cho máy); chưa bật thì không đặt được, và mức *Chặn* chỉ đặt được khi bạn đang dùng thiết
bị của tổ chức. Thiết bị không rõ được coi như không phải của tổ chức. Kết quả kiểm có hạn 7 ngày: quá hạn, người dùng bấm *Kiểm tra lại thiết bị này* hoặc đăng nhập
lại. Liên kết cho bất kỳ ai không bị giới hạn. Lỡ tự khoá: `UNMANAGED_DEVICES_DISABLED=true` trong `deploy/.env`, `docker compose up -d`, sửa cấu hình rồi đặt lại `false`.

Định dạng tệp cho phép mặc định gồm cả tệp Office có macro (`.docm`, `.xlsm`, `.pptm`, giống SharePoint): chúng được lưu và đồng bộ, trên web chỉ xem (macro không chạy); nên bật quét mã độc ClamAV (`CLAMAV_ENABLED=true` trong `deploy/.env`). Tệp thực thi / kịch bản luôn bị chặn. Chính sách mật khẩu, ngưỡng khóa tài khoản, thời gian tự đăng xuất, dung lượng mặc định, ngưỡng cảnh báo dung lượng, thời gian giữ thùng rác, kích thước tải lên tối đa, định dạng cho phép, ngưỡng tải xuống bất thường, tên đơn vị/phần mềm/logo, dòng cơ quan chủ quản và Quốc hiệu trên bản in. Mọi thay đổi được ghi *Nhật ký thay đổi hệ thống* và nhật ký *Đổi cấu hình*.

### 8a. Giới hạn của các thành phần nguồn mở đi kèm
- **ONLYOFFICE Document Server bản Community** (image `onlyoffice/documentserver`) cho phép tối đa **20 kết nối soạn thảo/xem đồng thời** trên toàn hệ thống (mỗi cửa sổ tài liệu đang mở là một kết nối, kể cả xem trên app mobile và liên kết công khai). Vượt giới hạn, trình soạn thảo hiện cảnh báo của ONLYOFFICE (theo bản dịch có sẵn của ONLYOFFICE) và mở tài liệu ở chế độ chỉ xem hoặc từ chối mở; giao diện BlueDrive hiện thêm thông báo "Trình soạn thảo báo lỗi" kèm hướng dẫn. Các chức năng khác (duyệt, tải lên/xuống, xem ảnh/video/PDF qua trình xem riêng) không bị ảnh hưởng.
  - Ước lượng: với khoảng 100 người dùng đồng thời, thường chỉ một phần nhỏ mở Office cùng lúc; nếu thường xuyên có trên 20 người soạn thảo, cần mua giấy phép ONLYOFFICE Docs Enterprise (theo số kết nối) hoặc chuyển sang bản Developer, rồi thay image trong `deploy/docker-compose.yml` — không phải sửa mã BlueDrive.
  - Theo dõi: `docker compose logs onlyoffice | grep -i "connection"`; người dùng nên đóng tab tài liệu không còn dùng.
- **Nhận dạng chữ trong ảnh và PDF quét**: Worker đọc từng ảnh một (khoảng 1–4 giây mỗi ảnh hoặc trang, ưu tiên thấp nhất), nên sau khi nâng cấp, kho có nhiều ảnh cần vài giờ tới vài ngày mới tìm được hết theo chữ. Tắt: `OCR_ENABLED=false` trong `deploy/.env`.
- **Nhận ra vật thể và cảnh trong ảnh**: Worker xem ảnh thu nhỏ của từng ảnh (khoảng 1 giây mỗi ảnh, chung hàng đợi ưu tiên thấp với nhận dạng chữ, chạy 5 phút một lần), ảnh cũ cũng được xem dần sau khi nâng cấp. Mô hình nằm sẵn trong image Worker, chạy trên CPU và chiếm khoảng 230 MB RAM khi làm việc; ảnh không gửi ra ngoài. Tắt: `PICTURE_LABELS_ENABLED=false` trong `deploy/.env` (nhãn đã có vẫn còn).
- **ClamAV**: tệp lớn hơn `CLAMAV_MAX_SCAN_MB` (mặc định 200 MB) không được quét, hiển thị "Bỏ qua quét (tệp quá lớn)" và tải được kèm cảnh báo. Tăng giới hạn thì clamd cần thêm RAM (khoảng 2–3 lần kích thước tệp). Khi ClamAV lỗi liên tục, tệp chuyển sang "Không quét được" sau 3 lần thử và hệ thống tạo cảnh báo *Không quét được mã độc*.
- **Trình soạn BlueOffice.** Khi máy chủ đã nối BlueOffice (`WOPI_DISCOVERY_URL`, xem hướng dẫn cài đặt), Cài đặt → nhóm Lưu trữ có công tắc mở tệp Office bằng BlueOffice, **mặc định tắt**.
  Bật thì những loại tệp BlueOffice mở được sẽ mở bằng nó; tệp có watermark, và mọi tệp khi BlueOffice không trả lời, vẫn dùng ONLYOFFICE. Một tệp chỉ sửa ở một trình soạn: người mở bằng trình soạn
  kia chỉ xem được cho tới khi bên đang sửa đóng tệp.

### 8b. Thông báo đẩy tới ứng dụng điện thoại

Mặc định tắt: người dùng vẫn thấy thông báo ở nút chuông khi mở ứng dụng. Muốn điện thoại hiện thông báo cả khi không mở ứng dụng:

1. **Android**: tạo dự án ở Firebase, thêm ứng dụng Android `vn.bluestar.bluedrive`. Tải `google-services.json`, đặt vào thư mục `mobile/` rồi dựng lại APK. Ở *Project settings › Service
   accounts*, tạo khoá (tệp JSON), đặt vào `deploy/push/` trên máy chủ và ghi `PUSH_FCM_KEY_FILE=/app/push/<tên tệp>` trong `.env`.
2. **iPhone, iPad**: ở Apple Developer, bật *Push Notifications* cho `vn.bluestar.bluedrive`, tạo khoá APNs (tệp `.p8`), đặt vào `deploy/push/`, ghi `PUSH_APNS_KEY_FILE`,
   `PUSH_APNS_KEY_ID`, `PUSH_APNS_TEAM_ID`.
3. Khởi động lại `api` và `worker`. Container chạy bằng người dùng không phải root nên phải đọc được các tệp khoá.

Nội dung thông báo (tên người, tên tệp) đi qua Google hoặc Apple và có thể hiện trên màn hình khoá; người dùng tắt được trong cài đặt của điện thoại. Điện thoại ngừng nhận khi người đó đăng xuất,
khi phiên bị thu hồi ở BlueID, hoặc khi không mở ứng dụng trong 60 ngày.

## 9. Sao lưu và phục hồi
*Quản trị > Sao lưu*.
- **Lịch tự động**: hằng ngày theo giờ, hằng tuần, hoặc cron tùy chỉnh; số bản giữ lại; ngày sao lưu đầy đủ trong tuần (các ngày khác sao lưu tăng dần); tùy chọn sao chép lên S3.
- **Sao lưu ngay**: tạo bản sao lưu đột xuất (tùy chọn đầy đủ).
- Mỗi bản gồm: `db.dump` (toàn bộ dữ liệu thuộc tính, pg_dump), `files.tar` (tệp số hóa đã mã hóa, lấy từ ổ đĩa máy chủ hoặc từ bucket S3 nếu `STORAGE_PROVIDER=s3`), `manifest.json` (checksum SHA-256). Tải xuống từng phần trên màn hình.
- **Sao chép lên S3** (bật trên màn hình hoặc `BACKUP_S3_ENABLED=true` trong `deploy/.env`): mỗi bản sao lưu được chép vào `backups/<thư mục bản sao lưu>/` trong bucket cấu hình ở `S3_*`, nên vẫn phục hồi được khi mất cả máy chủ. Chính sách giữ N bản áp dụng cho cả bản trên máy chủ và bản trên S3.
- Sao lưu thất bại → cảnh báo và email.
- **Phục hồi** (trên máy chủ):
  ```powershell
  pwsh -File scripts/restore.ps1 <mã-bản-sao-lưu>     # hoặc ./scripts/restore.sh <mã>
  ```
  Script kiểm tra checksum cả chuỗi (bản đầy đủ + tăng dần), dừng API/Worker, phục hồi CSDL và tệp (vào ổ đĩa hoặc ghi lại vào bucket S3) rồi khởi động lại. Bản nào trong chuỗi không còn trên máy chủ sẽ tự tải về từ bản sao trên S3 (máy chủ mới: cài đặt, khai báo cùng `S3_*` rồi chạy lệnh trên với mã bản sao lưu). Lưu ý: cần cùng `STORAGE_MASTER_KEY` với lúc sao lưu.
- Sao lưu từ dòng lệnh: `pwsh -File scripts/backup-now.ps1 [-Full]`.
- **Diễn tập phục hồi** (không ghi đè, chạy định kỳ được): `./scripts/restore-drill.sh [<thư mục bản sao lưu>]` (Linux) phục hồi bản mới nhất vào một container
  PostgreSQL tạm rồi so với CSDL đang chạy: checksum, số dòng, chỉ mục, migration, chuỗi audit, các tệp mà CSDL trỏ tới. In `PASS`/`FAIL` từng mục, xoá container khi xong.

## 10. Hỗ trợ người dùng, sự cố (SLA)
- Người dùng gửi yêu cầu qua nút *Hỗ trợ* (mức độ Khẩn cấp / Không khẩn cấp, mô tả, ảnh chụp).
- *Quản trị > Hỗ trợ & sự cố*: giao người xử lý, cập nhật trạng thái, ghi chú, kết quả. Hạn xử lý tự tính: **khẩn cấp 4 giờ, không khẩn cấp 24 giờ**; yêu cầu quá hạn tô đỏ. Báo cáo SLA xuất Excel/PDF.

## 11. Nhật ký thay đổi và trạng thái hệ thống
- *Nhật ký thay đổi hệ thống*: phiên bản đang chạy (kèm mã commit), lịch sử triển khai/nâng cấp (tự ghi), thay đổi cấu hình (tự ghi), thêm ghi nhận thủ công.
- **Chống trùng khối** (`STORAGE_DEDUP`, mặc định bật, cần `STORAGE_ENCRYPT_AT_REST=true`): mỗi phiên bản tệp được cắt thành khối theo nội dung;
  khối giống nhau trong cùng tổ chức chỉ lưu một lần (một tệp tải lên hai lần, các phiên bản chỉ khác một đoạn). Khối được mã hóa bằng khóa
  suy ra từ khóa của tổ chức — hai tổ chức không bao giờ dùng chung khối. Job đêm `storage-chunk-collect` xóa khối không còn tệp nào dùng
  sau 24 giờ; `storage-dedup-convert` chuyển dần (20 GB/đêm) các phiên bản lưu nguyên khối từ trước sang lưu theo khối. Hạn mức vẫn tính
  theo kích thước tệp (như Google Drive), không theo dung lượng thật sau khi bỏ trùng. Sao lưu/phục hồi không đổi (khối là tệp trong kho).
- *Trạng thái hệ thống*: CSDL, kho lưu trữ, ONLYOFFICE, ClamAV, dịch vụ xử lý nền, dung lượng đĩa, bản sao lưu gần nhất, số job chờ/lỗi.
- Khi thêm ghi nhận thủ công, chọn *Thông báo cho người dùng* và số ngày hiển thị (1–90) để đăng ngay nội dung thay đổi thành thông báo hệ thống.
- *Thông báo hệ thống* (quyền `announcement.view/edit`): tiêu đề, nội dung, loại (Thông tin / Lưu ý / Bảo trì), bật/tắt, thời gian hiệu lực (để trống = ngay lập tức / không hết hạn). Thông báo đang hiệu lực hiện ở đầu mọi trang cho mọi người dùng, cập nhật thời gian thực; người dùng ẩn được, sửa thông báo thì hiện lại. Dùng để báo trước lịch bảo trì, nâng cấp hoặc sự cố đang xử lý.

## 12. Bàn giao và xóa dữ liệu
- *Xuất toàn bộ dữ liệu*: gói ZIP gồm tệp gốc đã giải mã theo cây thư mục, `metadata.json`, `metadata.csv`, `audit-logs.csv`, `README.md` (xem `docs/data-export-format.md`). Gói giữ trên máy chủ 7 ngày rồi tự xoá.
- Kết thúc hợp đồng: `pwsh -File scripts/secure-wipe.ps1` (hoặc `./scripts/secure-wipe.sh`) → biên bản xóa dữ liệu có mã băm.
  - Nếu dùng S3 (`S3_BUCKET` trong `deploy/.env`), script xóa mọi đối tượng trong bucket (tệp số hóa và bản sao lưu `backups/`) trước khi dừng dịch vụ; biên bản ghi số đối tượng, dung lượng đã xóa và số còn lại (khác 0 → kết quả *CHƯA HOÀN TẤT*).
  - Bucket bật versioning hoặc object lock: các phiên bản cũ không bị xóa qua API thường, phải xóa thêm (hoặc xóa cả bucket) trên giao diện nhà cung cấp S3 và ghi vào biên bản.
  - Bản sao lưu đã tải xuống máy khác (từ màn hình Sao lưu) phải được hủy riêng; khóa chủ trong `deploy/.env` bị hủy nên các bản đó cũng không còn giải mã được tệp.

## 13. Xử lý sự cố thường gặp
| Hiện tượng | Kiểm tra |
|---|---|
| Không mở được tài liệu Office | *Trạng thái hệ thống* → ONLYOFFICE; `docker compose logs onlyoffice`; `ONLYOFFICE_JWT_SECRET` ≥ 32 ký tự và giống nhau ở api/onlyoffice |
| Office báo vượt số kết nối / chỉ mở được chế độ xem | Bản Community giới hạn 20 kết nối đồng thời (mục 8a); đóng bớt tài liệu hoặc nâng cấp giấy phép ONLYOFFICE |
| Tệp "Đang chờ quét" lâu | `docker compose ps clamav worker`; xem *Cảnh báo* → *Không quét được mã độc* |
| Không có ảnh thu nhỏ | Worker đang chạy (`docker compose ps worker`), xem `docker compose logs worker` |
| Không gửi được email | Biến `SMTP_*` trong `.env`; log API có dòng "Chưa cấu hình SMTP" |
| Hết dung lượng đĩa | *Trạng thái hệ thống*; giảm số bản sao lưu giữ lại, dọn thùng rác |
| Người dùng bị khóa do sai mật khẩu | Tự mở sau 15 phút hoặc quản trị *Mở khóa* |

## 14. BlueSite (giấy phép `site.*`)

*Site → Trung tâm quản trị site* (quyền `site.admin`) và *Quản trị > Cấu hình hệ thống*, nhóm **BlueSite**.

- **Chính sách** (Cấu hình hệ thống): bật BlueSite, nhóm có giấy phép, ai được tạo site (`everyone` / `approval` / `admins`), mẫu, dung lượng
  và múi giờ mặc định, miền được nhúng, bình luận trang, ghi tên người xem (tắt = chỉ đếm lượt xem), số tháng không hoạt động
  (`bluesite.inactive_months`, 0 = tắt) và cách xử lý (`notify` hoặc `read_only` sau 30 ngày không phản hồi). Chia sẻ ngoài của tổ chức ở nhóm **Chia sẻ**.
- **Tìm ảnh trên web** (Cấu hình hệ thống, mặc định tắt): bật thì người soạn trang tìm được ảnh phạm vi công cộng của Wikimedia Commons. Từ khoá họ gõ được máy chủ gửi tới
  Wikimedia (không kèm tên người dùng hay tổ chức); máy chủ cần ra được `commons.wikimedia.org`, `thumb.wikimedia.org` và `upload.wikimedia.org`.
- **Site đang hoạt động**: lọc (đang hoạt động, bị khoá, không có chủ, không hoạt động, đã xoá), tìm không dấu, sắp xếp theo dung lượng/hoạt động,
  **Xuất** Excel. Bấm tên site: đổi chủ sở hữu (chủ cũ thành người sửa), hạn mức, chia sẻ ngoài (chỉ chặt hơn mức tổ chức), khoá chỉ đọc / không
  truy cập, xoá / khôi phục (93 ngày) hoặc **Xoá vĩnh viễn** site đã xoá (không khôi phục được, địa chỉ được giải phóng), mở **nhật ký kiểm toán** của site. Site không có chủ hiện người được gợi ý thay.
- **Vòng đời** (chạy 01:45 hằng ngày): site không còn chủ → báo quản trị viên; site không hoạt động → báo chủ, rồi chuyển chỉ đọc nếu chính sách là
  `read_only`. Đợt rà soát quyền quá hạn → báo quản trị viên.
- **Báo cáo quản trị dữ liệu**: site chia sẻ ra ngoài nhiều, liên kết "Bất kỳ ai" đang mở (không hết hạn xếp trước), site nhiều quyền riêng,
  nội dung có nhãn nhạy cảm. Chọn site ở bảng *Site đang hoạt động* → **Gửi rà soát quyền** (chọn số ngày); theo dõi ở tab *Rà soát quyền truy cập*.
- **Tài sản của tổ chức**: đăng ký tối đa 30 thư viện (ảnh, mẫu tài liệu, phông); người dùng thấy tệp theo quyền của thư viện.
- **Khối tuỳ chỉnh**: tải gói (`.json` có `manifest` và `html`), xem phạm vi API khai báo rồi **Duyệt**; **Tắt** để dừng ngay mọi khối đang chạy.
  Gói chạy cách ly trong khung không có quyền gì ngoài thẻ 10 phút mang đúng phạm vi đã duyệt (`docs/bluesite-api.md`).
- **Hub, trang chủ tổ chức, điều hướng toàn cục, site tin tức chính thức, chủ đề, mẫu site, kiểu nội dung, kho thuật ngữ, cấu hình tìm kiếm**
  (đánh dấu theo từ khoá, dọc, lập lại chỉ mục): các nút trên trang *Site* và trong *Cài đặt site* của từng site.
- **Kho thuật ngữ, vai trò**: quản trị site tạo nhóm thuật ngữ và chọn *Người quản lý nhóm*; người quản lý sửa tên, mô tả và chọn *Người đóng góp*;
  người đóng góp tạo, sửa tập và thuật ngữ của nhóm nhưng không sửa nhóm.
  Từ gõ vào các cột *Thẻ* tự gom vào tập *Keywords* của nhóm *System*: đổi tên một từ ở đó thì lần nhập sau dùng tên mới, *Không dùng nữa* thì từ đó thôi được gợi ý.
- **Điều hướng từ kho thuật ngữ**: đặt *Liên kết điều hướng* cho từng thuật ngữ, rồi ở *Cài đặt site* › *Điều hướng* chọn *Từ tập thuật ngữ*. Nhiều site dùng
  chung một tập thì sửa tập một lần là menu của mọi site đổi theo.
  Mỗi site có thể có một nhóm riêng (*Cài đặt site* › *Kho thuật ngữ*, do chủ site tạo và quản lý): chỉ site đó thấy và dùng các tập của nhóm.
- **Việc nền** (Worker): chỉ mục tìm kiếm dựng lại 02:30, số liệu phân tích tính lại 01:15 (3 ngày gần nhất, từ dữ liệu gốc; quản trị có thể tính lại
  N ngày bằng `POST /api/v1/sites/analytics/recompute?days=N`), đồng bộ kiểu nội dung 5 phút, quy tắc ngày của danh sách mỗi giờ, webhook gửi lại 3 lần.
