# Báo cáo rà soát: tải đồng thời, tệp lớn, tranh chấp dữ liệu, hiệu năng request

- Ngày: 2026-11-04 · Commit gốc: `745e6d7` (cây làm việc có thay đổi chưa commit ở `desktop/`, `docs/`, `deploy/`)
- Phạm vi: máy chủ (`src/`), cấu hình triển khai (`deploy/`). Không rà ứng dụng desktop/mobile.
- Bối cảnh vận hành (HSMT mục 3.1, 3.4): 1 máy chủ 8 lõi / 16 GB RAM / SSD 520 GB / 300 Mbps; ~100 người dùng đồng thời; mỗi giao dịch phải < 10 giây (trừ báo cáo lớn có thông báo); "không mất dữ liệu hoặc ngắt kết nối bất thường".
- Không có kết quả chạy tải thật (`tests/load/t5-large-files.js` chưa được chạy/lưu kết quả). Các mức độ dưới đây suy ra từ đọc mã.

## Dành cho AI đánh giá/sửa

Mỗi mục có nhãn độ tin cậy:
- **Đã kiểm lại**: đã đọc lại đúng dòng mã và xác nhận.
- **Chưa kiểm lại**: do agent rà soát báo, có trích mã nhưng chưa được đối chiếu lần hai — hãy đọc mã trước khi sửa.
- **Nghi vấn**: hợp lý nhưng chưa chứng minh được kịch bản xảy ra.

Khi sửa, tuân theo `CLAUDE.md`: thông báo lỗi tiếng Việt (`AppException`/ProblemDetails), không để TODO, thêm test (unit hoặc integration với Testcontainers), migration bằng lệnh trong `CLAUDE.md`, chạy `scripts/ci.ps1` xanh trước khi commit. Mục "Đã loại" ở cuối liệt kê các báo cáo sai/được thiết kế như vậy — đừng sửa lại các mục đó.

## Tóm tắt theo mức độ

| # | Mức | Tin cậy | Vấn đề |
|---|---|---|---|
| A1 | Cao | Đã sửa | Hoàn tất tus lỗi → xóa luôn tệp đã tải, phải tải lại từ đầu |
| B1 | Cao | Đã kiểm lại | Mã hóa + băm toàn bộ tệp đồng bộ trong request "hoàn tất" |
| B2 | Cao | Đã sửa | Không kiểm tra dung lượng đĩa trống; mỗi tệp lớn chiếm 2–3 bản tạm |
| B3 | Cao | Đã sửa | Sao lưu đầy đủ ghi `files.tar` lên cùng đĩa, không kiểm tra chỗ trống |
| B4 | Cao | Đã sửa | Tạo ảnh thu nhỏ đọc cả tệp ảnh vào RAM, không giới hạn số điểm ảnh → Worker OOM |
| C1 | Cao | Đã sửa | Không có ràng buộc duy nhất tên tệp/thư mục → trùng tên khi thao tác đồng thời |
| C2 | Cao | Đã sửa | Kiểm tra `BaseETag` của sync là check-then-act → hai máy đẩy cùng lúc, bản sau ghi đè không tạo bản xung đột |
| D1 | Cao | Đã sửa một phần | N+1 kiểm tra quyền trong tìm kiếm / gần đây / gắn sao |
| D2 | Cao | Đã sửa | Sao chép thư mục đệ quy, `SaveChanges` từng nút, trong request |
| D3 | Cao | Đã sửa | Dọn thùng rác xóa từng mục tuần tự trong request |
| C3 | TB | Đã sửa | `VersionNo = max+1` đua nhau → request thua nhận lỗi 500 (không map `DbUpdateException`) |
| C4 | TB | Đã sửa | Quota kiểm tra trước, cộng sau, không giữ chỗ |
| D4 | TB | Đã sửa | Cây thư mục tải toàn bộ thư mục, không lọc `BreakInheritance` (nghi lộ tên thư mục bị hạn chế) |
| B5 | TB | Đã sửa | `pg_dump`/`pg_restore` không có timeout |
| B6 | TB | Đã sửa | Sao lưu định kỳ không chặn chạy chồng |
| B7 | TB | Đã sửa | Thư mục `.tmp` (bản giải mã cho ffmpeg/ClamAV) không được dọn khi tiến trình chết |
| B8 | TB | Đã sửa một phần | Xuất dữ liệu / báo cáo 200.000 dòng nạp toàn bộ vào RAM (Worker giới hạn 2 GB) |
| B9 | TB | Đã sửa | Callback ONLYOFFICE tải tệp không giới hạn kích thước; URL không khớp `InternalUrl` vẫn được gọi |
| D5 | TB | Đã sửa | Lô sync 500 thao tác, nạp lại principal sau mỗi thao tác |
| D6 | TB | Đã sửa một phần | Các truy vấn tổng hợp trong bộ nhớ / subquery tương quan (được chia sẻ, dashboard, thống kê, thùng rác, xác minh chuỗi nhật ký) |
| C5 | Thấp | Đã sửa | Phê duyệt hai lần đồng thời → nhật ký/thông báo đôi |
| C6 | Thấp | Đã sửa | Hai thao tác di chuyển chéo thư mục đồng thời → vòng lặp đường dẫn |
| C7 | Thấp | Chưa kiểm lại | Bộ đếm đăng nhập sai bị mất cập nhật |
| A2 | Thấp | Đã kiểm lại | Endpoint delta của sync xóa tệp tạm khi hoàn tất lỗi |
| B10 | Thấp | Đã sửa | Callback ONLYOFFICE lưu blob rồi `SaveChanges` lỗi → blob mồ côi |
| B11 | Thấp | Đã sửa | Tải zip thư mục: nạp toàn bộ danh sách tệp, không giới hạn số tệp/tổng dung lượng |

Thứ tự sửa đề xuất: A1 → B2 → C1 (+C3) → B1 → C2 → B4 → B3/B5/B6 → D1 → D2/D3 → phần còn lại.

---

