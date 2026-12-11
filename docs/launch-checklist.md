# Launch checklist

Production is [lekplatskartan.fly.dev](https://lekplatskartan.fly.dev). Use [configuration](configuration.md) for settings and the [backup runbook](backup-restore.md) for recovery.

## Accounts and access

- [ ] GitHub environment `production` exists, is limited to `main` and requires Alexander's approval. Every deploy and backup job waits for that approval in GitHub. `FLY_API_TOKEN` is an environment secret of `production` only (not a repository secret).
- [ ] Create the Fly.io organization, enable billing and restrict operator access.
- [ ] Use Fly Frankfurt (`fra`) for the app and AWS Europe (`eu-central-1`, Frankfurt) for Neon.
- [ ] Set up a private Tigris bucket for photos and a separate private S3 backup bucket or a dedicated backup prefix.
- [ ] Create a Google Cloud project and OAuth web client. Choose the audience, configure the consent screen and verify the publishing status. Use test users during testing and confirm a normal pilot account can sign in once published.
- [ ] Set up an SMTP provider with STARTTLS and a verified sender.
- [ ] Create the GitHub `production` environment and a Fly app deploy token. Set `FLY_API_TOKEN` in that environment. Set the optional `FLY_APP` repository variable only if overriding the app in `fly.toml`.

## Provision and deploy

- [ ] Reserve the globally unique app name with `fly apps create lekplatskartan` in the chosen organization. Confirm the checked-in settings with `fly config validate --strict`. When using `fly launch --no-deploy`, keep the checked-in configuration.
- [ ] Create a Neon Free project in AWS Frankfurt with PostgreSQL 17. Copy the pooled and direct URIs for the same database. The direct host omits the `-pooler` suffix. The Free plan suspends idle compute after five minutes, and its limited instant restore window makes the daily logical backup important. [Neon configuration and plan limits](configuration.md#postgresql-and-data-protection)
- [ ] Use a Neon role allowed to enable PostGIS, such as the default project owner. The first release creates the extension. After deploy, check `SELECT postgis_full_version();` with the direct connection or the Neon SQL Editor.
- [ ] Create a private photo bucket with `tigris buckets create '<private-photo-bucket>' --access private --locations eur` or select **EUR** for **Data Location** in the Tigris dashboard. The location restriction keeps photos that may show children in the EU as part of the project's GDPR data-residency setup. [Tigris bucket locations](https://www.tigrisdata.com/docs/buckets/locations/)
- [ ] Verify the bucket location is EU only and access is private. Then configure [presigned PUT CORS](configuration.md#photo-storage) for `https://lekplatskartan.fly.dev`.
- [ ] Generate the data-protection certificate and stage its two secrets, both Neon URIs, and the Tigris, Google and SMTP settings. Set a monitored `Site__ModerationEmail` and a verified bootstrap admin email under `Auth__AdminEmails__0`. [Fly secrets block](configuration.md#set-fly-secrets)
- [ ] In the OAuth client, set the authorized redirect URI to **`https://lekplatskartan.fly.dev/signin-google`** and the authorized JavaScript origin to **`https://lekplatskartan.fly.dev`**. The Google handler uses its default `/signin-google` callback. The application continues the flow internally at `/api/auth/external/callback`.
- [ ] Deploy with `fly deploy --remote-only --ha=false` or run **Deploy** on `main` in GitHub. Verify the release migration succeeded and confirm that exactly one Machine is provisioned in `fra`. Confirm the next successful main-branch CI run deploys its own revision.
- [ ] Check the HTTPS homepage, `/health`, `/health/ready` and `fly checks list --app lekplatskartan`. Check that HTTP redirects to HTTPS.

## Seed and verify

- [ ] Back up before import. Use the deployed source revision. Set the Importer's `ConnectionStrings__Default` privately using the direct Neon host, port, database and decoded credentials in Npgsql format (`Host=…;Port=5432;Database=…;Username=…;Password=…;SSL Mode=Require;Channel Binding=Require`). Use Npgsql quoting for values containing semicolons or quotes. Check the target with the Importer `stats` command before writing.
- [ ] Run the pilot OSM import below with a current, complete extract for Vänersborg and Trollhättan. Inspect the dry run and rerun without `--dry-run` once the scope is correct. Verify the count and sample place pages. Use production data sources and approved municipal imports only. [Importer details](../README.md#import-playgrounds)

  ```bash
  dotnet run -c Release --project src/Lekplatskartan.Importer -- stats
  dotnet run -c Release --project src/Lekplatskartan.Importer -- osm \
    --file data/raw/sweden-latest.osm.pbf --municipalities 1487,1488 --dry-run
  ```

- [ ] Verify map attribution for OpenStreetMap, OpenFreeMap and OpenMapTiles. Verify place cards show OSM/ODbL or the applicable municipal attribution and licence, including separately attributed facts. Verify the ODbL export has the right source and licence.
- [ ] Open [`/integritet`](https://lekplatskartan.fly.dev/integritet) and [`/villkor`](https://lekplatskartan.fly.dev/villkor).
- [ ] Try Google sign-in, email verification, password reset and admin access. Confirm the Google challenge redirects with the HTTPS callback above and account cookies have the Secure attribute.
- [ ] Upload a photo in a browser. Confirm the preflight and PUT succeed, the original stays private, review works, and only the approved variant is visible on the public page. Check that the photo queue resumes when a request wakes the Machine.

## Auto-stop and background jobs

The single Machine stops when idle and starts on demand. The photo worker, retention cleanup and aggregation job run only while the Machine is up. The next request wakes it so photo processing and cleanup can catch up. Aggregation resumes on its next scheduled tick if the Machine stays up that long. Quarantine objects and upload records can remain past their retention window when nobody visits.

For always-on operation, set `auto_stop_machines = "off"`, `auto_start_machines = false` and `min_machines_running = 1` under `[http_service]` in `fly.toml`, then run `fly deploy --remote-only --ha=false`. Confirm one Machine stays started. Fly charges for the Frankfurt `shared-cpu-1x` Machine with 1 GB of RAM continuously in this mode. [Fly pricing](https://fly.io/docs/about/pricing/)

## Operational checks

- [ ] Check `fly logs` shows a structured error for a test request. On an isolated Fly test app, deploy against an empty Postgres database using `--skip-release-command` and temporarily omit the service-level readiness check so the proxy can route the test request. Request `/health/ready` and look for HTTP 503 and a JSON health-check error with a UTC timestamp. Redeploy normally to apply the schema and restore the service check.
- [ ] Check CSP on the site and in the browser console, HSTS over HTTPS, and rate limiting on a test account or address. Confirm separate client IPs are rate-limited independently behind Fly and health checks still pass.
- [ ] Configure Fly billing alerts where available and review spend in the billing dashboard. Monitor Tigris usage, object count and growth, and set a Google Cloud budget alert when billing is linked even if no APIs are enabled.
- [ ] Configure backup secrets and turn on `BACKUPS_ENABLED`. Run **Database backup** manually, verify the archive, and complete and record the [restore test](backup-restore.md#restore-test).

## After go-live

- [ ] Re-measure mobile Lighthouse on a real Android phone for [issue #25](https://github.com/Alexander-Karlsson/lekplatskartan/issues/25).
  1. Enable USB debugging, connect the phone, open Chrome on the phone and verify the connection with `adb devices`. Run `adb forward tcp:9222 localabstract:chrome_devtools_remote`.
  2. Install web dependencies with `npm ci` in `web/`. Run this from `web/` for the homepage, an imported place page and `/logga-in`. Repeat three times per URL with unique output names, the same network and a signed-out Chrome profile. Use the Plaskdammen page if present, or record the alternative slug.

     ```bash
     mkdir -p artifacts
     npm exec --no -- lighthouse https://lekplatskartan.fly.dev/ \
       --port=9222 --form-factor=mobile --screenEmulation.disabled \
       --throttling-method=provided --no-emulated-user-agent --only-categories=performance,accessibility \
       --output=html --output=json --output-path=./artifacts/lighthouse-phone-map-1
     ```

  3. Record the median Performance and Accessibility scores and FCP, LCP and TBT, device model, Android and Chrome versions, network, URLs, date and deployed revision. Attach the reports or link them in issue #25. Compare against Performance 90 and Accessibility 95. Remove the forwarding port with `adb forward --remove tcp:9222`. [Chrome remote debugging](https://developer.chrome.com/docs/devtools/remote-debugging)
