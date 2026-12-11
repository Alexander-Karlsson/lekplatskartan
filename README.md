# Lekplatskartan

Lekplatskartan är en svensk karta för föräldrar som vill hitta en lekplats som passar barnets ålder och dagens behov. Med taggar, betyg och erfarenheter från andra besökare ska det bli lättare att hitta till exempel en inhägnad lekplats med skugga eller en plats som passar en tvååring.

**Status · PR 1 av 8 klar.** Kartan öppnas över Trollhättan och Vänersborg. Platslistan är tom tills dataimporten kommer i PR 2.

## Skärmdumpar

| Skrivbord | Mobil |
|---|---|
| ![Karta på skrivbord](docs/screenshots/karta-desktop.png) | <img src="docs/screenshots/karta-mobil.png" width="260" alt="Karta på mobil"> |

## Teknik

| Del | Teknik | Varför |
| --- | --- | --- |
| API | .NET 10 och ASP.NET Core minimal API | Ett litet API som också serverar webbappen i Compose. |
| Geodata | PostgreSQL 17, PostGIS, EF Core, Npgsql och NetTopologySuite | Geografiska typer och index gör det möjligt att söka på avstånd i meter. |
| Webb | React 19, TypeScript och Vite | Typkontroll och snabb återkoppling under utveckling. |
| Webbens grund | React Router, TanStack Query och i18next | Routing, serverstatus och svensk text har egna ingångar inför fler vyer. |
| Karta | MapLibre GL JS, OpenFreeMap och Protomaps PMTiles | Vektorkarta med valbar källa och en nyckelfri start för utvecklare. |
| Test och CI | xUnit, Testcontainers, Vitest, Testing Library och GitHub Actions | Snabba lokala tester och verifiering av den riktiga PostGIS-miljön i CI. |

## Arkitektur

```mermaid
flowchart LR
    SPA["React-app med MapLibre"] -->|"HTTP /api och /health"| API["ASP.NET Core"]
    API --> DB[("PostgreSQL + PostGIS")]
    SPA -->|"Baskarta"| Tiles["OpenFreeMap eller Protomaps PMTiles"]
    Import["Import från OSM och kommuner (kommer)"] -.-> DB
    API -.-> Features["Konton, betyg, taggar och foton (kommer)"]
```

I Compose serverar API-containern webbappen från `wwwroot`. Under utveckling skickar Vite vidare `/api` och `/health` till API:t på port 5080.

## Datakällor och licenser

Lekplatsdata ska komma från OpenStreetMap (ODbL) och kommunala öppna data med dokumenterad licens för varje källa. Kartan visar länken **© OpenStreetMap contributors**. Projektplanen föreskriver proveniens per plats och en ODbL-export av den OSM-härledda datamängden. Projektkoden har [MIT-licens](LICENSE).

Projektet avstår från Google Places som datakälla eftersom villkoren för lagring och användning som kartkatalog enligt projektets utredning är oförenliga med en beständig lekplatsdatabas. Se [beslutet om Google Places](docs/google-places-decision.md) och [projektplanen](docs/plan.md).

## Kör lokalt

### Hela appen med Docker Compose

```sh
docker compose up --build
```

Öppna [localhost:8080](http://localhost:8080). Compose väntar tills PostGIS är tillgängligt. API:t tillämpar sedan migrationerna genom `Database__MigrateOnStartup=true`.

### API och Vite lokalt med PostGIS i Docker

Installera .NET 10 SDK och Node 24. Om SDK:n ligger i `~/.dotnet`, lägg den på din sökväg.

```sh
export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT="$HOME/.dotnet"
docker compose up -d db
dotnet run --project src/Lekplatskartan.Api
```

Kör i en annan terminal och öppna [localhost:5173](http://localhost:5173).

```sh
cd web
npm ci
npm run dev
```

API:t använder den lokala Compose-databasen som standard i Development. Sätt `ConnectionStrings__Default` för att välja en annan databas. `GET /health` svarar även om databasen är nere. `GET /health/ready` kräver databasanslutning. I Development finns även OpenAPI-dokumentet på [localhost:5080/openapi/v1.json](http://localhost:5080/openapi/v1.json). Utvecklingsmigrationerna körs i bakgrunden och försöker igen när databasen tillfälligt är otillgänglig. Sätt `Database__MigrateOnStartup=false` för att stänga av dem.

### Tester och byggkontroller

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

PostGIS-testet startar en egen databas via Testcontainers och kräver en tillgänglig Docker-daemon. Lokalt hoppas testet över när Docker är otillgängligt. Med `CI=true` leder otillgänglig Docker till ett testfel. Den lokala EF CLI-versionen installeras med `dotnet tool restore`.

## Kartstil

OpenFreeMap Liberty är standard eftersom den kan användas direkt i utveckling utan API-nyckel eller egen tile-server. För produktion planeras ett svenskt PMTiles-arkiv på Cloudflare R2 med CDN, vilket ger kontroll över kartutsnittet och distributionen. PMTiles-läget använder Protomaps ljusa stil och dess värdbaserade ikoner och typsnitt. [Projektplanen, avsnitt 2.4](docs/plan.md#24-kartrendering-och-tiles) · [Protomaps dokumentation](https://docs.protomaps.com/basemaps/maplibre)

Kopiera `web/.env.example` till `web/.env.local` för lokal konfiguration.

| Variabel | Effekt |
| --- | --- |
| `VITE_MAP_STYLE_URL` | URL till ett MapLibre-stildokument. Standard är `https://tiles.openfreemap.org/styles/liberty`. |
| `VITE_PMTILES_URL` | HTTPS-adress till ett PMTiles-arkiv med Protomaps lager. Har företräde framför stil-URL:en. Värden behöver stöd för HTTP Range och CORS. |

Värdena läses när Vite startas eller när webbappen byggs. För Compose sätter du variablerna i terminalen eller i en `.env` vid reporoten och bygger om med `docker compose up --build`.

## Projektstruktur

```text
Lekplatskartan.slnx
src/
  Lekplatskartan.Domain/     Platsmodell
  Lekplatskartan.Api/        API, PostGIS-mappning och migrationer
tests/
  Lekplatskartan.Api.Tests/  API-, modell- och PostGIS-tester
web/                         React-app, kartkomponent och webbtester
docs/                        Projektplan och beslut
.github/                     CI, CodeQL, Dependabot och PR-mall
Dockerfile
docker-compose.yml
```

## Milstolpar

- [x] PR 1 · Skelett, CI och karta
- [ ] PR 2 · Dataimport och geo-API
- [ ] PR 3 · Konton, roller och favoriter
- [ ] PR 4 · Taggar, betyg, recensioner och SEO-sidor
- [ ] PR 5 · Foton
- [ ] PR 6 · Nya platser, rättelser, rapporter och moderering
- [ ] PR 7 · PWA, tillgänglighet och prestanda
- [ ] PR 8 · Drift, observabilitet, lansering och eventuella Google-tillägg

## Bidra

Håll varje PR till en milstolpe och beskriv vad du verifierat i PR-mallen. Alexander Karlsson författar och skapar projektets commits.