## A. Mất dữ liệu đã tải

### A1. Hoàn tất tus lỗi thì xóa luôn tệp đã nhận — Cao · Đã kiểm lại · **Đã sửa 13/12/2026**
- `src/BlueDrive.Api/Controllers/StorageControllers.cs:202-210`
  ```csharp
  try { return await Mediator.Send(new CompleteUploadCommand(Path.Combine(dir, tusId), meta)); }
  finally { await store.DeleteFileAsync(tusId, CancellationToken.None); System.IO.File.Delete(ownerFile); }
  ```
- Kịch bản: người dùng tải xong 5 GB; `CompleteUploadHandler` ném lỗi (hết quota vì người khác vừa tải vào cùng nhóm — xem C4, lỗi DB tạm thời, 415, trùng `VersionNo` — xem C3). Tệp tus bị xóa → phải tải lại toàn bộ 5 GB. Web (`web/src/stores/uploads.ts`, `finishComplete`) không còn gì để thử lại.
- Sửa: chỉ xóa tệp tus + `.owner` khi hoàn tất **thành công**. Lỗi "vĩnh viễn" (415, 403) có thể xóa ngay; lỗi có thể khắc phục (413 quota, 409, 5xx) giữ lại để `TusCleanupService` dọn sau 24 giờ. Phía web: khi hoàn tất lỗi có thể thử lại, cho nút "Thử lại" gọi lại `complete` thay vì tải lại. Cần test integration: hoàn tất lỗi quota → nâng quota → gọi lại `complete` thành công.
- **Đã sửa:** `UploadsController.Complete` chỉ xoá tệp tus khi thành công hoặc lỗi vĩnh viễn (400/403/404/409/415, kiểm tra hợp lệ); 413, 423, 5xx giữ lại (tus tự hết hạn sau 24 giờ). 409 coi là vĩnh viễn vì desktop bỏ phiên tus khi xung đột và tải bản xung đột riêng. Web (`stores/uploads.ts`): "Thử lại" gọi lại `complete`; 404 (đã hết hạn) thì tải lại từ đầu. Phép thử `StorageTests.A_completed_upload_survives_a_failure_that_can_go_away`.

### A2. Endpoint delta của sync cũng xóa trong `finally` — Thấp · Đã kiểm lại
- `src/BlueDrive.Api/Controllers/SyncControllers.cs:93-107`. Chỉ mất các khối thay đổi (thường nhỏ); client desktop tự gửi lại. Có thể giữ nguyên, ghi nhận để biết.

## B. Tài nguyên máy chủ khi tệp lớn / nhiều người

### B1. Mã hóa + băm cả tệp trong request "hoàn tất" — Cao · Đã kiểm lại
- `src/BlueDrive.Application/Features/Storage/UploadFeatures.cs:97-99` → `src/BlueDrive.Infrastructure/Storage/FileContentService.cs:47-75` (`ChunkedAesGcm.EncryptAsync` đọc toàn bộ bản rõ, ghi bản mã ra tệp tạm, rồi `ImportFileAsync`/`WriteAsync`).
- Kịch bản: tệp 2 GB ⇒ đọc 2 GB + ghi 2 GB (+ sao chép nếu storage không hỗ trợ import/rename) trong request. 10 người hoàn tất cùng lúc tranh nhau I/O SSD ⇒ mỗi request hàng chục giây đến vài phút, vượt yêu cầu < 10 giây; cũng là cửa sổ đua cho C2/C4.
- Cũng gặp ở: callback ONLYOFFICE (`src/BlueDrive.Application/Features/Office/OfficeFeatures.cs:115`), delta sync.
- Hướng sửa (chọn một):
  1. Hoàn tất bất đồng bộ: request tạo bản ghi tệp ở trạng thái "đang xử lý" và trả `202`, Hangfire job mã hóa + chuyển vào storage, đẩy kết quả qua SignalR; hoặc
  2. Mã hóa ngay khi nhận từng chunk (store tus tùy biến ghi thẳng định dạng `ChunkedAesGcm`; cần biết độ dài trước — tus có `Upload-Length`), để bước hoàn tất chỉ là đổi tên tệp + ghi DB.
  Phương án 2 tốt hơn về đĩa (B2) nhưng phức tạp hơn; cần giữ nguyên định dạng và khả năng giải mã/Range hiện tại (`DecryptingStream`).
- **Chưa sửa (13/12/2026), cần chọn hướng:** cả hai phương án đổi hợp đồng với client (web/desktop/di động chờ 202 + thông báo) hoặc đụng định dạng lưu trữ và chống trùng (`Storage:Dedup` cắt khúc theo nội dung khi lưu) — để chủ sản phẩm quyết. B2/C2/C4 đã đóng cửa sổ đua mà B1 mở rộng.

### B2. Không kiểm tra dung lượng đĩa trống; một tệp chiếm nhiều bản — Cao · Đã kiểm lại · **Đã sửa 13/12/2026**
- Không có kiểm tra chỗ trống trước khi nhận tệp (`TusSetup.OnBeforeCreateAsync`, `ValidateUploadHandler`). `FreeBytes()` (`src/BlueDrive.Infrastructure/Auditing/AuditMonitoring.cs:61`) chỉ dùng để cảnh báo. Quota là theo nhóm, không phản ánh đĩa thật.
- Trong lúc xử lý, một tệp có thể tồn tại đồng thời: tệp tus (`.tus/`), tệp mã hóa tạm (`TempDirectory`), tệp đích, và bản giải mã Worker tạo cho ffmpeg/ClamAV (`MediaSteps.cs:29-35`). Phiên tus dở dang giữ 24 giờ.
- Kịch bản: SSD 520 GB còn 30 GB, 10 người tải tệp 2–3 GB ⇒ đĩa đầy ⇒ PostgreSQL ngừng ghi (WAL), toàn hệ thống lỗi.
- Sửa: cấu hình ngưỡng (vd. `Storage:MinFreeBytes`, mặc định ~10% đĩa hoặc 20 GB); trong `OnBeforeCreateAsync` và trước bước mã hóa từ chối khi `free - (UploadLength × hệ số) < ngưỡng`, trả 507 với thông báo tiếng Việt; phát cảnh báo quản trị. Lưu ý Docker: đo đúng ổ của `Storage:LocalRoot` trong container.
- **Đã sửa:** `DiskRoom.Ensure` (ngưỡng `Storage:MinFreeGb`, mặc định 5 GB) từ chối 507 `disk_full` trước khi nhận byte (`ValidateUploadCommand`, cần 3 × kích thước) và trước khi mã hoá (`CompleteUploadHandler`, 2 ×); web không thử lại 507. Chưa phát cảnh báo quản trị riêng (cảnh báo đĩa sẵn có của trang trạng thái vẫn chạy). Phép thử `DiskRoomTests`.

