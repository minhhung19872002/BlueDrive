#!/usr/bin/env sh
# BlueID for the trial VM (docs/chuyen-sang-blueid.md, step B10): run once on the VM as hung, from ~/BlueDrive.
#   sh deploy/vm/blueid/setup.sh <blueid-host> <image-tag> [drive-url]
#   e.g. sh deploy/vm/blueid/setup.sh id.bluestar.com.vn a79d1e6 https://bluedrive.bluestar.com.vn
# Needs the image blueid/server:<tag> loaded (docker load < blueid-server-<tag>.tar.gz — built off
# the VM: building .NET here froze the VM on 2026-11-11). Without DNS of <blueid-host> → this VM it stops (exit 3) after starting
# BlueID; run it again once the name resolves. Idempotent: an existing ~/BlueID/deploy/.env, key and site are kept.
# What it does: ~/BlueID (public repo) at the image's commit, deploy/.env with fresh secrets and sample tenants (acme.test,
# bluemail.test), BlueDrive registered as a product with a key pair made here, the stack up (overlay docker-compose.vm.yml), the
# shared Caddy given a site, then BlueDrive's .env given the BLUEID_* settings. Secrets stay in files (mode 600), never printed.
set -eu
HOST="${1:?blueid host}"
TAG="${2:?image tag}"
DRIVE_URL="${3:-https://bluedrive.bluestar.com.vn}"
RESOURCE="$DRIVE_URL"
KIT="$(cd "$(dirname "$0")" && pwd)"
DRIVE="$(cd "$KIT/../../.." && pwd)"
BID="$HOME/BlueID"
rnd() { openssl rand -base64 48 | tr -dc 'A-Za-z0-9' | head -c "$1"; }

docker image inspect "blueid/server:$TAG" > /dev/null || { echo "Thiếu image blueid/server:$TAG (docker load trước)" >&2; exit 1; }

echo "==> ~/BlueID tại commit $TAG"
[ -d "$BID/.git" ] || git clone -q https://github.com/minhhung19872002/BlueID.git "$BID"
git -C "$BID" fetch -q origin
git -C "$BID" checkout -q -f "$TAG"

echo "==> deploy/.env của BlueID"
ENV="$BID/deploy/.env"
if [ ! -f "$ENV" ]; then
  umask 077
  {
    echo "BID_IMAGE_TAG=$TAG"
    echo "BID_HOST=$HOST"
    echo "BID_ACME_EMAIL=ops@bluestar.com.vn"
    echo "BID_DB_USER=blueid"
    echo "BID_DB_PASSWORD=$(rnd 32)"
    echo "BID_MASTER_KEY=$(openssl rand -base64 32)"
    echo "BID_VALKEY_PASSWORD=$(rnd 32)"
    echo "BID_PLATFORM_DOMAIN=bluestar.com.vn"
    echo "BID_PLATFORM_ADMIN_UPN=admin@bluestar.com.vn"
    echo "BID_PLATFORM_ADMIN_PASSWORD=Bid@$(rnd 16)7"
    # Trial machine: the sample tenants acme.test / bluemail.test (docs/12 5 of BlueID) give BlueDrive licensed people at once.
    echo "BID_SEED_SAMPLE_DATA=true"
    echo "BID_SEED_USER_PASSWORD=Smp@$(rnd 16)7"
    echo "BID_SEED_SAMPLE_LICENSES=true"
    # No mail server on this VM yet: mail BlueID sends (codes, resets) fails and is retried; set a STARTTLS server here when there is one.
    echo "BID_SMTP_HOST=localhost"
    echo "BID_SMTP_PORT=587"
    echo "BID_SMTP_FROM=no-reply@bluestar.com.vn"
    echo "BID_RESOURCE_DRIVE=$RESOURCE"
    echo "BID_PRODUCT_CLIENTS_FILE=/products/product-clients.json"
  } > "$ENV"
  chmod 600 "$ENV"
fi

