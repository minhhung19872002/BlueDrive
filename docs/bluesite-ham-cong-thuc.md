# BlueSite — công thức của cột tính toán và kiểm hợp lệ

Bộ máy công thức tự viết (`src/BlueDrive.Application/Features/Lists/Formulas`), cú pháp theo tập con thông dụng của công thức danh sách
SharePoint (nguồn đối chiếu, đọc 29/11/2026: https://support.microsoft.com/en-us/office/examples-of-common-formulas-in-lists-d81f5f21-2b4e-45ce-b170-bf7ebf6988b3).
Mỗi hàm có dòng ví dụ trong `tests/BlueDrive.UnitTests/Sites/FormulaTests.cs`; bộ phân tích được thử ngẫu nhiên 20.000 công thức.

## Cú pháp

- Dấu `=` đầu tuỳ chọn. Số (`1`, `2.5`, `1e3`), chuỗi trong `"…"` (nhân đôi `""` để viết dấu nháy), `TRUE` / `FALSE`.
- Cột: `[Tên cột]` (tên hiển thị hoặc mã cột); tên không dấu cách viết được không cần ngoặc.
- `[Today]` và `[Me]` (tên người đang dùng) **chỉ** trong giá trị mặc định và kiểm hợp lệ — cột tính toán không dùng được (như SharePoint), vì giá trị
  được tính khi lưu mục.
- Toán tử theo thứ tự ưu tiên tăng dần: so sánh `= <> < <= > >=` · nối chuỗi `&` · `+ -` · `* /` · `^` · dấu trừ một ngôi · `%`.
- Tham số cách nhau bằng `,` hoặc `;`. Tối đa 4.000 ký tự, lồng tối đa 64 cấp; chuỗi kết quả tối đa 10.000 ký tự.

## Kiểu và quy tắc chuyển đổi (như Excel)

| Tình huống | Kết quả |
|---|---|
| Ô trống trong phép tính / nối chuỗi | 0 / chuỗi rỗng |
| Ngày ± số | ngày (cộng ngày); ngày − ngày = số ngày |
| Ngày theo múi giờ | ngày giờ địa phương của site (cài đặt vùng) |
| Chia cho 0 | `#DIV/0!` |
| Kiểu không hợp | `#VALUE!` |
| Số quá lớn, căn số âm | `#NUM!` |
| So sánh chuỗi | không phân biệt hoa thường; số < chuỗi < logic |
| Lỗi | lan ra kết quả; `ISERROR`, `IFERROR` bắt lỗi |

## Hàm hỗ trợ

| Nhóm | Hàm |
|---|---|
| Logic | `IF(điều kiện, đúng, [sai])`, `AND(…)`, `OR(…)`, `NOT(x)`, `ISERROR(x)`, `IFERROR(x, thay thế)`, `ISBLANK(x)`, `ISNUMBER(x)`, `ISTEXT(x)` |
| Ngày giờ | `TODAY()`, `NOW()` (chỉ mặc định/kiểm hợp lệ), `DATE(năm, tháng, ngày)` (tháng/ngày tràn được), `YEAR`, `MONTH`, `DAY`, `HOUR`, `MINUTE`, `WEEKDAY(ngày, [1\|2\|3])`, `DATEDIF(đầu, cuối, "Y"\|"M"\|"D"\|"YM"\|"MD"\|"YD")`, `TEXT(giá trị, định dạng)` |
| Số | `SUM`, `PRODUCT`, `AVERAGE`, `MEDIAN`, `MIN`, `MAX`, `COUNT`, `COUNTA`, `ROUND(x, [chữ số])`, `ROUNDUP`, `ROUNDDOWN`, `INT`, `ABS`, `MOD`, `POWER`, `SQRT`, `VALUE` |
| Chuỗi | `UPPER`, `LOWER`, `PROPER`, `TRIM`, `LEN`, `CONCATENATE`, `EXACT`, `LEFT`, `RIGHT`, `MID`, `FIND` (phân biệt hoa thường), `SEARCH`, `REPT`, `SUBSTITUTE`, `REPLACE` |

`TEXT` nhận mã ngày của Excel (`d dd ddd dddd m mm mmm mmmm yy yyyy h hh mm ss AM/PM`, `m` sau `h` là phút) và mã số (`0`, `0.00`, `#,##0`, `0%`).

## Khác SharePoint (có chủ ý)

- Có thêm `IFERROR`, `ISTEXT`, `SQRT`, `SUBSTITUTE`, `REPLACE`, `HOUR`, `MINUTE`, `COUNTA`. Cột tra cứu không dùng trong công thức (như SharePoint).
- Không giới hạn số cột tham chiếu; không có hàm thống kê nâng cao, tài chính.