### B3. Sao lưu ghi lên cùng đĩa, không kiểm tra chỗ trống — Cao · Đã kiểm lại · **Đã sửa 13/12/2026**
- `src/BlueDrive.Infrastructure/Operations/BackupRunner.cs:50-73`: tạo thư mục rồi `pg_dump` + `ArchiveFilesAsync` (tar toàn bộ tệp khi full) ngay. `deploy/docker-compose.yml:25,79,103,181`: `Backup__Root: /data/backups` là volume Docker trên cùng máy, mặc định `BACKUP_S3_ENABLED=false`.
- Hệ quả: bản full chiếm ≈ toàn bộ dữ liệu ⇒ với đĩa 520 GB, dữ liệu thật chỉ dùng được dưới ~1/2 (ít hơn nếu giữ nhiều bản full). Khi đĩa không đủ, sao lưu làm đầy đĩa giữa chừng (phần dọn dẹp chỉ chạy sau khi lỗi).
- Sửa: trước khi chạy, ước tính dung lượng cần (full: tổng `UsedBytes`/dung lượng storage; incremental: tổng tệp mới từ `since`) + dump DB lần trước, từ chối và báo `BackupFailed` khi không đủ. Ghi rõ trong `docs/huong-dan-quan-tri.md` khuyến nghị đích sao lưu là S3/ổ khác. Nếu bật S3, cân nhắc stream thẳng lên S3 thay vì dựng bản cục bộ.
- **Đã sửa:** `BackupRunner.EnsureRoomAsync` trước khi ghi: ước tính bản đầy đủ = bản đầy đủ thành công gần nhất (hoặc tổng `used_bytes`), tăng dần = tổng phiên bản từ lần trước, +10 % + `Backup:MinFreeGb` (5 GB); thiếu → job `Failed` có lý do, không để lại gì. Phép thử `BackupRestoreTests.A_backup_that_cannot_fit_stops_before_writing`. Chưa stream thẳng lên S3.

### B4. Ảnh thu nhỏ: đọc cả tệp vào RAM, không giới hạn điểm ảnh — Cao · Đã kiểm lại · **Đã sửa 13/12/2026**
- `src/BlueDrive.Infrastructure/Media/MediaSteps.cs:183-190`
  ```csharp
  using var ms = new MemoryStream(); await stream.CopyToAsync(ms, ct);
  using var codec = SKCodec.Create(ms); SKBitmap? bmp = codec is null ? null : SKBitmap.Decode(codec);
  ```
- Kịch bản: tệp TIFF/PNG 800 MB, hoặc PNG nhỏ khai báo 30.000×30.000 (decompression bomb ⇒ ~3,6 GB RAM). Worker giới hạn 2 GB (`deploy/docker-compose.yml:110`), chạy 4 job song song (`HangfireSetup.cs:32`) ⇒ OOM, container khởi động lại, các job khác dừng giữa chừng.
- Sửa: dùng `SKCodec.Create` trên stream có thể tua (giải mã ra tệp tạm như nhánh ffmpeg) thay cho `MemoryStream`; kiểm tra `codec.Info.Width*Height` ≤ ngưỡng (vd. 100 MP) trước `Decode`, quá ngưỡng thì bỏ qua thumbnail; giải mã ở kích thước thu nhỏ (`codec.GetScaledDimensions`/`SKImageInfo` nhỏ) thay vì full resolution.
- **Đã sửa:** `ThumbnailStep.ImageAsync` giải mã từ tệp tạm (`SKCodec.Create(path)`), ở kích thước nhỏ nhất codec cho mà vẫn ≥ 1600 px (`ScaledSize`); kích thước giải mã > 64 MP (256 MB RGBA) thì bỏ ảnh thu nhỏ, vẫn ghi rộng/cao gốc, không rơi sang ffmpeg. Phép thử `ThumbnailDecodeTests`.

### B5. `pg_dump`/`pg_restore` không có timeout — TB · Đã kiểm lại · **Đã sửa 13/12/2026**
- `src/BlueDrive.Infrastructure/Operations/PgTools.cs:31-41`: chỉ chờ theo token của Hangfire. Treo (khóa, mạng) ⇒ chiếm một worker hàng đợi `maintenance` vô thời hạn, sao lưu kế tiếp không chạy.
- Sửa: `CancelAfter` (cấu hình, vd. 2 giờ) + `p.Kill(entireProcessTree: true)` khi hủy, giống `MediaSteps.RunAsync`.
- **Đã sửa:** `BoundedProcess.RunAsync` (`PgTools.cs`), trần `Backup:PgTimeoutMinutes` (mặc định 180); quá trần → giết cả cây tiến trình, `TimeoutException` → bản sao lưu thất bại + cảnh báo. Phép thử `BoundedProcessTests`.

