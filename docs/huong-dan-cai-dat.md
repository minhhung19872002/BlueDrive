# Hướng dẫn cài đặt BlueDrive

Tài liệu dành cho cán bộ kỹ thuật triển khai hệ thống trên máy chủ cloud của Chủ đầu tư.

## 1. Yêu cầu máy chủ

| Thành phần | Tối thiểu (theo HSMT 3.4) |
|---|---|
| CPU | 8 core |
| RAM | 16 GB |
| Ổ cứng | 520 GB SSD |
| Hệ điều hành | Ubuntu Server 22.04/24.04 LTS (khuyến nghị) hoặc Windows Server 2022 có Docker |
| Phần mềm | Docker Engine 24+ và Docker Compose v2, Git |
| Mạng | 01 IP tĩnh; mở cổng 80 và 443 (chỉ hai cổng này ra Internet) |

Phân bổ tài nguyên mặc định (`deploy/docker-compose.yml`): ONLYOFFICE 4 GB, PostgreSQL 3 GB, API 2 GB, Worker 2 GB, ClamAV 3 GB (nếu bật), web/Caddy 256 MB mỗi dịch vụ.

## 2. Cài đặt nhanh (một lệnh)

```bash
git clone https://github.com/minhhung19872002/BlueDrive.git /opt/bluedrive
cd /opt/bluedrive
BLUEID_ISSUER=https://id.example.gov.vn/ BLUEID_RESOURCE=https://api.drive.example.gov.vn \
BLUEID_PLATFORM_TENANT_ID=<guid> BLUEID_KEY=/secure/bluedrive.key.pem \
  ./scripts/install.sh drive.example.gov.vn admin@example.gov.vn     # Linux
# hoặc trên Windows:  pwsh -File scripts/install.ps1 -Domain drive.example.gov.vn -AcmeEmail admin@example.gov.vn `
#   -BlueIdIssuer https://id.example.gov.vn/ -BlueIdResource https://api.drive.example.gov.vn -BlueIdPlatformTenant <guid> -BlueIdKeyFile C:\secure\bluedrive.key.pem
```

Script sẽ:
1. Kiểm tra Docker.
2. Tạo `deploy/.env` từ `deploy/.env.example` với **các khóa bí mật ngẫu nhiên** (mật khẩu CSDL, JWT, ONLYOFFICE, khóa chủ mã hóa AES-256)
   và cấu hình đăng nhập BlueID (mục 2a); chép khoá riêng của client vào `deploy/blueid/client.key.pem`.
3. Build và khởi động toàn bộ dịch vụ: `postgres`, `api`, `worker`, `web`, `onlyoffice`, `reverse-proxy` (Caddy).
4. Chờ tới khi `/health` báo `Healthy`.

Khi có tên miền, Caddy tự cấp và gia hạn chứng chỉ TLS Let's Encrypt (bản ghi DNS A của tên miền phải trỏ về IP máy chủ trước khi chạy). Không có tên miền: để trống tham số, hệ thống chạy HTTP trên cổng 80 (chỉ dùng thử nghiệm nội bộ).

Các tùy chọn khác của `install.ps1`: `-HttpPort 8088` (đổi cổng), `-Demo` (dữ liệu mẫu), `-EnableClamAv` (bật quét mã độc).

### 2a. Đăng nhập: BlueID

BlueDrive không có tài khoản, mật khẩu riêng: mọi người đăng nhập qua **BlueID** (OpenID Connect, docs/chuyen-sang-blueid.md). Trước khi
cài, nhờ quản trị BlueID đăng ký sản phẩm BlueDrive và gửi lại:

| Biến `.env` | Ý nghĩa |
|---|---|
| `BLUEID_ISSUER` | Issuer đúng như discovery (có `/` cuối) |
| `BLUEID_RESOURCE` | Mã tài nguyên BlueDrive (`aud` của thẻ) |
| `BLUEID_CLIENT_ID`, `BLUEID_KEY_ID` | Client bảo mật của BlueDrive và mã khoá (`private_key_jwt`) |
| `BLUEID_KEY_FILE` | Tệp khoá riêng PEM của client — **chỉ** nằm trên máy chủ này, gắn chỉ đọc vào api/worker |
| `BLUEID_PLATFORM_TENANT_ID` | Tenant nền tảng (người vận hành); tổ chức khác được phục vụ khi có giấy phép BlueDrive |
| `BLUEID_EVENT_BEARER_TOKEN` | Thẻ BlueID gửi kèm sự kiện đẩy (nếu cấu hình) |

Địa chỉ quay về cần đăng ký ở BlueID: `<PUBLIC_BASE_URL>/signin-oidc`, `/signout-callback-oidc`, nhận sự kiện tại `/blueid/events`;
client công khai `bluedrive-desktop` (loopback `http://127.0.0.1/oauth/callback`) và `bluedrive-mobile` (`vn.bluestar.bluedrive:/oauth`).

