# Production configuration

The Fly app and public origin are `lekplatskartan` and `https://lekplatskartan.fly.dev`. Put non-secret app settings in `fly.toml` under `[env]` and credentials in Fly app secrets. ASP.NET maps `__` to a configuration section separator. Array indexes start at `__0`.

Production validates Postgres, the data-protection certificates, photo storage, Google, SMTP and the public origin at startup. Validation reports the setting names together. The release command only needs the database connection. Development and E2E use their existing local settings.

## App settings

| Environment variable | Required? | Example or default | Where to set it |
|---|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | Yes | `Production` | Fly env |
| `ASPNETCORE_URLS` | Yes | `http://0.0.0.0:8080` on Fly, `http://+:8080` in the image | Fly env / image |
| `DOTNET_gcServer` | Image default | `0` for workstation GC on a small VM | Image |
| `AllowedHosts` | Yes on Fly | `lekplatskartan.fly.dev` | Fly env |
| `Site__BaseUrl` | Yes | `https://lekplatskartan.fly.dev` | Fly env |
| `Site__ModerationEmail` | Set before launch | `moderation@example.test` for public contact in moderation messages | Fly env |
| `Site__SitemapPageSize` | Optional | `50000` | Fly env |
| `Auth__PublicOrigin` | Optional | Defaults to `Site__BaseUrl` in Production for confirmation and password-reset links | Fly env |
| `Auth__AdminEmails__0` | Optional bootstrap | `admin@example.test`, add `__1` for a second address | Fly app secret |
| `Auth__AllowHttp`, `Auth__RequireConfirmedEmail` | Local only | `true` / `true` for E2E | Local environment |
| `Authentication__Google__ClientId`, `Authentication__Google__ClientSecret` | Yes | `<google-client-id>`, `<google-client-secret>` | Fly app secrets |
| `Email__Smtp__Host`, `Email__Smtp__From` | Yes | `smtp.example.test`, `accounts@example.test` | Fly env or app secrets |
| `Email__Smtp__Port` | Optional | `587`, SMTP with STARTTLS | Fly env |
| `Email__Smtp__User`, `Email__Smtp__Password` | Yes | `<smtp-user>`, `<smtp-password>` | Fly app secrets |
| `Email__PickupDirectory` | Local only | `App_Data/mail` for the file-based sender | Local environment |
| `Proxy__UseFlyHeaders` | Yes on Fly | `true` | Fly env |
| `Proxy__KnownProxies__0`, `Proxy__KnownNetworks__0` | Optional | `192.0.2.10`, `192.0.2.0/24` for an installation with known proxy peers | Fly env or other host env |
| `Map__CspOrigins__0` | Optional | `https://tiles.example.test`, add one entry per custom HTTPS origin | Fly env |
| `VITE_MAP_STYLE_URL`, `VITE_PMTILES_URL` | Optional | `https://tiles.example.test/style.json`, `https://tiles.example.test/map.pmtiles`; PMTiles takes precedence | Docker build args under `[build.args]` or local Vite env |
| `Logging__LogLevel__Default`, `Logging__LogLevel__Microsoft.AspNetCore` | Optional | `Information`, `Warning` | App settings / Fly env |
| `RateLimits__ApiPerMinute`, `RateLimits__AuthPerMinute`, `RateLimits__ContributionsPerMinute`, `RateLimits__PhotoUploadsPerMinute` | Optional | `600`, `10`, `45`, `30` | Fly env |
| `Community__TrustedAccountAgeDays`, `Community__TrustedApprovals`, `Community__UpheldReportPenalty` | Optional | `7`, defaults to `Photos__TrustedApprovals`, `2` | Fly env |

Fly terminates TLS and redirects HTTP at the edge. The app uses the original `Host`, `Fly-Client-IP` and the rightmost `X-Forwarded-Proto` value. It also accepts `Fly-Forwarded-Proto` when `X-Forwarded-Proto` is absent. It sends HSTS for HTTPS requests in Production. `AllowedHosts` restricts the HTTP host, and Fly's health checks send that same host.

