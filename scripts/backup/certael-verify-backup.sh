#!/bin/sh
# Prove that a backup restores: create a scratch database, restore into it, run
# sanity queries, and drop it. Run this on a schedule; an untested backup is not
# a backup.
#
# Usage: certael-verify-backup.sh <backup-directory> <admin-libpq-url-without-database>
#   Example admin URL: postgresql://postgres:secret@db.internal:5432
set -eu

backup="${1:?Usage: certael-verify-backup.sh <backup-directory> <admin-url>}"
admin="${2:?Usage: certael-verify-backup.sh <backup-directory> <admin-url>}"
server="${admin%%\?*}"
options="${admin#"$server"}"
server="${server%/}"
maintenance="$server/postgres$options"
here="$(cd "$(dirname "$0")" && pwd)"
created=
cleanup() {
  if [ -n "$created" ]; then
    psql "$maintenance" -Xq -v ON_ERROR_STOP=1 -c "DROP DATABASE $created WITH (FORCE)"
    created=
  fi
}
trap cleanup EXIT
trap 'exit 1' INT TERM

restore_scratch() {
  # Multiple verification jobs can share a server. Only clean up databases
  # that this job successfully created.
  scratch="$(psql "$maintenance" -XAt -v ON_ERROR_STOP=1 -c \
    "SELECT 'certael_verify_' || replace(gen_random_uuid()::text, '-', '')")"
  psql "$maintenance" -Xq -v ON_ERROR_STOP=1 -c "CREATE DATABASE $scratch"
  created="$scratch"
  target="$server/$scratch$options"
  "$here/certael-restore.sh" "$backup" "$target" "$1"
}

restore_scratch certael
echo "certael-verify: sanity checks"
psql "$target" --no-psqlrc --set ON_ERROR_STOP=1 --quiet <<'SQL'
-- Every tenant-scoped table must still force row-level security after restore.
DO $$
DECLARE missing text;
BEGIN
  SELECT string_agg(relname, ', ') INTO missing
  FROM pg_class
  WHERE relkind = 'r' AND relname LIKE 'certael\_%'
    AND relname NOT IN ('certael_schema_migrations', 'certael_tenant_catalog')
    AND NOT (relrowsecurity AND relforcerowsecurity);
  IF missing IS NOT NULL THEN
    RAISE EXCEPTION 'tables without FORCE ROW LEVEL SECURITY: %', missing;
  END IF;
END $$;
SELECT 'tenants' AS item, count(*) FROM certael_tenant_catalog
UNION ALL SELECT 'migrations', count(*) FROM certael_schema_migrations;
SQL
cleanup
if [ -f "$backup/certael_control.dump" ]; then
  restore_scratch certael_control
  # The 0.4 control schema predates migration 003. Check the three
  # required relations without applying an upgrade to the restored copy.
  psql "$target" -Xq -v ON_ERROR_STOP=1 <<'SQL'
SELECT * FROM certael_match_leases LIMIT 0;
SELECT * FROM certael_region_transfer_grants LIMIT 0;
SELECT * FROM certael_coordinator_audit LIMIT 0;
SQL
  cleanup
fi
echo "certael-verify: backup $backup restored and passed sanity checks"
