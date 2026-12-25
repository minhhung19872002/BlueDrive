# Chuyển BlueDrive (kể cả BlueSite, desktop, di động) sang BlueID — nhiều khách hàng

Trạng thái: **đã duyệt** (2026-11-30, mục 8). B0–B2 xong (B2: e2e với BlueID dev còn chờ); R1–R9 đã chuyển cho phiên BlueID (đọc thẳng tệp này).

Nguồn duy nhất về BlueID là tài liệu của kho `minhhung19872002/BlueID` (không đọc mã, không đọc CSDL, không sửa kho đó):
`docs/05-hop-dong-tich-hop.md` (hợp đồng **1.18**), `docs/11-huong-dan-tich-hop.md`, `docs/12-moi-truong-phat-trien-cho-san-pham.md`,
`samples/SampleProduct`. Cách trình bày theo `docs/13-chuyen-sang-blueid.md` của BlueMail.

## 1. Đích đến

- BlueDrive không còn tự đăng nhập: mọi người dùng (web, SignalR, desktop đồng bộ, ONLYOFFICE desktop, di động, API công khai
  BlueSite) đến từ **BlueID** (OIDC/OAuth 2.0, code + PKCE `S256`, `resource` RFC 8707).
- **Nhiều khách hàng theo kiểu Microsoft 365**: hạ tầng dùng chung, **cách ly logic theo tenant** (`tid` của thẻ BlueID). Mỗi hàng
  nghiệp vụ có `tenant_id`; mọi đọc/ghi đều lọc theo tenant của người đang đăng nhập.
- **Không chỗ nào giả định mọi tenant chung một CSDL/kho tệp**: chuỗi kết nối, kho tệp, khoá mã hoá chọn theo tenant qua một chỗ
  (`ITenantStore`, mục 3.8). Giai đoạn này mọi tenant dùng chung một CSDL và một kho.
- Hai tài nguyên BlueID đã đăng ký sẵn: BlueDrive `https://api.drive.blue.test` (`drive.read`, `drive.write`, `drive.standard`,
  `Drive.Admin`) và BlueSite `https://api.site.blue.test` (`site.read`, `site.write`, `site.manage`, `site.standard`, `Site.Admin`).
  Issuer dev `https://id.blue.test:54443/`.
- Gói `BlueID.AspNetCore` **1.18.1** (B0–B1; **1.20.0** từ khi đối chiếu B2 với tài liệu tham chiếu gói; **1.38.0** từ 14/12/2026 cho ô ứng dụng của BlueAdmin) từ GitHub Packages (`nuget.config` có `packageSourceMapping` chỉ `BlueID.*`, mật khẩu
  `%GITHUB_PACKAGES_TOKEN%`; CI: secret `BLUEID_PACKAGES_TOKEN`). Không ghi token vào kho, không tham chiếu dự án BlueID theo đường dẫn.

## 2. Quyết định của chủ sản phẩm (2026-11-30)

| # | Câu hỏi | Quyết định |
|---|---|---|
| a | Giữ dữ liệu cũ (kể cả bluedrive.bluestar.com.vn)? | **Không.** Không viết bước chuyển người dùng, không cần công cụ nhập của BlueID. Migration gỡ hẳn bảng và dữ liệu đăng nhập cũ; dữ liệu gắn với người cũ (Drive cá nhân, quyền, chia sẻ, nhật ký) làm mới. Dữ liệu mẫu dựng lại trên `bluemail.test` và `acme.test` theo `sub` có `drive.standard`/`site.standard`, mốc thời gian tính từ ngày nạp. Trước khi đẩy lên máy thử nghiệm: `scripts/backup-now` một lần, ghi tên bản sao lưu vào tài liệu, rồi mới xoá CSDL — **hỏi chủ sản phẩm trước bước này** |
| b | Nhiều khách hàng một hay hai đợt? | **Một đợt, ngay trong lần chuyển này**; `tenant_id` thêm thẳng vào bảng (không có dữ liệu cần chuyển). Thứ tự trong đợt, không phát hành giữa chừng: (1) đăng nhập BlueID, tạm một tenant cấu hình sẵn → (2) cách ly dữ liệu toàn phần lõi → (3) mở nhiều tenant, tenant lấy từ `tid` của thẻ |
| c | Mô hình | Như Microsoft 365: dùng chung hạ tầng, cách ly logic; chọn CSDL/kho theo tenant qua `ITenantStore` để sau này tách tenant lớn mà không sửa mã nghiệp vụ. Để sau (ghi `docs/00` mục 23): khoá do khách giữ (kiểu Customer Key), dữ liệu theo vùng địa lý (kiểu Multi-Geo) |

## 3. Thiết kế

### 3.1. Bảng đối chiếu hiện tại → BlueID

| Hiện tại ở BlueDrive | Sau khi chuyển | Ghi chú |
|---|---|---|
| `POST /api/v1/auth/login`, `refresh`, `logout`; JWT HS256 tự phát (`TokenService`); claim stamp + `ISessionValidator` (`SecuritySetup.cs`) | Web: **BFF** — `/signin`, `/signin-oidc`, `/signout`, cookie `__Host-bd_session` (`HttpOnly`, `Secure`, `SameSite=Lax`), thẻ chỉ ở máy chủ; API nhận thẻ BlueID (`RequireBlueId`) cho desktop/di động | Thu hồi qua sự kiện, không còn stamp |
| `PasswordService`, chính sách mật khẩu, lịch sử mật khẩu, quên/đặt lại mật khẩu, khoá sau 5 lần sai, `SessionsController` | Bỏ — ở cổng BlueID | Phép thử của các chức năng này bỏ cùng (ghi lý do trong commit và `docs/00`) |
| `Guest`, `GuestOtp` (khách đăng nhập bằng mã email) | Khách mời BlueID (`acct = guest`, `home_tid`) | Liên kết chia sẻ "Bất kỳ ai" **vẫn của BlueDrive** |
| Máy chủ OAuth riêng cho desktop: `/connect/authorize`, `ConnectController`, `ConnectAuthorizePage`, bảng `OAuthAuthorizationCode` | Desktop đăng nhập thẳng BlueID: code + PKCE, redirect loopback `http://127.0.0.1:{cổng bất kỳ}/…` (hợp đồng 4, RFC 8252) | Gồm phần ONLYOFFICE Desktop Editors |
| Di động: `auth/login` + refresh của BlueDrive | Code + PKCE tới BlueID qua scheme riêng `vn.bluestar.bluedrive:/oauth`, refresh xoay vòng (một lần làm mới cho nhiều lời gọi song song), `insufficient_claims` → đăng nhập lại với `claims` | Máy khách công khai (R1) |
| `User`, `UserGroup`, `Organization` do quản trị viên BlueDrive tạo | **Bản đệm** đồng bộ từ BlueID: khoá = `sub` / mã nhóm / mã đơn vị BlueID; nguồn: thẻ, sự kiện SET, delta (R5) | Màn hình tạo/sửa người, nhóm, đơn vị bỏ; liên kết sang cổng BlueID |
| Cây quyền: `principals`, `principal_memberships`, `membership_versions`, `scope_grants`, ltree | **Giữ nguyên cách tính**, chỉ đổi nguồn dữ liệu; đổi thành viên ở BlueID → tăng `membership_version` của người liên quan | Property test so `ReferencePermissionEvaluator` phải xanh, chạy với hai tenant |
| Vai trò/`Perm` của BlueDrive gán cho người | Giữ bộ máy `Role`/`Perm`, gán cho **người/nhóm BlueID**; `Drive.Admin` / `Site.Admin` trong `roles` của thẻ ánh xạ vai trò quản trị của tenant | |
| `SettingsProductEntitlements` (tham số `bluesite.enabled`, `bluesite.licensed_groups`) | `IProductEntitlements` đọc claim `lic` (`drive.standard`, `site.standard`) | Gỡ giấy phép `site.standard` → mất cửa vào BlueSite |
| Thẻ `bsa_` / `bsw_` của API công khai BlueSite (`AppTokenAuthenticationHandler`) | Ứng dụng của tenant đăng ký ở BlueID, client credentials, `aud` BlueSite, `idtyp = app`, quyền theo `roles` | Thẻ khối web tùy chỉnh `bsw_` (HMAC, 10 phút, một site) là thẻ nội bộ của BlueSite, giữ lại nhưng mang `tenant_id` (R6) |
| `/hubs/notifications`, `/hubs/sync` với JWT cũ | Web: cùng cookie BFF; desktop/di động: thẻ BlueID (`access_token` trong truy vấn của SignalR) | Thu hồi → đóng kết nối |
| Một tổ chức (bản cài đặt cho Cục Dân số) | Nhiều tenant BlueID | Mục 3.7 |

### 3.2. Chạy song song chỉ trong lúc chuyển

Cờ `BD_IDENTITY = local | blueid` chỉ tồn tại trong các bước B1–B8; không phát hành bản còn cờ. B9 gỡ hẳn đăng nhập cũ, cờ,
bảng không dùng (migration chỉ thêm ở các bước giữa; migration gỡ bảng ở B9 là ngoại lệ đã được duyệt theo quyết định (a)).

