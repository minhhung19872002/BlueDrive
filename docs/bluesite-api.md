# BlueSite — API công khai, khối tuỳ chỉnh và webhook

Tài liệu cho nhà phát triển tích hợp với BlueSite (Phase 10). Mọi đường dẫn tương đối với địa chỉ máy chủ, ví dụ
`https://bluedrive.example.com`. Lỗi trả về dạng ProblemDetails (`application/problem+json`), thông điệp tiếng Việt.

## 1. Xác thực

| Cách | Header | Dùng cho |
|---|---|---|
| Người dùng (thẻ BlueID hoặc phiên web) | `Authorization: Bearer eyJ…` / cookie phiên | mọi API, đủ mọi phạm vi |
| Ứng dụng của tổ chức (thẻ BlueID `idtyp = app`) | `Authorization: Bearer eyJ…` | chỉ `/api/v1/public/*`, phạm vi theo vai trò BlueID |
| Thẻ khối tuỳ chỉnh | `Authorization: Bearer bsw_…` | chỉ `/api/v1/public/*`, một site, 10 phút |

- **Ứng dụng**: quản trị viên của tổ chức đăng ký ứng dụng ở BlueID, gán vai trò của tài nguyên BlueDrive; chương trình lấy thẻ bằng
  client credentials (`resource` = tài nguyên BlueDrive) rồi gọi API công khai. Ứng dụng đọc (hoặc ghi) **mọi site** của tổ chức qua mục
  quyền hệ thống trên site (chủ site thấy trong quyền của site); không gọi được API nội bộ → 403. Trang *Site → Cho nhà phát triển*
  (`/sites/developer`) tóm tắt cách kết nối.

  | Vai trò BlueID | Phạm vi |
  |---|---|
  | `Site.Read.All` | `sites.read`, `pages.read`, `lists.read` |
  | `Lists.ReadWrite.All` | `sites.read`, `lists.read`, `lists.write` |
  | `Site.ReadWrite.All` | mọi phạm vi |

- **Thẻ cá nhân `bsa_`** đã gỡ (bước B9b-3 khi chuyển sang BlueID): thẻ cũ trả 401.
- Thẻ khối hành động **bằng quyền của người dùng trang**: kết quả được cắt quyền đúng như khi người đó dùng giao diện. Đối tượng không có
  quyền hoặc ngoài site của thẻ trả **404** (không lộ sự tồn tại). Thẻ khối không gọi được API nội bộ (`/api/v1/sites`…) → 401.
- CORS: mọi nguồn gốc, không cookie (thẻ nằm trong header).

### Phạm vi

| Phạm vi | Cho phép |
|---|---|
| `sites.read` | danh sách site, thông tin site |
| `pages.read` | danh sách trang, nội dung trang đã xuất bản |
| `lists.read` | danh sách, mục danh sách |
| `lists.write` | thêm, sửa, xoá mục |
| `lists.manage` | tạo, gia hạn, xoá webhook của danh sách |

Thiếu phạm vi → 403 `Thẻ không có phạm vi "…"`.

## 2. Điểm cuối `/api/v1/public`

| Phương thức | Đường dẫn | Phạm vi | Ghi chú |
|---|---|---|---|
| GET | `/sites?query=` | sites.read | site người dùng mở được (lọc theo giới hạn của thẻ) |
| GET | `/sites/{siteId}` | sites.read | |
| GET | `/sites/{siteId}/pages?query=&news=` | pages.read | |
| GET | `/pages/{pageId}` | pages.read | nội dung JSON của trang (`content`) |
| GET | `/sites/{siteId}/lists` | lists.read | |
| GET | `/lists/{listId}` | lists.read | cột, cài đặt |
| GET | `/lists/{listId}/items?cursor=&search=&pageSize=` | lists.read | phân trang con trỏ: gửi lại `nextCursor` làm `cursor`; `pageSize` ≤ 500 |
| GET | `/items/{itemId}` | lists.read | |
| POST | `/lists/{listId}/items` | lists.write | thân `{ "values": { "title": "…", "<khoá cột>": … } }` |
| PATCH | `/items/{itemId}` | lists.write | chỉ các cột gửi lên |
| DELETE | `/lists/{listId}/items/{itemId}` | lists.write | vào thùng rác của danh sách |
| GET | `/lists/{listId}/webhooks` | lists.manage | |
| POST | `/lists/{listId}/webhooks` | lists.manage | xem mục 4 |
| PATCH | `/webhooks/{id}` | lists.manage | `{ "expirationDateTime": "…" }` (gia hạn, bật lại) |
| DELETE | `/webhooks/{id}` | lists.manage | |

Giá trị cột theo kiểu: chữ, số, `true/false`, ngày ISO 8601, lựa chọn (chuỗi hoặc mảng), người (id), tra cứu (id mục), thuật ngữ (id).
Quy tắc kiểm tra, cột bắt buộc, duy nhất, phê duyệt nội dung và phiên bản áp dụng như khi sửa trên giao diện.

Ví dụ:

```bash
curl -H "Authorization: Bearer $BLUESITE_TOKEN" "https://bluedrive.example.com/api/v1/public/lists/$LIST/items?pageSize=100"
```

## 3. Khối tuỳ chỉnh (khối của bên thứ ba)

### Gói

Một tệp JSON:

```json
{
  "manifest": {
    "id": "com.congty.thoitiet",
    "name": "Thời tiết",
    "description": "Dự báo 3 ngày",
    "version": "1.0.0",
    "scopes": ["lists.read"],
    "properties": [ { "key": "city", "label": "Thành phố", "type": "text" } ],
    "height": 240
  },
  "html": "<!doctype html><html>…</html>"
}
```

