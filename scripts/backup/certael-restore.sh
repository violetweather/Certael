#!/bin/sh
# Restore a Certael backup directory into an EMPTY PostgreSQL database.
#
# Usage: certael-restore.sh <backup-directory> <target-libpq-url> [certael|certael_control]
#
# The script refuses to restore into a database that already contains user
# tables, verifies checksums first, and restores in one transaction so a failed
# restore leaves the target empty. Stop every Certael workload that points at the
# target before running it, and read docs/backup-and-restore.md for the
# post-restore steps (Redis sequencing, session revocation, JetStream replay).
set -eu

backup="${1:?Usage: certael-restore.sh <backup-directory> <target-libpq-url> [database]}"
url="${2:?Usage: certael-restore.sh <backup-directory> <target-libpq-url> [database]}"
name="${3:-certael}"
case "$name" in
  certael|certael_control) ;;
  *) echo 'certael-restore: expected certael or certael_control' >&2; exit 2 ;;
esac
archive="$backup/$name.dump"

[ -f "$backup/MANIFEST" ] || { echo "certael-restore: $backup has no MANIFEST" >&2; exit 2; }
[ -f "$archive" ] || { echo "certael-restore: $archive is missing" >&2; exit 2; }
grep -q '^format=certael-backup-v1$' "$backup/MANIFEST" \
  || { echo "certael-restore: unsupported backup format" >&2; exit 2; }

echo "certael-restore: verifying checksums"
(cd "$backup" && sha256sum -c SHA256SUMS)

existing="$(psql "$url" --no-psqlrc --tuples-only --no-align --command \
  "SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND schemaname NOT LIKE 'pg_toast%'")"
if [ "$existing" != "0" ]; then
  echo "certael-restore: target already has $existing user tables; restore only into an empty database" >&2
  exit 3
fi

echo "certael-restore: restoring $archive"
pg_restore --dbname="$url" --no-owner --no-privileges --single-transaction \
  --exit-on-error "$archive"

if [ "$name" = "certael" ]; then
  expected="$(sed -n 's/^schema_migrations=//p' "$backup/MANIFEST")"
  actual="$(psql "$url" --no-psqlrc --tuples-only --no-align --command \
    "SELECT count(*) FROM certael_schema_migrations")"
  echo "certael-restore: schema migrations expected=$expected restored=$actual"
  if [ "$expected" != "unknown" ] && [ "$expected" != "$actual" ]; then
    echo "certael-restore: migration count mismatch" >&2
    exit 4
  fi
fi
echo "certael-restore: done. Grant the runtime role its privileges before starting Certael."