### 3.3. Web: BFF trong BlueDrive.Api

Theo `samples/SampleProduct` và BFF của BlueMail:
- Cookie phiên + `AddOpenIdConnect`: code + PKCE, `resource` BlueDrive, `private_key_jwt` (khoá `bluedrive`, `typ`
  `client-authentication+jwt`), `SaveTokens` (thẻ ở phiên máy chủ), giữ `iat`, `claims` có `xms_cc: cp1`, PAR khi discovery có.
- Phiên máy chủ lưu trong PostgreSQL (nhiều nút API), khoá theo `sid`; `BffTokenRelay`: một lần làm mới mỗi phiên (BlueID coi hai lần
  dùng một refresh token là đánh cắp).
- BlueSite cần thẻ `aud` BlueSite (giấy phép `site.standard` chỉ có trong thẻ của tài nguyên đó): BFF xin thêm thẻ bằng refresh token
  với `resource` BlueSite (hợp đồng 3.2) — cần ứng dụng `bluedrive` được dùng cả hai tài nguyên (R2).
- CSRF cho mọi yêu cầu ghi (`X-BlueDrive-Csrf`), `__Host-` cookie, không bao giờ trả thẻ cho JavaScript; web bỏ `useAuthStore` giữ JWT.
- `401 insufficient_claims` → web chuyển `/signin?claims=…`.
- Hiện cảnh báo khi thẻ có `act.bid_support` (phiên hỗ trợ của người điều hành BlueID); có thể chặn thao tác nhạy cảm.

### 3.4. Sự kiện và thu hồi (< 5 giây)

- `app.MapBlueIdEvents("/blueid/events")` + `IBlueIdEventHandler` idempotent (chống trùng `jti` 7 ngày, bỏ `bid_seq` cũ — gói làm sẵn).
- `IBlueIdRevocations` và `IBlueIdEventStore` dùng chung trên PostgreSQL (API nhiều nút + Worker; stack không có Valkey).
- `user.disabled`, `user.deleted`, `user.sessions_revoked`, `user.credentials_changed (password)`, `tenant.suspended` → từ chối thẻ
  có `iat ≤ toe`; kết thúc phiên BFF; **đóng kết nối SignalR** của người đó (nhóm theo `sub` trong tenant) để desktop ngừng đồng
  bộ và hỏi đăng nhập lại; API trả `401 insufficient_claims` (7.6). Đăng xuất kênh sau `/blueid/backchannel-logout` theo `sid`.
- `user.deleted` (`permanent = false`) → khoá người trong bản đệm; `permanent = true` → quy trình nghỉ việc đang có
  (`OwnershipTransfer`/`OffboardingRecord`); người đang bị giữ pháp lý → báo BlueID `PUT /internal/v1/users/{sub}/legal-hold`.
- `group.*`, `user.updated`, `user.license_changed`, `role.assignment_changed` → cập nhật bản đệm, tăng `membership_version`.
- `tenant.suspended`/`resumed` → chặn/mở tenant; `tenant.deleted` → xoá toàn bộ dữ liệu và tệp của tenant (mục 3.7).
- Tình trạng tenant: `app.MapBlueIdTenantStatus("/blueid/tenants/{tid}/status")` + `IBlueIdTenantStatusProvider`
  (`provisioned`, `activeUsers`, `storageBytes`) — hợp đồng 7.7.

### 3.5. Danh bạ (bản đệm)

- Nguồn theo thứ tự: thẻ của người đăng nhập (tạo/cập nhật bản đệm), payload sự kiện, **delta** `/directory/v1/users|groups/delta`
  (cần R5 — ứng dụng nền tảng đọc được danh bạ của từng tenant). Trong lúc chờ R5: chỉ thẻ + sự kiện (như BlueMail).
- `groups` của thẻ (bắc cầu, `groupClaims = SECURITY`) là nguồn nhanh cho thành viên nhóm của người đăng nhập; `hasgroups` →
  `GET /directory/v1/users/{sub}/transitiveMemberOf`.
- Đơn vị tổ chức: người có `orgUnitId`, nhưng hợp đồng chưa có API đọc **cây đơn vị** (R4). Quyền "đơn vị và đơn vị con" giữ
  nguyên cách tính khi có cây.
- Người dùng BlueDrive mới thấy ở lần đầu: tạo Drive cá nhân khi có `drive.standard`.

### 3.6. Desktop, ONLYOFFICE desktop, di động

- Máy khách **công khai** (`token_endpoint_auth_method = none` có trong hợp đồng 4, nhưng `product-clients.json` của `docs/12` chỉ
  mô tả ứng dụng `private_key_jwt`) → **R1**. Không tự đoán cách đăng ký.
- Desktop: trình duyệt hệ thống, PKCE, loopback cổng ngẫu nhiên, refresh token trong kho khoá của hệ điều hành (DPAPI/Keychain),
  `xms_cc cp1`, `insufficient_claims` → tạm dừng đồng bộ, mời đăng nhập lại. ONLYOFFICE Desktop Editors (`onlyoffice-provider`):
  cùng máy khách desktop.
- Di động (Expo): `expo-auth-session`, scheme riêng, refresh xoay vòng, xử lý `insufficient_claims`.

### 3.7. Nhiều khách hàng: cách ly dữ liệu

**Ngữ cảnh tenant.** `ITenantContext` (tenant của yêu cầu) lấy **chỉ** từ `tid` của thẻ/phiên BFF — không từ cấu hình hay tham
số yêu cầu. Khách mời: `tid` = tenant mời. Bước 1 (B1–B6): chỉ nhận tenant cấu hình sẵn, thẻ `tid` khác → 401.

**CSDL.**
- `tenant_id uuid NOT NULL` trên **mọi** bảng nghiệp vụ của BlueDrive và BlueSite (111 `DbSet`); bảng nền tảng (ghi rõ danh sách):
  `tenants`, cài đặt nền tảng, sự kiện BlueID đã nhận, khoá ký/JWKS đệm, Hangfire.
- Bộ lọc toàn cục EF Core `HasQueryFilter(e => e.TenantId == tenant.Id)` cho mọi thực thể nghiệp vụ; ghi tự gán `TenantId`
  (interceptor), sửa `TenantId` của hàng đã có → lỗi.
- Mọi chỉ mục duy nhất có `tenant_id` đứng đầu (tên Space, alias site, slug trang, mã vai trò…). **Ngoại lệ duy nhất toàn hệ thống**
  (ghi trong mã và `docs/00`): mã liên kết chia sẻ công khai, vé tải/xem nội dung, khoá tài liệu ONLYOFFICE, mã thiết bị đồng bộ,
  `jti` sự kiện BlueID, `sid` phiên BFF. Tra cứu theo các mã này **luôn** kiểm tenant của đối tượng tìm được.
- **SQL viết tay** (57 lời gọi trong 18 tệp: phân quyền `scope_grants`/`principal_memberships`/ltree, tìm kiếm thống nhất, danh sách
  1 triệu mục, đồng bộ desktop, báo cáo, việc nền) lọc `tenant_id`. **Phép thử quét mã**: mọi chuỗi SQL viết tay phải nhắc
  `tenant_id`, nếu không thì đỏ, trừ danh sách ngoại lệ có lý do.
- Chỉ mục hiện có đổi thành `(tenant_id, …)`; đo lại `tests/load/bluesite/lists-1m-*` và k6 5 triệu sau khi đổi.

**Cài đặt.** `SystemSetting` tách: **nền tảng** (người điều hành: hạn mức mặc định, giới hạn tải lên, ONLYOFFICE, SMTP…) và
**tenant** (thương hiệu, chính sách chia sẻ, chính sách mật khẩu tệp, nhãn phân loại, lưu giữ, `bluesite.*`…). Chính sách mật khẩu
**đăng nhập** chuyển hẳn sang BlueID.

**Kho tệp.** Khoá đối tượng có tiền tố `t/{tenantId}/…` (đĩa và S3). **Khoá mã hoá theo tenant**: khoá dữ liệu của tenant (DEK) bọc
bằng khoá chủ hiện có (`STORAGE_MASTER_KEY`, KEK); tệp mã bằng khoá tenant. Xoá tenant: xoá tiền tố và khoá tenant (xoá khoá là
xoá mật mã cả bản sao lưu cũ). Sao lưu/phục hồi theo tenant được (một tenant, không ghi đè tenant khác).

**Hạn mức.** Theo tenant: lấy từ gói/giấy phép BlueID khi hợp đồng có (R7), không thì cấu hình nền tảng (mặc định theo SKU).

**SignalR.** Nhóm `t:{tid}:u:{sub}`, `t:{tid}:space:{id}`…; không sự kiện nào gửi qua ranh giới tenant (phép thử).

**Việc nền (Hangfire).** Mỗi việc mang `tenantId` và chạy trong `ITenantContext` của tenant đó; việc định kỳ chạy lần lượt từng tenant
đang hoạt động; việc toàn nền tảng (dọn sự kiện, đệm JWKS) ghi rõ `[PlatformJob]`.

