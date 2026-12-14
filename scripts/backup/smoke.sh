#!/usr/bin/env bash
# Exercise the production scripts on a disposable, isolated PostgreSQL service.
set -euo pipefail
cd "$(dirname "$0")/../.."
pg=$(docker run -d --network none -e POSTGRES_USER=certael \
  -e POSTGRES_PASSWORD="$(openssl rand -hex 24)" \
  -v "$PWD/backend/Certael.Persistence/Migrations:/migrations:ro" \
  -v "$PWD/backend/Certael.Coordinator/Migrations:/control:ro" \
  -v "$PWD/scripts/backup:/scripts:ro" \
  -v "$PWD/deploy/helm/certael/files/backup:/backup:ro" postgres:17-alpine)
trap 'docker rm -f "$pg" >/dev/null' EXIT
for _ in {1..60}; do
  if docker exec "$pg" pg_isready -h localhost -U certael >/dev/null; then break; fi
  sleep 1
done
docker exec -i "$pg" sh -eu <<'CHECK'
export PGUSER=certael
export CERTAEL_POSTGRES_URL=postgresql://certael@localhost/certael
export CERTAEL_BACKUP_DIR=/tmp/backups
# Keep coordinator and test-only tables out of the main application database.
{
  echo 'BEGIN; CREATE TABLE certael_schema_migrations(migration_id text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now());'
  for sql in /migrations/*.sql; do
    cat "$sql"
    printf "\nINSERT INTO certael_schema_migrations(migration_id) VALUES ('%s');\n" "$(basename "$sql")"
  done
  echo 'COMMIT;'
} | psql -Xq -v ON_ERROR_STOP=1
createdb certael_control
export CERTAEL_CONTROL_POSTGRES_URL=postgresql://certael@localhost/certael_control
for sql in /control/*.sql; do psql -Xq -v ON_ERROR_STOP=1 -d certael_control -f "$sql"; done
# Hold the timestamp constant to reproduce overlapping backup jobs.
mkdir /tmp/clock
printf '%s\n' '#!/bin/sh' 'echo 20261214T010203Z' > /tmp/clock/date
chmod +x /tmp/clock/date
PATH="/tmp/clock:$PATH" /backup/certael-backup.sh
if PATH="/tmp/clock:$PATH" /backup/certael-backup.sh; then
  echo "Backup reused a completed timestamp" >&2
  exit 1
fi
test ! -d /tmp/backups/.partial-20261214T010203Z
# Concurrent checks must restore each database to a separate scratch target.
verify() {
  /scripts/certael-verify-backup.sh /tmp/backups/20* 'postgresql://certael@localhost/?connect_timeout=10'
}
verify > /tmp/check1.log &
job=$!
verify
wait "$job"
grep -F 'certael_control.dump' /tmp/check1.log
test "$(grep -c 'certael-restore: restoring ' /tmp/check1.log)" = 2
createdb unrelated
psql -Xq -d unrelated -c 'CREATE TABLE unrelated(id integer)'
if /scripts/certael-restore.sh /tmp/backups/20* postgresql://certael@localhost/unrelated; then
  echo "Restore accepted an unrelated application database" >&2
  exit 1
else
  test "$?" = 3
fi
if /scripts/certael-restore.sh /tmp/backups/20* "$CERTAEL_POSTGRES_URL"; then
  echo "Restore accepted a populated target" >&2
  exit 1
else
  test "$?" = 3
fi
test "$(psql -XAtc "SELECT count(*) FROM pg_database WHERE datname LIKE 'certael_verify_%'")" = 0
CHECK