- `id`: dạng tên miền ngược, chữ thường; mỗi (id, `version`) gửi một lần. `properties`: tối đa 20, kiểu `text` / `number` / `boolean`.
- `html`: **một** tài liệu tự chứa (script và CSS nội tuyến, ≤ 2 MB). Ảnh/phông chỉ từ `https:` hoặc `data:`; gọi mạng chỉ tới `https:` (CSP).
- Quản trị viên tải gói lên ở **Trung tâm quản trị site → Khối tuỳ chỉnh**, xem phạm vi khai báo rồi **Duyệt**. Gói được duyệt hiện trong nhóm
  **Tuỳ chỉnh** của trình soạn trang. **Tắt** gói làm mọi thẻ của gói hết hiệu lực ngay và khung không tải nữa.

### Môi trường chạy

- Khung `iframe sandbox="allow-scripts allow-forms allow-popups"` (không `allow-same-origin`) và CSP `sandbox`: nguồn gốc của gói là `"null"`,
  không đọc được cookie, bộ nhớ trình duyệt hay trang BlueSite. Gói không có quyền gì ngoài thẻ được trao.

### Giao thức `postMessage`

1. Gói tải xong gửi: `parent.postMessage({ type: 'bluesite:ready' }, '*')`.
2. BlueSite trả lời:
   ```js
   { type: 'bluesite:init', token: 'bsw_…', expiresAt: '…', apiBase: 'https://…/api/v1/public', siteId, pageId, properties: { city: 'Hà Nội' }, locale: 'vi', editing: false }
   ```
   Thông điệp này gửi lại mỗi khi tác giả đổi thuộc tính trong trình soạn.
3. Gói gọi API bằng `fetch(apiBase + '/lists/…', { headers: { Authorization: 'Bearer ' + token } })`. Thẻ chỉ có các phạm vi đã khai báo và
   chỉ dùng được trong site đang hiển thị.
4. Thẻ sống 10 phút. Gói xin thẻ mới: `parent.postMessage({ type: 'bluesite:token' }, '*')` → nhận `{ type: 'bluesite:token', token, expiresAt }`.
5. Đổi chiều cao: `parent.postMessage({ type: 'bluesite:resize', height: 420 }, '*')` (80–3000 px).

BlueSite chỉ trả lời tin nhắn đến từ chính cửa sổ của khung với nguồn gốc `"null"`.

Ví dụ tối thiểu:

```html
<!doctype html><html><body><div id="out">…</div><script>
let token, api;
addEventListener('message', async (e) => {
  if (e.source !== parent) return;
  if (e.data.type === 'bluesite:init' || e.data.type === 'bluesite:token') { token = e.data.token; api = e.data.apiBase ?? api; }
  if (e.data.type === 'bluesite:init') {
    const r = await fetch(api + '/sites/' + e.data.siteId + '/lists', { headers: { Authorization: 'Bearer ' + token } });
    document.getElementById('out').textContent = r.ok ? (await r.json()).length + ' danh sách' : 'Không có quyền';
    parent.postMessage({ type: 'bluesite:resize', height: document.body.scrollHeight }, '*');
  }
});
parent.postMessage({ type: 'bluesite:ready' }, '*');
</script></body></html>
```

## 4. Webhook danh sách

### Tạo

```http
POST /api/v1/public/lists/{listId}/webhooks
{ "url": "https://nhan.example.com/bluesite", "clientState": "chuoi-tuy-chon", "expirationDateTime": "2027-05-01T00:00:00Z" }
```

- Cần quyền quản lý danh sách. Chỉ `https`, không chứa tên đăng nhập, không trỏ vào địa chỉ nội bộ. Tối đa 20 đăng ký mỗi danh sách.
- Hạn tối đa **180 ngày** (mặc định 180). Gia hạn bằng `PATCH /webhooks/{id}`.
- **Bắt tay**: BlueSite gửi `POST {url}?validationToken=<chuỗi>`; người nhận phải trả **HTTP 200** với thân đúng chuỗi đó trong **5 giây**.
- Phản hồi: `{ "id": "…", "secret": "…", "expiresAt": "…" }` — `secret` là khoá ký, chỉ hiện một lần.

### Thông báo

```json
{ "value": [ { "subscriptionId": "…", "clientState": "…", "siteId": "…", "listId": "…", "itemId": "…", "changeType": "added", "occurredAt": "…" } ] }
```

- `changeType`: `added`, `updated` (gồm duyệt nội dung), `deleted`, `restored`.
- **Không có dữ liệu mục** trong thông báo: người nhận đọc lại mục qua API bằng thẻ của mình (quyền được kiểm khi đọc).
- Header `X-BlueSite-Signature: sha256=<hex>` = HMAC-SHA256(`secret`, thân thông báo đúng từng byte); `X-BlueSite-Subscription: <id>`.
  Người nhận phải kiểm chữ ký trước khi tin thông báo.
- Trả 2xx trong 10 giây. Lỗi → gửi lại sau 30 giây, 5 phút, 30 phút. 20 lần lỗi liên tiếp → đăng ký bị tắt (`disabled`), bật lại bằng gia hạn.

Kiểm chữ ký (Node.js):

```js
const sig = 'sha256=' + crypto.createHmac('sha256', SECRET).update(rawBody).digest('hex');
if (!crypto.timingSafeEqual(Buffer.from(sig), Buffer.from(req.headers['x-bluesite-signature']))) return res.status(401).end();
```