**Vòng đời tenant.**
- Tenant mới: hợp đồng **không có** `tenant.created` → khởi tạo lười khi gặp lần đầu `tid` có `drive.standard` (thẻ hoặc
  `user.license_changed`): tên/ngôn ngữ/múi giờ từ `GET /directory/v1/tenant`, thư viện mặc định, vai trò mặc định, cấp quyền mặc
  định, chủ đề BlueSite, cây quyền. Idempotent (khoá tư vấn theo tenant). Yêu cầu sự kiện riêng: R8.
- `tenant.suspended`/`resumed` → chặn/mở (thẻ của tenant bị từ chối, việc nền dừng); `tenant.deleted` → xoá dữ liệu + tệp + khoá.

**Quản trị.** Quản trị **nền tảng** (người điều hành: thẻ có `tid` = tenant nền tảng cấu hình + vai trò `Drive.Admin`) tách khỏi
quản trị **tenant** (`Drive.Admin`/`Site.Admin` của tenant): danh sách tenant, tình trạng, hạn mức, cài đặt nền tảng chỉ ở phần nền
tảng; quản trị viên tenant không thấy gì của tenant khác.

### 3.8. `ITenantStore` — một chỗ chọn nơi lưu của tenant

```csharp
public sealed record TenantPlacement(string ConnectionString, string StoragePrefix, string? S3Bucket, byte[] WrappedDataKey);
public interface ITenantStore
{
    ValueTask<TenantInfo?> FindAsync(string tid, CancellationToken ct);      // trạng thái, tên, hạn mức
    ValueTask<TenantPlacement> PlacementAsync(Guid tenantId, CancellationToken ct);
}
```

- `AppDbContext` dựng theo `PlacementAsync(tenant).ConnectionString` (một `NpgsqlDataSource` đệm cho mỗi chuỗi kết nối); `IFileStorage`
  và mã hoá lấy tiền tố/bucket/khoá từ đó. Mã nghiệp vụ không bao giờ đọc chuỗi kết nối hay đường dẫn kho trực tiếp.
- Giai đoạn này: mọi tenant cùng chuỗi kết nối và kho; bảng `tenants` (nền tảng) có cột nơi lưu để sau này tách tenant lớn.
- Phép thử: hai tenant trỏ hai CSDL khác nhau trong phép thử tích hợp (Testcontainers), nghiệp vụ chạy đúng mà không đổi mã.

## 4. Các bước (mỗi bước: mã + phép thử + commit; không phát hành giữa chừng)

