# BlueSite — kế hoạch phát hành

Trạng thái: **chủ sản phẩm đã duyệt phát hành ngày 06/12/2026** (đặc tả Phase 12) cho phạm vi ở mục 1 (Phase 0–10, 12). Cùng ngày chủ sản phẩm
chọn làm Phase 11 (soạn trang chung thời gian thực, đổi lựa chọn Z7 — `docs/00-quyet-dinh-ky-thuat-bluesite.md` mục 11, 56): đã làm cùng ngày,
đi kèm bản phát hành này (phép thử tích hợp + E2E hai trình duyệt xanh).

## 1. Phạm vi bản phát hành

| Phase | Nội dung | Đối chiếu SharePoint |
|---|---|---|
| 0–2 | Site, trang, khối nội dung, duyệt trang, phiên bản | `docs/doi-chieu-sharepoint.md` 6.1–6.3 |
| 3 | Danh sách trên bộ máy cột dùng chung, công thức, quy tắc, biểu mẫu | 6.4 |
| 4 | Tin tức, nội dung nổi bật, sự kiện, con người | 6.5 |
| 5 | Hub, trang chủ tổ chức, điều hướng toàn cục | 6.7 |
| 6 | Kho thuật ngữ, kiểu nội dung, bản dịch, đối tượng | 6.6 |
| 7 | Tìm kiếm thống nhất | 6.8 |
| 8 | Phân tích | 6.9 |
| 9 | Trung tâm quản trị site | 7 |
| 10 | Khối của bên thứ ba, API công khai, webhook | 8 |

Bảng đối chiếu không còn dòng "Chưa làm" / "Đang làm" (trừ mục ngoài phạm vi S-X01…S-X10).

## 2. Điều kiện trước khi phát hành

