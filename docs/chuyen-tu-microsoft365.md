# Chuyển dữ liệu từ Microsoft 365 (SharePoint Online, OneDrive) sang BlueDrive / BlueSite

Đặc tả của S-X07 (`docs/doi-chieu-sharepoint.md`). Yêu cầu của chủ sản phẩm (07/12/2026), chuyển qua phiên tổng hợp. Mọi điều về Graph dưới
đây lấy từ tài liệu chính thức trên learn.microsoft.com, đọc ngày 07/12/2026 (danh sách nguồn ở mục 11). Chưa có tenant để gọi thử: các
điểm tài liệu mâu thuẫn được đánh dấu **[kiểm thật]**, kiểm ở Việc 1.

## 1. Mục tiêu và giới hạn

- Quản trị BlueSite (`site.admin`) của một tenant BlueDrive chuyển nội dung của **tenant Microsoft 365 của chính họ**: OneDrive của từng
  người → "Drive của tôi"; site SharePoint → site BlueSite.
- **Chỉ đọc** ở phía Microsoft: không bao giờ ghi, xoá, chia sẻ gì trong Microsoft 365.
- **Chỉ Microsoft Graph** (REST, v1.0; beta không dùng). Không SharePoint REST/CSOM, không PnP, không thư viện đóng của Microsoft. Gọi Graph
  bằng `HttpClient` của .NET; lấy thẻ bằng OAuth 2.0 client credentials tự viết (một POST tới `login.microsoftonline.com/{tenant}/oauth2/v2.0/token`)
  — không cần MSAL. QuickXorHash tự cài theo mô tả công khai của Microsoft.
- Không tạo người: người nguồn ghép với người BlueID theo UPN/email; không ghép được thì báo (mục 4.1).

## 2. Ứng dụng Entra của khách và quyền

Khách tự đăng ký một ứng dụng trong Entra ID của họ (hướng dẫn từng bước: mục 10) và nhập vào BlueDrive: Directory (tenant) ID, Application
(client) ID, rồi chọn cách đăng nhập: **chứng chỉ** (nên dùng — BlueDrive tạo, khách chỉ tải tệp `.cer` lên ứng dụng) hoặc client secret.

| Mục đích | Quyền ứng dụng | Ghi chú |
|---|---|---|
| Site được chỉ định | `Sites.Selected` + gán vai trò `read` cho từng site (`POST /sites/{id}/permissions`, người gán cần `Sites.FullControl.All`, thường là quản trị SharePoint dùng Graph Explorer) | Ưu tiên. Phủ thư viện, danh sách, mục, trang của site đó theo kế thừa |
| Quyền riêng của mục/tệp | vai trò `fullcontrol` thay cho `read` trên site được chọn | Graph chỉ trả quyền của người khác cho người gọi "có quyền tạo quyền" (mục 7.1). BlueDrive vẫn chỉ gọi GET |
| Liệt kê mọi site để chọn | `Sites.Read.All` (tuỳ chọn) | `getAllSites` không ghi nhận `Sites.Selected`. Không có thì khách dán URL site |
| OneDrive | `Files.Read.All` | Tài liệu không nói `Sites.Selected` có áp cho OneDrive cá nhân |
| Ghép người, liệt kê OneDrive | `User.Read.All` | |

- Client secret mã hoá khi lưu bằng `ISensitiveDataProtector` (Data Protection, khoá trong CSDL). Không bao giờ trả lại cho trình duyệt (chỉ
  "đã có, hết hạn ngày …"). Có nút **Xoá thông tin kết nối**: xoá secret và thẻ đang đệm; lượt chuyển cũ vẫn xem báo cáo được.
