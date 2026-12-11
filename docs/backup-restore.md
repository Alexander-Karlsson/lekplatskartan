# Database backup and restore

The logical backup is a compressed PostgreSQL custom-format dump from `pg_dump`. It includes tables, data, EF migration history and the data-protection key ring. Treat dumps as production credentials and private user data. PostgreSQL roles, cluster settings and S3 photo bytes require separate recovery. Keep the dump bucket private and use HTTPS.

Use a private S3-compatible backup bucket or a dedicated prefix in a private bucket. On Tigris, keep the backup location EU-only and use separate credentials scoped to list, upload, download and delete there. Keep data-protection certificate pairs separately in the operator secret store so you can decrypt restored key rings. Photo storage needs its own recovery policy. Verify provider replication and configure versioning or soft-delete for published objects where supported. Align retention with deletion requirements and test recovery of a representative variant. A restored DB can reference an image that was deleted after the snapshot. [Tigris bucket locations](https://www.tigrisdata.com/docs/buckets/locations/)

## Daily job

The GitHub workflow runs at 02:23 UTC daily and supports manual runs from `main`. It requires `BACKUPS_ENABLED=true` and every required backup secret and variable in [configuration](configuration.md#github-and-backup-settings). Set values in the `production` GitHub environment and repository variables. Configure environment rules so scheduled runs can start unattended.

The GitHub runner connects to the direct, public Neon endpoint over TLS. Set `BACKUP_DATABASE_URL` to the same direct PostgreSQL URI as `DATABASE_URL_DIRECT`, with URL-encoded credentials and `sslmode=require` (or stronger). The direct endpoint is the host with `-pooler` removed. The role needs read access to all application tables and sequences, including the key ring. [Neon connection pooling](https://neon.com/docs/connect/connection-pooling)

Create the Neon production project in AWS Frankfurt (`eu-central-1`) with PostgreSQL 17. The workflow installs PostgreSQL 17 client tools from PGDG. The script checks that the `pg_dump` client major is at least the server major and reports an error for older clients. Update the workflow's client before a server major upgrade.

Successful dumps use the name `lekplatskartan-YYYYMMDDTHHMMSSZ-<suffix>.dump`. After upload, the script prunes archives older than `BACKUP_RETENTION_DAYS` (30 by default) under `BACKUP_PREFIX` (default `database`). It only deletes files matching its archive naming convention directly under that prefix. If S3 versioning or soft-delete is enabled for backups, use a matching provider lifecycle policy for old versions. Check GitHub failures and the age of the latest successful archive.

To run a backup from a trusted operator machine, load the direct URL and backup settings securely. Use GNU coreutils, Bash, Python 3, AWS CLI and PostgreSQL client tools.

```bash
scripts/backup-db.sh --dry-run
scripts/backup-db.sh
```

`--dry-run` validates configuration without connecting, writing or pruning. `--local-dir DIR` uses files under `DIR/BACKUP_PREFIX` in place of S3. For an isolated round-trip with disposable databases, set the local `PGHOST`, `PGPORT`, `PGUSER` and `PGPASSWORD` as needed, then run `scripts/test-backup.sh`.

## Restore to an isolated database

1. Select the most recent good archive or a specific timestamped file. Record the archive name and start time. Use PostgreSQL clients that support that dump format, and a target with the same PostgreSQL major and a compatible PostGIS version.
2. Provision an empty database, for example `lekplatskartan_restore`, in an isolated Neon branch or another PostgreSQL server with PostGIS available. Use a direct, TLS-protected URI and the role that should own the restored tables.
3. Keep `BACKUP_DATABASE_URL` set to the source URI and set `DATABASE_URL_DIRECT` to the production URI if available. The restore guard compares the target's host, port and database name against both. Host comparison ignores case and a trailing DNS dot, treats `localhost`, `127.0.0.1` and `::1` as aliases, and treats a Neon pooled hostname as the same host as its direct variant. An omitted port means 5432. The same database name on another host or port is permitted. Load `TARGET_DATABASE_URL` and the archive settings. The scripts support single-host Postgres URIs with a plain database name and optional `sslmode`, `sslrootcert`, `channel_binding` and `connect_timeout` query settings.

   ```bash
   scripts/restore-db.sh --backup latest
   # Or choose the archive recorded in the recovery log.
   scripts/restore-db.sh --backup lekplatskartan-20260101T022300Z-example1.dump
   ```

4. The script enables PostGIS if needed, keeps target-managed extensions in place, and runs `pg_restore --clean --if-exists --no-owner --no-acl` in one transaction. A target with unrelated objects needs cleanup separately. The app database uses PostGIS. Preinstall any other extensions that the selected dump depends on. Confirm the script prints the PostGIS version and place count. Apply any required role grants separately.
5. Before considering a cutover, run the checks below. Keep the previous database until the incident owner confirms recovery. For production recovery, prefer switching the app to a verified new database. Use `--force-production` only for an intentional in-place restore with app writes stopped, a fresh recovery backup and the target independently confirmed.

## Restore test

Run a drill before launch and after database major upgrades or changes to the backup process. Use a scheduled S3 archive and an isolated target that receives no user traffic, real email or photo jobs.

- [ ] Restore exit status is zero. The timestamp and archive name match the intended snapshot.
- [ ] `SELECT postgis_full_version();` succeeds and `SELECT count(*) FROM places;` is consistent with the snapshot.
- [ ] `SELECT count(*) FROM data_protection_keys;` is consistent with the source. Never print key XML.
- [ ] Confirm the current and any previous wrapping certificate needed for the selected snapshot are available in the separate operator secret store.
- [ ] A representative place with a geographic point loads. A read-only validation of the app returns healthy readiness and the expected place data.
- [ ] A representative published image referenced by the snapshot can be recovered with the separate object storage policy.
- [ ] Record elapsed time, latest recoverable data and any follow-up. Remove the isolated database and protected temporary data after recording the result.

```text
Date/time UTC | Operator | Source cluster | Isolated target
Archive name | Snapshot UTC | Restore start/end UTC
PostgreSQL/PostGIS versions | Archive size | Places count | Key row count
App read and image recovery results | Measured RPO/RTO | Follow-up
```

The daily logical snapshot targets an RPO of up to 24 hours when runs succeed. Missed runs extend that window. Start with a two-hour RTO target covering provisioning, download, restore and app checks, then revise it from measured drills. Neon Free's instant restore can cover up to six hours or 1 GB of changes, whichever comes first. Check the available window in Neon before choosing a point in time. Keep `pg_dump` archives for recovery beyond that window. [Neon pricing](https://neon.com/pricing)
