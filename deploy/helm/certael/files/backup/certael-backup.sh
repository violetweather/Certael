#!/bin/sh
# Certael PostgreSQL backup.
#
# Writes a timestamped directory with custom-format pg_dump archives, a manifest,
# and SHA-256 checksums. PostgreSQL is the only durable source of authoritative
# Certael state; Redis sequencing state, JetStream, and ClickHouse projections are
# rebuilt or re-established after restore (see docs/backup-and-restore.md).
#
# Environment:
#   CERTAEL_POSTGRES_URL           libpq URL for the main database (required)
#   CERTAEL_CONTROL_POSTGRES_URL   libpq URL for the coordinator database (optional)
#   CERTAEL_BACKUP_DIR             output root (default: ./certael-backups)
#   CERTAEL_BACKUP_RETENTION_DAYS  delete backups older than N days; 0 keeps all (default: 14)
set -eu

: "${CERTAEL_POSTGRES_URL:?Set CERTAEL_POSTGRES_URL}"
root="${CERTAEL_BACKUP_DIR:-./certael-backups}"
retention="${CERTAEL_BACKUP_RETENTION_DAYS:-14}"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
target="$root/$stamp"
partial="$root/.partial-$stamp"

umask 077
mkdir -p "$root"
# Reserve this second atomically. Never reuse a different job's partial dump.
mkdir "$partial" || { echo "certael-backup: $stamp is already in progress" >&2; exit 1; }
trap 'rm -rf "$partial"' EXIT
trap 'exit 1' INT TERM
if [ -e "$target" ]; then
  echo "certael-backup: $stamp already exists" >&2
  exit 1
fi

dump() {
  name="$1"
  url="$2"
  echo "certael-backup: dumping $name"
  # --no-owner/--no-privileges keep the archive portable across roles; row-level
  # security policies and FORCE RLS settings are part of the schema and are kept.
  pg_dump --dbname="$url" --format=custom --compress=6 --no-owner --no-privileges \
    --serializable-deferrable --file="$partial/$name.dump"
  pg_restore --list "$partial/$name.dump" > "$partial/$name.toc"
}

dump certael "$CERTAEL_POSTGRES_URL"
if [ -n "${CERTAEL_CONTROL_POSTGRES_URL:-}" ]; then
  dump certael_control "$CERTAEL_CONTROL_POSTGRES_URL"
fi

migrations="$(psql "$CERTAEL_POSTGRES_URL" --no-psqlrc --tuples-only --no-align \
  --command "SELECT count(*) FROM certael_schema_migrations" 2>/dev/null || echo unknown)"
server_version="$(psql "$CERTAEL_POSTGRES_URL" --no-psqlrc --tuples-only --no-align \
  --command "SHOW server_version" 2>/dev/null || echo unknown)"

{
  echo "format=certael-backup-v1"
  echo "created_utc=$stamp"
  echo "schema_migrations=$migrations"
  echo "postgres_server_version=$server_version"
  echo "pg_dump_version=$(pg_dump --version)"
} > "$partial/MANIFEST"

(cd "$partial" && sha256sum ./*.dump ./*.toc MANIFEST > SHA256SUMS)

mv "$partial" "$target"
trap - EXIT INT TERM
echo "certael-backup: wrote $target"

if [ "$retention" -gt 0 ] 2>/dev/null; then
  find "$root" -mindepth 1 -maxdepth 1 -type d -name '20*' -mtime +"$retention" \
    -exec rm -rf {} + -print | sed 's/^/certael-backup: pruned /'
fi
