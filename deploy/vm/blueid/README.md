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

- Bản ghi DNS A `<host BlueID>` (đề xuất `id.bluestar.com.vn`) → 14.225.83.93 — **chủ sản phẩm tạo**.
- Máy dev SSH được vào VM (`hung`).
- Image `blueid/server:<commit>` build **ngoài VM** (build .NET trên VM từng làm treo máy 2026-11-11):
  `git clone --depth 1 https://github.com/minhhung19872002/BlueID && docker build -f deploy/docker/blueid.Dockerfile -t blueid/server:<commit> .`
  rồi `docker save blueid/server:<commit> | gzip -1 > blueid-server-<commit>.tar.gz`.

## Các bước

```sh
# 0. Kiểm tài nguyên, sao lưu BlueDrive một lần (ghi tên bản sao lưu vào docs/chuyen-sang-blueid.md, B10)
ssh hung@14.225.83.93 'free -h; df -h /; cd ~/BlueDrive && sh scripts/backup-now.sh'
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
# 6. Kiểm: https://bluedrive.bluestar.com.vn/health, đăng nhập admin@acme.test qua BlueID, e2e với E2E_BASE_URL=https://bluedrive.bluestar.com.vn
```

## Lưu ý

- Máy chưa có máy chủ thư: thư BlueID gửi (mã đăng nhập, đặt lại mật khẩu) thất bại và được thử lại; điền `BID_SMTP_*` (STARTTLS) khi có.
- Bí mật nằm trong `~/BlueID/deploy/.env` (600) và `~/BlueDrive/deploy/blueid/client.key.pem`; không in ra log.
- Tenant nền tảng là tenant `PLATFORM` của BlueID này (`BLUEID_PLATFORM_TENANT_ID`); tổ chức mẫu `acme.test`, `bluemail.test` có giấy phép
  mọi SKU (`BID_SEED_SAMPLE_LICENSES=true`), BlueDrive nạp dữ liệu mẫu cho họ sau vòng đồng bộ danh bạ đầu tiên (`SEED_DEMO=true`).
