# Backup and restore

For [Core 0.4.0-alpha.4 to 0.5.0-alpha.1](platform-upgrade.md), record the last migration (025) and a known test record. Check that record on the restored copy before and after the API advances to 028. Keep the backup until rollback is no longer needed.

Before upgrading, restore the game and optional coordinator databases to separate isolated targets. Record the source schema revisions, replication position, backup time and compatible image digests. Retain both originals until reconciliation succeeds.

## What to back up

| Store | Authority | Backup |
|---|---|---|
| PostgreSQL (`certael`) | **Durable source of truth**: sessions, ticket redemption, action results, evidence, cases, policies, audit | Managed PITR **and** logical dumps (`certael-backup.sh`) |
| PostgreSQL (`certael_control`) | Multi-region leases (coordinator only) | Same as above, when the coordinator is enabled |
| Redis | High-rate action sequence and digest-chain state | Not restored. See "After a restore". |
| NATS JetStream | Replayable event stream | Optional `nats stream backup CERTAEL_EVENTS`; the outbox in PostgreSQL is authoritative |
| ClickHouse | Analytics projection | Not required; rebuild from PostgreSQL and JetStream replay |

## Take a backup

The Helm chart's backup CronJob runs
[`certael-backup.sh`](../deploy/helm/certael/files/backup/certael-backup.sh).
To run it by hand:

```bash
export CERTAEL_POSTGRES_URL='postgresql://certael_app:...@db.internal:5432/certael?sslmode=verify-full'
export CERTAEL_BACKUP_DIR=/srv/certael-backups
deploy/helm/certael/files/backup/certael-backup.sh
```

Each run writes `YYYYMMDDTHHMMSSZ/` with `certael.dump` (pg_dump custom format),
a table of contents, a `MANIFEST`, and `SHA256SUMS`. Dumps contain tenant data;
store them encrypted (the S3 mode uses SSE-KMS) and restrict access the same way
you restrict the database.

## Verify a backup

Run this on a schedule against a scratch database server:

```bash
scripts/backup/certael-verify-backup.sh /srv/certael-backups/20261019T031700Z \
  'postgresql://postgres:...@restore-test.internal:5432'
```

The verifier restores the main archive into a temporary database, compares the
migration count when recorded and checks tenant table policies. If the backup
includes `certael_control.dump`, it also restores that archive separately and
checks the three coordinator tables. Each verification uses its own scratch
databases and removes them after the checks. Supply the administrator URL
without a database name. Connection options such as `?sslmode=verify-full`
are preserved. For coordinator deployments, confirm that the control archive
exists before starting the verification.

## Restore

1. **Stop admission.** Scale the API, event worker, and analytics worker to zero.
   Game servers will see errors; Certael fails closed rather than accepting
   actions it cannot record.
2. Create an empty database and restore:

   ```bash
   scripts/backup/certael-restore.sh /srv/certael-backups/20261019T031700Z \
     'postgresql://certael_admin:...@db.internal:5432/certael_restored?sslmode=verify-full'
   ```

   For the coordinator, use a second empty database and select the control archive.

   ```bash
   scripts/backup/certael-restore.sh /srv/certael-backups/20261019T031700Z \
     'postgresql://certael_admin:...@db.internal:5432/certael_control_restored?sslmode=verify-full' certael_control
   ```

3. Grant the runtime role (see [Production deployment](production-deployment.md#2-create-the-runtime-database-role))
   and point `certael-connection-strings` at the restored database.

## After a restore

A restored database is older than the live system. These steps prevent an old
state from re-granting anything:

1. **Revoke every session issued after the backup time.** Use
   `POST /v1/admin/sessions/revoke` (scope `sessions:revoke:bulk`) for each
   tenant and environment. Players start fresh sessions.
2. **Flush Redis sequencing state** (`FLUSHDB` on the Certael database) so no
   sequence number from the newer timeline is accepted against older rows.
3. **Rotate the ticket signing key** if the incident involved key exposure, and
   revoke Agent sessions through `/v1/agent/sessions/{id}/revoke` as needed.
4. **Restart workers.** The event worker republishes any outbox rows that were
   not yet dispatched; JetStream's duplicate window and processing receipts
   absorb repeats.
5. **Rebuild ClickHouse** if it diverged: truncate the projection tables and let
   the analytics worker replay JetStream.
6. Record the incident and restore in the audit trail and in your incident log.

Test the full sequence at least quarterly, including step 1. The operations
checklist item "restoration from backup without re-granting an action" depends
on it.