BlueDrive từng không nhận được sự kiện của BlueID (sai cấu hình, ngừng lâu): đặt `BLUEID_POLL_EVENTS=true` trong `deploy/.env` rồi `docker compose up -d` để lấy lại các sự kiện chưa giao được trong 10 ngày gần nhất.

Máy chủ đã có reverse proxy khác chiếm cổng 80/443: cài BlueDrive ở cổng khác rồi cho proxy đó chuyển tiếp tới container `bluedrive-reverse-proxy-1:80` (nối proxy vào mạng `bluedrive_default`):
```bash
HTTP_PORT=8098 HTTPS_PORT=8448 PUBLIC_BASE_URL=https://drive.example.gov.vn ./scripts/install.sh
echo 'TRUSTED_PROXIES=172.16.0.0/12' >> deploy/.env && (cd deploy && docker compose up -d)   # giữ X-Forwarded-Proto=https của proxy ngoài
```

> **QUAN TRỌNG**: sao lưu tệp `deploy/.env` ra nơi an toàn (két, ổ mã hóa). Mất `STORAGE_MASTER_KEY` thì **không thể giải mã** tệp đã lưu và các bản sao lưu.
>
> **Đổi khóa chủ** (khóa bị lộ, hoặc định kỳ): sao lưu trước, rồi chạy `scripts/rotate-master-key.sh` (Linux) hoặc `scripts/rotate-master-key.ps1` (Windows). **Đừng sửa tay** `STORAGE_MASTER_KEY`: tệp đã lưu sẽ không mở được.
> Script dừng api và worker, bọc lại các khóa dữ liệu trong CSDL bằng khóa mới (tệp không phải mã lại), ghi khóa mới vào `.env` rồi khởi động lại; lỗi giữa chừng thì dữ liệu giữ nguyên theo khóa cũ, chạy lại là tiếp tục được.
> Trước và sau khi đổi, script mở thử mọi tệp; có tệp không mở được bằng khóa mới thì tự quay lại khóa cũ. Kiểm kỹ từng byte (so mã băm) bất cứ lúc nào, không cần dừng hệ thống: trong `deploy/`, `docker compose run --rm --no-deps worker verify-files`.
> Bản sao lưu làm trước khi đổi vẫn cần khóa cũ (`deploy/.env.before-key-rotation-…`), và ai có cả khóa cũ lẫn bản sao lưu cũ vẫn đọc được: sao lưu đầy đủ mới, rồi xóa các bản cũ cùng tệp khóa cũ.

## 3. Cài đặt thủ công

```bash
cd deploy
cp .env.example .env
# sửa .env: SITE_ADDRESS, PUBLIC_BASE_URL, POSTGRES_PASSWORD, JWT_SECRET (>=32 ký tự),
# ONLYOFFICE_JWT_SECRET (>=32 ký tự), STORAGE_MASTER_KEY (base64 32 byte), BLUEID_* (2a)
mkdir -p blueid && cp /secure/bluedrive.key.pem blueid/client.key.pem && chmod 600 blueid/client.key.pem
docker compose up -d --build
docker compose ps
curl http://localhost/health
```

Sinh khóa chủ: Linux `head -c 32 /dev/urandom | base64`; PowerShell `[Convert]::ToBase64String((1..32|%{Get-Random -Max 256}))`.

## 4. Đăng nhập lần đầu