1. ✅ `scripts/ci.ps1` xanh (30/11/2026: các bước không tích hợp chạy liền, phép thử tích hợp chạy theo 4 nhóm lớp vì máy dev thiếu RAM; GitHub Actions chạy đủ) (build, unit, integration Testcontainers, web lint/build, mobile, `docker compose config`).
2. ✅ Đo lại tải 1.000.000 mục danh sách (30/11/2026): mọi kịch bản p95 ≤ 188 ms, 0 mục bị lộ — `docs/00-quyet-dinh-ky-thuat-bluesite.md` mục 14.
3. k6 (`tests/load/bluesite/k6-search-home.js`, chạy bằng image `grafana/k6`), 30/11/2026 trên **máy dev dùng chung** (16 luồng, ~3 GB RAM trống,
   43 container khác đang chạy), chỉ mục 1.000.026 tài liệu, 50 người dùng ảo (25 tìm kiếm + 25 mở trang chủ, nghỉ 1 s), 60 s:

   | | trung vị | p90 | p95 | mục tiêu p95 |
   |---|---|---|---|---|
   | tìm kiếm (trước tối ưu) | 3,39 s | 31 s | 35 s | < 1 s |
   | tìm kiếm (sau tối ưu) | 214 ms | 1,04 s | 2,43 s | < 1 s |
   | trang chủ site (site + trang) | 38 ms | 337 ms | 2,09 s | < 200 ms |

   Chạy lại API ở chế độ **Production** (log mức Warning): trang chủ chạy một mình 50 người dùng ảo — trung vị 28 ms, **p95 108 ms (đạt)**; trộn
   với tìm kiếm — tìm kiếm p95 1,1–2,7 s, trang chủ p95 0,31–2,2 s, dao động gấp đôi giữa hai lượt liền nhau (máy dùng chung không ổn định).
   Một yêu cầu riêng lẻ: trang chủ site 25 ms + trang 2 ms (đã đệm), tìm kiếm 0,05–0,5 s. Phần đuôi p95 do máy bão hoà (trang chủ chạy một mình:
   trung vị 27 ms, p95 324 ms).

   **5.000.000 đối tượng, 500 người dùng (30/11/2026)** — 5.000.008 mục danh sách trong 5 danh sách, 5.000.033 tài liệu chỉ mục tìm kiếm, CSDL
   7,5 GB; **500 tài khoản thường riêng biệt** (`USERS_PREFIX`), không phải một tài khoản quản trị dùng chung; trên máy dev đã dừng các stack khác
   (PostgreSQL giới hạn 4–6 nhân/10 GB, `shared_buffers` 3 GB; API 3 nhân khi chạy trong container). Các lỗi tìm ra và đã sửa (commit `7575e10` và sau):

   | Lỗi | Trước | Sau |
   |---|---|---|
   | "Site truy cập được" của tìm kiếm tính tập mọi nút nhìn thấy (5 triệu) | 17 s/lần, 75 lần cùng lúc | kiểm gốc Space theo mã + đọc từ quyền của người dùng (`SpacesSharedWithAsync`), vài ms |
   | Pool Npgsql chạy `DISCARD ALL` ở mỗi truy vấn của EF | 115 yêu cầu/s khi CSDL bão hoà | 153 yêu cầu/s (`EfDataSource`, không reset) |
   | Tìm người bỏ dấu từng dòng mỗi lần tìm | 22 ms × 16.700 lần | cột lưu sẵn `users.search_text` |
   | Tạo người dùng song song | HTTP 500, mất membership của nhau | khoá tư vấn trong bộ chiếu quyền + phép thử |
   | Bộ đệm quyền 500 người hết hạn cùng một giây | pool mở 158 kết nối trong 3 s, p99 5–9 s | thời hạn rải 4–5 phút (quyền) và 50–70 s (site truy cập được) |

   Kết quả (nghỉ 5 s giữa hai thao tác, 30% tìm kiếm, 0 lỗi trên 48.000–59.000 yêu cầu mỗi lượt):

   | Lượt | trang chủ p95 | tìm kiếm p95 | ghi chú |
   |---|---|---|---|
   | 120 s, API trên máy | 61 ms | 105 ms | đạt |
   | 150 s, API trong container, máy yên | **29 ms** | **54 ms** | đạt; p99 5–7 s do bộ đệm hết hạn cùng lúc (đã sửa sau lượt này) |
   | 300–360 s, API trong container | 263–512 ms | 396–780 ms | tìm kiếm đạt; trang chủ chưa đạt: trung vị 20 ms nhưng có đợt chậm vài giây khi máy dùng chung bận (phiên khác chạy phép thử, CSDL mất bộ đệm sau khi Docker sập) |
   | Quá tải: nghỉ 1 s, 50% tìm kiếm (~400 yêu cầu/s đổ vào) | 1,0 s | 1,5 s | 264 yêu cầu/s với `Max Auto Prepare=50` (tuỳ chọn), 153 yêu cầu/s mặc định |

   **Trang chủ p95 < 200 ms chỉ đạt ở các lượt ngắn trên máy yên**; số liệu cuối cùng cần máy 8 nhân/16 GB riêng (kịch bản đã sẵn:
   `k6-search-home.js` với `USERS_PREFIX`, `THINK`, `SEARCH_SHARE`).
4. ✅ E2E `web/e2e/bluesite.spec.ts` (site, trang xuất bản, tìm kiếm không dấu có tô sáng, phân tích, trung tâm quản trị, khổ 375×812 không cuộn ngang,
   tên truy cập của mọi điều khiển) xanh ngày 30/11/2026. Lighthouse (axe) mục Accessibility = 100 trên trang site, kết quả tìm kiếm, trung tâm quản trị
   (desktop) và phân tích (điện thoại) sau khi sửa: độ tương phản chữ phụ/placeholder (token AntD), nhãn ô chọn và ô đánh dấu, tiêu đề bình luận h2,
   tên logo site, tiêu đề bảng là nút thay cho `<a>` không `href`.
   ✅ Rà cây truy cập (thứ trình đọc màn hình đọc) và thao tác chỉ bằng bàn phím trong trình soạn trang 30/11/2026, sửa các lỗi Lighthouse không bắt:
   tên biểu tượng tiếng Anh đọc trước nhãn ("edit Sửa", "upload Tải lên" — `web/src/a11y/iconNames.ts` ẩn biểu tượng khi điều khiển đã có tên),
   nút nằm trong link (hai điểm Tab cho một việc), hai vùng `main` lồng nhau, tên site đọc hai lần ở đầu site, nút tìm kiếm tên "search",
   số lượt xem chỉ đọc "7"; trình soạn: mở bộ chọn khối không đưa con trỏ vào ô tìm, bộ lọc khối phân biệt dấu ("nut" không ra "Nút"), Tab tới
   một khối thì ngăn thuộc tính giật mất con trỏ, Escape bỏ con trỏ trên phần tử đã ẩn, nút không nhãn thành link không tên. Phép thử
   `bluesite.spec.ts` › "page editor by keyboard only, screen reader tree" giữ các điều trên. Còn lại: một người nghe thử bằng NVDA/JAWS
   (đọc thông báo `aria-live`, thứ tự đọc khối) trước khi phát hành.
