# Database backup and restore

The logical backup is a compressed PostgreSQL custom-format dump from `pg_dump`. It includes tables, data, EF migration history and the data-protection key ring. Treat dumps as production credentials and private user data. PostgreSQL roles, cluster settings and S3 photo bytes require separate recovery. Keep the dump bucket private and use HTTPS.

Use Tigris for the private backup bucket or a dedicated backup prefix in the private storage bucket. Tigris credentials can be shared if they cover that location. A dedicated backup credential can be scoped to list, upload, download and delete in the backup location. Photo storage needs its own recovery policy. Verify provider replication and configure versioning or soft-delete for published objects where supported. Align retention with deletion requirements and test recovery of a representative variant. A restored DB can reference an image that was deleted after the snapshot. [Tigris object storage features](https://www.tigrisdata.com/features/)

## Daily job

The GitHub workflow runs at 02:23 UTC daily and supports manual runs from `main`. It requires `BACKUPS_ENABLED=true` and every required backup secret and variable in [configuration](configuration.md#github-and-backup-settings). Set values in the `production` GitHub environment and repository variables. Configure environment rules so scheduled runs can start unattended.

The GitHub runner uses `flyctl mpg proxy` on loopback. It reaches the direct database over private Fly WireGuard with no public database endpoint. Use a separate Fly organization token with an expiry, generated with `fly tokens create org --org '<fly-org>' --name database-backup --expiry 720h`. Put the full token in `BACKUP_FLY_API_TOKEN` and rotate it before expiry. This token has organization-wide Fly access. Keep the deploy token scoped to the app. Use a dedicated PostgreSQL reader that can dump all app tables and sequences, including the key ring. Store the loopback URI with its URL-encoded credentials in `BACKUP_DATABASE_URL`.

The workflow installs PostgreSQL 17 tools from PGDG. Provision the production cluster with PostgreSQL 17. The script checks the server major against `pg_dump` before dumping. Update the backup workflow's client major together with a server upgrade.

Successful dumps use the name `lekplatskartan-YYYYMMDDTHHMMSSZ-<suffix>.dump`. After upload, the script prunes archives older than `BACKUP_RETENTION_DAYS` (30 by default) under `BACKUP_PREFIX` (default `database`). It only deletes files matching its archive naming convention directly under that prefix. If S3 versioning or soft-delete is enabled for backups, use a matching provider lifecycle policy for old versions. Check GitHub failures and the age of the latest successful archive.

To run a backup from a trusted operator machine, start `fly mpg proxy '<mpg-cluster-id>' --local-port 16380` in a separate terminal and load the backup environment settings securely. Use GNU coreutils, Bash, Python 3, AWS CLI and matching PostgreSQL tools:

```bash
scripts/backup-db.sh --dry-run
scripts/backup-db.sh
```

`--dry-run` validates configuration without connecting, writing or pruning. `--local-dir DIR` uses files under `DIR/BACKUP_PREFIX` in place of S3. For an isolated round-trip with disposable databases, set the local `PGHOST`, `PGPORT`, `PGUSER` and `PGPASSWORD` as needed, then run `scripts/test-backup.sh`.

## Restore to an isolated database

1. Select the most recent good archive or a specific timestamped file. Record the archive name and start time. Use PostgreSQL clients that support that dump format, and a target with the same PostgreSQL major and a compatible PostGIS version.
2. Provision an empty database with a different name from production, for example `lekplatskartan_restore`. For a separate Fly cluster, enable PostGIS support when provisioning. Open its private connection via `fly mpg proxy '<restore-cluster-id>' --local-port 16381` or private WireGuard. Use the role that should own the restored tables.
3. Keep `BACKUP_DATABASE_URL` set to the source URI so the script can compare database names. Load `TARGET_DATABASE_URL` and the archive settings. The scripts use single-host Postgres URIs with explicit database names and support optional `sslmode`, `sslrootcert` and `connect_timeout` query settings. Use a direct connection and an SSL mode suitable for the tunnel. Restore:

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
- [ ] A representative place with a geographic point loads. A read-only validation of the app returns healthy readiness and the expected place data.
- [ ] A representative published image referenced by the snapshot can be recovered with the separate object storage policy.
- [ ] Record elapsed time, latest recoverable data and any follow-up. Remove the isolated database and protected temporary data after recording the result.

```text
Date/time UTC | Operator | Source cluster | Isolated target
Archive name | Snapshot UTC | Restore start/end UTC
PostgreSQL/PostGIS versions | Archive size | Places count | Key row count
App read and image recovery results | Measured RPO/RTO | Follow-up
```

The daily logical snapshot targets an RPO of up to 24 hours when runs succeed. Missed runs extend that window. Start with a two-hour RTO target covering provisioning, download, restore and app checks, then revise it from measured drills. Fly Managed Postgres includes automatic backups. Its v2 clusters can restore to a point within the window shown in the Fly dashboard. `fly mpg restore` can restore a backup ID or supported recovery timestamp into a new cluster. Verify the current recovery window before selecting a timestamp. [Fly Managed Postgres](https://fly.io/mpg/) · [Fly point-in-time recovery](https://fly.io/changelog/managed-postgres-point-in-time-restore/)