- Truy cập `PUBLIC_BASE_URL`: trình duyệt chuyển sang BlueID. Quản trị viên BlueDrive là người có **vai trò ứng dụng `Drive.Admin`**
  ở BlueID (BlueSite: `Site.Admin`); người dùng cần giấy phép `drive.standard` (BlueSite: `site.standard`).
- Danh bạ (người, nhóm, đơn vị) tự đồng bộ từ BlueID khi API khởi động và mỗi 15 phút.
- Vào *Quản trị > Cấu hình hệ thống* để đặt dung lượng mặc định, lịch sao lưu, cấu hình SMTP (trong `.env`) để gửi thông báo, cảnh báo.

## 5. Thành phần tùy chọn

| Thành phần | Bật bằng |
|---|---|
| Quét mã độc ClamAV | `CLAMAV_ENABLED=true` trong `.env`, khởi động: `docker compose --profile clamav up -d` |
| Lưu tệp trên S3 | `STORAGE_PROVIDER=s3` và các biến `S3_*` |
| Sao chép bản sao lưu lên S3 | `BACKUP_S3_ENABLED=true` (hoặc bật trong màn hình Sao lưu) |
| Soạn bằng BlueOffice (WOPI) | `WOPI_DISCOVERY_URL` (discovery của BlueOffice), `BLUEOFFICE_ORIGIN` (origin của BlueOffice, thêm vào CSP của web) và khoá ký token: `openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out deploy/wopi/signing.key.pem` + `WOPI_SIGNING_KEY_FILE=/app/wopi/signing.key.pem`. Phía BlueOffice khai host với `BaseUrl={địa chỉ}/api/v1/wopi/files`, `JwksUrl={địa chỉ}/api/v1/wopi/jwks.json`, `Issuer={địa chỉ}`, `AllowedOrigins={địa chỉ}`. ONLYOFFICE vẫn dùng song song |
| Email (SMTP) | `SMTP_HOST`, `SMTP_PORT`, `SMTP_USER`, `SMTP_PASSWORD`, `SMTP_FROM` |
| Dữ liệu mẫu | `scripts/seed.ps1` (`SEED_DEMO=true`): mỗi tổ chức BlueID có ≥ 3 người được cấp `drive.standard` nhận 2 Space, tệp mẫu các loại, một site BlueSite sau vòng đồng bộ danh bạ kế tiếp; không tạo tài khoản nào |

### 5a. BlueSite ở địa chỉ riêng của từng tổ chức (tuỳ chọn, mặc định tắt)

Mỗi tổ chức có `https://<tên ngắn>.bluesite.example.com`; `https://bluesite.example.com` đăng nhập rồi đưa người dùng tới địa chỉ của tổ chức họ.
Tên ngắn đặt ở BlueID (hợp đồng 1.80), BlueDrive tự lấy theo. Làm theo thứ tự, mỗi bước chưa đổi gì với người đang dùng cho tới bước 4:

1. **DNS**: bản ghi `bluesite.example.com` và `*.bluesite.example.com` trỏ về máy chủ.
2. **BlueID**: thêm vào ứng dụng BlueDrive địa chỉ nhận đăng nhập `https://bluesite.example.com/signin-oidc` và địa chỉ sau đăng xuất
   `https://bluesite.example.com/signout-callback-oidc`. Chỉ hai địa chỉ này, không cần địa chỉ của từng tổ chức.
3. **Chứng chỉ và proxy**: theo `deploy/examples/bluesite.caddy`. Sao lưu cấu hình, `caddy validate`, rồi `caddy reload`.
4. `BLUESITE_URL=https://bluesite.example.com` trong `.env`, rồi `docker compose up -d`.

Sau khi bật: mở `https://<tên>.bluesite.example.com` và đăng nhập; người của tổ chức khác phải bị từ chối; tên không có thật phải báo không tìm thấy.
Link `…/sites/…` cũ của BlueDrive vẫn mở được. Muốn tắt: để trống `BLUESITE_URL`, `docker compose up -d`; dữ liệu không đổi.

## 6. Kiểm tra sau cài đặt