### B6. Sao lưu định kỳ không chặn chạy chồng — TB · Đã kiểm lại · **Đã sửa 13/12/2026**
- `src/BlueDrive.Infrastructure/Operations/BackupRunner.cs:295-302` (`RunScheduledAsync`) tạo job và chạy ngay, không kiểm tra job `Queued/Running` như đường sao lưu đột xuất (agent báo `BackupFeatures.cs:87` có kiểm tra — chưa kiểm lại). Sao lưu đột xuất đang chạy lúc 2 giờ sáng ⇒ hai bản chạy song song, gấp đôi đĩa/I/O.
- Sửa: `[DisableConcurrentExecution]` hoặc dùng chung kiểm tra `AnyAsync(Queued||Running)`; nếu đang chạy thì bỏ lượt định kỳ và ghi log.
- **Đã sửa:** `BackupGuard.BusyAsync` dùng chung cho sao lưu đột xuất và định kỳ (lượt định kỳ bỏ qua + ghi log). Kèm lỗi phát hiện thêm: job `Queued/Running` do Worker chết để lại chặn mọi bản sao lưu sau đó → quá 24 giờ thì đánh dấu thất bại ("Bị gián đoạn"). Phép thử `OperationsTests.An_abandoned_backup_does_not_block_the_next_one`.

### B7. `.tmp` không được dọn khi Worker/API chết — TB · **Đã sửa 13/12/2026**
- Bản giải mã (`proc-*`) cho ffmpeg/ClamAV và tệp tạm ONLYOFFICE nằm ở `TempDirectory`; chỉ xóa trong `finally`. OOM/khởi động lại ⇒ để lại **bản rõ chưa mã hóa** trên đĩa (cũng là vấn đề ATTT với mã hóa lưu trữ) và chiếm chỗ.
- Sửa: dọn tệp trong `TempDirectory` cũ hơn N giờ khi khởi động và định kỳ (gộp vào `TusCleanupService` hoặc recurring job).
- **Đã sửa:** `TempSweeper.Sweep` xoá tệp (và thư mục rỗng) trong `TempDirectory` cũ hơn 24 giờ; chạy trong `TusCleanupService` lúc API khởi động và mỗi giờ (API và Worker dùng chung volume lưu trữ). Tệp đang mở thì để lượt sau. Phép thử `TempSweeperTests`.

### B8. Xuất dữ liệu / báo cáo nạp toàn bộ vào RAM — TB · Chưa kiểm lại
- `src/BlueDrive.Infrastructure/Operations/DataExporter.cs:41-52` (`ToListAsync` phiên bản, bình luận, ACL…); `src/BlueDrive.Application/Features/Monitoring/ReportFeatures.cs:173` (`Take(200_000)` rồi ClosedXML dựng workbook trong RAM).
- Sửa: duyệt theo lô / `AsAsyncEnumerable`; với Excel lớn dùng ghi luồng (OpenXML SAX) hoặc hạ trần và báo người dùng.
- **Đã sửa 13/12/2026 (một phần):** gói bàn giao ghi `metadata.json`/`metadata.csv` thẳng vào mục zip (trước dựng cả chuỗi trong RAM) và tra phiên bản bằng từ điển/lookup (trước quét cả danh sách phiên bản cho mỗi tệp — O(tệp × phiên bản)); danh sách thực thể vẫn nạp một lần (cần để dựng đường dẫn). Báo cáo nhật ký: Excel tối đa 100.000 dòng, PDF 10.000 dòng, quá thì giữ dòng mới nhất và ghi rõ trong phần mô tả bộ lọc của báo cáo. Chưa chuyển sang ghi Excel dạng luồng.

### B9. Callback ONLYOFFICE tải tệp không giới hạn — TB · **Đã sửa 13/12/2026**
- `src/BlueDrive.Application/Features/Office/OfficeFeatures.cs:112-115`; `Internalize()` trong `src/BlueDrive.Infrastructure/Office/OnlyOfficeProvider.cs`. Callback đã xác thực JWT nên rủi ro thấp hơn, nhưng nên: giới hạn kích thước theo `Content-Length` và khi sao chép; từ chối URL không thuộc gốc ONLYOFFICE đã cấu hình.
- **Đã sửa:** `OnlyOfficeProvider.Internalize` luôn gọi về `InternalUrl` (chỉ giữ đường dẫn của URL nhận được); bản tải về bị cắt khi vượt `upload.max_size_mb` (0 = không giới hạn, như tải lên) → không lưu, trả `error: 1`. Phép thử trong `CollaborationTests` (liên kết sửa của khách).

### B10. Blob mồ côi khi lưu phiên bản ONLYOFFICE lỗi DB — Thấp · **Đã sửa 13/12/2026**
- `OfficeFeatures.cs:114-148`: `content.SaveAsync` trước `SaveChangesAsync`; lỗi DB không dọn blob. Sửa: bắt lỗi sau khi lưu blob và `content.DeleteAsync`. (Cùng mẫu có thể có ở `CompleteUploadHandler` — kiểm tra luôn.)
- **Đã sửa:** `SaveChanges` lỗi (`DbUpdateException`, vd. trùng số phiên bản — C3) → xoá blob vừa lưu, trả `error: 1` để ONLYOFFICE gọi lại.

### B11. Tải zip thư mục không giới hạn — Thấp · **Đã sửa 13/12/2026**
- `src/BlueDrive.Application/Features/Storage/DownloadFeatures.cs:114-122` nạp toàn bộ tệp của cây thư mục; không giới hạn số tệp/tổng dung lượng. Truyền zip đã stream đúng (không đệm). Sửa: đặt trần số tệp và tổng dung lượng, báo lỗi tiếng Việt khi vượt.
- **Đã sửa:** `ZipLimits` theo thiết đặt `download.zip_max_files` (10 000) / `download.zip_max_gb` (20) như OneDrive; kiểm khi tạo liên kết zip (đếm + cộng dung lượng bằng SQL) và lại khi mở liên kết; vượt → 413 tiếng Việt. Phép thử trong `StorageTests` (sao chép/di chuyển/zip).

## C. Tranh chấp khi thao tác đồng thời

