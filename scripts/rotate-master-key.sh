#!/usr/bin/env sh
# Đổi khóa chủ mã hóa (STORAGE_MASTER_KEY). Dùng: ./scripts/rotate-master-key.sh [--yes]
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
old=.env.before-key-rotation-$(date +%Y%m%d%H%M%S)
cp .env "$old"
sed '/^STORAGE_MASTER_KEY=/d' "$old" > .env.tmp
printf '\nSTORAGE_MASTER_KEY=%s\n' "$NEW_STORAGE_MASTER_KEY" >> .env.tmp
cat .env.tmp > .env && rm .env.tmp "$pending"
docker compose up -d --no-build --wait --wait-timeout 600 api worker
echo "Đã đổi khóa chủ. Sao lưu deploy/.env ra nơi an toàn và chạy một bản sao lưu đầy đủ mới."
echo "Bản sao lưu cũ vẫn cần khóa cũ (deploy/$old): xóa tệp đó khi đã xóa các bản sao lưu cũ."