```bash
docker compose ps                           # tất cả "Up"/"healthy"
curl -s https://drive.example.gov.vn/health # {"status":"Healthy",...}
pwsh -File scripts/test-large-upload.ps1 -BaseUrl https://drive.example.gov.vn -AccessToken (dotnet bluedrive-perf.dll token --server https://drive.example.gov.vn)
```

Trang *Quản trị > Trạng thái hệ thống* hiển thị tình trạng CSDL, kho lưu trữ, ONLYOFFICE, ClamAV, dung lượng đĩa, bản sao lưu gần nhất và hàng đợi xử lý nền.

## 7. Nâng cấp phiên bản

```bash
cd /opt/bluedrive
git pull
cd deploy && docker compose up -d --build
```

Migration CSDL chạy tự động khi API khởi động; mỗi lần triển khai được ghi vào *Nhật ký thay đổi hệ thống*. Nên chạy `scripts/backup-now.ps1 -Full` trước khi nâng cấp.

### Tự động (CI/CD — GitHub Actions)

`.github/workflows/ci-cd.yml`: mỗi lần push / pull request chạy CI (build + unit/integration test .NET, lint + build web, typecheck + lint mobile, kiểm tra `docker compose config`). Push lên `main` và CI xanh → tự triển khai lên máy chủ qua SSH rồi kiểm tra `/health` công khai.

Thiết lập một lần trên máy chủ (đang dùng cho VM 14.225.83.93):
1. Chép `scripts/deploy-vm.sh` thành `~/apps/bluedrive-deploy.sh` (`chmod 755`); script cập nhật `~/BlueDrive` đúng commit được đẩy, kéo ba image (api, worker, web) mà CI đã build, quét Trivy và đẩy lên GHCR (`ghcr.io/minhhung19872002/bluedrive-*:<sha>`), `docker compose up -d --no-build --wait`, chờ `/health`, không đụng tới `deploy/.env`. VM **không build**: máy dùng chung, 11 GB RAM, không swap, build .NET trên đó từng làm treo cả máy (2026-11-11). Package GHCR là private; job `deploy` gửi `GITHUB_TOKEN` của chính nó qua stdin, script đăng nhập vào một docker config tạm rồi xóa.
2. Tạo cặp khóa riêng cho GitHub Actions, thêm khóa công khai vào `~/.ssh/authorized_keys` **kèm giới hạn** để khóa chỉ chạy được script triển khai:
   `command="/home/hung/apps/bluedrive-deploy.sh",restrict ssh-ed25519 AAAA… github-actions-deploy-bluedrive`
3. Secret của repo GitHub: `DEPLOY_SSH_KEY` (khóa bí mật), `DEPLOY_KNOWN_HOSTS` (`ssh-keyscan <ip>`), `DEPLOY_TARGET` (`hung@<ip>`).

Triển khai tay một commit: `~/apps/bluedrive-deploy.sh <sha>` (chế độ `build`: build ngay trên VM, chỉ chạy khi máy đang rảnh RAM); commit đang chạy ghi ở `~/apps/bluedrive.REVISION`.

## 8. Gỡ cài đặt / kết thúc hợp đồng

1. *Quản trị > Sao lưu > Xuất toàn bộ dữ liệu* → tải gói bàn giao cho Chủ đầu tư (định dạng: `docs/data-export-format.md`).
2. `pwsh -File scripts/secure-wipe.ps1` (hoặc `./scripts/secure-wipe.sh`): xóa mọi volume, hủy `.env` và lập biên bản xóa dữ liệu có mã băm.

## 9. Môi trường phát triển (Windows + Docker Desktop)

```powershell
docker compose -f deploy/docker-compose.dev.yml up -d   # postgres :5432, onlyoffice :8082, mailpit :8025
dotnet run --project src/BlueDrive.Api                  # http://localhost:8080
dotnet run --project src/BlueDrive.Worker
cd web; npm install; npm run dev                         # http://localhost:5173
powershell -File scripts/ci.ps1                          # build + test toàn bộ
```
Khi chạy API trên máy dev với ONLYOFFICE trong Docker, đặt `OnlyOffice__CallbackBaseUrl=http://host.docker.internal:8080`, `OnlyOffice__PublicUrl=http://localhost:8082`, `OnlyOffice__InternalUrl=http://localhost:8082`.