### C1. Không có ràng buộc duy nhất tên tệp/thư mục — Cao · Đã kiểm lại · **Đã sửa 13/12/2026**
- `src/BlueDrive.Infrastructure/Persistence/AppDbContext.cs`: chỉ `(FileId, VersionNo)` và các mã danh mục là `IsUnique`; tên tệp/thư mục chỉ có index trigram để tìm kiếm.
- Tạo thư mục: `src/BlueDrive.Application/Features/Storage/ItemOperations.cs:46-51` (`AnyAsync` rồi `Add`). Đặt tên tệp khi tải lên: `UniqueFileNameAsync` (`StorageCore.cs:56-80`) đọc tên anh em rồi chọn tên "(1)". Riêng tải lên thư mục có advisory lock theo workspace (`FolderChain.EnsureAsync`) — chỉ bảo vệ đường đó.
- Kịch bản: hai người tải `Báo cáo.docx` vào cùng thư mục cùng lúc ⇒ hai tệp cùng tên; hai cú "Tạo thư mục" ⇒ hai thư mục "Tài liệu". Desktop sync ánh xạ theo tên ⇒ khó xử lý (xem `desktop/src/BlueDrive.Sync.Core/NameMapper.cs`).
- Sửa: migration thêm partial unique index, ví dụ
  `files (workspace_id, folder_id, lower(name)) WHERE NOT is_deleted` với `NULLS NOT DISTINCT` (PG16 hỗ trợ; `folder_id` null = gốc), tương tự `folders (workspace_id, parent_id, lower(name)) WHERE NOT is_deleted`. **Trước khi thêm**, migration phải xử lý dữ liệu trùng sẵn có (đổi tên kèm hậu tố). Bắt `DbUpdateException` có `PostgresException.SqlState == "23505"`: với tải lên thì thử lại tên kế tiếp; với tạo/đổi tên thì trả 409 tiếng Việt. Kiểm tra lại quy tắc so sánh tên hiện có (`ToLower()`) để index khớp đúng ngữ nghĩa, và quy tắc tên trong thùng rác khi khôi phục.
- **Đã sửa:** migration `UniqueSiblingNames`: đổi tên các mục đang trùng (giữ mục cũ nhất, mục khác thêm ` (<8 ký tự đầu id>)`), rồi `ux_files_sibling_name` / `ux_folders_sibling_name` trên `(workspace_id, folder_id|parent_id, lower(name)) NULLS NOT DISTINCT WHERE NOT is_deleted`. Tải lên trùng tên vừa lưu → chọn tên kế tiếp và thử lại (trễ ngẫu nhiên, tối đa 10 lần; `FailOnConflict` → 409); tạo/đổi tên/di chuyển đụng chỉ mục → 409 "Đã có mục cùng tên ở nơi này". `UniqueFileNameAsync`/`UniqueFolderNameAsync`, mẫu site và khôi phục thùng rác so tên không phân biệt hoa thường. Phép thử `StorageTests.Siblings_made_at_the_same_moment_get_distinct_names`.

### C2. Kiểm tra `BaseETag` của sync không nguyên tử — Cao · Đã kiểm lại · **Đã sửa 13/12/2026**
- `src/BlueDrive.Application/Features/Storage/UploadFeatures.cs:55`: so `meta.BaseETag` với `f.Revision` trong `UploadRules.CheckAsync`, sau đó mới mã hóa (B1, có thể hàng chục giây) rồi ghi phiên bản. `Revision` được tăng trong bộ nhớ (`src/BlueDrive.Infrastructure/Persistence/ChangeJournalInterceptor.cs:61,90`) và **không** là concurrency token (không có `IsConcurrencyToken`/xmin trong `AppDbContext`).
- Kịch bản: máy A và máy B cùng sửa một tệp, cùng `BaseETag = r5`, cùng đẩy. Cả hai qua kiểm tra; cả hai ghi phiên bản; bản sau trở thành hiện hành, bản trước chỉ còn là phiên bản cũ — **không tạo "bản xung đột"** như đặc tả sync yêu cầu (xem `docs/kich-ban-kiem-thu-desktop.md` dòng 51), người dùng A không biết thay đổi của mình bị đè.
- Sửa: đánh dấu `Revision` là concurrency token (EF sinh `WHERE revision = @old`), bắt `DbUpdateConcurrencyException` trong đường tải phiên bản và đổi thành `PreconditionFailedException` (412) để client tạo bản xung đột; hoặc khóa dòng tệp (`SELECT ... FOR UPDATE`) và kiểm tra lại ETag ngay trước khi ghi. Lưu ý đổi sang concurrency token ảnh hưởng mọi chỗ `SaveChanges` sửa `StoredFile`/`Folder` — `GlobalExceptionHandler` đã map `DbUpdateConcurrencyException` → 409; cần rà các handler khác.
- **Đã sửa:** không đổi `Revision` thành concurrency token (ảnh hưởng mọi `SaveChanges`); thay vào đó tải phiên bản mới mở transaction, `SELECT revision … FOR UPDATE` dòng tệp và kiểm lại `BaseETag` ngay trước khi ghi (cũng hết mất lượt tăng `Revision` khi hai bản ghi cùng lúc). 412 (và 507) là lỗi cuối: tệp tus được bỏ. Phép thử `StorageTests.Versions_pushed_from_the_same_revision_at_once_let_one_win`.

