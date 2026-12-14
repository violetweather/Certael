# Backup scripts

Before moving Core 0.4.0-alpha.4 to 0.5.0-alpha.1, preserve the database at 025 and confirm restore into an empty destination. Follow the [backup and restore procedure](../../docs/backup-and-restore.md) separately for the game database and the coordinator database. Verify both restored copies before migrating either service.

| Script | Purpose |
|---|---|
| [`../../deploy/helm/certael/files/backup/certael-backup.sh`](../../deploy/helm/certael/files/backup/certael-backup.sh) | Dump PostgreSQL to a checksummed directory. The Helm chart mounts this exact file into its backup CronJob. |
| [`certael-restore.sh`](certael-restore.sh) | Verify checksums and restore into an empty database in one transaction. |
| [`certael-verify-backup.sh`](certael-verify-backup.sh) | Restore into a scratch database, check row-level security, and drop it. |

The scripts need the PostgreSQL 17 client tools (`pg_dump`, `pg_restore`, `psql`)
and POSIX `sh`. Read [Backup and restore](../../docs/backup-and-restore.md)
before you restore a production database.
