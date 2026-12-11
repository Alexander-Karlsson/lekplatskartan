# Lekplatskartan

Lekplatskartan is a developer-portfolio project by Alexander Karlsson: a Swedish map for parents who want to find a playground that suits their child's age and the needs of the day. Tags, ratings, photos and experiences from other visitors make it easier to find, for example, a fenced playground with shade or a place that works for a two-year-old.

**Status · PR 8 deployment groundwork.** The pilot area is Trollhättan and Vänersborg. Production launch is tracked in the [launch checklist](docs/launch-checklist.md).

## Features

- Map with clustering, filters, nearby search and place cards for playgrounds, indoor play areas and splash pads.
- Import from OpenStreetMap and municipal CSV files, with provenance per source and an ODbL export.
- Accounts with email or Google, roles (`user`, `moderator`, `admin`) and favourites.
- Tags, ratings and reviews. OSM facts and user votes are shown on separate lines.
- Photos with quarantine, resizing, face detection and review.
- Community contributions: users can add places, suggest corrections and report content.
- Moderation queue sorted by risk, audit log and in-app notifications with a statement of reasons.
- Swedish pages per playground and municipality, with their own title, description and sitemap.
- Light and dark interface. Bottom sheet on narrow screens and a floating side panel from 900 px.

The search field in the top bar is enabled and finds places by name or town via `GET /api/places/search`.

## Screenshots

| Desktop | Mobile |
|---|---|
| ![Place card for Ravinen on desktop](docs/screenshots/pr5/place-desktop-light.png) | <img src="docs/screenshots/pr5/galleri-mobil-ljust.png" width="260" alt="Place card on mobile"> |
| ![Moderator queue on desktop in dark mode](docs/screenshots/pr6/moderatorko-desktop-dark.png) | <img src="docs/screenshots/pr6/moderatorko-mobile-light.png" width="260" alt="Moderator queue on mobile"> |

## Tech stack

| Part | Technology | Why |
| --- | --- | --- |
| API | .NET 10 and ASP.NET Core minimal API | A small API that also serves the web app in Compose. |
| Geodata | PostgreSQL 17, PostGIS, EF Core, Npgsql and NetTopologySuite | Geographic types and indexes make distance searches in metres possible. |
| Web | React 19, TypeScript and Vite | Type checking and fast feedback during development. |
| Web foundations | React Router, TanStack Query, react-map-gl, i18next and Lucide | Routing, server data, the map, Swedish text and icons. |
| Interface | Plain CSS with custom properties and Inter Variable | Glass panels, dark mode and the same components on mobile and desktop. |
| Map | MapLibre GL JS, OpenFreeMap and Protomaps PMTiles | Vector map with a selectable source and a key-free start for developers. |
| Photos | SkiaSharp, blurhash, ONNX Runtime with YuNet, file system or S3 | The API processes images. Compose uses SeaweedFS as S3. |
| Tests and CI | xUnit, Testcontainers, Vitest, Testing Library, Playwright and GitHub Actions | Unit tests locally, PostGIS in CI and browser tests for accounts, photos and community. |

## Architecture

```mermaid
flowchart LR
    SPA["React app with MapLibre"] -->|"HTTP /api, /media and /health"| API["ASP.NET Core"]
    API --> DB[("PostgreSQL + PostGIS")]
    API --> Store["Photos on file system or S3"]
    SPA -->|"Basemap"| Tiles["OpenFreeMap or Protomaps PMTiles"]
    Import["Import from OSM and municipalities"] --> DB
```

Accounts, favourites, tags, reviews, photos, community contributions, moderation and SEO live in the API. In Compose, the API container serves the web app from `wwwroot`. During development, Vite proxies `/api`, `/media`, `/health` and Google's callback `/signin-google` to the API on port 5080.

## Data sources and licences

Playground data comes from OpenStreetMap (ODbL) and municipal open data with a documented licence for each source. The map and the place card show **© OpenStreetMap contributors**. The project code is [MIT licensed](LICENSE).

The project does not use Google Places as a data source, because, according to the project's investigation, its terms on storage and use as a map directory are incompatible with a persistent playground database. See the [Google Places decision](docs/google-places-decision.md) and the [project plan](docs/plan.md).

## Production deployment

Every deploy and scheduled backup runs in the GitHub environment `production`, which is limited to `main` and requires Alexander's approval in GitHub before the job starts. `FLY_API_TOKEN` is an environment secret of `production` only.

Production runs at `https://lekplatskartan.fly.dev` on one auto-stopping Fly Machine in Frankfurt (`fra`). Deploy with `fly deploy --remote-only --ha=false` or let successful main-branch CI deploy the tested revision with a configured deploy token. Photo processing, cleanup and aggregation run while the Machine is up. Private Tigris photo storage uses the EU-only bucket location.

