#!/usr/bin/env sh
# Dữ liệu mẫu (vận hành thử): bật SEED_DEMO=true và khởi động lại API. Mỗi tổ chức BlueID nhận dữ liệu mẫu sau vòng đồng bộ danh bạ kế
# tiếp, khi đã có ít nhất 3 người được cấp giấy phép drive.standard (2 Space, tệp mẫu, một site BlueSite). Người dùng là của BlueID.
set -eu
cd "$(dirname "$0")/../deploy"
sed -i 's/^SEED_DEMO=.*/SEED_DEMO=true/' .env
docker compose up -d api
echo "Đã bật dữ liệu mẫu: xuất hiện sau vòng đồng bộ danh bạ BlueID kế tiếp (khi khởi động API và mỗi 15 phút)."
