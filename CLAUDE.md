# BlueDrive — hướng dẫn cho Claude Code

BlueDrive là **sản phẩm thương mại** lưu trữ và cộng tác tài liệu (kiểu Google Drive / OneDrive), bán quốc tế, nhiều khách hàng (đăng nhập
BlueID — `docs/chuyen-sang-blueid.md`). **BlueSite** (`PROMPT_BlueSite_ClaudeCode.md`) là tầng site / trang / tin tức / danh sách / cổng nội bộ
trên cùng nền (tương đương SharePoint), bán bằng giấy phép riêng (`site.*`).
Lịch sử: kho bắt đầu là gói thầu cho Trung tâm Thông tin, Chuyển đổi số và Dịch vụ dân số (Cục Dân số); đặc tả gốc `PROMPT_BlueDrive_ClaudeCode.md`,
HSMT `docs/hsmt/yeu-cau-ky-thuat.txt` và `docs/traceability.md` giờ là **tài liệu lịch sử** (không còn là điều kiện nghiệm thu).

## Nguyên tắc bắt buộc
- Không để TODO/stub/mock trong code bàn giao. Không hard-code secret (chỉ đọc từ `deploy/.env`).
- Giao diện: tiếng Anh (gốc, `en`) + tiếng Việt (`vi`); chuỗi mới thêm vào cả hai tệp ngôn ngữ. Tài liệu nội bộ tiếng Việt. Code, tên file, commit: tiếng Anh.
- Phép thử hiện có là lưới an toàn: phép thử nào chỉ kiểm yêu cầu riêng của hồ sơ thầu mới được sửa/bỏ, ghi lý do trong commit và `docs/00-quyet-dinh-ky-thuat-bluesite.md`.
- BlueSite: làm tuần tự theo phase của đặc tả; sau **mỗi** chức năng đối chiếu SharePoint theo `docs/doi-chieu-sharepoint.md`; mọi đối tượng mới là nút của cây quyền (`securables`), lọc quyền trong SQL; quyết định kỹ thuật ghi `docs/00-quyet-dinh-ky-thuat-bluesite.md`; commit `bluesite-phase-N: ...`.
- Sau mỗi phase: `scripts/ci.ps1` xanh → commit → push `origin main` (https://github.com/minhhung19872002/BlueDrive).
- Push `main` → GitHub Actions (`.github/workflows/ci-cd.yml`) chạy CI, đẩy image api/worker/web lên GHCR rồi tự deploy lên **máy thử nghiệm** VM 14.225.83.93 (`~/apps/bluedrive-deploy.sh` = `scripts/deploy-vm.sh`, khóa SSH bị ghim `command=`, VM chỉ `docker pull`, không build) → https://bluedrive.bluestar.com.vn. Chỉ push khi build và mọi phép thử xanh. Sửa `scripts/deploy-vm.sh` thì chép lại lên VM.

## Stack
- .NET 10 (SDK 10.0.403), Clean Architecture: `src/BlueDrive.{Domain,Application,Infrastructure,Api,Worker}`.
- EF Core 10 + Npgsql (PostgreSQL 16), snake_case (EFCore.NamingConventions). Enum lưu dạng chuỗi snake_case (`SnakeCaseEnumConverter`), riêng `AccessLevel` lưu int để so sánh thứ bậc.
- MediatR **12.5.0** (bản Apache-2.0 cuối — không nâng lên 13+ vì license thương mại). FluentValidation 12. FluentAssertions **7.2.0** (8+ là thương mại).
- Ảnh: **SkiaSharp** (MIT) thay ImageSharp (ImageSharp ≥3.2 yêu cầu license key khi build Release; 3.1.x có CVE).
- Hangfire (PostgreSQL storage, schema `hangfire`): API chỉ enqueue, Worker chạy server.
- Web: React 19 + react-router 7 + Vite + TS + AntD 6 (viVN) + TanStack Query + Zustand + react-i18next (`web/src/locales/vi.json`).
- Mobile: Expo (React Native) trong `mobile/`.

## Quy ước
- API prefix `/api/v1`, phân trang `{ items, total, page, pageSize }`, lỗi ProblemDetails viết bằng tiếng Việt trong code (`AppException` + `GlobalExceptionHandler`), trả tiếng Anh mặc định qua `src/BlueDrive.Application/Localization/ServerText.en.json` (chỉ `Accept-Language: vi` giữ tiếng Việt; thông báo mới phải thêm bản tiếng Anh — phép thử `ServerTextCatalogueTests`).
- Thông báo và email viết tiếng Việt trong code, bản tiếng Anh theo loại thông báo ở `src/BlueDrive.Application/Localization/NotificationText.en.json` (thông báo mới phải thêm — phép thử `NotificationTextCatalogueTests`); chọn theo người đọc: `NotificationText.Localize` / `RequestLanguage`.
- Nhãn máy chủ gửi để màn hình hiện nguyên văn (cấp quyền, nguồn quyền, ghi chú phiên bản, tiêu đề cột báo cáo): trường DTO gắn `[property: Localized]`, cột xuất tệp `Labels: true`, bản tiếng Anh ở `LabelText.en.json` cùng thư mục (phép thử `LabelTextCatalogueTests`); không gắn lên thứ người dùng tự đặt tên.
- Ứng dụng máy tính: chuỗi cho người dùng viết tiếng Việt trong `Tr(…)` (cửa sổ: `{v:Tr '…'}`), bản tiếng Anh ở `desktop/src/BlueDrive.Sync.Core/Localization/DesktopText.en.json` (phép thử `DesktopTextTests` báo chuỗi thiếu, thừa hoặc chưa bọc); không so sánh với chuỗi đã dịch; tên ghi ra đĩa nhận cả hai ngôn ngữ (`DesktopText.Both`).
- Quyền chức năng: `Perm` (`src/BlueDrive.Application/Security/Permissions.cs`) dạng `function.action`, action ∈ view/upload/edit/delete/share/approve/admin.
- Audit: `IAuditLogger` (append-only, hash chain, advisory lock) + `IAuditableRequest` qua MediatR `AuditBehavior`.
- Tìm kiếm không dấu: hàm SQL `f_unaccent(text)` (map LINQ `DbFn.Unaccent`), trigger `files.search_vector`.
- Migration: `dotnet ef migrations add <Name> -p src/BlueDrive.Infrastructure -s src/BlueDrive.Infrastructure -o Persistence/Migrations`.

## Lệnh thường dùng (PowerShell)
```powershell
dotnet build BlueDrive.slnx
dotnet test tests/BlueDrive.UnitTests
dotnet test tests/BlueDrive.IntegrationTests      # cần Docker (Testcontainers)
cd web; npm run dev | npm run build | npm run lint
docker compose -f deploy/docker-compose.dev.yml up -d   # postgres + onlyoffice + mailpit cho dev
cd deploy; docker compose up -d --build                 # toàn bộ stack
powershell -File scripts/ci.ps1
cd web; npm run test:e2e                                # Playwright qua BlueID dev (E2E_BASE_URL, E2E_BLUEID_PASSWORD; e2e/blueid.ts)
cd mobile; npx tsc --noEmit; npx expo lint              # app Expo SDK 58 (đọc mobile/AGENTS.md trước khi sửa)
```

## Lưu ý đã gặp
- Tham số action tên `q` + query `?q=` làm MVC coi là prefix → luôn đặt tên tham số complex `query`.
- Rate limit chỉ áp cho login/forgot/reset; không áp cho `/auth/me`, `/content/*` (nhiều người dùng chung IP NAT).
- `DateTime` không có Kind được coi là UTC (`UtcDateTimeConverter`); lọc theo ngày dùng giờ Việt Nam (UTC+7).
- ONLYOFFICE: secret ≥ 32 ký tự (HS256), URL Document Server trả về được chuyển sang InternalUrl trước khi tải.
- nginx phải khớp `location /tus` (không có dấu `/`) vì tạo phiên tus là `POST /tus`.
- Caddy gửi ONLYOFFICE `X-Forwarded-Host {hostport}/office` (không dùng `{host}` — mất cổng, lỗi "Download failed" khi chạy cổng 8088).
- `UseExceptionHandler` đặt sau `UseSerilogRequestLogging`, nếu không lỗi 4xx đã xử lý bị log thành 500.
- `NameModal`: AntD gọi lại callback ref của `Input` mỗi lần render → chỉ bôi chọn tên mặc định một lần (E2E gõ từng phím bằng `pressSequentially`, `fill()` không bắt được lỗi này).
- Đặt sau reverse proxy khác (VM dùng chung): `TRUSTED_PROXIES` trong `.env` để Caddy giữ `X-Forwarded-Proto=https`, nếu không ONLYOFFICE trả link `http` (mixed content).
- Chép `scripts/deploy-vm.sh` lên VM phải đổi CRLF → LF (`sed 's/\r$//'`), nếu không shebang hỏng ("cannot execute: required file not found") và deploy lỗi.
- `deploy/downloads` phải tạo trước `docker compose up` (Docker tạo bind mount thiếu với chủ root → `sync-desktop-downloads.sh` không ghi được).
- Velopack 1.2.161: `Setup.exe --silent -- <tham số>` làm bộ cài panic (clap) → máy chủ triển khai hàng loạt đi qua chính sách registry / `deploy.json`, không qua tham số bộ cài.
- Desktop build hai đích (`net10.0-windows…`, `net10.0`): mã Windows sau `#if WINDOWS`; publish phải chỉ `-f`. Test Cloud Files dễ chập chờn: chạy `BlueDrive.Sync.Windows.Tests` nhiều lần khi đổi engine / `PhysicalFileSystem`.
- Emulator x86_64 cần APK `-Abis x86_64`; xem Office trên emulator cần `adb reverse tcp:8088 tcp:8088`.
- Status UI Explorer (`StatusUiServer`): `desktop3:CloudFiles` trong manifest buộc có đủ CustomState/Thumbnail/ExtendedProperty/Banners handler + `CloudFilesContextMenus` (dùng CLSID giữ chỗ); `StorageProviderStatusUI.ProviderSecondaryCommands` mặc định null → phải gán list mới, nếu không Explorer im lặng không hiện nút; icon là đường dẫn tệp SVG. Bản EXE: CLSID trong HKCU + giá trị `StorageProviderStatusUISourceFactory` ở khóa `SyncRootManager\<id>`. Explorer chỉ đọc lại sau khi khởi động lại explorer.exe.
- Gỡ gói MSIX (hoặc Windows mất đăng ký sync root) xóa các tệp giữ chỗ chưa tải → engine phải tải lại chúng (`RegistrationLost` → `RestoreLocalDeletions`), không được coi là người dùng xóa (đã từng đẩy 5 tệp lên thùng rác máy chủ).
- BlueSite: bảng `spaces`/`libraries`/`securables` của một workspace bị `PermissionProjection` xoá và dựng lại → khoá ngoại của `site.sites` trỏ `workspaces.id`; nút của site (kind `page`/`list`/`list_item` và thư viện "Trang của site") được bộ chiếu bỏ qua, phép thử `SiteTests.A_site_from_a_template…`.
- BlueSite: mọi ghi trang qua `IPageStore`; trang chưa xuất bản ẩn bằng đúng luật bản nháp của tệp (`Restrictions.FactsAsync`). Duyệt trang cần chức năng `doc.approve` của vai trò (chủ site vai trò Chỉnh sửa không tự duyệt).
- BlueSite: `SpaceState.LoadAsync` chạy ở mỗi quyết định quyền chưa đệm → chỉ một truy vấn (đọc thêm bảng nào cũng gộp vào câu đó, nếu không các phép thử quyền toàn cục chạy chậm gấp đôi).
- Integration test: token admin dùng chung sống 15 phút; `AdminClientAsync` đăng nhập lại sau 10 phút (cả bộ chạy > 15 phút).
- Chuỗi BlueSite sinh từ `web/scripts/sites-locales.py` (+ `locales_pages.py`) ra `en.sites.json`/`vi.sites.json`; `npm run lint` kiểm hai tệp đủ khoá như nhau.
- BlueSite danh sách: `SqlQueryRaw<T>` theo quy ước snake_case của context — bí danh cột kết quả phải là snake_case (`approval_status`), riêng kiểu vô hướng dùng `AS "Value"`.
- BlueSite danh sách: điều kiện quyền trong SQL dùng `(…) IS NOT TRUE`, không dùng `NOT (…)` — `owner_user_id = u` cho NULL làm `NOT` ra NULL và lộ mục bị ẩn (phép thử `ListTests.Item_permissions…`).
- BlueSite danh sách: chỉ mục cột `(expr NULLS FIRST, id)` + sắp `id` cùng chiều + con trỏ so sánh theo hàng (không `OR`) — đổi một trong ba là 1 triệu mục chậm hàng giây (`tests/load/bluesite/lists-1m-*`).
- Chỉ mục có `HasFilter`: viết theo `npgsql ? "deleted_at IS NULL" : "DeletedAt IS NULL"` — phép thử thuộc tính quyền dựng SQLite không snake_case (`PermissionEngineProperties` lỗi "no such column").
- Máy dev chạy nhiều stack Docker: `scripts/ci.ps1` đầy đủ có thể bị dừng vì thiếu RAM → chạy `-SkipIntegration` rồi phép thử tích hợp theo nhóm lớp (`--filter FullyQualifiedName~…`).
- AntD 6: danh sách dùng `@/components/SimpleList` (không `List` của AntD — bị khai tử, `Listy` là danh sách ảo), ô có chữ kèm trước/sau dùng `AddonInput`/`AddonInputNumber` (`@/components/WithAddon`, không `addonBefore/After`); E2E kiểm console nên mọi prop bị khai tử làm đỏ phép thử. Nút xoá của `allowClear` là một nút nhận Tab (nhãn `global.clear`, gói `vi_VN` thiếu → vá ở `LocaleRoot`). Bộ chọn E2E: `.ant-drawer-section` (không `-content`), giá trị `Select` lọc bằng `.ant-select` + `hasText`.
- react-router 7 chuyển trang trong transition: URL đổi trước khi màn hình mới thay màn hình cũ → E2E sau khi mở thư mục phải chờ nội dung của thư mục mới (không chỉ `toHaveURL`), nếu không bấm trúng nút của thư mục cha (từng tải tệp vào thư mục gốc).
- Web: `dayjs.extend(localizedFormat)` đặt ở `LocaleRoot` (dùng chung); nạp trong một mô-đun lười thì màn hình khác in chữ "L" thay cho ngày. Ô bấm trong bảng dùng `<Button type="link">`, không `<a onClick>` (không `href` = không bàn phím, không vai trò link).
- Web bố cục: `npx playwright test -c playwright.layout.config.ts` (trong `ci.ps1`, cần `npm run build`; `LAYOUT_SERVER=dev` dùng Vite dev) đo mọi màn ở 4 cỡ × sáng/tối với API giả — màn mới tự có trong phép đo; dữ liệu mẫu cố ý dài nên chữ trong nút/thẻ/bảng phải cắt (`ellipsis`) hoặc xuống dòng, bảng nhiều cột cần `scroll={{ x: 'max-content' }}`. Tên lớp CSS dùng chung toàn cục: đừng đặt trùng (thẻ site từng tràn vì trùng lớp của phần web). Mẫu dữ liệu của API giả sinh từ kiểu ở `api.get<T>` (và `api.post<T>` của đường dẫn kết thúc `/query`): lời gọi không có kiểu nhận `{}` và màn đó trống/vỡ mà phép đo vẫn xanh (các màn site từng trống vì `getSiteByAlias` không có kiểu).
- Web chế độ tối (OD-020): CSS riêng dùng biến `--bd-*` (`global.css` `:root` + `:root[data-theme='dark']`), không viết màu nền/chữ sáng cứng; biến `--ant-*` của AntD chỉ có trên phần tử AntD nên dùng ngoài đó là rỗng. Site giữ màu theo chủ đề của site (`SiteThemeScope`).
- Web truy cập: biểu tượng AntD có `aria-label` tên tiếng Anh → `a11y/iconNames.ts` ẩn khi điều khiển đã có tên; Drawer không che trang (`mask={false}`) phải `autoFocus={false}`, nếu không nó giật con trỏ; `autoFocus` trong nội dung Popover chạy trước khi hiện → focus bằng `setTimeout` sau khi mở. Lighthouse không bắt các lỗi này: rà bằng `take_snapshot`/E2E `screenReaderTree`.
- Gói `BlueID.AspNetCore` từ GitHub Packages: `nuget.config` đọc `GITHUB_PACKAGES_TOKEN` (máy dev: biến người dùng; shell của công cụ không có sẵn → `export GITHUB_PACKAGES_TOKEN=…` từ biến User trước `dotnet restore`/`ci.ps1`); image API dựng bằng `DOCKER_BUILDKIT=1 docker build --secret id=nuget_token,env=GITHUB_PACKAGES_TOKEN`; CI lấy secret `BLUEID_PACKAGES_TOKEN`.
- Đo tải: k6 với một người cho mỗi người dùng ảo (`perfNNN` của BlueID giả `fake-blueid`, thẻ từ `PERF_ID_URL/perf/token`; `tests/BlueDrive.FakeBlueId` dùng chung với phép thử tích hợp) — một tài khoản dùng chung làm khoá dòng (`recent_items`) và đệm quyền sai lệch. Bộ đệm theo người dùng phải rải thời hạn (người đăng nhập cùng lúc hết hạn cùng lúc → pool mở hàng trăm kết nối SCRAM). Mảng tham số (`= ANY($1)`) không có ước lượng số dòng: tập nhỏ của người dùng (quyền được cấp) đọc trước thành danh sách rồi mới tra nút.
- EF dùng pool riêng `EfDataSource` (không `DISCARD ALL`); `Max Auto Prepare` chỉ bật qua chuỗi kết nối vì prepared statement hỏng ("cached plan must not change result type") sau khi phục hồi/DDL ngoài ứng dụng. Phục hồi phải `ReloadTypesAsync` trên cả hai pool.
- BlueID là cách đăng nhập duy nhất (từ B9b); cách chạy dev ở `docs/chuyen-sang-blueid.md` mục "Chạy dev với BlueID". Trình duyệt thử (Chromium) dùng `--host-resolver-rules=MAP id.blue.test 127.0.0.1` (`playwright.config.ts`) thay cho sửa hosts. `TaskStop` một `dotnet run` không dừng tiến trình API con — dừng theo cổng (`Get-NetTCPConnection -LocalPort …`).
- BlueID: chỉ dựa vào `docs/05` (hợp đồng) và `docs/11` của BlueID (gói: mục 7 "Tham chiếu gói" + chú thích XML; điều ghi "không được dựa vào" thì không dựa) — **không dịch ngược** `BlueID.AspNetCore` để lấy giả định; điều chưa ghi → yêu cầu R10+ trong `docs/chuyen-sang-blueid.md`; hành vi gói mà BlueDrive dựa vào phải có phép thử trong `BlueIdPackageContractTests`. Sự kiện BlueID: handler idempotent (nhiều nút có thể nhận trùng), thẻ có `iat` ≤ `users.blue_id_changed_at` không ghi đè giấy phép/vai trò.
- BlueID danh bạ (B3): mọi ghi vào bản đệm người/nhóm/đơn vị từ BlueID (vòng delta **và** sự kiện) phải trong transaction có `BlueIdDirectorySync.LockAsync` — thiếu khoá thì vòng nền và sự kiện đụng nhau (`DbUpdateConcurrencyException`). Nhóm lồng và đơn vị chuyển chỗ không qua bộ chặn quyền → gọi `PermissionProjection.ProjectAsync` cho người bị ảnh hưởng. Phép thử dùng danh bạ giả phải giữ danh bạ khớp với sự kiện gửi đi (vòng đầy đủ chạy nền gỡ thứ không có trong danh bạ).
- Tenant (B7b): mọi bảng nghiệp vụ có `tenant_id` + bộ lọc có tên `tenant` (`AppDbContext.Tenancy.cs`); bảng nền tảng liệt kê ở `AppDbContext.PlatformTypes`. Dòng mới nhận tenant khi bắt đầu được theo dõi (interceptor thêm dòng trong lúc `SaveChanges`); cột không có giá trị mặc định → SQL viết tay `INSERT` phải ghi `tenant_id`; `SqlQuery`/`ExecuteSql` không được lọc → SQL viết tay trên bảng nghiệp vụ phải có `tenant_id = {db.TenantId}` (phép thử `RawSqlTenantScanTests` đỏ nếu quên; ngoại lệ ghi lý do trong `Allowed`). Context tạo tay (`new AppDbContext(options)`) thuộc tenant mặc định `StableGuid.Tenant`; phép thử nhiều tenant dùng `new AppDbContext(options, new FixedTenant(id))`.
- Phép thử tích hợp (từ B9a) luôn chạy với BlueID giả: người dùng qua `AdminClientAsync`/`CreateUserClientAsync` hoặc `factory.BearerClient(FakeBlueId.Person.Member(...))`; nhóm/đơn vị qua `CreateGroupAsync`/`CreateUnitAsync` (danh bạ giả + vòng đồng bộ, API nhóm/đơn vị cục bộ là 404); desktop qua `DesktopSessions.EnrollAsync`. Danh bạ giả tự liệt kê người được phát thẻ của `TenantA` — đừng gỡ cơ chế đó (vòng đồng bộ đầy đủ sẽ vô hiệu hoá người của phép thử khác). Xoá phép thử bằng script: cẩn thận lớp/khối đi sau phép thử (đã từng cuốn mất `NoTenant` và khai báo lớp kế tiếp).
- E2E (từ B9c-1) đăng nhập qua BlueID dev: API chạy theo `docs/chuyen-sang-blueid.md` "Chạy dev với BlueID" + Worker, web `VITE_BACKEND=… npx vite --port 5200`; `admin@acme.test` phải có vai trò ứng dụng `Drive.Admin` + `Site.Admin` ở BlueID (gán qua `/admin/v1/app-role-assignments` của cổng quản trị). Mỗi người thử một ngữ cảnh trình duyệt, mọi lời gọi API của họ qua `u.person.api`. Máy dev có PostgreSQL cài trên Windows chiếm 5432 → CSDL thử ở cổng khác (`ConnectionStrings__Default`). ONLYOFFICE dev: `OnlyOffice__PublicUrl/InternalUrl=http://127.0.0.1:8082` (`localhost` → `::1:8082` là `wslrelay` của WSL, trình duyệt báo `ERR_BLOCKED_BY_ORB`), `OnlyOffice__CallbackBaseUrl=http://host.docker.internal:<cổng API>` và API nghe `0.0.0.0`. Header CSRF chỉ gắn cho ngữ cảnh API của Playwright, không cho ngữ cảnh trình duyệt.
- nginx của web (`deploy/nginx.conf`) phải có `proxy_buffer_size`/`proxy_buffers` lớn: cookie phiên BFF chứa thẻ BlueID làm header của `/signin-oidc` vượt 4/8 KB mặc định → 502 "upstream sent too big header" (chỉ lộ ở bản dựng production; dev/e2e đi qua Vite).
- BlueSite soạn chung (Phase 11, `web/src/features/pages/live/`): ô nhập có điều khiển (tiêu đề) phải cập nhật state ngay khi gõ — tài liệu Yjs chỉ được đọc lại ở khung hình sau, chờ nó thì mất phím; khối mới cũng chỉ có trong DOM sau khung hình đó (focus phải thử lại vài khung hình). Nhãn con trỏ của người khác nằm trong DOM của trình soạn (`.collaboration-carets__caret`) → so chữ phải bỏ nó. Cập nhật realtime qua NOTIFY tối đa 8 000 byte → cập nhật lớn chỉ gửi số, máy khách kéo về.
- Biến không đặt trong `.env` tới ứng dụng là **chuỗi rỗng** (`${X:-}` của compose), không phải null: tuỳ chọn không bắt buộc phải kiểm `IsNullOrWhiteSpace` trước khi đưa cho thư viện (bearer rỗng từng làm mọi sự kiện BlueID bị từ chối 400 trên bản thật mà không ai thấy — kiểm `events.deliveries` của BlueID sau khi đổi cấu hình).
- Cookie phiên chứa thẻ BlueID nên header lớn: Caddy ≥ 2.11.6 mặc định trả 431 từ khoảng 16–20 KB, Kestrel từ 32 KB → cả hai đặt 64 KB (`max_header_size` trong `deploy/Caddyfile`, `ApiSetup`). Chỉ sửa `Caddyfile` thì `docker compose up -d` không tạo lại container: đổi kèm một biến môi trường của `reverse-proxy`.
- BlueSite ở địa chỉ riêng (`Sites:BaseUrl` / `BLUESITE_URL`, trống = tắt; `SiteHosts.cs`, `SiteAddresses.cs`): tên máy chủ chọn tổ chức và thẻ phải cùng tổ chức đó; đường dẫn mới dùng được ở địa chỉ BlueSite phải thêm vào danh sách trong `UseSiteHosts` (web: `isSiteRoute` ở `routes.tsx`). Trả lời của `/signin-oidc` không được 302 sang máy chủ khác (CSP `form-action` của trang BlueID áp cho cả chuyển hướng sau form) → trang 200 tự chuyển. Tên ngắn là của BlueID, không sửa ở BlueDrive; tên dành riêng (kể cả `bluemail`) coi như chưa có địa chỉ. E2E `site-address.spec.ts` cần bản dựng sau `deploy/nginx.conf` + TLS.
- APK phát hành: `build-apk.ps1` rồi `sign-apk.ps1` (khoá ở `~/.bluedrive-keys`, ngoài repo). APK chưa qua `sign-apk.ps1` mang khoá debug công khai: không phát hành.