Fly Proxy peers have no fixed allowlist. With `Proxy__UseFlyHeaders=true` and both allowlists empty, the app trusts the forwarding headers from any peer. Keep port 8080 reachable only through Fly Proxy and use the IPv4 bind in `fly.toml` to leave the private IPv6 listener closed. Keep this mode off if another deployment exposes the listener directly. [Fly request headers](https://docs.fly.io/networking/request-headers)

Production logs go to `fly logs` as JSON with UTC timestamps. Keep connection strings, OAuth query strings, presigned URLs and request bodies out of logs. OpenTelemetry can be evaluated later if traces or metrics are needed.

## PostgreSQL and data protection

| Environment variable | Required? | Example or default | Where to set it |
|---|---|---|---|
| `DATABASE_URL` | Yes unless the explicit override is set | Pooled Neon PostgreSQL URI, with `-pooler` in the endpoint hostname | Fly app secret |
| `DATABASE_URL_DIRECT` | Required for production release setup | Direct Neon PostgreSQL URI for the same database, with the `-pooler` suffix removed from the endpoint name | Fly app secret |
| `ConnectionStrings__Default` | Optional runtime override | Npgsql connection string | Environment or Fly app secret |
| `Database__MigrateOnStartup` | Local only | Leave unset for the Development migration service, or use `true` for blocking migrations such as in Compose | Local environment |
| `DataProtection__CertificatePfxBase64`, `DataProtection__CertificatePassword` | Yes in Production | Base64 PKCS#12 (PFX) with an RSA private key and its password | Fly app secrets |
| `DataProtection__PreviousCertificatePfxBase64`, `DataProtection__PreviousCertificatePassword` | Optional pair for rotation | Previous base64 PFX and password | Fly app secrets |

Create a Neon Free project in **AWS Europe (Frankfurt), `eu-central-1`**, using PostgreSQL **17**. In the Neon **Connect** dialog, copy both connection variants for the same database. Enable connection pooling for `DATABASE_URL`. Disable it for `DATABASE_URL_DIRECT`. For example, `ep-example-pooler.eu-central-1.aws.neon.tech` becomes `ep-example.eu-central-1.aws.neon.tech`. The app accepts either `postgresql://` or `postgres://`, decodes credentials and database names, and supports `sslmode` and `channel_binding`. SSL defaults to `require`. Duplicate and unsupported query options fail validation. An explicit `ConnectionStrings__Default` takes precedence for normal traffic. [Neon regions](https://neon.com/docs/introduction/regions) · [Neon connection pooling](https://neon.com/docs/connect/connection-pooling)

`dotnet Lekplatskartan.Api.dll --migrate` applies pending EF migrations and exits. Fly runs it on a temporary release Machine before switching the app image. The release command selects `DATABASE_URL_DIRECT` first and fails if a configured direct URL is invalid. If the setting is absent, it logs a warning and tries `ConnectionStrings__Default`, then `DATABASE_URL` according to runtime precedence. Regular production startup warns when the direct URL is missing. A nonzero release exit blocks deployment. The initial migration generates `CREATE EXTENSION IF NOT EXISTS postgis`. Use a role allowed to enable the extension, such as the default Neon project owner. Verify with `SELECT postgis_full_version();`. [Neon PostGIS](https://neon.com/docs/extensions/postgis) · [Neon database roles](https://neon.com/docs/manage/roles)

Neon's PgBouncer uses transaction pooling. Photo claims and deletion jobs hold their `FOR UPDATE SKIP LOCKED` locks through the transaction that updates them. Aggregation and moderation use transaction-scoped work, including transaction advisory locks where needed. Identity and data-protection key storage use ordinary EF queries and writes. The runtime has no dependency on session settings, SQL `PREPARE`, temp tables, or `LISTEN/NOTIFY`.

The pooled URI keeps up to ten Npgsql connections per Machine to reuse TLS connections to PgBouncer. It sets `No Reset On Close=true`, `Multiplexing=false`, and `Max Auto Prepare=0`. It enables TCP keepalive and leaves SQL keepalive off so probe queries do not wake Neon. Connect and command timeouts are 30 seconds. Readiness has a 15-second database timeout and Fly repeats the probe. EF-wide retries are disabled because replay would require handling explicit transactions, ambiguous commits, and external photo and email operations safely. The photo worker and aggregation job already retry on later polls. [Npgsql connection options](https://www.npgsql.org/doc/connection-string-parameters) · [EF Core connection resiliency](https://learn.microsoft.com/ef/core/miscellaneous/connection-resiliency)

The Free plan currently includes **1 GB of storage** and **100 CU-hours/month** per project. Compute suspends after five minutes without database activity. Allow roughly a second or two for it to wake on the first request after a long idle period, plus the Fly Machine start. Health probes and background queries can keep the database active while the Machine is up. At 1–3 KiB per place for rows, source facts and indexes, 21,000 places would take roughly 20–65 MiB before municipality geometries and community data. Measure the actual size after import with `SELECT pg_size_pretty(pg_database_size(current_database()));` and check Neon usage. Free instant restore is limited to six hours or 1 GB of changes, whichever comes first. Keep daily logical backups for longer recovery. [Neon pricing](https://neon.com/pricing) · [Neon scale to zero](https://neon.com/docs/introduction/scale-to-zero)

### Data-protection certificate

Production stores its key ring in `data_protection_keys` using the stable application name `Lekplatskartan`. The current RSA certificate wraps newly generated key XML before it is written. The app needs read and write access to this table, and readiness checks that it can read it. Startup requires a loadable current certificate with its private key and a valid date range, and warns in its last 30 days. Development and E2E keep their default key storage and use certificate protection only when configured. Treat logical dumps as private production data. [ASP.NET Core key encryption](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-encryption-at-rest)

Generate the certificate using OpenSSL 3 in a private directory outside the checkout. The script creates the two named files with mode `600` and prints no secret values.

```bash
scripts/generate-dataprotection-cert.sh /path/to/private/current.pfx.b64 /path/to/private/current.password
```

For rotation, stage the old PFX and password in the two `DataProtection__PreviousCertificate*` secrets and stage the new pair in the current secrets. Apply all four together on the next deployment and verify a pre-rotation session on the new Machine. New key rows use the current certificate. Existing rows retain their original protection, and an expired previous certificate can still decrypt its rows. Keep both pairs separately from database backups and retain historical pairs as long as a live key ring or a retained backup needs them. Before another rotation, verify that the one previous-certificate slot can cover the remaining keys needed for live sessions and that archived certificates are available for restore drills.

## Photo storage

| Environment variable | Required? | Example or default | Where to set it |
|---|---|---|---|
| `Storage__Provider` | Yes | `S3` on Fly; `FileSystem` is the local default | Fly env |
| `AWS_ENDPOINT_URL_S3`, `AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY`, `BUCKET_NAME` | Tigris default | `https://t3.storage.dev`, `<access-key>`, `<secret-key>`, `<private-bucket>` | Fly app secrets |
| `Storage__S3__ServiceUrl` | Required without the Fly endpoint | `https://<account-id>.r2.cloudflarestorage.com` | Fly env or app secret |
| `Storage__S3__AccessKey`, `Storage__S3__SecretKey` | Required without the Fly keys | `<s3-access-key>`, `<s3-secret-key>` | Fly app secrets |
| `Storage__QuarantineBucket`, `Storage__PublicBucket` | Required for a two-bucket setup | `<private-upload-bucket>`, `<published-photo-bucket>` | Fly env or app secrets |
| `Storage__S3__Region`, `Storage__S3__ForcePathStyle` | Optional | `auto`, `true` | Fly env |
| `Storage__S3__UploadUrl` | Optional | Browser signing origin; defaults to the service URL | Fly env |
| `Media__BaseUrl` | Required to be `/media` in shared-bucket mode | `/media` by default, or `https://media.example.test` for a separate published bucket behind a CDN | Fly env |
| `Storage__FileSystem__Root` | Local only | `App_Data/uploads` | Local environment |
| `Photos__RunJobs` | Optional | `true` runs photo processing and cleanup | Fly env / process command |
| `Photos__MaxBytes`, `Photos__MaxPixels` | Optional | `10485760`, `40000000` | Fly env |
| `Photos__TrustedApprovals`, `Photos__FacePolicy` | Optional | `3`, `Review`; `Blur` is also supported | Fly env |
| `Photos__UploadMinutes`, `Photos__RetentionHours`, `Photos__PollSeconds` | Optional | `10`, `24`, `2` | Fly env |
| `Photos__ModelPath` | Optional | Defaults to `/app/models/face_detection_yunet_2023mar.onnx` in the image | Fly env |
| `Aggregation__IntervalMinutes` | Optional | `10`; use `0` to disable periodic refresh in a process | Fly env / process command |

**Tigris.** Photos may show children. Restrict photo storage to the EU as part of the project's GDPR data-residency setup. In the Tigris dashboard for the Fly organization, create a private bucket with **Data Location** set to **EUR**. The Tigris CLI equivalent is below. `eur` stores objects in Amsterdam and Frankfurt. The installed Fly CLI exposes no data location setting in `fly storage create` or `fly storage update`. [Fly Tigris dashboard](https://fly.io/docs/tigris/) · [Tigris bucket locations](https://www.tigrisdata.com/docs/buckets/locations/)

```bash
tigris buckets create '<private-photo-bucket>' --access private --locations eur
tigris buckets get '<private-photo-bucket>'
```

Before accepting uploads, verify EU-only placement and private access in the Tigris dashboard or CLI output. For an empty existing bucket, `tigris buckets set-locations '<private-photo-bucket>' --locations eur` applies to subsequent writes. Migrate or rewrite any pre-existing objects into verified EU storage and remove the old copies if the bucket previously held uploads. Create an access key scoped to the bucket with the Editor role, then stage the four storage secrets below. Originals and review images stay private. Approved variants use the `published/` prefix and are served through `/media`. Explicit `Storage__S3__*` values take precedence over the Fly fallbacks. [Tigris location updates](https://www.tigrisdata.com/docs/cli/buckets/set-locations/) · [Tigris access keys](https://www.tigrisdata.com/docs/cli/access-keys/create/)

**R2 or another S3-compatible service.** Configure the provider's S3 API origin, credentials and two distinct buckets. Keep the quarantine bucket private. With `Media__BaseUrl=/media`, the published bucket can also stay private. For a CDN, expose only the separate bucket of approved variants and use its HTTPS URL as `Media__BaseUrl`. The presigned PUT uses the S3 API origin even when published images use a CDN. [R2 presigned URLs](https://developers.cloudflare.com/r2/api/s3/presigned-urls/)

Set CORS on the upload bucket in the provider dashboard or with its S3 API. For AWS CLI `s3api put-bucket-cors`, the request body is:

```json
{
  "CORSRules": [{
    "AllowedOrigins": ["https://lekplatskartan.fly.dev"],
    "AllowedMethods": ["PUT"],
    "AllowedHeaders": ["Content-Type", "Content-Length", "If-None-Match"],
    "MaxAgeSeconds": 600
  }]
}
```

The browser sends `Content-Type` and `If-None-Match: *`. The signed request also binds the length set by the browser. The S3 service answers the `OPTIONS` preflight for PUT. Confirm the preflight and upload from the real site before launch. The app adds the resolved S3 upload origin to CSP `connect-src`. If using virtual-hosted URL signing, verify the browser's signed URL origin matches CSP. [Tigris CORS](https://www.tigrisdata.com/docs/buckets/cors/) · [R2 CORS](https://developers.cloudflare.com/r2/buckets/cors/)

## Set Fly secrets

Replace the placeholders using a private operator terminal. Copy the two database URIs from Neon and use the contents of the two certificate files for their respective values.

```bash
fly secrets set --stage --app lekplatskartan \
  'DATABASE_URL=postgresql://<user>:<encoded-password>@<endpoint>-pooler.eu-central-1.aws.neon.tech/<db>?sslmode=require&channel_binding=require' \
  'DATABASE_URL_DIRECT=postgresql://<user>:<encoded-password>@<endpoint>.eu-central-1.aws.neon.tech/<db>?sslmode=require&channel_binding=require' \
  'DataProtection__CertificatePfxBase64=<base64-pfx>' \
  'DataProtection__CertificatePassword=<pfx-password>' \
  'AWS_ENDPOINT_URL_S3=https://t3.storage.dev' \
  'AWS_ACCESS_KEY_ID=<photo-bucket-access-key>' \
  'AWS_SECRET_ACCESS_KEY=<photo-bucket-secret-key>' \
  'BUCKET_NAME=<private-photo-bucket>' \
  'Authentication__Google__ClientId=<google-client-id>' \
  'Authentication__Google__ClientSecret=<google-client-secret>' \
  'Email__Smtp__Host=smtp.example.test' \
  'Email__Smtp__From=accounts@example.test' \
  'Email__Smtp__User=<smtp-user>' \
  'Email__Smtp__Password=<smtp-password>' \
  'Auth__AdminEmails__0=admin@example.test'
```

For R2, use these storage settings in place of the four Tigris settings above.

```bash
fly secrets set --stage --app lekplatskartan \
  'Storage__S3__ServiceUrl=https://<account-id>.r2.cloudflarestorage.com' \
  'Storage__QuarantineBucket=<private-upload-bucket>' \
  'Storage__PublicBucket=<published-photo-bucket>' \
  'Storage__S3__AccessKey=<r2-access-key>' \
  'Storage__S3__SecretKey=<r2-secret-key>'
```

Keep actual values out of shell history, screenshots and issues. Staged secrets take effect with the next deploy.

## GitHub and backup settings

| Environment variable or secret | Required? | Example or default | Where to set it |
|---|---|---|---|
| `FLY_API_TOKEN` | Enables deployment | `<app-deploy-token>` from `fly tokens create deploy --app lekplatskartan` | GitHub `production` secret |
| `FLY_APP` | Optional override | `lekplatskartan`; defaults to the app in `fly.toml` | GitHub repository variable |
| `BACKUPS_ENABLED` | Required for scheduled backups | `true`; unset skips | GitHub repository variable |
| `BACKUP_DATABASE_URL` | Yes for backups and the restore guard | Same direct Neon URI as `DATABASE_URL_DIRECT` | GitHub `production` secret / operator env |
| `BACKUP_S3_ENDPOINT`, `BACKUP_S3_BUCKET` | Required for object storage | `https://t3.storage.dev`, `<private-backup-bucket>` | GitHub `production` secrets / operator env |
| `BACKUP_S3_ACCESS_KEY_ID`, `BACKUP_S3_SECRET_ACCESS_KEY` | Required for object storage | `<backup-access-key>`, `<backup-secret-key>` | GitHub `production` secrets / operator env |
| `BACKUP_S3_REGION`, `BACKUP_PREFIX`, `BACKUP_RETENTION_DAYS` | Optional | `auto`, `database`, `30` | GitHub repository variables / operator env |
| `TARGET_DATABASE_URL` | Required for restore | `postgresql://<restore-owner>:<encoded-password>@<restore-endpoint>.eu-central-1.aws.neon.tech/<restore_db>?sslmode=require` | Operator env |
| `PGHOST`, `PGPORT`, `PGUSER`, `PGPASSWORD` | Local test only | `localhost`, `5432`, `<local-role>`, `<local-password>` | Local environment for the backup round-trip |
| `LEKPLATSKARTAN_TEST_POSTGRES` | Optional for backend tests | `Host=localhost;Port=5432;Database=postgres;Username=<local-role>;Password=<local-password>` | Local environment; tests otherwise use Testcontainers |

See the [backup and restore runbook](backup-restore.md) for direct TLS access and retention.

Workflows pin actions to full release commit SHAs and container images by digest. Dependabot covers GitHub Actions, the Dockerfile and Docker Compose. When updating a pin manually, verify the upstream release tag's commit (dereference annotated tags) or the registry's manifest index digest for the stated image tag. Update the version comment or tag with its pin and run CI.

## Machines and background jobs

Start with one Machine using `shared-cpu-1x` and 1 GB of RAM. SkiaSharp can hold several decoded image buffers and ONNX Runtime holds the YuNet model and inference buffers. Watch Fly memory and worker logs before raising upload dimensions or reducing memory. The image uses Fly health checks with no extra probe tools.

Deploy in Frankfurt (`fra`) with `fly deploy --remote-only --ha=false`. Confirm one Machine is provisioned with `fly status` and use `fly scale count 1 --app lekplatskartan` if needed.

To scale HTTP later, first stop background jobs on the web process. Define these commands under `[processes]` in `fly.toml`:

```toml
[processes]
  app = "env Photos__RunJobs=false Aggregation__IntervalMinutes=0 dotnet Lekplatskartan.Api.dll"
  worker = "env Photos__RunJobs=true Aggregation__IntervalMinutes=10 dotnet Lekplatskartan.Api.dll"
```

Set `processes = ["app"]` under both `[http_service]` and `[checks.liveness]`. Deploy the process groups, confirm one worker remains active, and scale with `fly scale count app=2 worker=1 --app lekplatskartan` when needed. The worker shares the DB, key ring and storage, and receives no public traffic. Keep exactly one photo and aggregation worker across regions and apps pointed at the same database. Coordinate the worker handoff so the old web process has stopped its jobs before the new worker runs them. [Fly process groups](https://docs.fly.io/launch/processes/)

## Machine lifecycle (auto stop)

`fly.toml` lets the single Machine stop when idle with `auto_stop_machines = "stop"`, `auto_start_machines = true` and `min_machines_running = 0`. The photo worker, retention cleanup and aggregation job only run while the Machine is up. After the next request starts it, the photo worker resumes polling and cleanup runs a sweep. Aggregation catches up on its next scheduled tick if the Machine stays up that long. Uploads and quarantine objects may remain past the configured retention window when nobody visits.

For always-on operation, set `auto_stop_machines = "off"`, `auto_start_machines = false` and `min_machines_running = 1` under `[http_service]` in `fly.toml`. Redeploy with `fly deploy --remote-only --ha=false` and confirm one Machine stays started. The Frankfurt `shared-cpu-1x` Machine with 1 GB of RAM then accrues compute charges continuously. [Fly pricing](https://fly.io/docs/about/pricing/)
