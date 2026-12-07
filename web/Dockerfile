# Build context: repository root (see deploy/docker-compose.yml: context "..", dockerfile "web/Dockerfile").
#   docker build -f web/Dockerfile -t bluedrive/web .

# ---------- Build stage ----------
FROM node:26-alpine AS build
WORKDIR /app

COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund

COPY web/ ./
RUN npm run build

# ---------- Runtime stage ----------
# nginx stable branch; apk upgrade picks up Alpine security fixes released after the base image (Trivy gate in CI).
FROM nginx:1.30-alpine
RUN apk upgrade --no-cache

# A template: the nginx image fills ${BLUEOFFICE_*} at start (only those: the filter keeps nginx's own $variables), so the CSP lets the
# BlueOffice editor be framed and its form posted (BlueOffice docs/wopi-bluedrive.md 3). Empty = no BlueOffice.
COPY deploy/nginx.conf /etc/nginx/templates/default.conf.template
ENV NGINX_ENVSUBST_FILTER=^BLUEOFFICE_ BLUEOFFICE_ORIGIN=""
COPY --from=build /app/dist /usr/share/nginx/html

EXPOSE 80

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
  CMD wget -q -O /dev/null http://127.0.0.1/index.html || exit 1
