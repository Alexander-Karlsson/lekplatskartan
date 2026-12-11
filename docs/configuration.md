# Production configuration

The Fly app and public origin are `lekplatskartan` and `https://lekplatskartan.fly.dev`. Put non-secret app settings in `fly.toml` under `[env]` and credentials in Fly app secrets. ASP.NET maps `__` to a configuration section separator. Array indexes start at `__0`.

Production validates Postgres, photo storage, Google, SMTP and the public origin at startup. Validation reports the setting names together. The release command only needs the database connection. Development and E2E use their existing local settings.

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
| `ConnectionStrings__Default` | Yes | `Host=<direct-mpg-host>;Port=5432;Database=<db>;Username=<user>;Password=<password>;SSL Mode=Require` | Fly app secret, or operator environment for Importer |
| `DATABASE_URL` | Fly attachment metadata | `postgresql://<user>:<password>@<host>:5432/<db>` | Set by `fly mpg attach` |
| `Database__MigrateOnStartup` | Local only | Leave unset for the Development migration service, or use `true` for blocking migrations such as in Compose | Local environment |

Fly's attachment writes a Postgres URI to `DATABASE_URL`. Convert the dashboard's **direct** connection to Npgsql's semicolon-delimited form and set `ConnectionStrings__Default`. Copy the direct host and port, URL-decode the username, password and database name, and quote connection string values if they contain semicolons or quotes. Use the same database for the app and the release migration. The direct connection supports the session behavior needed by migrations. Keep the database on Fly's private network. [Managed Postgres connections](https://docs.fly.io/mpg/create-and-connect)

`dotnet Lekplatskartan.Api.dll --migrate` applies pending EF migrations and exits. Fly runs it on a temporary release Machine before switching the app image. A nonzero exit blocks deployment. Enable PostGIS support when provisioning the cluster and verify the extension in the app database. The initial migration also declares PostGIS and creates it when permitted. Production app startup leaves migrations to the release command.

The release migration adds `data_protection_keys`. Production uses that table and a stable application name, `Lekplatskartan`, to keep cookies and protected tokens valid across deploys. The app uses the same connection string and needs read/write access to the table. The ready check verifies it can read the table. Fly encrypts the database storage. The application stores the key XML without a separate wrapping certificate, so protect database access and logical dumps as credentials. [ASP.NET Core key storage](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-storage-providers)

## Photo storage

| Environment variable | Required? | Example or default | Where to set it |
|---|---|---|---|
| `Storage__Provider` | Yes | `S3` on Fly; `FileSystem` is the local default | Fly env |
| `AWS_ENDPOINT_URL_S3`, `AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY`, `BUCKET_NAME` | Tigris default | `https://t3.storage.dev`, `<access-key>`, `<secret-key>`, `<private-bucket>` | Fly app secrets provisioned by `fly storage create` |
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

**Tigris.** Run `fly storage create --app lekplatskartan` and keep the bucket private. The app uses all four Fly-provisioned settings without manual mapping. In this layout originals and review images stay private and approved variants use the `published/` prefix. The API serves approved variants through `/media`. Explicit `Storage__S3__*` values take precedence over Fly fallbacks. [Fly Tigris provisioning](https://fly.io/object-storage/)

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

For Tigris, the bucket provisioning command has already set the storage secrets. Replace the placeholders using a private operator terminal before staging the rest:

```bash
fly secrets set --stage --app lekplatskartan \
  'ConnectionStrings__Default=Host=<direct-mpg-host>;Port=5432;Database=<db>;Username=<user>;Password=<password>;SSL Mode=Require' \
  'Authentication__Google__ClientId=<google-client-id>' \
  'Authentication__Google__ClientSecret=<google-client-secret>' \
  'Email__Smtp__Host=smtp.example.test' \
  'Email__Smtp__From=accounts@example.test' \
  'Email__Smtp__User=<smtp-user>' \
  'Email__Smtp__Password=<smtp-password>' \
  'Auth__AdminEmails__0=admin@example.test'
```

For R2, stage these additional storage settings:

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
| `BACKUP_MPG_CLUSTER_ID` | Yes for the workflow | `<mpg-cluster-id>` | GitHub repository variable |
| `BACKUP_FLY_API_TOKEN` | Yes for the workflow | `<org-token-for-mpg-proxy>`; supplied to flyctl as `FLY_API_TOKEN` | GitHub `production` secret |
| `BACKUP_DATABASE_URL` | Yes for backups and the restore guard | `postgresql://<reader>:<encoded-password>@127.0.0.1:16380/<db>?sslmode=require` | GitHub `production` secret / operator env |
| `BACKUP_S3_ENDPOINT`, `BACKUP_S3_BUCKET` | Required for object storage | `https://t3.storage.dev`, `<private-backup-bucket>` | GitHub `production` secrets / operator env |
| `BACKUP_S3_ACCESS_KEY_ID`, `BACKUP_S3_SECRET_ACCESS_KEY` | Required for object storage | `<backup-access-key>`, `<backup-secret-key>` | GitHub `production` secrets / operator env |
| `BACKUP_S3_REGION`, `BACKUP_PREFIX`, `BACKUP_RETENTION_DAYS` | Optional | `auto`, `database`, `30` | GitHub repository variables / operator env |
| `TARGET_DATABASE_URL` | Required for restore | `postgresql://<restore-owner>:<encoded-password>@127.0.0.1:16381/<restore_db>?sslmode=require` | Operator env |
| `PGHOST`, `PGPORT`, `PGUSER`, `PGPASSWORD` | Local test only | `localhost`, `5432`, `<local-role>`, `<local-password>` | Local environment for the backup round-trip |
| `LEKPLATSKARTAN_TEST_POSTGRES` | Optional for backend tests | `Host=localhost;Port=5432;Database=postgres;Username=<local-role>;Password=<local-password>` | Local environment; tests otherwise use Testcontainers |

See the [backup and restore runbook](backup-restore.md) for private database access and retention.

## Machines and background jobs

Start with one Machine using `shared-cpu-1x` and 1 GB of RAM. SkiaSharp can hold several decoded image buffers and ONNX Runtime holds the YuNet model and inference buffers. Watch Fly memory and worker logs before raising upload dimensions or reducing memory. The image uses Fly health checks with no extra probe tools.

Deploy with `fly deploy --remote-only --ha=false`, then confirm `fly scale count 1 --app lekplatskartan`. The Machine stays up at idle so the photo queue, cleanup and periodic aggregation continue running. To change the deployment region, edit `primary_region` in `fly.toml` before provisioning and choose the same Managed Postgres region. For an existing app, coordinate a database move if needed and explicitly move the Machine, then check its region with `fly status`.

To scale HTTP later, first stop background jobs on the web process. Define these commands under `[processes]` in `fly.toml`:

```toml
[processes]
  app = "env Photos__RunJobs=false Aggregation__IntervalMinutes=0 dotnet Lekplatskartan.Api.dll"
  worker = "env Photos__RunJobs=true Aggregation__IntervalMinutes=10 dotnet Lekplatskartan.Api.dll"
```

Set `processes = ["app"]` under both `[http_service]` and `[checks.liveness]`. Deploy the process groups, confirm one worker remains active, and scale with `fly scale count app=2 worker=1 --app lekplatskartan` when needed. The worker shares the DB, key ring and storage, and receives no public traffic. Keep exactly one photo and aggregation worker across regions and apps pointed at the same database. Coordinate the worker handoff so the old web process has stopped its jobs before the new worker runs them. [Fly process groups](https://docs.fly.io/launch/processes/)

## Machine lifecycle (auto stop)

`fly.toml` lets the single app Machine stop when idle (`auto_stop_machines = "stop"`,
`auto_start_machines = true`, `min_machines_running = 0`), which fits accounts on starter
credits. The in-process photo worker and the aggregation job only run while the Machine is up and
catch up from the database queue after a start. For an always-on setup, set
`auto_stop_machines = "off"`, `auto_start_machines = false` and `min_machines_running = 1`, and keep
exactly one Machine (`fly scale count 1`).