| Bước | Nội dung | Phép thử chính |
|---|---|---|
| **B0** Môi trường ✅ 2026-11-30 (product check 7/7 PASS, gói 1.18.1, CI dùng secret) | BlueID dev (4 container + web/api trên máy, `docs/12`), dòng hosts, CA Caddy, khoá `bluedrive` (`dev-product-key.py`), `product-clients.json` (redirect/logout/back-channel/events về BlueDrive trên máy), `nuget.config` + `BlueID.AspNetCore` 1.18.1, secret CI `BLUEID_PACKAGES_TOKEN` | `dev-product-check.py bluedrive https://api.drive.blue.test "drive.read drive.write"` → PASS |
| **B1** Đăng nhập web (một tenant) ✅ 2026-11-30: `Identity:Mode = blueid` (mặc định `local`); `BlueIdSetup` (scheme chính sách: thẻ BlueID cho `Bearer`, còn lại cookie `__Host-bd_session` của BFF; OIDC code + PKCE + `resource` + `private_key_jwt`, PAR khi discovery có; `/api/v1/auth/signin|signout`, `/signin-oidc`; một tenant `BlueId:TenantId`; giấy phép; CSRF `X-BlueDrive-Csrf`); bản đệm `BlueIdUsers` (`users.licenses`, vai trò `quan_tri`/`quan_tri_site` theo `Drive.Admin`/`Site.Admin`, Drive cá nhân khi có `drive.standard`); `LicenseEntitlements`; đăng nhập cũ trả 404 ở chế độ blueid; web BFF (`api/identity.ts`). Phép thử: 6 tích hợp với bộ phát thẻ giả (`BlueIdSignInTests`), e2e `web/e2e/blueid.spec.ts` với BlueID dev thật (`admin@acme.test`) đạt. Cả bộ phép thử hiện có vẫn chạy ở chế độ `local`; chuyển sang bộ phát thẻ giả ở B9 khi gỡ đăng nhập cũ | `AddBlueId`, cờ `BD_IDENTITY`, BFF (mục 3.3), `ICurrentUser` từ `sub/tid/sid/roles/lic`, bản đệm người từ thẻ, `IProductEntitlements` đọc `lic`, ánh xạ `Drive.Admin`/`Site.Admin`; tenant cấu hình sẵn, `tid` khác → 401; **bộ phát thẻ giả đúng hợp đồng chỉ trong tests** (JWKS RSA+EC, `at+jwt`, SET, logout token) | Toàn bộ phép thử tích hợp chạy với bộ phát thẻ giả; e2e đăng nhập web qua BlueID dev |
| **B2** Sự kiện, thu hồi ✅ 2026-11-30 (mã + phép thử với bộ phát thẻ giả; e2e với BlueID dev còn chờ, xem dưới bảng): `/blueid/events`, `/blueid/backchannel-logout`, `/blueid/tenants/{tid}/status`; `IBlueIdRevocations`/`IBlueIdEventStore` trên PostgreSQL (`PgBlueIdRevocations`, `PgBlueIdEventStore`); `BlueDriveEventHandler` (khoá/mở, xoá mềm/hẳn, giấy phép, vai trò, `tenant.deleted`); giữ pháp lý báo BlueID; đóng kết nối SignalR bị thu hồi (`HubConnections`); `users.blue_id_changed_at`. Phép thử: `BlueIdEventTests` (10), `BlueIdPackageContractTests` (12, hành vi của gói mà BlueDrive dựa vào, mỗi cái gắn dòng tài liệu) | `/blueid/events`, back-channel logout, thu hồi PostgreSQL, đóng SignalR, tình trạng tenant, giữ pháp lý, nghỉ việc theo `user.deleted` | Từng loại sự kiện, gửi lại không đổi kết quả; e2e: khoá người ở cổng → web + SignalR + desktop bị ngắt < 5 s |
| **B3** Danh bạ, quyền — **B3a ✅ 2026-11-30** (đồng bộ danh bạ): delta `orgUnits` → `users` → `groups` qua `IBlueIdTenants.Directory(tid)` (mỗi vòng một transaction + khoá tư vấn theo tenant + token delta `blueid_delta_tokens`; chạy lúc khởi động, mỗi `BlueId:DirectorySyncMinutes` phút, và sau sự kiện cần); sự kiện `org_unit.*`, `group.created/deleted/membership_changed`, `user.created/updated` áp ngay dưới cùng khoá; id BlueID = khoá chính của `organizations`/`user_groups` (như `sub`), cờ `from_blue_id`; chỉ nhóm bảo mật; nhóm lồng → `group_nestings`; người có trong danh bạ trước khi đăng nhập; vòng đầy đủ (`IsFullSync`) gỡ thứ không còn ở BlueID. Phép thử `BlueIdDirectoryTests` (5). **B3b ✅ 2026-11-30**: vai trò BlueDrive gán cho nhóm BlueID (`group_roles`; mọi thành viên, kể cả qua nhóm lồng, có chức năng và là thành viên của vai trò trong cây quyền); `PUT /users/{id}/roles`, `GET|PUT /user-groups/{id}/roles`; vai trò quản trị (`quan_tri`, `quan_tri_site`) chỉ theo `Drive.Admin`/`Site.Admin` của BlueID, không gán tay; tạo/sửa/xoá người, nhóm, đơn vị, khoá, đặt lại mật khẩu, nhập Excel, gán hàng loạt → 404 ở chế độ BlueID; web: thông báo + nút "Mở BlueID" (`BlueId:PortalUrl`, mặc định issuer), chỉ còn "Vai trò BlueDrive". Phép thử `BlueIdDirectoryTests` thêm 2 | Bản đệm người/nhóm/đơn vị (thẻ, sự kiện, delta khi có R5), `membership_version`, vai trò BlueDrive gán cho người/nhóm BlueID, màn hình quản trị người chỉ đọc + liên kết cổng BlueID | Property test `ReferencePermissionEvaluator`; e2e: thêm người vào nhóm ở BlueID → quyền trên tệp đổi |
| **B4** Desktop + ONLYOFFICE desktop — **phần mã ✅ 2026-11-30** (theo "Thiết kế B4"): máy chủ `GET /api/v1/auth/desktop`, `GET /api/v1/auth/desktop/authorize` (302 sang BlueID với máy khách công khai `bluedrive-desktop`, chỉ loopback `/oauth/callback`, PKCE S256, `cp1` + `nbf`), `POST /api/v1/sync/devices/enroll`, cổng nhận `X-BlueDrive-Device` (thiết bị của đúng người, còn hoạt động → claim `did`; bị thu hồi → 403 `X-BlueDrive-Device-Status: revoked`); web `/connect/authorize` ở chế độ BFF chuyển tiếp; desktop luôn mở trang của máy chủ ngay, dò chế độ sau khi có code, đổi code/làm mới ở BlueID (xoay vòng, giữ thiết bị), gửi thiết bị ở mọi lời gọi và SignalR, dừng khi thiết bị bị thu hồi, `insufficient_claims` → đăng nhập lại với `claims`. Phép thử: `BlueIdDesktopTests` (2, tích hợp), `ClientTests.With_BlueID…` (desktop). **e2e đăng nhập desktop với BlueID dev ✅ 2026-12-06** (`web/e2e/blueid-revocation.spec.ts`: trang đăng nhập của máy chủ → BlueID với máy khách công khai `bluedrive-desktop`, máy nghe loopback thật, đổi mã PKCE ở `/connect/token`, ghi danh thiết bị, `/hubs/sync`). **Còn lại**: ONLYOFFICE Desktop Editors kiểm với BlueID dev | PKCE loopback (R1), lưu refresh token an toàn, dừng đồng bộ khi bị thu hồi | `BlueDrive.Sync.Tests`, e2e đăng nhập desktop qua BlueID dev |
| **B5** Di động — **phần mã ✅ 2026-11-30**: máy chủ `GET /api/v1/auth/mobile` (issuer, máy khách công khai `bluedrive-mobile`, `resource`, phạm vi, redirect `vn.bluestar.bluedrive:/oauth`); app (Expo SDK 58) dò máy chủ khi nhập địa chỉ — BlueID thì ẩn tên/mật khẩu, đăng nhập bằng `expo-auth-session` (`AuthRequest` code + PKCE S256, `resource` + `claims` có `cp1`, `exchangeCodeAsync`), làm mới ở BlueID bằng `refreshAsync` (xoay vòng, một lần làm mới cho mọi lời gọi song song như trước), `insufficient_claims` → lưu `claims` cho lần đăng nhập sau; máy chủ cũ (404) giữ đăng nhập mật khẩu; mã ứng dụng đổi sang `vn.bluestar.bluedrive` (iOS/Android, mục 8.4), scheme `vn.bluestar.bluedrive` (giữ `bluedrive`); gói `expo-auth-session`, `expo-crypto`, `expo-web-browser` (cài bằng `npx expo install`). Kiểm: `tsc`, `expo lint` xanh; phép thử máy chủ `The_mobile_app_learns_its_BlueID_public_client`. **Còn lại**: e2e trên emulator với BlueID dev (cần bản dựng phát triển — Expo Go không chạy OAuth) | `expo-auth-session`, scheme riêng (R1), refresh xoay vòng, `insufficient_claims` | typecheck/lint; e2e trên emulator |
| **B6** API công khai BlueSite — **✅ 2026-12-01** (cách "cấp qua ACL hệ thống", chủ sản phẩm chọn 2026-12-01): thẻ ứng dụng của tenant (`idtyp = app`) chỉ mở `/api/v1/public/*`; ứng dụng là tài khoản ứng dụng trong bản đệm (`users.is_app`, id = service principal, không hiện trong danh sách/tra cứu người); `Site.Read.All` → vai trò `ung_dung_doc` (mục ACL "Chỉ xem" ở gốc mọi site), `Site.ReadWrite.All`/`Lists.ReadWrite.All` → `ung_dung_ghi` ("Chỉnh sửa"); site mới có mục ở lời gọi ứng dụng kế tiếp; vai trò ứng dụng → phạm vi API công khai (`sites.read`, `pages.read`, `lists.read`, `lists.write`, `lists.manage`); không cần giấy phép cá nhân; hai vai trò không gán tay được. Sửa lỗi từ B1: API công khai khai scheme `Bearer` không tồn tại ở chế độ BlueID → thêm bí danh `Bearer` chuyển sang scheme BlueID (thẻ `bsa_`/`bsw_` vẫn chạy). `bsw_` mang tenant: làm cùng B7. Phép thử `BlueIdApplicationTests` (2) | Ứng dụng client credentials của tenant (R6), `bsw_` mang tenant | Phép thử API công khai |
| **B7** Cách ly dữ liệu — làm theo phần nhỏ: **B7a ✅ 2026-12-01** nền tenant: bảng nền tảng `tenants` (id = `tid` BlueID; trạng thái theo sự kiện `tenant.suspended/resumed/deleted`, đã xoá thì không quay lại), `ITenantStore` là nơi duy nhất biết tenant ở đâu (CSDL dùng chung, tiền tố kho tệp `t/<tid>/`, tenant mặc định giữ tiền tố rỗng cho tệp cũ, chỗ cho khoá dữ liệu bọc), `ITenantContext` (BlueID: chỉ từ `tid` của thẻ/phiên; đăng nhập sẵn có: một tenant mặc định — từ B7b là `StableGuid.Tenant` `0193f000-0000-7000-8000-0000000000a1`, id mô hình quyền đã dùng; Worker: việc nền phải nêu tenant), tenant tạo lười ở cổng khi gặp lần đầu (idempotent giữa các nút), tình trạng tenant cho BlueID đọc từ bảng; phép thử `TenantTests`, `BlueIdTenantTests`. **B7b ✅ 2026-12-01** cột `tenant_id` ở mọi bảng nghiệp vụ (80 bảng thêm, các bảng BlueSite kế thừa `TenantEntity` đã có; dòng cũ thuộc tenant mặc định, cột không giữ giá trị mặc định), bộ lọc truy vấn có tên `tenant` (EF Core 10) cho mọi thực thể nghiệp vụ, dòng mới nhận tenant lúc bắt đầu được theo dõi, chuyển tenant bị chặn, thiếu tenant thì ném lỗi; bảng nền tảng ghi rõ (`AppDbContext.PlatformTypes`); mọi chỉ mục duy nhất có `tenant_id` đứng đầu trừ mã băm của thẻ/liên kết (`TokenHash`, `CodeHash`) và khoá ngoại một-một; chuỗi băm nhật ký kiểm toán riêng từng tenant; chủ đề/mẫu site có sẵn (`tenant_id` null) dùng chung; phép thử `TenantTests.Each_tenant_reads_and_writes_only_its_own_rows…`. **B7c ✅ 2026-12-01** SQL viết tay lọc `tenant_id` (quyền/ltree, danh sách 1 triệu mục, tìm kiếm thống nhất, phân tích, việc nền, nhật ký kiểm toán); bảng chỉ ghi bằng SQL (`search.documents`, `analytics.daily_*`) có `tenant_id` (migration `TenantRawTables`); `IAppDbContext.TenantId` cho mã nghiệp vụ; **phép thử quét** `RawSqlTenantScanTests` (đơn vị, danh sách bảng lấy từ mô hình EF): mọi câu lệnh có `FROM/JOIN/UPDATE/INTO` + bảng nghiệp vụ phải nhắc `tenant_id` hoặc đi qua `FromSql` (EF bọc bộ lọc), ngoại lệ ghi lý do và phải còn dùng. **B7d ✅ 2026-12-01** kho tệp: tệp mới của tenant nằm dưới tiền tố của tenant (`ITenantStore.PlacementAsync`; tenant mặc định tiền tố rỗng, tệp cũ không chuyển), khoá ba tầng khoá chủ → khoá tenant (`tenants.wrapped_data_key`, tạo lười, `TenantKeyring`) → khoá từng tệp (`t1:<tenant>:…`); tệp cũ (khoá bọc bằng khoá chủ) vẫn đọc được; quên khoá tenant = xoá mật mã; `IFileContentService` thành scoped. Còn: **B7e ✅ 2026-12-01** (phần mã) SignalR theo tenant (`t:<tid>:…`, cả nhóm thông báo hệ thống), việc Hangfire mang tenant và chạy trong tenant đó, cài đặt tách nền tảng (`system_settings`, khoá `PlatformOnly`) / tenant (`tenant_settings`, giá trị nền tảng là mặc định); quản trị nền tảng và hạn mức theo gói (R7) để B8; **đo lại ✅ 2026-12-01**: `lists-1m` 1 triệu mục đều đạt (p95 lớn nhất 129 ms < 400 ms), k6 tìm kiếm trên 1 triệu tài liệu p95 376 ms (< 1 s), trang chủ p95 26 ms (docs/00 mục 37); **còn chờ**: lượt 5 triệu / 500 tài khoản cần máy riêng. Phạm vi: `tenant_id` mọi bảng, bộ lọc toàn cục, chỉ mục duy nhất, SQL viết tay + **phép thử quét SQL**, cài đặt nền tảng/tenant, kho tệp tiền tố + khoá tenant, hạn mức, SignalR theo tenant, Hangfire theo tenant, `ITenantStore`, quản trị nền tảng/tenant; đo lại hiệu năng | Toàn bộ phép thử hiện có xanh (một tenant); quét SQL; đo `lists-1m`, k6 5 triệu |
| **B8** Mở nhiều tenant — làm theo phần nhỏ (docs/00 mục 38): **B8a ✅ 2026-12-01** khoá chính `(tenant_id, id)` cho `permission_levels`/`principals` (mức quyền hệ thống, "Mọi người" giữ id cố định trong mọi tenant), thẻ `bsw_` mang tenant và ký bằng khoá của tenant, thẻ `bsa_` tra trên mọi tenant rồi chạy trong tenant của thẻ (claim `tid`). **B8b ✅ 2026-12-01** khởi tạo tenant lần đầu gặp (vai trò hệ thống + nhãn; không mang danh mục/đơn vị/admin của gói thầu cũ; khoá tư vấn, `tenants.provisioned_at`), khởi động cập nhật vai trò hệ thống của mọi tenant. **B8c-1 ✅ 2026-12-01** cổng nhận mọi tenant có giấy phép BlueDrive (người, phiên BFF, ứng dụng; khởi tạo lần đầu gặp), sự kiện BlueID/tình trạng tenant chạy trong tenant của chúng (tenant chưa khởi tạo: bỏ qua), đồng bộ danh bạ lần lượt từng tenant BlueID; `ITenantSwitch`; yêu cầu ẩn danh tạm thuộc tenant cấu hình (đối tượng tenant khác: không tìm thấy); R14. **B8c-2 ✅ 2026-12-01** yêu cầu ẩn danh chạy trong tenant của đối tượng (liên kết công khai, ONLYOFFICE, khung phần web, vé nội dung), việc định kỳ xếp cho từng tenant đang hoạt động (`EveryTenantJob`, tenant tạm ngừng thì dừng). **B8d ✅ 2026-12-01** `tenant.deleted` → việc `TenantPurger`: xoá mọi dòng của tenant (thứ tự con trước cha theo khoá ngoại của mô hình), tệp dưới tiền tố, rồi quên khoá dữ liệu; nhật ký kiểm toán chỉ cho xoá dòng của đúng tenant đang dọn. **B8e ✅ 2026-12-01** quản trị nền tảng: người vận hành = quản trị viên của tổ chức nền tảng; khoá cài đặt nền tảng chỉ họ sửa; danh sách tổ chức (`/platform/tenants`, trang "Tổ chức"), tổ chức khác thấy 404. **B8f ✅ 2026-12-01** phép thử truy cập chéo (16 đường đọc + ghi + tìm kiếm với id của tenant khác → 404/403, có đối chứng), tính chất phân quyền với hai tenant (dòng của tenant khác không đổi quyết định nào). **Còn chờ**: hai tenant trên hai CSDL qua `ITenantStore` (docs/00 mục 44 — làm khi có tenant cần CSDL riêng). Trước B8f: d vòng đời, e quản trị nền tảng, f truy cập chéo. Phạm vi: Tenant từ `tid`; vòng đời (khởi tạo lười, tạm ngừng/mở, xoá); khách mời | **Truy cập chéo**: người tenant A gọi mọi endpoint (cả BlueSite, tìm kiếm, nội dung, SignalR, liên kết công khai, đồng bộ) với mã của tenant B → 404, không lộ dữ liệu hay số đếm; trùng tên/alias/slug giữa hai tenant đều được, trong một tenant bị chặn; property test phân quyền với hai tenant; hai tenant trên hai CSDL qua `ITenantStore`; e2e: gỡ `site.standard` → mất BlueSite |
| **B9** Gỡ đăng nhập cũ, dữ liệu mẫu — chủ sản phẩm đồng ý push dù máy thử nghiệm mất đăng nhập tới B10 (2026-12-01); làm theo phần nhỏ: **B9a ✅ 2026-12-01** cả bộ phép thử tích hợp chạy với BlueID (bộ phát thẻ giả, danh bạ giả, đăng ký thiết bị BlueID; phép thử bỏ/đổi ghi ở docs/00 mục 45; tìm và sửa lỗi xoá từ xa thiết bị BlueID). **B9b-1 ✅ 2026-12-01** API chỉ còn BlueID (bỏ cờ chế độ, JWT cục bộ, endpoint đăng nhập/phiên/OAuth cục bộ/sửa người-nhóm-đơn vị; ONLYOFFICE Desktop mở trang soạn thảo web); máy thử nghiệm: API không khởi động tới B10. **B9b-2 ✅ 2026-12-01** gỡ mã/bảng/cột/cài đặt đăng nhập cũ (migration `RemoveLocalSignIn`), khách = khách mời BlueID (chia sẻ theo email chỉ tìm người/khách đã có trong danh bạ), không còn `admin` cục bộ (docs/00 mục 47; các lớp Sync*/Taxonomy/Tenant/UnifiedSearch chưa chạy lại cục bộ, để CI kiểm). **B9b-3 ✅ 2026-12-05** gỡ thẻ cá nhân `bsa_` (tích hợp = ứng dụng BlueID, B6) và mã quyền `session.*` (docs/00 mục 48). **B9c-1 ✅ 2026-12-06** web chỉ còn BFF BlueID, quản trị người/nhóm/đơn vị chỉ xem + vai trò, e2e đăng nhập qua BlueID dev (docs/00 mục 49). **B9c-2 ✅ 2026-12-06** desktop và công cụ đo chỉ đăng nhập BlueID (docs/00 mục 50). **B9c-3 ✅ 2026-12-06** di động chỉ BlueID (mục 51). **B9d-1 ✅ 2026-12-06** dữ liệu mẫu theo tổ chức BlueID, compose và script cài đặt trỏ BlueID (mục 52). **B9d-2 ✅ 2026-12-06** tài liệu hướng dẫn theo BlueID (mục 53). **B9d-3 ✅ 2026-12-06** công cụ đo tải/hiệu năng đăng nhập qua BlueID giả dùng chung (mục 54). B9 xong. **B10** chủ sản phẩm chọn dựng BlueID lên chính VM (2026-12-06): bộ triển khai `deploy/vm/blueid/` (README). 2026-12-06: **sao lưu** CSDL BlueDrive trước B10 = `~/backups-b10/bluedrive-truoc-b10-20261205-2215.dump` trên VM (pg_dump -Fc, 140 bảng; tệp lưu trữ giữ nguyên trong volume); image BlueID `a79d1e6` nạp; BlueID chạy trên VM (`~/BlueID`, 5 container healthy, ~430 MB); chưa có DNS `id.bluestar.com.vn` nên BlueID chạy **tạm** ở `https://id.14-225-83-93.sslip.io` (tên sslip.io tự trỏ về IP máy; BID_HOST của BlueID + BLUEID_ISSUER/HOSTNAME của BlueDrive); Caddy dùng chung có site `blueid.caddy` và mạng `blueid_default` (ghi vào `~/proxy/docker-compose.yml`, bản lưu `.bak-truoc-them-blueid-20261206`); `admin@acme.test` có Drive.Admin + Site.Admin; CSDL BlueDrive dựng lại với `SEED_DEMO=true`; đăng nhập web qua BlueID chạy (sửa nginx: header `/signin-oidc` lớn; sửa dữ liệu mẫu: tenant BlueID không có danh mục của gói thầu cũ; tenant mới đánh thức vòng danh bạ); dữ liệu mẫu `acme.test` đủ (5 người, 2 Space, tệp mọi loại, site `tin-tuc-dan-so`); e2e chỉ đọc vào máy thử nghiệm 32/32 (`blueid.spec`, `pages.spec`). **B10 ✅ 2026-12-06**: DNS có → BlueID chuyển sang `https://id.bluestar.com.vn` (chứng chỉ Let's Encrypt, discovery đúng issuer). BlueID không đổi được issuer khi đã có dữ liệu (`scope_taken`, README "Lưu ý") nên dựng lại BlueID và CSDL BlueDrive (chỉ có dữ liệu mẫu, không ai thao tác; sao lưu trước: `~/backups-b10/bluedrive-truoc-doi-ten-blueid-20261206-0118.dump`, `blueid-truoc-doi-ten-20261206-0118.dump`); Drive.Admin/Site.Admin gán lại; dữ liệu mẫu nạp ngay sau lần đăng nhập đầu; e2e chỉ đọc 32/32. Còn ngoài B10: máy chủ thư của BlueID (`BID_SMTP_*`) — chủ sản phẩm quyết định 2026-12-06 chờ BlueMail chính thức `mail.bluestar.com.vn` (không dùng stack thử `bm`): người gửi `noreply@mail.bluestar.com.vn` (người BlueID có giấy phép thư, mật khẩu ứng dụng BlueID), `smtp.mail.bluestar.com.vn:587` STARTTLS; phiên BlueMail báo khi sẵn sàng; R14 đã đóng (docs/00 mục 55). 2026-12-06: image BlueID trên VM nâng `a79d1e6` → `7d9950b` (có bản sửa đổi issuer BUG-125; sao lưu trước `~/backups-b10/blueid-truoc-nang-7d9950b-20261206-0247.dump`), giữ dữ liệu, e2e chỉ đọc đạt. Phạm vi: Migration gỡ bảng/cột đăng nhập cũ (mật khẩu, phiên, refresh token, `OAuthAuthorizationCode`, `Guest`/`GuestOtp`, `AppToken` `bsa_`…), gỡ cờ, `TokenService`, `PasswordService`, `ConnectAuthorizePage`; seeder dữ liệu mẫu cho `bluemail.test` và `acme.test` (Drive cá nhân, Space, site BlueSite, tệp, quyền theo `sub` có giấy phép); `CLAUDE.md`, PROMPT, hướng dẫn cài đặt/quản trị/sử dụng; compose production trỏ BlueID | Toàn bộ đơn vị, tích hợp, web, e2e, mobile, desktop |
| **B10** Máy thử nghiệm (**hỏi trước**) | `scripts/backup-now` một lần, ghi tên bản sao lưu vào tài liệu này; máy đó cần một BlueID chạy được; xoá CSDL; đẩy bản mới; nạp dữ liệu mẫu | Sức khoẻ, e2e trên bluedrive.bluestar.com.vn |

**B2 e2e ✅ 2026-12-06** (`web/e2e/blueid-revocation.spec.ts`, BlueID dev `7d9950b`): một người đăng nhập web (BFF) và BlueDrive Desktop
(đăng nhập + ghi danh + `/hubs/sync`), quản trị viên khoá người đó ở cổng quản trị BlueID → phiên web bị từ chối sau 246 ms, thẻ desktop
sau 247 ms (`401 insufficient_claims`, `token revoked: user_disabled`, kèm `claims` để đăng nhập lại), kết nối SignalR của web và desktop
đóng sau ~50 ms; phép thử mở khoá lại người đó khi xong. Chạy: `E2E_BASE_URL=http://localhost:5200 E2E_BLUEID_PASSWORD=… npx playwright test
e2e/blueid-revocation.spec.ts` (người bị khoá: `E2E_BLUEID_REVOKE_USER`, mặc định người thứ ba của `E2E_BLUEID_MEMBERS`). Lần chạy có một
sản phẩm khác đăng ký ở BlueID dev mà không chạy thì sự kiện tới chậm tới 18 s — phía BlueID, yêu cầu **R15** (mục 6, BlueID đã sửa ở `f4df8de`).

### Thiết kế B4 — desktop + ONLYOFFICE desktop (2026-11-30, theo hợp đồng 1.19 mục 3.1, 4; `docs/12` mục 4)

- **Máy khách**: máy khách công khai `bluedrive-desktop` (`"type": "public"`), redirect `http://127.0.0.1:{cổng}/oauth/callback` (cổng bất kỳ, không
  `localhost`), PKCE S256, phạm vi `openid profile email offline_access drive.read drive.write`, `resource` BlueDrive, `claims` có `xms_cc: cp1`
  (và `nbf` khi bị thách thức lại). Refresh xoay vòng ở token endpoint của BlueID: **một** lần làm mới cho mọi lời gọi song song (đã có
  `DeviceAuthHandler` khoá một lần); dùng lại refresh token cũ = BlueID thu hồi cả chuỗi.
- **Cấu hình**: desktop hỏi `GET /api/v1/auth/desktop` (ẩn danh) → `{ issuer, clientId, resource, scopes }`; discovery đọc từ issuer. Desktop
  không cần biết BlueID trước.
- **Thiết bị** (thay `/connect/token` của BlueDrive): sau khi có thẻ BlueID, desktop gọi `POST /api/v1/sync/devices/register` (thẻ BlueID; tên,
  hệ điều hành, phiên bản, `machineId`) → `{ deviceId, deviceSecret }` — cùng luật "một thiết bị mỗi bản cài" như cũ, bí mật thiết bị cho xoá từ
  xa có chữ ký giữ nguyên. Mỗi lời gọi API/SignalR mang `X-BlueDrive-Device: <deviceId>` (SignalR WebSocket: tham số `device`); cổng BlueID của API
  nhận nó chỉ khi thiết bị thuộc `sub` của thẻ và còn hoạt động, rồi đặt claim `did` như thẻ cũ (`ICurrentUser.DeviceId`, `SyncHub`, LAN sync,
  ONLYOFFICE desktop không đổi). Thiết bị bị thu hồi/xoá → `403` mã `device_revoked`: desktop dừng đồng bộ (như `invalid_grant` cũ).
- **Thu hồi BlueID** (`401 insufficient_claims`, B2 đóng SignalR): desktop tạm dừng đồng bộ, mời đăng nhập lại với `claims` của thách thức.
- **ONLYOFFICE Desktop Editors** (`onlyoffice-provider`) dùng cùng thẻ của BlueDrive Desktop (vé mở tài liệu do BlueDrive cấp như cũ).
- Đăng nhập cũ của desktop (`/connect/authorize`, `ConnectAuthorizePage`, `OAuthAuthorizationCode`) trả 404 ở chế độ BlueID, gỡ ở B9.

### Chạy dev với BlueID (B1)

API: `BlueId__Issuer=https://id.blue.test:54443/`, `BlueId__Resource=https://api.drive.blue.test`,
`BlueId__ClientId=bluedrive`, `BlueId__KeyFile=<BlueID>/deploy/dev/products/bluedrive.key.pem`, `BlueId__KeyId=bluedrive-1`,
`BlueId__TenantId=01a210db-b3a9-7fcb-bc4d-3ae79c58ba32` (acme.test trên BlueID dev máy này — lấy từ log "Từ chối đăng nhập: tenant …" khi
chưa biết), `BlueId__CaFile=<root.crt của Caddy BlueID dev>`, `BlueId__DevHosts=id.blue.test=127.0.0.1` (không cần sửa hosts),
`ReverseProxy__TrustedProxies=127.0.0.1/32`. Web: `VITE_BACKEND=http://127.0.0.1:5132 npx vite --port 5200` (cổng đã đăng ký ở BlueID dev).
Worker: cùng biến môi trường **và `DOTNET_ENVIRONMENT=Development`** (generic host, không đọc `ASPNETCORE_ENVIRONMENT`: thiếu thì chạy như Production, bật mã hoá khi lưu và mọi việc nền lỗi "thiếu khóa chủ STORAGE_MASTER_KEY"), `dotnet run --project src/BlueDrive.Worker` (ảnh thu nhỏ, việc nền). E2E: `E2E_BASE_URL=http://localhost:5200
E2E_BLUEID_PASSWORD=… npx playwright test` (`admin@acme.test` cần vai trò ứng dụng `Drive.Admin` + `Site.Admin` ở BlueID; người khác: `E2E_BLUEID_MEMBERS`).
`product-clients.json` của máy (BlueID `deploy/dev/products/`, không thuộc git): `bluedrive-desktop` phải khai
`http://127.0.0.1/oauth/callback` đúng như docs/12 mục 4 — tệp mẫu `product-clients.example.json` của BlueID ghi `/callback`, chép nguyên thì
BlueID từ chối đăng nhập desktop (`invalid_request`, "not a valid redirect_uri"); BlueID chỉ đọc tệp lúc `dev-run.sh web` khởi động.
E2E `picker.spec.ts`: API cần `Picker__AllowedOrigins=http://localhost:5200` (origin của web thử), thiếu thì bộ chọn từ chối và phép thử hết giờ.

ONLYOFFICE cho e2e khi stack `deploy/` đang chạy: dùng luôn Document Server của nó thay vì bật thêm (~1,5 GB) — `OnlyOffice__PublicUrl`/`InternalUrl=http://127.0.0.1:8088/office`, `OnlyOffice__CallbackBaseUrl=http://host.docker.internal:<cổng API>`, `OnlyOffice__JwtSecret` = `ONLYOFFICE_JWT_SECRET` của `deploy/.env` (đọc lúc chạy, không chép ra tệp). CSDL dev: PostgreSQL cài trên Windows giữ `127.0.0.1:5432`, Docker Desktop không chuyển `::1:5432` → chạy CSDL thử ở cổng khác (vd. `55433`).
Thử chung với sản phẩm khác trên cùng máy (bộ chọn tệp, WOPI): trình duyệt gửi cookie của `localhost` cho **mọi cổng**, nên cookie phiên của
BlueMail (5173) cộng cookie OIDC của Drive làm `/signin-oidc` trả **431** — chạy web với `NODE_OPTIONS=--max-http-header-size=65536` và API với
`Kestrel__Limits__MaxRequestHeadersTotalSize=65536` (chỉ dev; máy thật mỗi sản phẩm một tên miền). `webUrl` trả cho sản phẩm khác lấy từ
`App:PublicBaseUrl` (mặc định dev 5173 = cổng của BlueMail) → đặt `App__PublicBaseUrl=http://localhost:5200`. WOPI dev: `Wopi:FilesBaseUrl` và
`Wopi:Issuer` = `http://localhost:5132` (`appsettings.Development.json`), khớp `BaseUrl` khai ở BlueOffice dev. E2E `wopi.spec.ts` (mở .docx
bằng BlueOffice để xem, rồi sửa + Ctrl+S → phiên bản mới; BlueOffice dev chạy ở 5310) chỉ chạy khi `E2E_BLUEOFFICE=1`, CI bỏ qua.

**BlueSite ở địa chỉ riêng** (`Sites__BaseUrl=https://bluesite.blue.test`, đã đăng ký ở BlueID dev): cookie `__Host-` cần HTTPS và CSP thật chỉ có ở bản dựng, nên
chạy bản dựng sau `deploy/nginx.conf` (thay `api:8080` bằng `host.docker.internal:<cổng API>`, bỏ `${BLUEOFFICE_ORIGIN}`) và một Caddy `tls internal` cho
`bluesite.blue.test`, `*.bluesite.blue.test` ở `127.0.0.1:5443`; `ReverseProxy__TrustedProxies` thêm dải mạng Docker. Rồi
`E2E_BLUESITE_DOMAIN=bluesite.blue.test E2E_BLUEID_PASSWORD=… npx playwright test site-address --project=desktop --no-deps` (hai tổ chức `acme` và `beta-mail`;
tên `bluemail` là tên dành riêng nên không có địa chỉ).

## 5. Phép thử bắt buộc (tổng hợp)

- Tích hợp: bộ phát thẻ giả đúng hợp đồng (chỉ trong `tests/`), toàn bộ phép thử phân quyền hiện có xanh, kể cả property test so
  `ReferencePermissionEvaluator`, chạy với dữ liệu **hai tenant**.
- Truy cập chéo mọi endpoint (danh sách endpoint sinh từ bảng định tuyến, không viết tay, để endpoint mới tự vào phép thử).
- Quét SQL viết tay thiếu `tenant_id`.
- e2e với BlueID dev thật: đăng nhập web, desktop, di động; khoá người → mọi phiên (web, SignalR, desktop đang đồng bộ) bị ngắt < 5 s;
  thêm người vào nhóm → quyền trên tệp đổi; gỡ `site.standard` → mất BlueSite.
- Dữ liệu mẫu: cả `bluemail.test` và `acme.test` đều có Drive, Space, site, tệp riêng.

## 6. Yêu cầu gửi BlueID (hợp đồng 1.18 chưa có; BlueDrive không tự đoán)

- **R1. Máy khách công khai của sản phẩm** (BlueID đang làm trong hợp đồng 1.19) (desktop BlueDrive + ONLYOFFICE desktop, di động BlueDrive): `token_endpoint_auth_method =
  none`, PKCE bắt buộc, redirect loopback `http://127.0.0.1/callback` (cổng bất kỳ) và scheme `vn.bluestar.bluedrive:/oauth`, phạm vi
  `openid profile email offline_access drive.read drive.write` (+ BlueSite, R2), `resource` BlueDrive, refresh xoay vòng, first-party.
  `product-clients.json` (D36) chỉ mô tả ứng dụng `private_key_jwt`: cần trường khai máy khách công khai (hoặc tệp riêng). Cùng nhu cầu
  với R3 của BlueMail.
- **R2. BlueDrive và BlueSite là một tài nguyên.** Đề xuất của chủ sản phẩm (2026-11-30): gộp hai tài nguyên `https://api.drive.<domain>`
  và `https://api.site.<domain>` thành **một** tài nguyên BlueID (phạm vi `drive.read`, `drive.write`, `site.read`, `site.write`,
  `site.manage`; giấy phép `drive.standard`, `site.standard`; vai trò `Drive.Admin`, `Site.Admin`), vì hai bên chạy chung một máy chủ,
  một ứng dụng web, một lần đăng nhập — như OneDrive và SharePoint của Microsoft. Một thẻ mang đủ `lic`/`roles` của cả hai; không phải
  đổi `resource` giữa chừng. Cách khác nếu BlueID không gộp: ứng dụng `bluedrive` được xin thẻ cho cả hai tài nguyên (refresh token
  đổi `resource`, hợp đồng 3.2).
- **R3. Địa chỉ thật của tình trạng tenant ở dev** (`{identifier}/blueid/tenants/{tid}/status` với `https://api.drive.blue.test` không
  trỏ về máy dev) — như R4 của BlueMail.
- **R4. Cây đơn vị tổ chức**: đọc đơn vị (`id`, `parentId`, tên) và delta của chúng; sự kiện khi đơn vị/người đổi đơn vị (BlueDrive cấp
  quyền "đơn vị và đơn vị con").
- **R5. Danh bạ/delta của từng tenant cho ứng dụng nền tảng** — giống R5 của BlueMail (thẻ client credentials hiện mang `tid` của tenant
  nền tảng): tham số chọn tenant ở client credentials, hoặc delta toàn nền tảng có `tenantId` + cách liệt kê tenant.
- **R6. Ứng dụng của tenant gọi API BlueSite**: vai trò ứng dụng cho thẻ `idtyp = app` (vd. `Site.Read.All`, `Site.ReadWrite.All`,
  `Lists.ReadWrite.All`) trong khai báo tài nguyên BlueSite — hiện chỉ có `Site.Admin`.
- **R7. Hạn mức theo gói**: dung lượng của tenant theo SKU/gói (vd. `GET /internal/v1/tenants/{tid}/subscriptions` có `storageQuotaBytes`),
  hoặc xác nhận để sản phẩm tự cấu hình.
- **R8. Sự kiện tenant mới / gói được bật** (`tenant.created` hoặc `subscription.changed` cho SKU của tài nguyên) để khởi tạo tenant
  không phải chờ người đầu tiên.
- **R9. Gán giấy phép/vai trò bằng API** cho seeder và e2e (như R2 của BlueMail), hoặc dữ liệu mẫu BlueID dev gán sẵn `drive.standard`,
  `site.standard` cho một nhóm người mẫu.

**Trạng thái R1–R9 (đọc hợp đồng 1.20, 2026-11-30)**: R1 máy khách công khai (1.19, `"type": "public"`), R2 một tài nguyên cho BlueDrive +
BlueSite (1.19, `BID_RESOURCE_SITE` bỏ), R3 `tenantStatusBaseUrl` (1.19), R4 `GET /directory/v1/orgUnits` + `orgUnits/delta` + `org_unit.*`
(1.19–1.20), R5 client credentials `tenant=<tid>` + `IBlueIdTenants` (1.19–1.20), R6 `Site.Read.All`/`Site.ReadWrite.All`/`Lists.ReadWrite.All`
(1.19), R7 `skuLimits`/`limits` (1.20), R8 `tenant.subscription_changed` (1.19), R9 `POST|DELETE /directory/v1/users/{id}/licenses` (1.19) — đều
đã có trong hợp đồng; mỗi bước dùng tới thì đối chiếu lại mục tương ứng.

**Yêu cầu về tài liệu của gói `BlueID.AspNetCore`** (2026-11-30, chỉ đạo của chủ sản phẩm: BlueDrive chỉ dựa vào `docs/05` và `docs/11`;
điều nào cần mà tài liệu chưa ghi thì xin BlueID cam kết, không làm giả định trong mã. Chủ sản phẩm đã nhờ BlueID viết tài liệu tham chiếu
cho gói; có tài liệu thì đối chiếu lại B2 và các phép thử `BlueIdPackageContractTests`):

- **R10. Hợp đồng của hai điểm mở rộng** `IBlueIdRevocations` và `IBlueIdEventStore`: ý nghĩa từng phương thức (`RevokeUserAsync(tid, sub,
  toe, reason)`, `RevokeSessionsAsync`, `SuspendTenantAsync`, `ResumeTenantAsync`, `CheckAsync`; `SeenAsync`, `LastSeqAsync` khi chưa có thì
  trả gì, `MarkAsync`), gói gọi chúng khi nào và theo thứ tự nào, giá trị `reason` nào được dùng (BlueDrive đang theo lý do của hợp đồng 7.6),
  `MarkAsync` có cần nguyên tử với `SeenAsync` không; thu hồi người theo `sub` hay theo cặp (`tid`, `sub`); ý nghĩa các trường của
  `BlueIdEvent` (`Type` không có tiền tố/phiên bản, `Version`, `Seq`, `Toe`, `Payload`).
- **R11. Danh sách đầy đủ sự kiện gói tự ghi thu hồi** trước handler. `docs/11` liệt kê `user.disabled`, `user.deleted`, `user.sessions_revoked`,
  `user.credentials_changed (password)`, `tenant.suspended/resumed`; chưa nói `tenant.deleted` (hợp đồng 7.5: từ chối mãi mãi),
  `app.consent_revoked`, `user.sessions_revoked` có `sessionIds` ghi thu hồi theo phiên hay theo người. BlueDrive tạm tự ghi `tenant.deleted`.
- **R12. Cách sản phẩm lấy thẻ ứng dụng và metadata của BlueID qua gói** (client credentials `private_key_jwt` cho `/directory`, `/internal`,
  đệm thẻ, HttpClient dùng `BackchannelHandler`), nếu gói có thì công bố; chưa công bố thì BlueDrive tự làm theo hợp đồng mục 10 (đang làm vậy).
- **R13. Xử lý sự kiện khi sản phẩm chạy nhiều nút**: `docs/11` nói "xử lý tuần tự" nhưng không nói phạm vi (một tiến trình hay mọi nút
  dùng chung kho), có khoá phân tán không, một sự kiện giao trùng tới hai nút cùng lúc có thể tới handler hai lần không. BlueDrive giả định
  **có thể** (handler idempotent); xin BlueID ghi rõ, hoặc thêm vào `IBlueIdEventStore` một thao tác nhận-giữ nguyên tử.

- **R14. Dạng chuỗi của `tid` (B8c, 2026-12-01)**: BlueDrive chạy nhiều tenant, lưu tenant theo GUID và gọi lại `/directory/v1` của từng tenant
  bằng `tid` dựng lại từ GUID (chữ thường, có gạch: `0b9f3c1e-…`). Hợp đồng nói `tid` là GUID nhưng không nói dạng chữ; xin BlueID ghi rõ
  `tid` luôn ở dạng chữ thường có gạch (hoặc đường dẫn danh bạ không phân biệt hoa thường).
  **Đã trả lời 2026-12-06** (docs/05 mục 1 quy tắc 4, hợp đồng 1.21): mã là chuỗi mờ, so nguyên chuỗi; BlueDrive đọc qua `BlueIdIds.TryParse`
  (chỉ nhận chuỗi Guid ghi lại y hệt) — docs/00 mục 55.
- ✅ **R15. Một sản phẩm không trả lời làm chậm sự kiện của mọi sản phẩm (2026-12-06, e2e `blueid-revocation.spec.ts`)** — **BlueID đã sửa
  (commit `f4df8de`, BUG-130, báo 13/12/2026)**: `EventPusher` giao mỗi tài nguyên một làn riêng; `docs/05` 7.3 ghi p95 < 5 s tính cho từng
  tài nguyên (không đổi nghĩa, không tăng phiên bản), BlueDrive không cần kéo song song với đẩy. Còn: chạy lại e2e khi BlueID dev chạy bằng
  `main` mới — **đã chạy lại 13/12/2026** với BlueID dev chạy `f4df8de`: phiên web bị từ chối sau 748 ms, thẻ desktop 747 ms,
  SignalR của web/desktop đóng sau ~340 ms. Mô tả ban đầu: trên BlueID dev
  (`7d9950b`), khoá một người lúc 13:15:49.763 → `user.disabled` tới BlueDrive lúc 13:16:08 (lần gửi đầu, `attempts = 1`): 18,6 s, trong khi
  hợp đồng 7.3 hẹn p95 < 5 s. Log của BlueID: các lần gửi tới BlueChat dev (`localhost:5180`, không chạy) mỗi lần mất ~4,1 s, và lô gửi đi
  sau phải chờ lô trước xong hết. Xin BlueID: mục tiêu p95 < 5 s giữ được cho một tài nguyên dù tài nguyên khác chậm/không trả lời
  (ghi rõ trong 7.3), hoặc nói sản phẩm phải dùng kéo (7.4) song song với đẩy để có 5 s. Trong lúc chờ: phần BlueDrive tự lo đã đạt —
  back-channel logout tới ngay, phiên web và kết nối SignalR của web bị ngắt trong ~1 s; thẻ desktop và `/hubs/sync` bị ngắt ngay khi
  sự kiện tới (phép thử tích hợp `BlueIdEventTests`/`BlueIdDesktopTests`).
- **R16. Trình duyệt trên thiết bị không được quản lý (2026-12-23, cho OD-086 / SP-296)**: SharePoint cho quản trị viên chọn, với thiết bị không được quản lý: truy cập
  đầy đủ, chỉ xem trên web (không tải, in, đồng bộ) hoặc chặn. BlueDrive tự làm được phần hạn chế, nhưng không biết thiết bị nào được quản lý: hợp đồng BlueID
  chưa có thông tin này. Xin BlueID: (1) cách tổ chức đánh dấu thiết bị được quản lý và cách trình duyệt chứng minh nó chạy trên thiết bị đó; (2) một claim trong
  thẻ, có cả ở phiên web, cho biết thiết bị được quản lý hay không, và "không biết" khác với "không"; (3) điều gì xảy ra khi trạng thái đổi giữa phiên (sự kiện
  hay chờ làm mới thẻ). Chưa có trả lời thì BlueDrive không tự đoán theo tên trình duyệt hay cookie.
  **Đã có ở hợp đồng 1.56** (2026-12-23, `docs/05` mục 8.7): claim `managed_device`; BlueDrive dùng ở `DevicePolicy` (vắng = không phải của tổ chức).
- **R17. Tên ngắn của tổ chức làm địa chỉ BlueSite ✅ (hợp đồng 1.80, mục 13.53, 2026-12-25)**: `slug`, `formerSlugs` ở `GET /internal/v1/tenants`, sự kiện
  `tenant.slug_changed`; một địa chỉ nhận đăng nhập chung và một địa chỉ sau đăng xuất cho mọi tổ chức. Quyết định phía BlueDrive: `docs/00`.

**R10–R13 đã được BlueID trả lời (hợp đồng 1.20, 2026-11-30)**: `docs/11` mục 7 "Tham chiếu gói `BlueID.AspNetCore`" (đảm bảo có phép thử,
điều không được dựa vào, nhiều máy chủ, mẫu bộ lưu PostgreSQL/Valkey) và chú thích XML trong gói 1.20.0. B2 đã đối chiếu lại: `tenant.deleted`
do gói ghi thu hồi (R11) nên handler thôi tự ghi; thẻ ứng dụng dùng `BlueIdTokenClient` + `BlueIdDefaults.HttpClient` đã công bố (R12) thay
cho mã tự viết; thu hồi phiên/tenant cũng "không yếu đi"; gói không có khoá phân tán, một sự kiện có thể tới handler hai lần (R13) — handler
vốn idempotent; luật bộ lưu (R10) khớp `PgBlueIdEventStore`/`PgBlueIdRevocations`. `BlueIdPackageContractTests` bám các đảm bảo đó (thêm:
`tenant.deleted`, các sự kiện **không** ghi thu hồi, handler lỗi → đúng 500).

Trong lúc chờ: R1 chặn B4–B5 (làm phần mã với bộ phát thẻ giả), R2 chặn BlueSite trong BFF (tạm: thẻ BlueDrive + kiểm `lic` khi R2 có),
R5 chặn đồng bộ delta (tạm: thẻ + sự kiện), R4 chặn quyền theo đơn vị con (tạm: một cấp), R7/R8 có cách tạm như mục 3.7.

## 7. Rủi ro

| Rủi ro | Cách giảm |
|---|---|
| Khối lượng lớn: 111 bảng, 57 lời gọi SQL viết tay, desktop + di động + web cùng đổi | Thứ tự B1→B9, mỗi bước xanh mới đi tiếp; phép thử quét SQL và truy cập chéo sinh từ mã chứ không viết tay |
| Hiệu năng giảm khi thêm `tenant_id` vào chỉ mục và bộ lọc | `tenant_id` đứng đầu chỉ mục; đo lại `lists-1m` (p95 < 400 ms) và k6 5 triệu (tìm kiếm p95 < 1 s) ở B7 |
| Bộ lọc toàn cục bị bỏ qua (`IgnoreQueryFilters`, SQL tay, việc nền không có ngữ cảnh) | Phép thử quét; `ITenantContext` thiếu → ném lỗi (không mặc định "tất cả"); việc nền bắt buộc tenant |
| Phép thử SQLite (property test) và bộ lọc theo tenant | Chạy property test trên cả hai tenant trong cùng CSDL |
| Yêu cầu BlueID (R1–R9) chưa có | Làm phần mã với bộ phát thẻ giả; báo chủ sản phẩm khi một yêu cầu chặn e2e |
| Máy dev thiếu RAM khi chạy BlueID dev + BlueDrive + phép thử | Chạy theo nhóm (đã gặp: `docs/00`, CLAUDE.md); báo số đo cụ thể |
| Mất dữ liệu trên máy thử nghiệm | Đã duyệt (quyết định a); `backup-now` trước, hỏi trước khi xoá |

## 8. Đã duyệt (2026-11-30)

1. Kế hoạch mục 3 và thứ tự B0–B10.
2. R1–R9 chuyển cho phiên BlueID (đọc thẳng tệp này). R1 BlueID đang làm trong hợp đồng 1.19; R2 theo đề xuất gộp một tài nguyên.
   Trong lúc chờ R1, R2, R5: làm B0.
3. Tenant quản trị nền tảng: **tenant nền tảng của BlueID** (người điều hành = thẻ có `tid` của tenant đó + `Drive.Admin`).
4. Scheme di động: **`vn.bluestar.bluedrive`** (`vn.bluestar.bluedrive:/oauth`). `mobile/app.json` hiện có mã `vn.gov.danso.bluedrive`
   (gói thầu cũ); chủ sản phẩm chọn (2026-11-30) **đổi mã ứng dụng Android/iOS sang `vn.bluestar.bluedrive`** — ứng dụng mới trên cửa
   hàng, người dùng cài lại. Làm ở B5.