### C3. `VersionNo = max+1` → request thua nhận 500 — TB · Đã kiểm lại · **Đã sửa 13/12/2026**
- `UploadFeatures.cs:112`, `OfficeFeatures.cs:121` (callback), `OfficeFeatures.cs:182` (khôi phục phiên bản). Unique index `(file_id, version_no)` chặn được dữ liệu sai, nhưng `src/BlueDrive.Api/Infrastructure/GlobalExceptionHandler.cs:26-28` chỉ map `DbUpdateConcurrencyException`; `DbUpdateException` (23505) rơi vào nhánh 500.
- Kịch bản: ONLYOFFICE lưu cưỡng bức (status 6) và desktop đẩy phiên bản cùng lúc ⇒ một bên lỗi 500 (kết hợp A1 ⇒ mất tệp tus).
- Sửa: khóa dòng tệp/advisory lock theo `file_id` khi tạo phiên bản, hoặc thử lại khi gặp 23505; thêm map 23505 → 409 tiếng Việt trong `GlobalExceptionHandler` làm lưới an toàn chung.
- **Đã sửa:** `Libraries.SaveNewVersionAsync` (tải lên phiên bản mới, lưu từ ONLYOFFICE, khôi phục phiên bản) đánh số, đóng dấu rồi lưu; trùng chỉ mục `(file_id, version_no)` thì đánh số lại và lưu lại (tối đa 10 lần, nghỉ ngẫu nhiên). `GlobalExceptionHandler` trả 409 cho mọi lỗi 23505 còn lại. Phép thử `StorageTests.Versions_saved_at_the_same_moment_each_get_a_number` (6 phiên bản cùng lúc).

### C4. Quota kiểm tra trước, cộng sau — TB · Đã kiểm lại · **Đã sửa 13/12/2026**
- `src/BlueDrive.Application/Features/Storage/StorageCore.cs:14-25` (đọc `UsedBytes`, so sánh) và `:28-32` (`ExecuteUpdateAsync` cộng nguyên tử). Giữa hai bước là cả quá trình tải + mã hóa.
- Kịch bản: nhóm còn 3 GB, 3 người cùng tải 2 GB ⇒ cả ba qua kiểm tra lúc tạo phiên; ở bước hoàn tất ai kiểm tra trước cộng trước — có thể vượt quota nếu các bước hoàn tất trùng nhau; người cuối bị từ chối **sau khi** đã tải xong (kết hợp A1 ⇒ mất phần đã tải).
- Sửa: kiểm tra + cộng trong một câu lệnh có điều kiện (`UPDATE workspaces SET used_bytes = used_bytes + @d WHERE id=@id AND (quota_bytes=0 OR used_bytes+@d<=quota_bytes)`), hoàn trả nếu bước sau lỗi; hoặc giữ chỗ (reserved_bytes) từ lúc tạo phiên tus và giải phóng khi hoàn tất/hết hạn.
- **Đã sửa:** `QuotaService.ReserveAsync` giữ chỗ bằng một `UPDATE … WHERE quota_bytes <= 0 OR used_bytes + d <= quota_bytes`; tải lên giữ chỗ ngay sau khi mã hoá, trả lại (và xoá blob không ai dùng) nếu phiên bản không lưu được. Hạn mức toàn hệ thống vẫn chỉ kiểm trước (gần đúng). Phép thử `StorageTests.Uploads_finishing_together_stay_within_the_quota`.

### C5. Phê duyệt hai lần đồng thời — Thấp · **Đã sửa 13/12/2026**
- `src/BlueDrive.Application/Features/Sharing/ShareLinkFeatures.cs:294-296` (và `SubmitForApproval` ~:320): đọc trạng thái `Pending` rồi ghi. Hai người duyệt cùng lúc ⇒ nhật ký và thông báo đôi. Sửa: `ExecuteUpdateAsync(... WHERE approval_status = 'pending')`, kiểm tra số dòng = 1, ngược lại 409.
- **Đã sửa:** duyệt / từ chối và gửi duyệt là một `ExecuteUpdate` có điều kiện trạng thái; bên thua nhận 409. Phép thử `SharingTests` (hai người duyệt cùng lúc).

### C6. Di chuyển chéo thư mục đồng thời → vòng lặp — Thấp · Nghi vấn · **Đã sửa 13/12/2026**
- `src/BlueDrive.Application/Features/Storage/ItemOperations.cs:234-248`: kiểm tra `target.Path.StartsWith(folder.Path)` không khóa. A chuyển `/a` vào `/b`, B chuyển `/b` vào `/a` cùng lúc ⇒ có thể tạo vòng trong `path`. Sửa: advisory lock theo workspace khi di chuyển thư mục (như `FolderChain`) và kiểm tra lại sau khi khóa.
- **Đã sửa:** di chuyển thư mục giữ `pg_advisory_xact_lock` theo tenant trong transaction, đọc lại đường dẫn thư mục nguồn/đích sau khi khoá rồi mới kiểm "vào chính nó". Phép thử `StorageTests.Folders_moved_into_each_other_at_once_make_no_loop`.

### C7. Bộ đếm đăng nhập sai mất cập nhật — Thấp · Chưa kiểm lại
- `src/BlueDrive.Application/Features/Auth/AuthCommands.cs:88-95`: `FailedLoginCount++` trong bộ nhớ. Đăng nhập dồn dập song song có thể đếm thiếu, khóa tài khoản muộn hơn ngưỡng (đã có rate limit đăng nhập nên mức thấp). Sửa: tăng bằng `ExecuteUpdateAsync(u => u.FailedLoginCount + 1)` rồi đọc lại.

## D. Hiệu năng trong request (yêu cầu < 10 giây)

### D1. N+1 kiểm tra quyền — Cao · Đã kiểm lại
- `src/BlueDrive.Application/Features/Search/SearchFeatures.cs:82-84`: mỗi kết quả gọi `auth.CanAsync` và `FileLocation.BuildAsync`.
- `src/BlueDrive.Application/Features/Storage/DriveQueries.cs:262-266` (gần đây, tới 400 ứng viên) và `:284-286` (gắn sao, **không giới hạn số lượng** — `:278`).
- `ResourceAuthorizationService` (`src/BlueDrive.Application/Security/ResourceAuthorization.cs:57+`) không có bộ nhớ đệm trong request; mỗi lần gọi nhiều truy vấn (principal, workspace, ACL, chuỗi thư mục…).
- Kịch bản: trang tìm kiếm 100 kết quả ⇒ hàng trăm truy vấn tuần tự; với 100 người dùng đồng thời dễ vượt 10 giây và cạn pool kết nối.
- Sửa: tính tập principal một lần cho mỗi request (cache scoped trong service), thêm API kiểm tra theo lô (`FilterVisibleAsync(ids)`) dùng truy vấn tập hợp như `ListItemsHandler` đang làm; dựng breadcrumb theo lô; giới hạn danh sách gắn sao (vd. 500) và phân trang.
- **Đã sửa (một phần):** bộ máy quyền mới (`ItemPermissionService`) đã có đệm theo request + đệm quyết định 10 giây + trạng thái Space một lần mỗi request, nên nhận định "không có bộ nhớ đệm" không còn đúng. Thêm: "Gần đây" và "Gắn sao" lọc trước bằng `AccessFilter` trong SQL (kiểm tra chính xác từng mục chỉ còn chạy cho mục sẽ hiện); "Gắn sao" lấy tối đa 500 mục mới nhất (`ListStarredQuery.Limit`); tìm kiếm dựng đường dẫn một lần cho mỗi thư mục trong trang. Chưa có API kiểm tra quyền theo lô.

