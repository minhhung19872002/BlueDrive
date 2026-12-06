# BlueID cho máy thử nghiệm (bước B10)

Máy thử nghiệm 14.225.83.93 dùng chung (4 vCPU, 11 GB, khoảng 10 ứng dụng) chạy một BlueID riêng cho BlueDrive. Chủ sản phẩm chọn
"dựng BlueID lên chính VM" (2026-12-06). Đã chạy thử bộ này trên máy dev ở chế độ production: mọi container healthy, discovery đúng
issuer, BlueDrive đăng ký đủ 3 client (`bluedrive`, `bluedrive-desktop`, `bluedrive-mobile`), tổng RAM khoảng 430 MB.

| Tệp | Vai trò |
|---|---|
| `docker-compose.vm.yml` | Overlay lên compose của BlueID: một bản `web`/`api` (tắt `web-b`, `api-b`, Caddy riêng), giới hạn RAM nhỏ, không mở cổng |
| `blueid.caddy` | Site cho Caddy dùng chung `~/proxy/sites/` (đường API → `blueid-api-a-1`, còn lại → `blueid-web-a-1`) |
| `product-clients.json.template` | BlueDrive là sản phẩm của BlueID (redirect/logout/sự kiện về `bluedrive.bluestar.com.vn`) |
| `setup.sh` | Chạy trên VM: `~/BlueID`, `.env` bí mật mới + tenant mẫu, khoá client, khởi động, site Caddy, `BLUEID_*` cho BlueDrive |
| `assign-admin.mjs` | Chạy ở máy dev: gán `Drive.Admin` + `Site.Admin` cho quản trị viên tổ chức qua API cổng quản trị BlueID |
| `../../docker-compose.vm.yml` | Overlay của BlueDrive trên VM: tên BlueID trỏ về chính máy (`host-gateway`) để container tới được Caddy dùng chung |

## Điều kiện

