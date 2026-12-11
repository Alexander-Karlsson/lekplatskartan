# Lekplatskartan

Lekplatskartan är en svensk karta för föräldrar som vill hitta en lekplats som passar barnets ålder och dagens behov. Med taggar, betyg och erfarenheter från andra besökare ska det bli lättare att hitta till exempel en inhägnad lekplats med skugga eller en plats som passar en tvååring.

**Status · PR 2 av 8 klar.** Importera lekplatser till PostGIS och utforska dem på kartan. Startvyn visar Trollhättan och Vänersborg.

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
    Import["Import från OSM och kommuner"] --> DB
    API -.-> Features["Konton, betyg, taggar och foton (kommer)"]
```

I Compose serverar API-containern webbappen från `wwwroot`. Under utveckling skickar Vite vidare `/api` och `/health` till API:t på port 5080.

## Datakällor och licenser

Lekplatsdata kommer från OpenStreetMap (ODbL) och kommunala öppna data med dokumenterad licens för varje källa. Kartan och platskortet visar **© OpenStreetMap contributors**. Projektkoden har [MIT-licens](LICENSE).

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

PostGIS-testerna använder Testcontainers i CI. Sätt `LEKPLATSKARTAN_TEST_POSTGRES` till en anslutningssträng för att köra mot en befintlig PostGIS-server. Testrollen behöver kunna skapa testdatabaser och aktivera PostGIS. Varje testklass skapar och tar bort sin egen databas. Lokalt hoppas integrationstesterna över när både Docker och anslutningssträngen saknas. Med `CI=true` leder en saknad testdatabas till ett testfel. Den lokala EF CLI-versionen installeras med `dotnet tool restore`.

## Importera lekplatser

Hämta [Sverige-extraktet från Geofabrik](https://download.geofabrik.de/europe/sweden-latest.osm.pbf), cirka 1 GB med dagliga uppdateringar. Appen läser från PostGIS. Använd aldrig publika Overpass som backend. [Geofabrik Sverige](https://download.geofabrik.de/europe/sweden.html) · [Overpass-policy](https://dev.overpass-api.de/overpass-doc/en/preface/commons.html)

```sh
mkdir -p data/raw
curl --fail --location https://download.geofabrik.de/europe/sweden-latest.osm.pbf -o data/raw/sweden-latest.osm.pbf

# Vänersborg (1487) och Trollhättan (1488)
dotnet run -c Release --project src/Lekplatskartan.Importer -- osm \
  --file data/raw/sweden-latest.osm.pbf --municipalities 1487,1488

# Hela Sverige
dotnet run -c Release --project src/Lekplatskartan.Importer -- osm \
  --file data/raw/sweden-latest.osm.pbf

dotnet run -c Release --project src/Lekplatskartan.Importer -- stats
```

Importören läser PBF och OSM XML och kör migrationerna före dataskrivning. Anslutningen väljs via `--connection` eller `ConnectionStrings__Default`. Standard är lokal PostgreSQL på port 5432, databas och användare `lekplatskartan` samt lösenord `lekplatskartan-dev`. Lägg till `--dry-run` för att läsa och validera OSM-filen utan databasanslutning.

Med `osmium` kan du välja ut lekplatser, kommungränser och deras refererade objekt i förväg. Använd samma taggmappning som importören vid omkörning. En fil som utelämnar en taggtyp kan dölja tidigare importerade platser av den typen.

```sh
osmium tags-filter data/raw/sweden-latest.osm.pbf \
  nwr/leisure=playground,indoor_play,splash_pad nwr/playground=indoor,splash_pad \
  nwr/amenity=splash_pad r/boundary=administrative -o data/raw/filtered.osm.pbf