### D2. Sao chép thư mục đệ quy trong request — Cao · **Đã sửa 13/12/2026**
- `src/BlueDrive.Application/Features/Storage/ItemOperations.cs:343-354`: mỗi nút một `SaveChangesAsync` + một truy vấn con. Cây 500 thư mục / 2.000 tệp ⇒ hàng nghìn round-trip, không có điểm dừng; lỗi giữa chừng để lại bản sao dở (cần kiểm tra có transaction không).
- Sửa: thêm vào change tracker theo lô rồi lưu một lần (hoặc theo lô vài trăm), bọc transaction; với cây lớn hơn ngưỡng chuyển sang job nền trả `202` + thông báo khi xong.
- **Đã sửa:** `CopyFolderAsync` đọc cây con bằng ba truy vấn (thư mục theo `path`, tệp, phiên bản hiện hành), dựng bản sao trong bộ nhớ (chỉ phần đi tới được qua thư mục không nằm trong thùng rác) và lưu một lần — nguyên tử, không còn bản sao dở. Chưa chuyển sang job nền cho cây rất lớn. Phép thử `StorageTests.A_folder_copy_brings_the_whole_tree_but_not_the_trash`.

### D3. Dọn thùng rác tuần tự trong request — Cao · **Đã sửa 13/12/2026**
- `src/BlueDrive.Application/Features/Storage/TrashFeatures.cs:141-149`: `foreach (item) await purger.PurgeAsync(item, ...)`, mỗi lần nhiều lệnh xóa. "Dọn sạch thùng rác" với hàng nghìn mục ⇒ vượt xa 10 giây.
- Sửa: chuyển sang job nền theo lô, trả `202` và cập nhật giao diện khi xong (hoặc xóa theo lô bằng `ExecuteDeleteAsync` theo tập id).
- **Đã sửa:** "Dọn sạch" tầng 1 = một `UPDATE` mỗi bảng (+ nhật ký từng mục); tầng 2 không kiểm quyền lặp từng mục (đã kiểm ở mức Space) và dừng sau 8 giây, trả `{ purged, remaining }`; web gọi lại tới khi `remaining = 0`. Phép thử bổ sung trong `StorageTests.Trash_restore_purge_and_quota_release`.

### D4. Cây thư mục: tải toàn bộ và không lọc quyền thư mục — TB · Đã kiểm lại (phần bảo mật: Nghi vấn) · **Đã sửa 13/12/2026**
- `src/BlueDrive.Application/Features/Storage/DriveQueries.cs:178-185`: chỉ `EnsureAsync(Workspace, View)` rồi trả **mọi** thư mục chưa xóa của workspace. Thư mục có `BreakInheritance` (`ResourceAuthorization.cs:181-182`) nhưng không được lọc ở đây ⇒ thành viên không có quyền với thư mục bị hạn chế vẫn thấy **tên** thư mục đó trong hộp chọn "Sao chép tới / Di chuyển tới".
- Cần xác minh: cách `ListItemsHandler` lọc thư mục `BreakInheritance` và liệu đây có phải hành vi mong muốn không. Nếu không: lọc theo cùng scope SQL; cân nhắc tải cây theo từng cấp (lazy) cho workspace lớn.
- **Đã sửa:** cây thư mục lọc bằng `AccessFilter.Folders` (cùng SQL với danh sách); thư mục được mở dưới cha bị ẩn hiện ở gốc. Phép thử thêm kênh cây vào `PermissionModelTests.A_folder_that_stopped_inheriting_leaks_on_no_channel`. Chưa tải lười theo cấp.

### D5. Lô sync 500 thao tác — TB · Chưa kiểm lại
- `src/BlueDrive.Application/Features/Sync/SyncOperations.cs:108,146`: tối đa 500 thao tác/lô, `access.InitAsync` gọi lại sau mỗi thao tác. Sửa: chỉ khởi tạo khi principal thực sự đổi, hạ trần lô (vd. 100) — nhớ chỉnh client desktop tương ứng (`desktop/src/BlueDrive.Sync.Client/HttpRemoteStore.cs`).
- **Đã sửa 13/12/2026:** cái đắt không phải principal (đã đệm) mà là `InitAsync` xoá bản đồ quyền của workspace, nên mỗi thao tác nạp lại cả workspace. Giờ lô chạy hết thao tác rồi mới `InitAsync` một lần và mô tả các mục (bản đồ nạp một lần cho mỗi workspace); mục trả về là trạng thái sau cả lô. Giữ trần 500 (không phải đổi client).