Create a Neon Free project in AWS Frankfurt (`eu-central-1`) with PostgreSQL 17 and PostGIS. Set the pooled URI as `DATABASE_URL` and use the direct URI without the `-pooler` suffix for `DATABASE_URL_DIRECT` and `BACKUP_DATABASE_URL`. The Fly release step applies migrations over the direct connection. Neon suspends after five idle minutes, so the first request can wait for both Neon and Fly to start. The Free plan currently includes 1 GB of storage and a limited instant restore window. Keep daily logical backups for longer recovery. [Neon pricing](https://neon.com/pricing)

- [Production configuration](docs/configuration.md)
- [Launch checklist](docs/launch-checklist.md)
- [Backup and restore runbook](docs/backup-restore.md)

## Run locally

### The whole app with Docker Compose

```sh
docker compose up --build
```

Open [localhost:8080](http://localhost:8080). Compose waits until PostGIS is available. The API also waits for the one-shot `storage-init` service to create the photo buckets and then applies migrations through `Database__MigrateOnStartup=true`.

The Docker image creates `/app/App_Data/mail` and `/app/App_Data/uploads`, owned by the app user (`$APP_UID`). Compose mounts the named volume `app-data` at `/app/App_Data`. The paths can be changed with `Email__PickupDirectory` and `Storage__FileSystem__Root`. If the confirmation email fails during registration, the account and its role are rolled back. Registration responds with HTTP 503, and the user can try again with the same address.

The `db` service has `platform: linux/amd64` because the `postgis/postgis:17-3.5` image has no arm64 variant. On Macs with Apple Silicon it therefore runs under emulation (Rosetta in Docker Desktop).

### API and Vite locally with PostGIS in Docker

Install the .NET 10 SDK and Node 24. If the SDK is in `~/.dotnet`, add it to your path.

```sh
export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT="$HOME/.dotnet"
docker compose up -d db
dotnet run --project src/Lekplatskartan.Api
```

Run this in another terminal and open [localhost:5173](http://localhost:5173).

```sh
cd web
npm ci
npm run dev
```

In Development, the API uses the local Compose database by default. Set `ConnectionStrings__Default` to use another database. `GET /health` responds even when the database is down. `GET /health/ready` requires a database connection. In Development, the OpenAPI document is available at [localhost:5080/openapi/v1.json](http://localhost:5080/openapi/v1.json). Development migrations run in the background and retry when the database is temporarily unavailable. Set `Database__MigrateOnStartup=false` to turn them off.

### Tests and build checks

```sh
dotnet restore
dotnet format --verify-no-changes
dotnet build -c Release
dotnet test

cd web
npm ci
npm run lint
npm test
npm run build
```

The PostGIS tests use Testcontainers in CI. Set `LEKPLATSKARTAN_TEST_POSTGRES` to a connection string to run against an existing PostGIS server. The test role must be able to create test databases and enable PostGIS. Each test class creates and drops its own database. Locally, the integration tests are skipped when both Docker and the connection string are missing. With `CI=true`, a missing test database makes the tests fail. The local EF CLI is installed with `dotnet tool restore`.

## Import playgrounds

Download the [Sweden extract from Geofabrik](https://download.geofabrik.de/europe/sweden-latest.osm.pbf), about 1 GB with daily updates. The app reads from PostGIS. Never use public Overpass as a backend. [Geofabrik Sweden](https://download.geofabrik.de/europe/sweden.html) · [Overpass policy](https://dev.overpass-api.de/overpass-doc/en/preface/commons.html)

```sh
mkdir -p data/raw
curl --fail --location https://download.geofabrik.de/europe/sweden-latest.osm.pbf -o data/raw/sweden-latest.osm.pbf

# Vänersborg (1487) and Trollhättan (1488)
dotnet run -c Release --project src/Lekplatskartan.Importer -- osm \
  --file data/raw/sweden-latest.osm.pbf --municipalities 1487,1488

# All of Sweden
dotnet run -c Release --project src/Lekplatskartan.Importer -- osm \
  --file data/raw/sweden-latest.osm.pbf

dotnet run -c Release --project src/Lekplatskartan.Importer -- stats
```

The importer reads PBF and OSM XML and runs migrations before writing data. The connection is chosen with `--connection` or `ConnectionStrings__Default`. The default is local PostgreSQL on port 5432, with database and user `lekplatskartan` and password `lekplatskartan-dev`. Add `--dry-run` to read and validate the OSM file without a database connection.

With `osmium`, you can pre-filter playgrounds, municipal boundaries and the objects they reference. Use the same tag mapping as the importer when re-running. A file that leaves out a tag type can hide previously imported places of that type.

```sh
osmium tags-filter data/raw/sweden-latest.osm.pbf \
  nwr/leisure=playground,indoor_play,splash_pad nwr/playground=indoor,splash_pad \
  nwr/amenity=splash_pad r/boundary=administrative -o data/raw/filtered.osm.pbf
```

- `leisure=playground` becomes a playground. `leisure=indoor_play` or `playground=indoor` becomes an indoor play area. An explicit `splash_pad` tag on `playground`, `leisure` or `amenity` becomes a splash pad. A water park needs such an explicit tag to become a splash pad.
- `access=private` and `access=no` are skipped. Attributes come from the playground object's own tags. Equipment mapped as separate child objects is outside the import.
- Municipal boundaries are built from administrative OSM relations with `admin_level=7` and `ref:scb`. Codes can also be read from `ref:se:kommun` and `ref:se:scb`. A point inside the area represents the place. For multipolygons, the largest part polygon is stored in `places.area`. Municipal boundaries are stored as multipolygons with an OSM reference and import time. Places without a matching boundary get an empty municipality code in a national import.
- OSM objects are identified by source and a stable reference, for example `osm:way/123`. Re-running the import updates changed details and hides previously imported places that are missing from the imported municipality selection. `import_runs` stores counters, selection, times and SHA-256. Run it with a complete extract for the selected area.

### Municipal CSV files

Use the national [Lekplatser specification](https://www.dataportal.se/sv/specifications/lekplatser/1.0). The importer reads the required fields by column name according to [Internetstiftelsen's guide](https://internetstiftelsen.se/dataverkstaden/datamangder/lekplats/). It supports `organisationsnummer`, `id`, `namn`, `typ`, `latitud` and `longitud`, including the short forms `lat` and `lon`. Headers are case-insensitive, and other filled-in columns are stored as source facts. Comma, semicolon and decimal comma are supported. Coordinates must be in WGS84.

Check the licence of the actual distribution and provide `CC0` or `CC-BY-4.0` and the attribution the source specifies. Example for Malmö once a CC0 licence has been confirmed:

```sh
dotnet run -c Release --project src/Lekplatskartan.Importer -- municipal \
  --file data/raw/malmo-lekplatser.csv --source-key malmo --license CC0 \
  --attribution "Malmö stad" --municipality-code 1280
```

If the municipality code is omitted, the imported OSM boundaries are used. An active OSM place of the same type within 40 metres gets the municipal details as a separate source. The OSM place's position, name and details keep their provenance. Fully fictional files for testing are in `tests/fixtures/`. For example, use `--file tests/fixtures/lekplatser-sample.csv --source-key fictional --license CC0 --attribution "Fiktiva testdata" --municipality-code 1488`.

### ODbL export

```sh
dotnet run -c Release --project src/Lekplatskartan.Importer -- export-odbl \
  --output data/raw/lekplatser-odbl.geojson
```

The GeoJSON export contains OSM places and their OSM facts, together with ODbL and attribution metadata. It includes OSM places that are active, closed, merged, temporarily hidden or hidden by moderation, and uses the imported name and position (`imported_name`, `imported_location`) when a correction has changed the displayed values. User-submitted places are not included. The core details in `places` have a source reference, licence and attribution. Imported attributes are stored in `place_source_facts`, and municipal data keeps its source key, reference, licence and attribution even when linked to an OSM place. Community contributions are kept in separate tables. [OSMF collective database guideline](https://osmfoundation.org/wiki/Licence/Community_Guidelines/Collective_Database_Guideline_Guideline)

### Geo API

```sh
curl 'http://localhost:5080/api/places?bbox=12.1,58.2,12.5,58.46&kinds=playground,indoor_play&facts=wheelchair,lit&limit=2000'
curl 'http://localhost:5080/api/places/nearby?lat=58.31&lon=12.22&radius=1500&limit=50'
curl 'http://localhost:5080/api/places/<id-or-slug>'
curl 'http://localhost:5080/api/municipalities'
```

The map view returns a GeoJSON FeatureCollection with at most 2,000 points in longitude, latitude order. `truncated` indicates that more places match. `zoom` is accepted, and MapLibre clusters the points on the client. Source filters require `yes` in OSM for each selected key. Nearby search supports the same filters and returns at most 50 places sorted by distance in metres within a radius of at most 25 km. Place details include source groups, provenance and a directions link. The municipality list shows the number of active places per imported municipality.

## Interface

The web app is styled with plain CSS and custom properties, without a CSS framework. `web/src/styles.css` imports `tokens.css`, `layout.css`, `glass.css`, `components.css`, `sheet.css`, `map.css`, `tags.css`, `reviews.css`, `place-page.css`, `photos.css`, `accounts/accounts.css`, `moderation.css` and `community-add.css`.

`tokens.css` collects colour, typography, radii and glass. The surface is warm grey (`--color-bg`) with a green accent (`--color-accent`). The typeface is Inter Variable from `@fontsource-variable/inter`, set as `--font-body`. Dark mode follows `prefers-color-scheme` and switches both the tokens and the basemap.

Below 900 px, the playground list is a bottom sheet with the snap points peek, half and full. From 900 px, the panel is a floating column, 380 px wide, on the left. The same breakpoint drives `useMediaQuery('(width < 900px)')` in `web/src/App.tsx`.

Buttons, filters and the sheet handle have a touch target of at least 44 px. `:focus-visible` draws a ring in `--color-focus`. `prefers-reduced-motion` shortens animations. `prefers-reduced-transparency` and `prefers-contrast: more` replace glass with a solid surface, and `forced-colors` keeps a visible outline. An axe review of the whole app belongs to PR 7.

The map's `AttributionControl` and the place card show **© OpenStreetMap contributors**.

## Map style

OpenFreeMap is the default and requires no API key. Light mode uses `https://tiles.openfreemap.org/styles/positron` and dark mode `https://tiles.openfreemap.org/styles/dark`. The theme follows `prefers-color-scheme`. A non-empty `VITE_MAP_STYLE_URL` is used in both themes. `VITE_PMTILES_URL` takes precedence and draws Protomaps layers for the same theme, with Swedish labels and Protomaps-hosted icons and fonts. For production, a Swedish PMTiles archive on Cloudflare R2 with a CDN is planned. [Project plan, section 2.4](docs/plan.md#24-kartrendering-och-tiles) · [Protomaps documentation](https://docs.protomaps.com/basemaps/maplibre)

Copy `web/.env.example` to `web/.env.local` for local configuration. It is the only `.env.example` in the repo.

| Variable | Effect |
| --- | --- |
| `VITE_MAP_STYLE_URL` | URL of a MapLibre style document. An empty value gives OpenFreeMap Positron in light mode and OpenFreeMap Dark in dark mode. |
| `VITE_PMTILES_URL` | HTTPS URL of a PMTiles archive with Protomaps layers. Takes precedence over the style URL. The host must support HTTP Range and CORS. |

The values are read when Vite starts or when the web app is built. For Compose, set the variables in the terminal or in a `.env` file at the repo root and rebuild with `docker compose up --build`.

## Accounts and sign-in

Create an account with email and password, confirm the address and sign in. The sign-in page also offers password reset and Google sign-in when Google is configured. Both registration flows require accepted terms and a confirmation that the user is 18 or older. From a signed-in profile, a Google account with the same confirmed email address can be linked. Users who only use Google do not need a password for Lekplatskartan.

- `user` is assigned to new accounts and can use the profile and favourites.
- `moderator` and `admin` can access `GET /api/moderation/ping`. `admin` can also list accounts via `GET /api/admin/users?page=1&pageSize=25` and change roles with `PUT /api/admin/users/{id}/roles`.
- Add administrators' email addresses to the `Auth:AdminEmails` configuration array. On successful sign-in, matching accounts with a confirmed email get the `admin` role. When registering with Google, the role is assigned directly after the account is created. To revoke the role, first remove the address from the configuration and then change the account's roles via the admin API.

```sh
dotnet user-secrets set "Auth:AdminEmails:0" "admin@example.test" --project src/Lekplatskartan.Api
```

The environment variable for the first address is `Auth__AdminEmails__0`. Google and SMTP are configured with .NET User Secrets locally and through the hosting environment's secrets in production.

### Email and HTTPS

Development emails are saved as JSON in `src/Lekplatskartan.Api/App_Data/mail` when the API is started with the project as the working directory. The link is also logged locally. Set `Email:PickupDirectory` or `Email__PickupDirectory` for another directory. Clear local test emails after use. Email confirmation is enabled by default. `Auth:RequireConfirmedEmail=false` can only be used in Development or E2E, and admin bootstrap still requires a confirmed address.

Production uses SMTP with STARTTLS. Configure `Email:Smtp:Host`, `Port` (default 587), `From`, `User` and `Password`. Set `Auth:PublicOrigin` to the public HTTPS origin used in confirmation and reset links. Share and persist ASP.NET Core Data Protection keys across multiple replicas or restarts to keep cookies and outstanding links valid.

### Security and personal data

- The session cookie `__Host-lekplatskartan` is `HttpOnly`, `Secure` and `SameSite=Lax`, with a sliding 14-day lifetime. The local HTTP profile and Compose explicitly set `Auth:AllowHttp=true` and use `lekplatskartan` with `SecurePolicy=SameAsRequest`.
- The web app fetches a token from `GET /api/auth/csrf` and sends it as `X-XSRF-TOKEN` on every mutating API call. The API responds with 401 when not signed in, 403 when permissions are insufficient, and 400 for an invalid token on a call that has passed the permission check.
- Identity stores passwords as PBKDF2 hashes. Five failed password attempts lock the account for 15 minutes. Requests are limited per client IP to 10 sensitive account requests and 600 API requests per minute. The strict IP limit applies even if the same client changes email address. Adjust with `RateLimits:AuthPerMinute` and `RateLimits:ApiPerMinute`. Responses when a limit is reached are 429 with `Retry-After`.
- The Content Security Policy allows scripts from the same origin, blocks framing and allows only workers from the same origin (`worker-src 'self'`). The map library uses inline styles for the map layout and controls, so `style-src` includes `'unsafe-inline'`. The CSP allows OpenFreeMap and Protomaps map resources. Add exact HTTPS origins to `Map:CspOrigins` for another tile, style or PMTiles host.
- The profile page exports account details, roles, linked sign-ins, favourites and timestamps as JSON. Deletion removes the account and its links from the database and ends the session. `/integritet` and `/villkor` are Swedish drafts. Contact details, processors and retention periods must be decided before launch. [IMY on data rights](https://www.imy.se/privatperson/dataskydd/dina-rattigheter/)

### Create a Google OAuth client

1. Open Google Cloud Console and create or select the project for Lekplatskartan.
2. Open **APIs & Services → OAuth consent screen** or **Google Auth Platform**. Under **Branding**, enter the app name **Lekplatskartan** and a support and contact address. Choose **External** under **Audience** and add the Google accounts that should test while the app has status **Testing**. Only use `openid`, email and profile under **Data Access**. [Google's setup guide](https://developers.google.com/identity/oauth2/web/guides/get-google-api-clientid)
3. Under **Clients**, choose **Create client → Web application**. Add `http://localhost:5173`, `http://localhost:5080` and later `https://<production-domain>` under **Authorized JavaScript origins**.
4. Add exactly the following under **Authorized redirect URIs**. Port 5173 goes through Vite's proxy to the API. [Google's web server flow guide](https://developers.google.com/identity/protocols/oauth2/web-server)

   - `http://localhost:5080/signin-google`
   - `http://localhost:5173/signin-google`
   - `https://<production-domain>/signin-google` once the production domain exists

5. Copy the client ID and client secret to the API project's User Secrets and restart the API. Both are required for the **Fortsätt med Google** button to be enabled.

   ```sh
   dotnet user-secrets set "Authentication:Google:ClientId" "..." --project src/Lekplatskartan.Api
   dotnet user-secrets set "Authentication:Google:ClientSecret" "..." --project src/Lekplatskartan.Api
   ```

6. In production, add both as Fly secrets. Set `Proxy__UseFlyHeaders=true` for Fly's headers and add the trusted proxy's IP address or network to `Proxy__KnownProxies__0` or `Proxy__KnownNetworks__0`. Set the production domain in `AllowedHosts` and make sure the proxy keeps the public `Host` header. The API needs to see the original HTTPS scheme to send the correct OAuth callback to Google. Check `redirect_uri` in the browser after deployment. [Microsoft's guide to trusted proxies](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0)

   ```sh
   fly secrets set Authentication__Google__ClientId="..." Authentication__Google__ClientSecret="..."
   ```

### Browser tests for accounts, photos and community

Run from the repo root with local PostGIS and the PostgreSQL client tools. For first-time Chromium setup, run `npm --prefix web ci` and `npm --prefix web exec -- playwright install chromium`. The database role must be able to recreate the test database.

```sh
scripts/e2e.sh --build
scripts/e2e.sh --project=mobile -g "photo" --repeat-each=5
```

The script resets `lekplatskartan_e2e` on each run, imports the OSM fixture with migrations, and creates fresh photo storage and mail pickup directories. Override `ConnectionStrings__Default` to use another database whose name ends in `_e2e`. The script refuses to start if ports 5080 or 5081 are in use or either API process is already running. CI sets the same environment variables and uses a fresh PostGIS service.

Both processes share the database and photo root. Only the API on port 5080 runs the photo worker. The test host on port 5081 runs the same API and simulates Google's HTTP responses for sign-in, callback and registration. The email flow uses the confirmation link from the test mail directory. A test with a real Google account requires an OAuth client from the steps above.

## Tags, ratings and reviews

The map filters can be combined, for example `tags=fenced,toilet,shade,swings,age_0_2&minRating=4`. A place must match every selected tag. A confirmed user tag or a clear OSM fact can produce a match. The place card shows the details on separate lines, **Enligt OSM** and **Enligt användare**.

Each account has at most one vote per tag and place and one review per place. Consensus becomes **yes** when at least two users vote yes and the yes votes make up at least 70 percent of all yes and no votes. The same rule applies to **no**. Consensus is mixed when there are votes and neither side reaches the threshold. Without votes there is no consensus. In "7 av 8 bekräftar", only yes and no votes count towards the denominator. The rating is calculated from published reviews.

The summary is updated in the same transaction as the vote or review. A background job recalculates it every ten minutes. The interval is controlled with `Aggregation__IntervalMinutes`. Run the importer's `aggregate` command for a manual recalculation.

Run the following against the local development database after the pilot import. The command runs any pending migrations and adds contributions from fictional demo accounts on up to 16 pilot places.

```sh
dotnet run --project src/Lekplatskartan.Importer -- seed-demo --users 8
```

## Photos

Signed-in users accept the photo terms before choosing an image. The upload link is bound to the user, place, file type and size and is valid for ten minutes by default. The original is uploaded to quarantine. Upload requests are limited per account, and API calls that change data are protected with antiforgery.

The worker checks MIME type, file signature, size and pixel count. It accepts still images in JPEG, PNG and WebP. SkiaSharp (MIT) uses EXIF to correct orientation and re-encodes the pixels to WebP without metadata. The gallery uses widths of up to 320, 800 and 1600 px, calculated from the longest side, and shows a blurhash while the image loads. The self-contained Linux variant `SkiaSharp.NativeAssets.Linux.NoDependencies` is used in Docker.

Processing is run by a `BackgroundService` through `IPhotoProcessor`. PostgreSQL locks one job at a time per worker with `FOR UPDATE SKIP LOCKED`. Temporary failures are stored with the number of attempts and the last error and can be retried. This means one fewer service and dashboard to operate. Hangfire is planned for PR 8 and can reuse the same processor. A separate job cleans up the quarantine. The original is deleted as soon as processing completes. Remaining originals are deleted within the configured retention time (at most 24 hours when storage and workers are available). Failed deletions of processed files are queued for retry.

### Face detection and review

YuNet runs locally with Microsoft.ML.OnnxRuntime (MIT). The model `face_detection_yunet_2023mar.onnx` is in `models/` together with its MIT licence. Its SHA-256 is `8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4`. The test uses a cropped public-domain image of NASA's Eileen Collins and a generated image without people. [OpenCV Zoo's YuNet model and licence](https://github.com/opencv/opencv_zoo/tree/main/models/face_detection_yunet), [origin of the test image](tests/fixtures/face-eileen-collins.md)

- `Review` sends matches to manual review. `Blur` blurs detected faces with a margin before any publication and records the match in metadata.
- At least three approved photos are required by default for automatic publication. New users and photos with an unknown detection result need manual approval. This includes cases where the model file is missing.
- Moderators and administrators have photo review at `/moderering/foton`. The preview requires permission. A report that a photo shows children hides the photo immediately and shows it in the queue of hidden photos. Uploaders see the status of their own photos and can delete them from their profile.
- The account export includes photo metadata. When an account is deleted, its photos, uploads and associated files are removed.

| Setting | Default / values |
| --- | --- |
| `Photos:MaxBytes` | `10485760` (10 MB) |
| `Photos:MaxPixels` | `40000000` |
| `Photos:UploadMinutes` | `10` |
| `Photos:RetentionHours` | `24`, can be lowered |
| `Photos:TrustedApprovals` | `3` |
| `Photos:FacePolicy` | `Review` or `Blur` |
| `Photos:ModelPath` | The model file included in the build |
| `Photos:PollSeconds` | `2` |
| `RateLimits:PhotoUploadsPerMinute` | `30` |

### File storage and media domain

- **FileSystem** is the default in development, tests and CI. `Storage:FileSystem:Root` selects the directory (default `App_Data/uploads` relative to the API's content root). The PUT link goes through the API and uses a time-limited Data Protection token. Files are stored in separate directories for quarantine and published images.
- **S3** uses AWSSDK.S3. Set `Storage:Provider=S3`, `Storage:QuarantineBucket`, `Storage:PublicBucket`, `Storage:S3:ServiceUrl`, `Storage:S3:AccessKey`, `Storage:S3:SecretKey` and `Storage:S3:Region` (`auto` for R2, `us-east-1` in Compose). `Storage:S3:ForcePathStyle` is `true` by default. `Storage:S3:UploadUrl` can set the browser's S3 address if it differs from the API's internal address. With R2, the S3 API domain is used for presigned PUT links. Configure the quarantine bucket's CORS so that the web app's origin may use `PUT` with `Content-Type` and `If-None-Match`. An R2 lifecycle rule for the `originals/` prefix can clean up after a longer outage. [R2 presigned URLs](https://developers.cloudflare.com/r2/api/s3/presigned-urls/), [R2 CORS configuration](https://developers.cloudflare.com/r2/buckets/cors/)
- **Compose** uses SeaweedFS 4.57 as the S3 gateway, with images for Linux amd64 and arm64. MinIO Community is distributed as source code, and its older images no longer receive updates. The one-shot `storage-init` service creates `photo-quarantine` and `photo-public`. The API connects via `http://storage:8333`, and the browser uploads via `http://localhost:8333`. Both buckets are private in Compose, and the API serves approved photos. [SeaweedFS](https://github.com/seaweedfs/seaweedfs/tree/4.57), [MinIO Community](https://github.com/minio/minio#install-from-source)
- **CDN** is selected with `Media:BaseUrl`. The default is the API's `/media`. For example, set `Media__BaseUrl=https://img.lekplatskartan.se` and point the domain at the separate publication bucket when R2 is used. The API adds the media origin to the CSP's `img-src` and the S3 upload address to `connect-src`. Let the CDN respect `Cache-Control: no-store` on images so that a deletion or a report about children also takes effect through the media domain.

### Demo photos

Run after the pilot import. Use the same absolute storage path or S3 settings for the importer and the API.

```sh
export Storage__FileSystem__Root="$PWD/src/Lekplatskartan.Api/App_Data/uploads"
timeout 120 dotnet run -c Release --project src/Lekplatskartan.Importer -- seed-demo-photos
```

The importer generates illustrations of play equipment without people and releases them under CC0. They go through image processing and are shown on up to six pilot places, including Ravinen when it exists in the database. One additional photo is left in the review queue. The command can be run again without creating duplicates.

## Community and moderation

### Adding a place

Signed-in users choose **Lägg till plats** on the map, place a pin (tap the map, drag the pin, use "Använd min position" or type latitude/longitude with the keyboard) and fill in name, type, description and optional tags. `GET /api/places/duplicates?lat=&lon=` looks for active or pending places within **40 metres**. If there are matches, a warning with links is shown, and the user must tick "Det är en ny plats". The server runs the same check on `POST /api/places` and responds with `409` unless `confirmNotDuplicate=true`.

Places from new users get status `pending` and are not shown on the map, in search or in the sitemap until a moderator approves them. The submitter sees them under "Mina bidrag". Places from trusted users are published directly but are logged and reviewed afterwards.

### ODbL separation

User-submitted places are stored in `places` with `source = user` and `source_license = user-contrib`, but are never written to `place_source_facts`. What the user wrote (name, type, description, tags) is stored in `place_submissions`. Corrections are stored in `edit_suggestions` and never change imported OSM facts. The ODbL export contains only data from OSM.

### Corrections

**Föreslå ändring** on the place card (`POST /api/places/{id}/suggestions`). An approved suggestion does the following:

- `name`: changes the displayed name. The imported name is kept in `imported_name`.
- `wrong_location`: moves the displayed position. The imported position is kept in `imported_location`.
- `closed`: sets status `closed`.
- `duplicate`: sets status `merged` and `merged_into_id`.
- `tag`: is published as a community vote in `tag_votes`.
- `other`: is handled manually.

If three independent trusted users submit the same suggestion, it is approved automatically and logged with the system as the actor.

### Trust levels

A user becomes trusted when the account is at least `Community:TrustedAccountAgeDays` days old (default 7) and has enough approved contributions (`Community:TrustedApprovals`, default the same as for photos, 3). Each report against the user that a moderator upholds subtracts `Community:UpheldReportPenalty` (default 2). Moderators and admins count as trusted. A moderator can suspend a user for 1–365 days (`banned_until`), and suspended users get `403` when they try to create content.

### Reports (DSA)

All reports go to the `reports` table (`target_type` review | photo | place | user) via `POST /api/reports`. Report buttons on reviews, photos, places and users use the same accessible dialog. The public page **/rapportera** ("Rapportera innehåll") is the notice mechanism under DSA Art. 16. Anonymous visitors can also report content there, with a link, a description, an optional email address and a good-faith statement. The page also describes the contact point and what happens next (target response time 24 h, statement of reasons). The contact point can be set with `Site:ModerationEmail`.

Automatic rules:

- Reports from at least three different users hide the content temporarily and are logged in `moderation_actions` with the system as the actor.
- A user can only report the same content once.
- `visar_barn` on a photo hides the photo immediately.

### Moderator interface and audit log

`/moderering` has a shared queue (`GET /api/moderation/queue`) sorted by risk: reports about children first, then photos with faces, new places, corrections and other reports. `/moderering/foton` is still available, and `/moderering/logg` shows the audit log (`GET /api/moderation/actions`). A decision (`POST /api/moderation/{type}/{id}/decision`) requires a reason of at least 10 characters. Each decision is written to `moderation_actions` and closes related reports with a `statement_of_reasons`. All moderation endpoints require the moderator or admin role. Regular users get `403` and anonymous visitors `401`.

### Notifications

When content is removed, rejected or hidden (including automatically), or when someone is suspended, the owner gets an in-app notification at **/notiser**, with an unread badge in the account menu. The notification contains the statement of reasons and information on how to appeal (DSA Art. 17). An email is also sent through the regular email service. If the email fails, the decision still stands and the error is logged. Notifications, reports, submitted places and corrections are included in the GDPR export. When an account is deleted, its notifications are removed and its reports are anonymised.

### Demo data

```sh
dotnet run --project src/Lekplatskartan.Importer -- seed-demo-community
```

This adds a few pending places, a correction and an open report to the local database, so that the moderator queue has content.

## PWA, accessibility and performance

- **PWA (vite-plugin-pwa).** The app has a Swedish manifest, 192 and 512 px icons, a maskable icon, and an “Installera appen” button when the browser offers installation. The app shell is precached. Offline navigation falls back to `index.html` outside `/api`, `/media`, and the sitemaps. The offline banner says “Du är offline – visar sparade platser”. An available update prompts “Ny version finns – Uppdatera”. The service worker caches only eligible GET requests and CSP uses `worker-src 'self'`.
- **Offline storage.** Favorites, place details, and place pages use Workbox NetworkFirst. After three seconds on a slow connection, these routes can serve a cached response so saved places open promptly. Cached favorites and place details stay readable offline for up to 30 days, as configured by `ExpirationPlugin`’s `maxAgeSeconds`. Signing out or switching accounts deletes the previous account’s favorites cache entry. Recently viewed places (“Senast visade”, `lekplatskartan:recent-places`) and the Lekplatsrunda (`lekplatskartan:round`) are stored in `localStorage` per browser. Signing out, deleting the account, an expired session, or signing directly into another account removes both entries, and open screens clear them without a reload. Anonymous visitors, and a first sign-in when no account was remembered before, keep their entries.
- **Performance.** Routes load on demand, so the lazy-loaded moderation and account views become separate chunks. Vendor code is grouped with Rolldown `build.rolldownOptions.output.codeSplitting.groups` in `web/vite.config.ts`: `react` holds React, React DOM, React Router, and scheduler; `query-i18n` holds TanStack Query, i18next, and react-i18next; and the `maplibre` chunk holds MapLibre GL JS, react-map-gl, PMTiles, and the Protomaps packages. The `maplibre` chunk is only loaded together with the lazy map view. JavaScript loaded from the HTML fell from 1,678.67 kB (478.49 kB gzip) to 381.64 kB (122.45 kB gzip). MapLibre loads separately (1,197.55 kB, 330.59 kB gzip).
- **Dark mode.** Theme switching can load the dark style while a slow light-style request is still pending, so dark map tiles appear on desktop and mobile.
- **Search, error pages, and empty states.** The top-bar search is enabled online and finds places by name or town via `GET /api/places/search`. The app uses the glass design for its 404 and 500 pages, including the error boundary. Unknown places return HTTP 404. Search, filters, favorites, the moderation queue, and notifications have empty states.
- **Lekplatsrunda (`/runda`).** Select places from a place card or the favorites list, reorder them, and open a walking route in Google Maps. The direct link (`https://www.google.com/maps/dir/?api=1`) supports up to 9 waypoints and 11 stops total.
- **Accessibility checks.** Playwright runs axe on the map, place page, add-place form, moderation queue, and login page in light and dark mode on desktop and mobile. Serious and critical violations fail the tests. Filter chip text and borders have contrast against the fill of at least 5.77:1 in light mode and 7.53:1 in dark mode. Playwright also checks that a viewed favorite can open offline and that previous accounts’ favorites are removed after sign-out or an account switch.
- **Mobile Lighthouse CI.** `web/lighthouserc.json` measures `/`, a place page, and `/logga-in` three times each. Accessibility must reach 0.95 on all three pages, and login performance must reach 0.90. The map and place page use software WebGL (SwiftShader) in headless Chrome and warn when performance falls below 0.90. Local performance scores were 0.64 for the map and place page and 0.96 for login. All three scored 1.00 for accessibility. Playwright checks the manifest, icons, and active service worker for installability because Lighthouse 12 removed its PWA category. [Before and after measurements](docs/plan.md#pr-7--pwa-tillgänglighet-prestanda-polering-ca-34-kvällar-)

## SEO

Places have the URL `/lekplats/{kommun-slug}/{plats-slug}` and municipality pages have the URL `/lekplatser/{kommun-slug}`. When the API serves the built web app, the home page, place pages and municipality pages get their own title, description, canonical, Open Graph, Twitter metadata and JSON-LD. Unknown place and municipality pages respond with HTTP 404 and `noindex`. During development with Vite, the page title is updated in the browser.

Set the public address in `Site:BaseUrl` or the environment variable `Site__BaseUrl`, for example `https://lekplatskartan.example`. The default is `http://localhost:8080`. `/sitemap.xml` lists the home page, municipalities and active places. When the list exceeds 50,000 URLs, it links to sub-sitemaps. `/robots.txt` links to the sitemap and excludes API and account pages.

## Project structure

```text
Lekplatskartan.slnx
src/
  Lekplatskartan.Domain/       Place model
  Lekplatskartan.Api/          API, accounts, community, moderation, photos, SEO and migrations
  Lekplatskartan.Importer/     OSM and CSV import, demo data, statistics and ODbL export
tests/
  Lekplatskartan.Api.Tests/    API, model and PostGIS tests
  Lekplatskartan.E2E.Host/     Test host that simulates Google in browser tests
  fixtures/                    OSM, CSV and image fixtures
web/                           React app
  src/styles/                  Tokens, layout, glass and components
  src/map, accounts, community, photos
  e2e/                         Playwright
models/                        YuNet model for face detection
docs/                          Project plan, decisions and screenshots
.github/                       CI, CodeQL, Dependabot and PR template
Dockerfile
docker-compose.yml
```

## Milestones

- [x] PR 1 · Skeleton, CI and map
- [x] PR 2 · Data import and geo API
- [x] PR 3 · Accounts, roles and favourites
- [x] PR 4 · Tags, ratings, reviews and SEO pages
- [x] PR 5 · Photos
- [x] PR 6 · New places, corrections, reports and moderation
- [x] PR 7 · PWA, accessibility and performance
- [ ] PR 8 · Deployment groundwork and production launch

## Contributing

Keep each PR to one milestone and describe what you verified in the PR template. Alexander Karlsson authors and creates the project's commits.

## License

The code is released under the [MIT License](LICENSE). Map and playground data from OpenStreetMap is © OpenStreetMap contributors and available under the [Open Database License](https://www.openstreetmap.org/copyright). The basemap is served by [OpenFreeMap](https://openfreemap.org).