5. Sao lưu → phục hồi: `BackupRestoreTests` (toàn cơ sở dữ liệu + tệp) xanh trong CI. ✅ Diễn tập cục bộ 30/11/2026 trên CSDL BlueSite 1 triệu mục
   (`pg_dump -Fc` → `pg_restore` vào CSDL mới, đúng định dạng của `BackupRunner`): bản sao 114 MB; số dòng `site.sites`, `pages.pages`, `lists.lists`,
   `lists.list_items` (1.000.008), `search.documents` (1.000.026), `analytics.page_views` (bảng phân vùng), `securables` khớp hết; 98/98 chỉ mục của các
   schema BlueSite, gồm chỉ mục biểu thức tạo động của danh sách, được phục hồi.
   ✅ **Máy thử nghiệm 30/11/2026** (bluestar01, bản `6f31b69`), không ghi đè dữ liệu đang chạy: sao lưu đầy đủ bằng chính worker
   (`docker compose run --rm --no-deps worker backup full`, 594 MB, 3.526 tệp) → `scripts/restore-drill.sh` phục hồi vào container PostgreSQL tạm
   (không mở cổng, giới hạn 768 MB, xoá khi xong) và so với CSDL thật: checksum `db.dump`/`files.tar` khớp manifest; `pg_restore` 10 s; số dòng mọi bảng
   nghiệp vụ khớp; 325/325 chỉ mục; migration cuối `BlueSiteExtensibility`; phần mở rộng `ltree, pg_trgm, unaccent`; chuỗi audit 5.741 bản ghi khớp
   từng mã băm và nối liền (`prev_hash`); 1.177/1.177 khoá tệp mà CSDL trỏ tới có trong chuỗi lưu trữ (bản đầy đủ + gia tăng). Phục hồi ghi đè thật
   (`scripts/restore.sh <id>`) chỉ chạy khi có sự cố; sau đó chạy `POST /api/v1/search/reindex` và `POST /api/v1/sites/analytics/recompute?days=90`.
6. Rà bảo mật lần cuối: khối tuỳ chỉnh (CSP `sandbox`, không `allow-same-origin`), thẻ ứng dụng BlueID/`bsw_` không mở API nội bộ, webhook chặn địa chỉ nội bộ,
   liên kết xem trước chặn SSRF, HTML trang qua bộ lọc, 404 cho đối tượng không có quyền.

## 3. Các bước triển khai

1. Push `main` → GitHub Actions chạy CI, đẩy image lên GHCR, tự triển khai lên máy thử nghiệm (migration chạy khi API khởi động; mọi migration
   BlueSite chỉ thêm, không mất dữ liệu).
2. Trên máy thử nghiệm: bật `bluesite.enabled`, đặt `bluesite.licensed_groups`, chạy lập lại chỉ mục tìm kiếm một lần.
3. Thử theo `docs/huong-dan-su-dung.md` mục 13 và `docs/huong-dan-quan-tri.md` mục 14 với tài khoản demo.
4. Chủ sản phẩm duyệt → gắn thẻ phiên bản, ghi nhật ký thay đổi.

## 4. Quay lui

- Image trước đó vẫn trên GHCR: triển khai lại thẻ cũ. Migration BlueSite chỉ thêm bảng/cột nên bản cũ chạy được trên cơ sở dữ liệu mới.
- Tắt nhanh tính năng: `bluesite.enabled = false` (API trả 404, menu ẩn); dữ liệu giữ nguyên.
