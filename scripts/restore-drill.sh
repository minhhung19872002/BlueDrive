#!/usr/bin/env sh
# Non-destructive restore drill: restores the newest (or given) backup into a throwaway PostgreSQL container and compares it with
# the live database. The live database and storage are only read. Run on the server, from the deploy folder's parent:
#   ./scripts/restore-drill.sh [<backup-folder>]
# Prints PASS / FAIL lines and exits non-zero on any mismatch.
set -eu
PROJECT=${COMPOSE_PROJECT_NAME:-bluedrive}
LIVE=${PROJECT}-postgres-1
DRILL=${PROJECT}-restore-drill
PG_IMAGE=$(docker inspect "$LIVE" --format '{{.Config.Image}}')
DBUSER=$(docker exec "$LIVE" sh -c 'echo $POSTGRES_USER')
DBNAME=$(docker exec "$LIVE" sh -c 'echo $POSTGRES_DB')
BACKUPS=${PROJECT}_backups
STORAGE=${PROJECT}_file_storage
fail=0
say() { printf '%s\n' "$*"; }
check() { if [ -n "$2" ] && [ "$2" = "$3" ]; then say "PASS $1 ($2)"; else say "FAIL $1: backup=$2 live=$3"; fail=1; fi; }

# Read-only helper container with the backups volume mounted.
inbackups() { docker run --rm -v "$BACKUPS":/b:ro alpine:3.20 sh -c "$1"; }
DIR=${1:-$(inbackups 'ls -1 /b | grep -E "^[0-9]{8}-[0-9]{6}-" | sort | tail -1')}
say "Backup folder: $DIR"

# 1. Checksums of the parts against the manifest.
inbackups "cd /b/$DIR && for p in db.dump files.tar; do
  want=\$(grep -A3 \"\\\"\$p\\\"\" manifest.json | grep -o '\"sha256\": *\"[0-9a-f]*\"' | grep -o '[0-9a-f]\\{64\\}')
  got=\$(sha256sum \$p | cut -d' ' -f1); [ \"\$want\" = \"\$got\" ] && echo \"PASS checksum \$p\" || { echo \"FAIL checksum \$p\"; exit 1; }
done" || fail=1

# 2. Restore the dump into a throwaway container (no published port, capped memory).
docker rm -f "$DRILL" >/dev/null 2>&1 || true
docker run -d --name "$DRILL" --memory 768m -e POSTGRES_USER="$DBUSER" -e POSTGRES_DB="$DBNAME" -e POSTGRES_PASSWORD=drill \
  -v "$BACKUPS":/b:ro "$PG_IMAGE" >/dev/null
trap 'docker rm -f "$DRILL" >/dev/null 2>&1 || true' EXIT
i=0; until docker exec "$DRILL" pg_isready -U "$DBUSER" -d "$DBNAME" >/dev/null 2>&1; do i=$((i+1)); [ $i -lt 60 ] || { say "FAIL drill database did not start"; exit 1; }; sleep 1; done
sleep 2
start=$(date +%s)
docker exec "$DRILL" pg_restore -U "$DBUSER" -d "$DBNAME" --no-owner --exit-on-error "/b/$DIR/db.dump" && say "PASS pg_restore ($(( $(date +%s) - start )) s)" || { say "FAIL pg_restore"; exit 1; }

q() { docker exec "$1" psql -U "$DBUSER" -d "$DBNAME" -Atc "$2"; }
# Exact row counts of every user table; rows written after the backup (logs, sessions, jobs) are excluded by the cut-off.
COUNTS="select string_agg(t, ',' order by t) from (select format('%s.%s=%s', schemaname, relname,
  (xpath('/row/c/text()', query_to_xml(format('select count(*) as c from %I.%I', schemaname, relname), false, true, '')))[1]::text) t
  from pg_stat_user_tables where schemaname not in ('hangfire') and relname not in
  ('audit_logs','backup_jobs','refresh_tokens','user_sessions','notifications','page_views','file_views','alerts','login_attempts')
  and relname !~ '_p[0-9]{6}$' and relname !~ '^__') x"
check "row counts of business tables" "$(q "$DRILL" "$COUNTS" | md5sum | cut -c1-12)" "$(q "$LIVE" "$COUNTS" | md5sum | cut -c1-12)"
if [ $fail -ne 0 ]; then
  q "$DRILL" "$COUNTS" | tr ',' '\n' > /tmp/drill-counts.txt; q "$LIVE" "$COUNTS" | tr ',' '\n' > /tmp/live-counts.txt
  diff /tmp/drill-counts.txt /tmp/live-counts.txt || true
fi
check "indexes" "$(q "$DRILL" "select count(*) from pg_indexes where schemaname not in ('pg_catalog','information_schema')")" \
  "$(q "$LIVE" "select count(*) from pg_indexes where schemaname not in ('pg_catalog','information_schema')")"
check "migrations" "$(q "$DRILL" 'select max(migration_id) from __ef_migrations_history')" "$(q "$LIVE" 'select max(migration_id) from __ef_migrations_history')"
check "extensions" "$(q "$DRILL" "select string_agg(extname, ',' order by extname) from pg_extension")" "$(q "$LIVE" "select string_agg(extname, ',' order by extname) from pg_extension")"
# Audit chain: the restored copy holds the live chain up to the backup's last entry, hash for hash. Every tenant has a chain of its own.
CUT=$(q "$DRILL" "select max(occurred_at) from audit_logs")
check "audit chain up to $CUT" "$(q "$DRILL" "select count(*) || ':' || md5(string_agg(hash, '' order by occurred_at, id)) from audit_logs")" \
  "$(q "$LIVE" "select count(*) || ':' || md5(string_agg(hash, '' order by occurred_at, id)) from audit_logs where occurred_at <= '$CUT'")"
check "audit chain links" "$(q "$DRILL" "select count(*) from (select prev_hash, lag(hash) over (partition by tenant_id order by id) prev from audit_logs) x where prev is not null and prev_hash is distinct from prev")" "0"
check "search index documents" "$(q "$DRILL" "select count(*) from search.documents")" "$(q "$LIVE" "select count(*) from search.documents")"

# 3. Files: every blob the restored database points to is in the archive chain (full + incrementals) or still on the live volume.
q "$DRILL" "select storage_key from file_versions where storage_key is not null union select storage_key from lists.attachments" | sort -u > /tmp/drill-keys.txt
inbackups "cd /b && full=\$(ls -1 | grep -E '^[0-9]{8}-' | sort | awk -v d=$DIR '\$0<=d' | while read x; do grep -q '\"mode\": *\"full\"' \$x/manifest.json && echo \$x; done | tail -1);
  ls -1 | grep -E '^[0-9]{8}-' | sort | awk -v f=\$full -v d=$DIR '\$0>=f && \$0<=d' | while read x; do tar -tf \$x/files.tar; done" | sed 's#^\./##' | sort -u > /tmp/drill-archive.txt
missing=$(comm -23 /tmp/drill-keys.txt /tmp/drill-archive.txt | wc -l)
check "blobs referenced by the database found in the archives ($(wc -l < /tmp/drill-keys.txt) keys)" "$missing" "0"
rm -f /tmp/drill-keys.txt /tmp/drill-archive.txt /tmp/drill-counts.txt /tmp/live-counts.txt

[ $fail -eq 0 ] && say "RESTORE DRILL PASSED" || { say "RESTORE DRILL FAILED"; exit 1; }