- Thẻ truy cập chỉ giữ trong bộ nhớ của tiến trình (hết hạn ~1 giờ, xin lại khi cần).
- Client secret là đủ cho thẻ ứng dụng của Graph (chỉ SharePoint REST mới bắt chứng chỉ, mà BlueDrive không dùng), nhưng **chứng chỉ được
  khuyên dùng** (07/12/2026): nút **Tạo chứng chỉ** sinh RSA 2048 tự ký (1–24 tháng, mặc định 6), khoá riêng (PKCS#12) mã hoá như secret và
  không rời BlueDrive; trình duyệt chỉ nhận phần công khai `.cer` để tải lên Entra → Certificates & secrets → Certificates. Lấy thẻ bằng
  client assertion (JWT RS256, header `x5t#S256`, `aud` = endpoint token, 10 phút). Không ai phải gõ, dán hay chép bí mật. Có chứng chỉ thì
  dùng chứng chỉ, không thì secret; "Xoá thông tin đăng nhập" xoá cả hai. Tạo chứng chỉ mới thay chứng chỉ cũ (tải `.cer` mới lên rồi xoá
  cái cũ trong Entra).

## 3. Quy trình

Một **lượt chuyển** (`m365_migrations`) gồm: kết nối, phạm vi nguồn (các site + các OneDrive), ánh xạ đích, tuỳ chọn. Các bước:

1. **Quét / kiểm kê** (Hangfire): đếm site, thư viện, thư mục, tệp, dung lượng, phiên bản, danh sách, mục, trang, tin, mục có quyền riêng;
   liệt kê sẵn những thứ sẽ không chuyển được (mục 6). Kết quả: bảng kiểm kê, xuất CSV.
2. **Ánh xạ**:
   - site nguồn → site BlueSite mới (alias đề xuất từ URL) hoặc site có sẵn;
   - OneDrive của người nguồn → Drive của người BlueID tương ứng (ghép tự động, sửa tay được);
   - người/nhóm Microsoft (Entra) → người/nhóm BlueID (theo UPN/email, nhóm theo tên hiển thị + email nhóm); bảng "không ghép được".
3. **Chạy thử** (dry run): đi hết cây nguồn như thật, không ghi gì vào BlueDrive; báo cáo những gì sẽ tạo, đổi tên, bỏ qua, lỗi.
4. **Chuyển** (Hangfire, hàng đợi `migration` riêng, số luồng có giới hạn):
   - Mỗi đối tượng nguồn có dòng trong `m365_items` (khoá: lượt + `driveId/itemId` hoặc `listId/itemId` hoặc `pageId`) với đích, trạng thái,
     `eTag`/`cTag`, hash. **Chạy lại không trùng**: đã có dòng và `cTag` không đổi → bỏ qua; đổi → tạo phiên bản mới trên tệp đích.
   - **Tiếp tục khi đứt**: việc được chia theo từng thư viện/danh sách; con trỏ (`nextLink`/`deltaLink`) lưu sau mỗi trang kết quả; tệp đang
     tải dở tiếp tục theo `Range` từ byte đã ghi.
   - **429/503**: chờ đúng `Retry-After`; không có thì lùi theo luỹ thừa có nhiễu (tối đa 5 phút); đếm vào báo cáo. Một bộ hạn chế chung theo
     tenant nguồn (Graph tính hạn mức theo ứng dụng + tenant, không theo luồng). Gửi `User-Agent: ISV|BlueStar|BlueDrive/<phiên bản>`.
   - **Tệp lớn**: tải theo đoạn 10 MiB bằng `Range` trên URL tải trực tiếp (sau 302 của `/content`), ghi thẳng vào kho của BlueDrive (stream,
     không giữ cả tệp trong bộ nhớ); URL hết hạn → xin lại `/content`.
5. **Lượt bổ sung (delta)**: drive dùng `/drives/{id}/root/delta`, danh sách dùng `/lists/{id}/items/delta`; `deltaLink` lưu sau lượt đầu.
   `410 Gone` (resync) → quét lại đầy đủ và so theo `m365_items`. Mục bị xoá ở nguồn: **không xoá** ở đích, chỉ ghi vào báo cáo.
6. **Báo cáo đối chiếu**: theo từng site/thư viện/danh sách: số lượng nguồn/đích; tệp: QuickXorHash tính trên bytes đã ghi so với
   `file.hashes.quickXorHash` của Graph (khác → lỗi, thử lại một lần); quyền: quyền nguồn đã ghép / không ghép được; danh sách những thứ
   không chuyển (mục 6); lỗi kèm mã Graph. Xuất CSV/XLSX.

## 4. Ánh xạ

### 4.1. Người và nhóm

- Người: `userPrincipalName` rồi `mail` của Entra → `users` của BlueDrive (tra theo `Username` và `EmailHash`). Không ghép được: không cấp
  quyền, ghi vào báo cáo; "Tạo bởi / Sửa bởi" của tệp/mục giữ tên hiển thị gốc trong ghi chú phiên bản.
- Nhóm Entra (Microsoft 365 group, security group) → nhóm BlueID có cùng email hoặc tên (danh bạ đệm `UserGroup.FromBlueId`).
- Nhóm SharePoint (`siteGroup` trong `grantedToV2`): Graph **không đọc được thành viên** nhóm SharePoint. Nhóm mặc định của site
  (Owners/Members/Visitors, nhận theo tên "… Owners" …) → nhóm site tương ứng của BlueSite (`SpaceGroupKind.Owners/Members/Visitors`); nhóm
  khác → nhóm site tuỳ chỉnh cùng tên, **rỗng**, ghi vào báo cáo để quản trị thêm người. Xem điểm cần quyết Q1.

### 4.2. Site và thư viện

| SharePoint | BlueSite |
|---|---|
| Site nhóm / site truyền thông | `Site` Team / Communication (`SiteProvisioner`), tiêu đề, mô tả |
| Thư viện tài liệu | thư viện (`Libraries.CreateFolderLibraryAsync`), cài đặt phiên bản (chính/phụ) |
| Thư mục, tệp | `Folder`, `StoredFile` (`IFileContentService.SaveAsync`) |
| Phiên bản | `FileVersion` với ngày và người gốc; N bản gần nhất (tuỳ chọn, mặc định 0 = chỉ bản hiện tại) |
| Cột của thư viện | `LibraryColumn` + `FileColumnValue` (bảng kiểu ở 4.3) |
| Kiểu nội dung | `ContentType` của site, cột theo kiểu; chỉ tên, mô tả, danh sách cột (không quy trình, không mẫu tài liệu) |
| Site Pages | thư viện "Trang của site" (trang chuyển theo 4.4, không chép tệp .aspx) |
| Site Assets | thư viện tài sản (ảnh mà trang dùng chép vào đây) |

Tên: ký tự `/ \ : * ? " < > |` thay bằng `_`; quá 200 ký tự rút gọn giữ phần mở rộng; trùng tên sau khi đổi → thêm " (2)". Mỗi lần đổi tên ghi
vào báo cáo (đường dẫn nguồn → đích). Đường dẫn dài (SharePoint cho tới 400 ký tự) không giới hạn ở BlueDrive.

### 4.3. Danh sách

| Kiểu cột Graph (`columnDefinition`) | `ColumnType` BlueDrive |
|---|---|
| `text` (một dòng / nhiều dòng) | Text / MultilineText |
| `number` | Number |
| `currency` | Currency |
| `dateTime` | DateTime |
| `choice` (`allowTextEntry`, nhiều lựa chọn) | Choice / MultiChoice |
| `boolean` | Boolean |
| `personOrGroup` | Person |
| `hyperlinkOrPicture` | Link / Image |
| `lookup` | Lookup (danh sách đích phải chuyển trước; thứ tự theo phụ thuộc) |
| `calculated` | Calculated (công thức chép nguyên; hàm không hỗ trợ → cột văn bản với giá trị tĩnh, ghi báo cáo) |
| `term` (managed metadata) | Term (tập thuật ngữ không đọc được qua Graph → giá trị nhãn thành Choice, ghi báo cáo) |
| khác | Text với giá trị chuỗi, ghi báo cáo |

Mục: giá trị theo cột, "Tạo bởi/lúc", "Sửa bởi/lúc" giữ nguyên (ghép người; không ghép → để trống + ghi tên gốc). Phiên bản mục: chỉ bản hiện
tại. Tệp đính kèm: Graph **không có** API cho tệp đính kèm của mục danh sách (v1.0 lẫn beta) → không chuyển, đếm và liệt kê trong báo cáo
(Q1).

### 4.4. Trang hiện đại và tin

`GET /sites/{id}/pages` + `…/microsoft.graph.sitePage?$expand=canvasLayout`. Trang có `promotionKind = newsPost` → tin (`IsNews`).

| Graph | BlueSite |
|---|---|
| `horizontalSection.layout` oneColumn/twoColumns/threeColumns/oneThirdLeftColumn/oneThirdRightColumn/fullWidth | `one/two/three/oneThirdLeft/oneThirdRight/fullWidth` |
| `verticalSection` | `vertical` của phần cuối |
| `emphasis` | `background` |
| `textWebPart.innerHtml` | `text` (`html`, qua bộ lọc HTML khi lưu) |
| `standardWebPart` đã biết (tiêu đề `title` + `webPartType`): ảnh, hero, liên kết nhanh, nút, đường kẻ, khoảng trống, nhúng, tin | `image`, `hero`, `quickLinks`, `button`, `divider`, `spacer`, `embed`, `news` |
| `standardWebPart` khác | `text` với dòng "Phần [tiêu đề] không chuyển được từ SharePoint", ghi báo cáo |

Danh sách GUID `webPartType` và cấu trúc `data` **không được Microsoft công bố** → bảng ánh xạ là danh sách có kiểm soát trong mã, kiểm
lại với site thật ở Việc 1 **[kiểm thật]**; chỉ dùng trường được thấy trong dữ liệu thật, thiếu trường thì rơi về khối văn bản. Ảnh trong trang:
chép tệp ảnh từ thư viện nguồn vào "Site Assets", khối tham chiếu `fileId`. Trạng thái: đã xuất bản → xuất bản (`PublishNowAsync`, không
qua duyệt); bản nháp → bản nháp. Trang chủ của site nguồn → trang chủ của site đích.

### 4.5. Điều hướng

Graph **không có** API điều hướng (quick launch, top nav, hub). Mặc định: dựng điều hướng của site đích từ cấu trúc đã chuyển (trang chủ,
các thư viện, danh sách, trang đã chuyển), ghi báo cáo "điều hướng được dựng lại, không chép" (Q1).

### 4.6. Quyền

- Quyền riêng của thư viện/danh sách/thư mục/tệp/mục: `GET …/permissions` (drive item, list, list item). SharePoint **không trả
  `inheritedFrom`** → coi là quyền riêng khi tập quyền (người/nhóm + vai trò) khác tập quyền của cha; khi đó `BreakInheritanceAsync` +
  `GrantAsync`.
- Vai trò `read` → Xem (`Viewer`); `write` → Chỉnh sửa (`Editor`); `owner` → Toàn quyền (`Owner`).
- Liên kết chia sẻ (permission có `link`): **không chuyển**, đếm trong báo cáo.
- Khác biệt quyền (không ghép được người/nhóm, nhóm SharePoint rỗng) liệt kê trong báo cáo.

## 5. Mô hình dữ liệu (tenant hoá như mọi bảng nghiệp vụ)

- `m365_connections`: tenant Microsoft, client id, secret đã mã hoá, ngày hết hạn secret (khách nhập), người tạo, lần kiểm cuối.
- `m365_migrations`: kết nối, tên, phạm vi + ánh xạ + tuỳ chọn (jsonb), trạng thái (`scanning/scanned/dry_running/running/paused/completed/failed`),
  tiến độ, thống kê, thời điểm.
- `m365_sources`: một dòng cho mỗi thư viện/OneDrive/danh sách/tập trang của lượt: id nguồn, đích, con trỏ phân trang, `deltaLink`, trạng thái.
- `m365_items`: một dòng cho mỗi đối tượng đã chuyển: khoá nguồn (duy nhất trong lượt), loại, id đích, `cTag`/`eTag`, kích thước, QuickXorHash
  nguồn/đích, trạng thái, lỗi, đổi tên.
- Không lưu nội dung tệp ngoài kho chuẩn của BlueDrive (mã hoá, chống trùng như tải lên thường).

## 6. Không chuyển (ghi trong báo cáo)

Liên kết chia sẻ; Power Automate / Power Apps; SPFx và web part tuỳ chỉnh (`standardWebPart` lạ → khối văn bản); trang kiểu cũ, site con
(S-X03); tệp đính kèm của mục danh sách, thành viên nhóm SharePoint, điều hướng (Graph không có — Q1); phiên bản cũ của mục danh sách;
quy trình của kiểu nội dung, mẫu tài liệu; lịch sử bình luận trang; số lượt xem.

## 7. Giao diện và BlueAdmin

- Trung tâm quản trị BlueSite → thẻ **"Chuyển dữ liệu từ Microsoft 365"** (`web/src/features/siteAdmin/M365MigrationTab.tsx`): kết nối
  (nhập, kiểm tra, xoá secret, xoá); lượt chuyển (tạo với địa chỉ site, UPN OneDrive, số phiên bản, quyền riêng; quét, chạy thử, chạy, lấy
  thay đổi); tiến độ; báo cáo (kiểm kê, chạy thử, lần chạy gần nhất, số lượng theo loại/kết quả, mục cần xem lại; tải XLSX đủ mọi mục).
  Ánh xạ là tự động (site mới theo địa chỉ, thư viện/danh sách cùng tên); **tạm dừng** không có — lượt chạy dừng giữa chừng (Worker khởi
  động lại) thì chạy lại là tiếp tục từ vị trí đã lưu.
- BlueAdmin: lượt chuyển là một **thao tác dài** của hợp đồng `/blueadmin/v1` (mục 8 của hợp đồng). Chỉ thêm khi BlueAdmin cần (đề xuất
  `GET migrations`, `GET operations/{id}` cho lượt đang chạy), không làm trước.

## 8. Kiểm thử

- **Máy chủ Graph giả** (chỉ trong `tests/`, ASP.NET Core tối thiểu, dữ liệu trong bộ nhớ), đúng hình dạng tài liệu: token endpoint, sites,
  drives, children, delta (nextLink/deltaLink/410), content (302 + Range), versions, lists/columns/items/delta, pages + canvasLayout,
  permissions, users. Có chế độ lỗi: 429 với `Retry-After`, 503 không có `Retry-After`, đứt kết nối giữa tệp.
- Phép thử tích hợp: tệp lớn (> 3 đoạn), ký tự cấm, tên > 200 ký tự, đường dẫn sâu/dài, phiên bản (N gần nhất, ngày/người gốc), quyền riêng
  (tệp, thư mục, mục), ghép người không được, chạy lại không trùng, tiếp tục sau khi đứt, delta (thêm/sửa/xoá), báo cáo hash khác.
- Phép thử đơn vị QuickXorHash với vectơ của Microsoft.
- **Kiểm thật chỉ đọc** trên site thử nghiệm của Việc 1 (quyền `Sites.Selected` chỉ cho site đó).

## 9. Đối chiếu với công cụ của Microsoft

| Chức năng | SPMT [SP1][SP2] | Migration Manager [MM] | BlueDrive |
|---|---|---|---|
| Nguồn | SharePoint Server 2010–2019, file share | file share, Google, Box, Dropbox, Egnyte | SharePoint Online, OneDrive (qua Graph) |
| Tệp, thư mục, phiên bản | có, chọn số phiên bản | có | có, N phiên bản gần nhất |
| Danh sách, mục | có | không | có (không tệp đính kèm; cột tính toán thành giá trị tĩnh) |
| Trang, web part | có (site OOTB) | không | trang hiện đại; phần chữ giữ HTML, phần web khác thành khối chữ (báo cáo) |
| Điều hướng | có (OOTB) | không | dựng lại (Graph không đọc được) |
| Quyền | có | có (file share) | quyền riêng của tệp/thư mục, ghép người/nhóm (cần fullcontrol); không quyền của danh sách |
| Metadata được quản lý | có (mặc định tắt) | không | thành chữ (nhãn thuật ngữ) |
| Chạy bổ sung | chạy lại tác vụ | chạy lại | delta query |
| Quét trước, báo cáo | báo cáo tác vụ | quét trước, báo cáo | kiểm kê, chạy thử, báo cáo đối chiếu + hash |
| Tuỳ biến (mã) | không | không | không (SPFx) |

## 10. Đăng ký ứng dụng trong Entra (anh/khách làm, dùng cho kiểm thật ở Việc 1)

1. entra.microsoft.com → **Identity → Applications → App registrations → New registration**. Tên: `BlueDrive migration (read)`;
   Supported account types: **Accounts in this organizational directory only**; không cần Redirect URI → **Register**.
2. Ghi lại **Application (client) ID** và **Directory (tenant) ID** ở trang Overview.
3. **Đăng nhập bằng chứng chỉ (nên dùng)**: ở BlueDrive thêm kết nối (chỉ tenant ID, client ID) → **Tạo chứng chỉ** → tệp `.cer` được tải
   về; ở Entra **Certificates & secrets → Certificates → Upload certificate** → chọn tệp đó → **Add**. Không có bí mật nào cần chép.
   Hoặc client secret: **Certificates & secrets → Client secrets → New client secret**: mô tả `BlueDrive`, hạn 3 tháng → **Add**; chép ngay
   **Value** (chỉ hiện một lần).
4. **API permissions → Add a permission → Microsoft Graph → Application permissions**: chọn `Sites.Selected` (và khi kiểm OneDrive:
   `Files.Read.All`, `User.Read.All`) → **Add permissions** → **Grant admin consent for …** (cần Global Administrator hoặc Privileged Role
   Administrator).
5. Cho ứng dụng vào **đúng site thử nghiệm** (cần SharePoint Administrator): Graph Explorer (developer.microsoft.com/graph/graph-explorer),
   đăng nhập, cấp `Sites.FullControl.All` cho Graph Explorer khi được hỏi, rồi:
   - `GET https://graph.microsoft.com/v1.0/sites/<tên-miền>.sharepoint.com:/sites/<tên-site>` → chép `id`.
   - `POST https://graph.microsoft.com/v1.0/sites/<id>/permissions` với thân
     `{"roles":["fullcontrol"],"grantedToIdentities":[{"application":{"id":"<client id>","displayName":"BlueDrive migration (read)"}}]}`
     (`fullcontrol` để đọc được quyền riêng; chỉ kiểm tệp/trang/danh sách thì `read`).
6. Nhập tenant ID, client ID, secret vào BlueDrive → **Kiểm tra kết nối**. Xong việc: xoá secret trong Entra (bước 3) và trong BlueDrive.

## 10b. Kiểm thật trên site thử (P-DRIVE-13)

Rào chắn (chủ sản phẩm giao, 07/12/2026): chỉ ghi trong **một** site thử; không đổi gì ở trung tâm quản trị SharePoint/M365 hay chính sách
chia sẻ của tenant; ứng dụng chỉ có `Sites.Selected` + quyền riêng trên site đó; bí mật chỉ ở biến môi trường; không chép dữ liệu công ty
vào kho, ảnh chụp che tên/email/tenant (`scripts/redact-screenshot.py`).

Chủ sản phẩm làm (một lần): mục 10 bước 1–5 với site thử. Vai trò `fullcontrol` cần cho cả hai việc: script tạo dữ liệu mẫu (ghi) và
công cụ chuyển đọc quyền riêng. Đặt ba biến môi trường người dùng trên máy chạy thử (không dán vào chat):
`M365_TEST_TENANT_ID`, `M365_TEST_CLIENT_ID`, `M365_TEST_CLIENT_SECRET`.

Chạy thử (`scripts/m365-test-site.ps1`, chỉ làm việc trong thư mục `BlueDrive migration test` của thư viện mặc định):
1. `pwsh scripts/m365-test-site.ps1 seed -SiteUrl <url site> -ShareWith <một người trong tenant>` — thư mục lồng nhau tên tiếng Việt,
   tên có ký tự đặc biệt, một tệp 4 phiên bản, một tệp 300 MB (phiên tải lên nhiều phần), một tệp có quyền riêng.
2. BlueDrive dev → Trung tâm quản trị site → **Chuyển dữ liệu từ Microsoft 365**: kết nối bằng cùng ứng dụng, quét, chạy thử, chạy.
3. `pwsh scripts/m365-test-site.ps1 manifest -SiteUrl <url site> -Out <tệp ngoài kho>` rồi đối chiếu với báo cáo xlsx của lần chạy:
   - số tệp và thư mục khớp;
   - QuickXorHash nguồn = QuickXorHash BlueDrive từng tệp (báo cáo đã so; `HashMismatches` = 0);
   - số phiên bản của tệp nhiều phiên bản;
   - tệp có quyền riêng mang đúng người được cấp ở BlueDrive.
   Ghi kết quả (chỉ số đếm, không tên thật) vào mục 8.
4. Chạy bù (delta): sửa một tệp, thêm một tệp ở site → chạy lại → chỉ hai tệp đó được chuyển.

Dọn dẹp khi xong:
1. `pwsh scripts/m365-test-site.ps1 cleanup -SiteUrl <url site>`, rồi làm trống thùng rác của site (cả thùng rác cấp hai).
2. BlueDrive: xoá đợt chuyển và kết nối (hoặc **Quên bí mật**).
3. Chủ sản phẩm gỡ quyền của ứng dụng:
   - Graph Explorer `GET /sites/<id>/permissions` → `DELETE /sites/<id>/permissions/<permission id>`;
   - Entra: xoá client secret (hoặc cả app registration);
   - gỡ quyền `Sites.FullControl.All` đã cấp cho Graph Explorer (Entra → Enterprise applications → Graph Explorer → Permissions).
4. Xoá ba biến môi trường trên máy chạy thử.

## 11. Điểm cần quyết

- **Q1. Ba thứ Graph không đọc được**: tệp đính kèm của mục danh sách, thành viên nhóm SharePoint, điều hướng. Mặc định (đang làm): không
  chuyển, ghi báo cáo, điều hướng dựng lại, nhóm SharePoint tạo rỗng. Cách khác: thêm một bộ đọc **SharePoint REST** chính thức
  (`/_api/web/lists/…/items(n)/AttachmentFiles`, `/_api/web/sitegroups`, `/_api/web/navigation`) — trái yêu cầu "chỉ Graph" và SharePoint REST
  chỉ cho thẻ ứng dụng bằng **chứng chỉ** (không nhận client secret), nên khách phải tải chứng chỉ lên Entra.
- **Q2. Đọc quyền riêng cần vai trò `fullcontrol`** trên site (Graph chỉ cho người "tạo được quyền" thấy quyền của người khác). BlueDrive chỉ gọi
  GET, nhưng khách phải cấp vai trò mạnh. Mặc định: chuyển quyền là tuỳ chọn, chỉ bật khi kết nối có `fullcontrol`.

## 12. Các bước làm (commit `migration-m365-N: …`)

1. Kết nối + client Graph (thẻ, 429, phân trang, User-Agent) + QuickXorHash + máy chủ Graph giả; kiểm kê.
2. Thư viện và OneDrive: thư mục, tệp (đoạn, tiếp tục), phiên bản, chạy lại không trùng, chạy thử, lượt delta (xong).
3. Danh sách: cột, mục, thứ tự lookup (xong).
4. Trang và tin; điều hướng dựng lại (xong).
5. Quyền riêng của tệp, thư mục; cột của thư viện (xong; kiểu nội dung chỉ báo cáo).
6. Delta, báo cáo đối chiếu, giao diện quản trị, bảng đối chiếu SharePoint (S-X07) (xong; còn kiểm thật chỉ đọc ở Việc 1).

## Nguồn (đọc 07/12/2026)

- Quyền chọn lọc: https://learn.microsoft.com/en-us/graph/permissions-selected-overview ; gán quyền site:
  https://learn.microsoft.com/en-us/graph/api/site-post-permissions?view=graph-rest-1.0
- Site: https://learn.microsoft.com/en-us/graph/api/site-getallsites?view=graph-rest-1.0 ; drive:
  https://learn.microsoft.com/en-us/graph/api/drive-get?view=graph-rest-1.0 , https://learn.microsoft.com/en-us/graph/api/drive-list?view=graph-rest-1.0
  (hai trang ghi khác nhau về quyền ứng dụng cho OneDrive **[kiểm thật]**)
- Delta: https://learn.microsoft.com/en-us/graph/api/driveitem-delta?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/graph/api/listitem-delta?view=graph-rest-1.0
- Nội dung, phiên bản: https://learn.microsoft.com/en-us/graph/api/driveitem-get-content?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/graph/api/driveitem-list-versions?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/graph/api/driveitemversion-get-contents?view=graph-rest-1.0
- Hash: https://learn.microsoft.com/en-us/graph/api/resources/hashes?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/onedrive/developer/code-snippets/quickxorhash
- Danh sách: https://learn.microsoft.com/en-us/graph/api/listitem-list?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/graph/api/resources/listitem?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/graph/api/resources/columndefinition?view=graph-rest-1.0
- Trang: https://learn.microsoft.com/en-us/graph/api/basesitepage-list?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/graph/api/sitepage-get?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/graph/api/resources/standardwebpart?view=graph-rest-1.0
- Site (không có điều hướng): https://learn.microsoft.com/en-us/graph/api/resources/site?view=graph-rest-beta
- Quyền: https://learn.microsoft.com/en-us/graph/api/driveitem-list-permissions?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/graph/api/resources/permission?view=graph-rest-1.0 ,
  https://learn.microsoft.com/en-us/graph/api/listitem-list-permissions?view=graph-rest-1.0
- Điều tiết: https://learn.microsoft.com/en-us/sharepoint/dev/general-development/how-to-avoid-getting-throttled-or-blocked-in-sharepoint-online ,
  https://learn.microsoft.com/en-us/graph/throttling , https://learn.microsoft.com/en-us/onedrive/developer/rest-api/concepts/scan-guidance
- [SP1] https://learn.microsoft.com/en-us/sharepointmigration/introducing-the-sharepoint-migration-tool ; [SP2]
  https://learn.microsoft.com/en-us/sharepointmigration/what-is-supported-spmt ; [MM]
  https://learn.microsoft.com/en-us/sharepointmigration/mm-get-started
