#!/usr/bin/env sh
# Đổi khóa chủ mã hóa (STORAGE_MASTER_KEY). Dùng: ./scripts/rotate-master-key.sh [--yes]
# Trước và sau khi đổi, script mở thử mọi tệp đã lưu; sau khi đổi mà có tệp không mở được thì tự quay lại khóa cũ.
# Tệp đã lưu không phải mã lại: chỉ các khóa dữ liệu trong CSDL được bọc lại bằng khóa mới, trong một transaction. api và worker dừng
# trong lúc chạy. Không in khóa ra màn hình. Chạy dở (mất điện, mất kết nối) thì chạy lại: script dùng tiếp khóa mới đã sinh.
set -eu
if [ "${1:-}" != "--yes" ]; then
  printf "api và worker sẽ dừng trong lúc đổi khóa. Hãy sao lưu trước. Gõ 'DOI KHOA' để tiếp tục: "; read -r ans
  [ "$ans" = "DOI KHOA" ] || { echo "Đã hủy"; exit 1; }
fi
cd "$(dirname "$0")/../deploy"
umask 077
# A deploy at the same time would start api again with the old key.
if [ -f "$HOME/apps/bluedrive.lock" ]; then exec 9> "$HOME/apps/bluedrive.lock"; flock 9; fi
pending=.env.new-master-key
# Files that do not open now would look like a failure of the new key. (An unfinished run has the database under the new key already.)
if [ ! -s "$pending" ]; then
  docker compose run --rm --no-deps worker verify-files quick || { echo "Có tệp không mở được với khóa hiện tại (xem ở trên): chưa đổi gì."; exit 1; }
fi
# Written before the database changes, so the new key can never be lost.
[ -s "$pending" ] || head -c 32 /dev/urandom | base64 | tr -d '\n' > "$pending"
NEW_STORAGE_MASTER_KEY=$(cat "$pending"); export NEW_STORAGE_MASTER_KEY
[ "$(printf %s "$NEW_STORAGE_MASTER_KEY" | base64 -d | wc -c)" -eq 32 ] || { echo "Tệp deploy/$pending hỏng"; exit 1; }
grep -q '^STORAGE_MASTER_KEY=.' .env || { echo "deploy/.env không có STORAGE_MASTER_KEY"; exit 1; }
docker compose stop api worker
set +e
docker compose run --rm --no-deps -e NEW_STORAGE_MASTER_KEY worker rotate-master-key; code=$?
set -e
if [ $code -ne 0 ]; then
  docker compose start api worker
  echo "Đổi khóa thất bại. Hệ thống chạy lại với khóa cũ; xem lỗi ở trên rồi chạy lại script (giữ tệp deploy/$pending)."; exit $code
fi
# Everything must open with the new key before the system starts with it; otherwise back to the old one.
Storage__MasterKey=$NEW_STORAGE_MASTER_KEY; export Storage__MasterKey
if ! docker compose run --rm --no-deps -e Storage__MasterKey worker verify-files quick; then
  NEW_STORAGE_MASTER_KEY=$(sed -n 's/^STORAGE_MASTER_KEY=//p' .env | tail -1 | tr -d '\r')
  docker compose run --rm --no-deps -e Storage__MasterKey -e NEW_STORAGE_MASTER_KEY worker rotate-master-key \
    || { echo "Không quay lại được khóa cũ. api và worker đang dừng; giữ nguyên deploy/.env và deploy/$pending, phục hồi từ bản sao lưu nếu cần."; exit 1; }
  unset Storage__MasterKey
  docker compose start api worker
  echo "Có tệp không mở được bằng khóa mới (xem ở trên). Đã quay lại khóa cũ, hệ thống chạy lại như trước."; exit 1
fi
unset Storage__MasterKey
old=.env.before-key-rotation-$(date +%Y%m%d%H%M%S)
cp .env "$old"
sed '/^STORAGE_MASTER_KEY=/d' "$old" > .env.tmp
printf '\nSTORAGE_MASTER_KEY=%s\n' "$NEW_STORAGE_MASTER_KEY" >> .env.tmp
cat .env.tmp > .env && rm .env.tmp "$pending"
docker compose up -d --no-build --wait --wait-timeout 600 api worker
echo "Đã đổi khóa chủ. Sao lưu deploy/.env ra nơi an toàn và chạy một bản sao lưu đầy đủ mới."
echo "Bản sao lưu cũ vẫn cần khóa cũ (deploy/$old): xóa tệp đó khi đã xóa các bản sao lưu cũ."