```

- `leisure=playground` ger lekplats. `leisure=indoor_play` eller `playground=indoor` ger innelek. En uttrycklig `splash_pad`-tagg på `playground`, `leisure` eller `amenity` ger plaskdamm. En vattenpark behöver en sådan uttrycklig tagg för att bli plaskdamm.
- `access=private` och `access=no` hoppas över. Attribut hämtas från lekplatsobjektets egna taggar. Utrustning som kartlagts som separata barnobjekt ligger utanför importen.
- Kommungränser byggs från administrativa OSM-relationer med `admin_level=7` och `ref:scb`. Koder kan även läsas från `ref:se:kommun` och `ref:se:scb`. En punkt i ytan representerar platsen. För multipolygoner sparas den största delpolygonen i `places.area`. Kommungränser sparas som multipolygoner med OSM-referens och importtid. Platser utan matchande gräns får tom kommunkod vid nationell import.
- OSM-objekt identifieras med källan och stabil referens, till exempel `osm:way/123`. En omkörning uppdaterar ändrade uppgifter och döljer tidigare platser som saknas i det importerade kommunurvalet. `import_runs` sparar räknare, urval, tider och SHA-256. Kör med ett komplett utdrag för det valda området.

### Kommunala CSV-filer

Använd den nationella [specifikationen Lekplatser](https://www.dataportal.se/sv/specifications/lekplatser/1.0). Importören läser obligatoriska uppgifter per kolumnnamn enligt [Internetstiftelsens guide](https://internetstiftelsen.se/dataverkstaden/datamangder/lekplats/). Den stöder `organisationsnummer`, `id`, `namn`, `typ`, `latitud` och `longitud`, även med kortformerna `lat` och `lon`. Rubriker är skiftlägesokänsliga och övriga ifyllda kolumner sparas som källuppgifter. Komma, semikolon och decimalkomma stöds. Koordinaterna ska vara i WGS84.

Kontrollera licensen på den faktiska distributionen och ange `CC0` eller `CC-BY-4.0` och den attribution som källan anger. Exempel för Malmö när en CC0-licens har bekräftats:

```sh
dotnet run -c Release --project src/Lekplatskartan.Importer -- municipal \
  --file data/raw/malmo-lekplatser.csv --source-key malmo --license CC0 \
  --attribution "Malmö stad" --municipality-code 1280
```

Om kommunkoden utelämnas används de importerade OSM-gränserna. En aktiv OSM-plats av samma typ inom 40 meter får kommunens uppgifter som en egen källa. OSM-platsens position, namn och uppgifter behåller sin proveniens. För tester finns helt fiktiva filer i `tests/fixtures/`. Använd exempelvis `--file tests/fixtures/lekplatser-sample.csv --source-key fictional --license CC0 --attribution "Fiktiva testdata" --municipality-code 1488`.

### ODbL-export

```sh
dotnet run -c Release --project src/Lekplatskartan.Importer -- export-odbl \
  --output data/raw/lekplatser-odbl.geojson
```

GeoJSON-exporten innehåller aktiva OSM-platser, deras OSM-uppgifter och ODbL- och attributionsmetadata. Kärnuppgifterna i `places` har källreferens, licens och attribution. Importerade attribut ligger i `place_source_facts` och kommundata behåller sin källnyckel, referens, licens och attribution även när den länkats till en OSM-plats. Framtida communitydata får egna tabeller. [OSMF:s riktlinje för kollektiva databaser](https://osmfoundation.org/wiki/Licence/Community_Guidelines/Collective_Database_Guideline_Guideline)

### Geo-API

```sh
curl 'http://localhost:5080/api/places?bbox=12.1,58.2,12.5,58.46&kinds=playground,indoor_play&facts=wheelchair,lit&limit=2000'
curl 'http://localhost:5080/api/places/nearby?lat=58.31&lon=12.22&radius=1500&limit=50'
curl 'http://localhost:5080/api/places/<id-eller-slug>'
curl 'http://localhost:5080/api/municipalities'
```

Kartvyn returnerar en GeoJSON FeatureCollection med högst 2 000 punkter i ordningen longitud, latitud. `truncated` anger att fler platser matchar. `zoom` accepteras och MapLibre klustrar punkterna i klienten. Källfiltren kräver `yes` i OSM för varje vald nyckel. Nära mig stöder samma filter och returnerar högst 50 platser sorterade på avstånd i meter inom en radie på högst 25 km. Platsdetaljer innehåller källgrupper, proveniens och en länk för vägbeskrivning. Kommunlistan visar antal aktiva platser per importerad kommun.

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
  Lekplatskartan.Importer/   OSM- och CSV-import, statistik och ODbL-export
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
- [x] PR 2 · Dataimport och geo-API
- [ ] PR 3 · Konton, roller och favoriter
- [ ] PR 4 · Taggar, betyg, recensioner och SEO-sidor
- [ ] PR 5 · Foton
- [ ] PR 6 · Nya platser, rättelser, rapporter och moderering
- [ ] PR 7 · PWA, tillgänglighet och prestanda
- [ ] PR 8 · Drift, observabilitet, lansering och eventuella Google-tillägg

## Bidra

Håll varje PR till en milstolpe och beskriv vad du verifierat i PR-mallen. Alexander Karlsson författar och skapar projektets commits.