### D6. Tổng hợp trong bộ nhớ / subquery tương quan — TB · Đã sửa một phần 14/12/2026
- "Được chia sẻ với tôi": `src/BlueDrive.Application/Features/Sharing/ShareFeatures.cs:161-170` — nạp hết rồi `GroupBy`/lọc từ khóa trong C# trước khi phân trang.
- Dashboard quản trị: `src/BlueDrive.Application/Features/Dashboards/DashboardFeatures.cs:133` — nạp mọi tệp 30 ngày rồi đếm theo ngày trong C# (có cache 2 phút).
- Dashboard cá nhân: `DashboardFeatures.cs:55-60` — gộp theo thư mục O(n²) trong C# (cache 1 phút).
- Thống kê dung lượng theo người dùng: `src/BlueDrive.Application/Features/Monitoring/MonitoringFeatures.cs:170` — `COUNT` tương quan mỗi người dùng (kiểm tra có index `files.created_by`).
- Thùng rác: `TrashFeatures.cs:43` — tổng dung lượng thư mục bằng subquery `LIKE path%` mỗi thư mục; `:58` breadcrumb từng dòng.
- Xác minh chuỗi nhật ký: `MonitoringFeatures.cs:88` — `Max` lấy từ query string, mặc định 200.000, chạy đồng bộ.
- Tìm kiếm theo quyền thư mục: `src/BlueDrive.Infrastructure/Search/FileSearchService.cs:37` — `Path.Contains("/" + g + "/")` không dùng được index.
- Sửa chung: đẩy `GROUP BY`/`DISTINCT ON` xuống SQL, trần tham số từ client, việc dài chuyển job nền có thông báo.
- **Đã kiểm lại / sửa 14/12/2026:**
  - Dashboard quản trị: tải lên theo ngày đếm bằng `GROUP BY` ngày giờ Việt Nam trong SQL (trước nạp mọi tệp 30 ngày); mốc bắt đầu tính theo ngày Việt Nam (trước lệch một ngày sau 17 giờ UTC). Phép thử `DashboardTests.Admin_dashboard_requires_permission` kiểm ô hôm nay.
  - Dashboard cá nhân: cộng dồn dung lượng thư mục O(thư mục × độ sâu) thay cho O(n²).
  - Thùng rác: dung lượng thư mục (subquery `LIKE path%`) chỉ tính cho mục trong trang đang xem (`TrashAccess.FolderSizesAsync`), không cho cả thùng rác; đường dẫn vẫn dựng từng dòng của trang (≤ cỡ trang).
  - Xác minh chuỗi nhật ký: `Max` không còn nhận từ query string (đã sửa trước).
  - Tìm kiếm theo thư mục: nay là `Path.StartsWith` (dùng được chỉ mục), không còn `Contains`.
  - "Được chia sẻ với tôi": đã viết lại với `AccessFilter` (lọc trong SQL theo quyền được cấp trực tiếp của người xem); phần gộp/lọc từ khoá còn trong bộ nhớ nhưng chỉ trên tập quyền được cấp cho chính người đó.
  - Thống kê theo người dùng: `COUNT` tương quan dùng chỉ mục `ix_files_created_by` — giữ nguyên.

---

## Đã loại (không phải lỗi / theo thiết kế — đừng sửa)

- **Rò tệp spool trong `ChunkedAesGcm.EncryptAsync`** (`ChunkedAesGcm.cs:72-77`): đúng là nếu `CopyToAsync` lỗi thì tệp spool ở lại, nhưng mọi nơi gọi (`FileContentService.SaveAsync` ← upload/ONLYOFFICE dùng `FileStream`, thumbnail/báo cáo/seed dùng `MemoryStream`) đều truyền stream tua được ⇒ nhánh spool không chạy. Chỉ cần sửa nếu sau này có nơi truyền stream mạng.
- **Khôi phục phiên bản / sao chép cộng quota dù dùng chung blob**: theo thiết kế "quota tính mọi phiên bản (kể cả thùng rác), chỉ giải phóng khi xóa vĩnh viễn" (`StorageCore.cs:11`; xóa vĩnh viễn trừ `versions.Sum(SizeBytes)` ở `TrashFeatures.cs:183,204`) ⇒ nhất quán.
- **Tải multipart (`files/upload`) xóa tệp tạm trong `finally`**: tệp ≤ 512 MB gửi một request, client gửi lại cả request — chấp nhận được.
- **ffmpeg đọc stdout/stderr**: hai lệnh đọc khởi động trước `WaitForExitAsync`, có timeout 5 phút và dọn tệp trong `finally` — ổn.

## Đã kiểm tra, ổn

- Tải lên tus qua nginx/Caddy không đệm (`proxy_request_buffering off`, `request_body max_size 0`), timeout 1 giờ; tusdotnet ghi thẳng đĩa.
- Tải xuống/Range trên tệp mã hóa: `DecryptingStream` tua được theo khối, không đệm cả tệp; zip stream thẳng ra response.
- Sao chép/khôi phục phiên bản dùng lại blob (không mã hóa lại); xóa vĩnh viễn chỉ xóa blob khi không còn phiên bản nào tham chiếu.
- Chuỗi băm nhật ký dùng `pg_advisory_xact_lock`; tải lên thư mục dùng advisory lock theo workspace (`FolderChain.EnsureAsync`).
- Giới hạn lượt truy cập liên kết chia sẻ dùng `ExecuteUpdateAsync` có điều kiện — nguyên tử.
- ClamAV: tệp > `CLAMAV_MAX_SCAN_MB` đánh dấu "quá lớn"; quét lỗi tối đa 3 lần rồi `Failed`, không chặn vĩnh viễn.
- Docker có giới hạn bộ nhớ cho mọi container (`deploy/docker-compose.yml`).
- Sync: luồng thay đổi giới hạn 1.000 mục/lần, snapshot phân trang con trỏ; tìm kiếm có GIN `search_vector` + trigram, `PageSize` ≤ 100.
- Báo cáo xuất Excel chạy ở Worker (trả `202`).

## Kiểm chứng sau khi sửa

- Integration test cho A1, C1, C2, C3, C4 (chạy song song bằng `Task.WhenAll` trên Testcontainers).
- Chạy `tests/load/t5-large-files.js` (10 người tải 200 MB–2 GB + 20 người xem video) trên cấu hình tương đương máy chủ thật, lưu kết quả vào hồ sơ vận hành thử; theo dõi `upload_total_s`, thời gian request `complete`, dung lượng đĩa trống, bộ nhớ Worker.