- Bản ghi DNS A `<host BlueID>` (đề xuất `id.bluestar.com.vn`) → 14.225.83.93 — **chủ sản phẩm tạo**. Chưa có thì dùng tạm
  `id.14-225-83-93.sslip.io` (sslip.io trả đúng IP ghi trong tên; Let's Encrypt cấp chứng chỉ được) — máy thử nghiệm chạy như vậy sáng 2026-12-06,
  từ chiều cùng ngày chạy ở `id.bluestar.com.vn`.
- Máy dev SSH được vào VM (`hung`).
- Image `blueid/server:<commit>` build **ngoài VM** (build .NET trên VM từng làm treo máy 2026-11-11):
  `git clone --depth 1 https://github.com/minhhung19872002/BlueID && docker build -f deploy/docker/blueid.Dockerfile -t blueid/server:<commit> .`
  rồi `docker save blueid/server:<commit> | gzip -1 > blueid-server-<commit>.tar.gz`.

## Các bước

```sh
# 0. Kiểm tài nguyên, sao lưu CSDL BlueDrive một lần (ghi tên vào docs/chuyen-sang-blueid.md, B10). backup-now.sh cần compose chạy được,
#    mà bản sau B9 thiếu BLUEID_* → pg_dump thẳng từ container đang chạy:
ssh hung@14.225.83.93 'free -h; df -h /; mkdir -p ~/backups-b10; docker exec bluedrive-postgres-1 sh -c "pg_dump -U \$POSTGRES_USER -d \$POSTGRES_DB -Fc" > ~/backups-b10/bluedrive-truoc-b10-$(date +%Y%m%d-%H%M).dump'
# 1. Đưa image lên, nạp
scp blueid-server-<commit>.tar.gz hung@14.225.83.93:~/ && ssh hung@14.225.83.93 'gunzip -c ~/blueid-server-<commit>.tar.gz | docker load && rm ~/blueid-server-<commit>.tar.gz'
# 2. Mã BlueDrive mới nhất trên VM (bộ này nằm trong repo), rồi dựng BlueID
ssh hung@14.225.83.93 'cd ~/BlueDrive && git fetch -q && git checkout -f -B main origin/main && sh deploy/vm/blueid/setup.sh id.bluestar.com.vn <commit>'
# 3. Thêm mạng blueid_default vào ~/proxy/docker-compose.yml (networks của caddy + external) để còn sau khi tạo lại proxy-caddy
# 4. Quản trị viên BlueDrive: người có Drive.Admin (mật khẩu người mẫu: BID_SEED_USER_PASSWORD trong ~/BlueID/deploy/.env)
BLUEID_URL=https://id.bluestar.com.vn BLUEID_ADMIN=admin@acme.test BLUEID_PASSWORD=… DRIVE_RESOURCE=https://bluedrive.bluestar.com.vn \
  node deploy/vm/blueid/assign-admin.mjs
# 5. BlueDrive: xoá CSDL cũ (đã sao lưu ở bước 0), bật dữ liệu mẫu, triển khai bản mới
ssh hung@14.225.83.93 'cd ~/BlueDrive/deploy && docker compose down && docker volume rm bluedrive_pg_data && sed -i "s/^SEED_DEMO=.*/SEED_DEMO=true/" .env && ~/apps/bluedrive-deploy.sh $(git rev-parse HEAD) pull'
#    Tenant acme.test được biết khi người đầu tiên của nó đăng nhập; vòng danh bạ chạy ngay sau đó và nạp dữ liệu mẫu.
# 6. Kiểm: https://bluedrive.bluestar.com.vn/health, đăng nhập admin@acme.test qua BlueID, e2e chỉ đọc (không rải dữ liệu thử lên máy demo):
cd web && E2E_BASE_URL=https://bluedrive.bluestar.com.vn E2E_BLUEID_HOST=<host BlueID> E2E_BLUEID_PASSWORD=…   npx playwright test --project=desktop e2e/blueid.spec.ts e2e/pages.spec.ts
```

## Lưu ý

- Đổi tên BlueID với image **trước** commit BlueID `2f47db7` (như `a79d1e6`; VM chạy `7d9950b` từ 2026-12-06) **phải dựng lại cả hai CSDL**: tài nguyên danh bạ có
  định danh `<issuer>/directory`, issuer mới làm BlueID tạo tài nguyên mới mà các scope `directory.*` vẫn thuộc tài nguyên cũ → web dừng ở
  `scope_taken`. Từ `2f47db7` (BUG-125) BlueID tự đổi tên tài nguyên của nó tại chỗ khi khởi động: chỉ cần làm theo docs/04 mục 4a của BlueID
  (passkey đăng ký lại, IdP liên kết/SAML cập nhật metadata), rồi chạy lại `setup.sh` và triển khai lại BlueDrive. Cách đã làm (2026-12-06, chỉ có dữ liệu mẫu):
  sao lưu hai CSDL (`~/backups-b10/`), dừng api/worker/postgres của BlueDrive và xoá `bluedrive_pg_data`, `docker compose … down -v` ở
  `~/BlueID/deploy`, sửa `BID_HOST`, chạy lại `setup.sh <tên mới> <tag>`, `docker compose up -d --no-build --wait` ở `~/BlueDrive/deploy`,
  gán lại quản trị (bước 4), đăng nhập một lần (dữ liệu mẫu nạp ngay), e2e chỉ đọc. Mọi phiên đăng nhập cũ mất.
- Chạy lại `setup.sh` trên một BlueID đã có dữ liệu với `.env` mới sinh lại làm web dừng ở `scope_taken`: giữ `~/BlueID/deploy/.env` (script không ghi đè).

- Máy chưa có máy chủ thư: thư BlueID gửi (mã đăng nhập, đặt lại mật khẩu) thất bại và được thử lại; điền `BID_SMTP_*` (STARTTLS) khi có — dự kiến BlueMail chính thức: `BID_SMTP_HOST=smtp.mail.bluestar.com.vn`, `BID_SMTP_PORT=587`, `BID_SMTP_SECURITY=starttls`, `BID_SMTP_USER`/`BID_SMTP_FROM=noreply@mail.bluestar.com.vn`, `BID_SMTP_PASSWORD` = mật khẩu ứng dụng BlueID (đọc từ tệp 600, không chép vào lệnh), rồi `docker compose … up -d` lại riêng BlueID.
- Bí mật nằm trong `~/BlueID/deploy/.env` (600) và `~/BlueDrive/deploy/blueid/client.key.pem`; không in ra log.
- Tenant nền tảng là tenant `PLATFORM` của BlueID này (`BLUEID_PLATFORM_TENANT_ID`); tổ chức mẫu `acme.test`, `bluemail.test` có giấy phép
  mọi SKU (`BID_SEED_SAMPLE_LICENSES=true`), BlueDrive nạp dữ liệu mẫu cho họ sau vòng đồng bộ danh bạ đầu tiên (`SEED_DEMO=true`).