echo "==> BlueDrive đăng ký ở BlueID (khoá riêng của client sinh tại đây)"
PRODUCTS="$BID/deploy/products"
mkdir -p "$PRODUCTS"
# Read by the BlueID containers (uid 10001): the folder must be traversable whatever the umask the .env step left.
chmod 755 "$PRODUCTS"
python3 "$BID/scripts/dev-product-key.py" bluedrive "$PRODUCTS" > /dev/null
sed -e "s|DRIVE_RESOURCE|$RESOURCE|g" -e "s|DRIVE_URL|$DRIVE_URL|g" "$KIT/product-clients.json.template" > "$PRODUCTS/product-clients.json"
chmod 644 "$PRODUCTS/product-clients.json" "$PRODUCTS/bluedrive.jwks.json"
# The BlueID containers run as uid 10001: the public files must be readable; the private key stays with BlueDrive only.
mkdir -p "$DRIVE/deploy/blueid"
umask 077
cp "$PRODUCTS/bluedrive.key.pem" "$DRIVE/deploy/blueid/client.key.pem"
# Kept (owner only) so that running the script again reuses the key BlueID already registered instead of making a new one.
chmod 600 "$PRODUCTS/bluedrive.key.pem"
chmod 644 "$DRIVE/deploy/blueid/client.key.pem"   # read by the api/worker containers (non-root); the folder is hung's only

echo "==> Khởi động BlueID"
cd "$BID/deploy"
cp "$KIT/docker-compose.vm.yml" docker-compose.vm.yml
docker compose -f docker-compose.yml -f docker-compose.vm.yml --env-file .env up -d --no-build --wait --wait-timeout 600

# The certificate needs the name to lead here: up to this point everything runs without DNS; run the script again once it does.
getent hosts "$HOST" > /dev/null || { echo "BlueID đã chạy; DNS của $HOST chưa có: chạy lại script khi có để gắn Caddy và cấu hình BlueDrive." >&2; exit 3; }
echo "==> Caddy dùng chung"
docker network connect blueid_default proxy-caddy 2>/dev/null || true
if ! grep -q blueid_default "$HOME/proxy/docker-compose.yml"; then
  cp "$HOME/proxy/docker-compose.yml" "$HOME/proxy/docker-compose.yml.bak-truoc-them-blueid-$(date +%Y%m%d)"
  echo "    (nhớ thêm mạng blueid_default vào ~/proxy/docker-compose.yml để còn sau khi tạo lại proxy-caddy)"
fi
sed -e "s|BLUEID_HOST|$HOST|" "$KIT/blueid.caddy" > "$HOME/proxy/sites/blueid.caddy"
docker exec proxy-caddy caddy validate --config /etc/caddy/Caddyfile > /dev/null
docker exec proxy-caddy caddy reload --config /etc/caddy/Caddyfile
i=0
until curl -fsS "https://$HOST/.well-known/openid-configuration" > /dev/null 2>&1; do
  i=$((i+1)); [ "$i" -gt 60 ] && { echo "BlueID chưa trả discovery qua https://$HOST" >&2; exit 1; }
  sleep 5
done

echo "==> BLUEID_* trong .env của BlueDrive"
PLATFORM=$(docker exec blueid-postgres-1 psql -U blueid -d blueid -tAc "select id from tenant.tenants where type = 'PLATFORM' limit 1")
DENV="$DRIVE/deploy/.env"
for kv in "BLUEID_ISSUER=https://$HOST/" "BLUEID_RESOURCE=$RESOURCE" "BLUEID_CLIENT_ID=bluedrive" "BLUEID_KEY_ID=bluedrive-1" \
          "BLUEID_PLATFORM_TENANT_ID=$PLATFORM" "BLUEID_KEY_FILE=./blueid/client.key.pem" "BLUEID_HOSTNAME=$HOST"           "COMPOSE_FILE=docker-compose.yml:docker-compose.vm.yml"; do
  k=${kv%%=*}
  if grep -q "^$k=" "$DENV"; then sed -i "s|^$k=.*|$kv|" "$DENV"; else echo "$kv" >> "$DENV"; fi
done
echo "Xong. Tài khoản quản trị nền tảng BlueID và mật khẩu người mẫu: $ENV (BID_PLATFORM_ADMIN_*, BID_SEED_USER_PASSWORD)."
