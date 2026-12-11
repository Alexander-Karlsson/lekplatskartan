# Lekplatskartan

Lekplatskartan är en svensk karta för föräldrar som vill hitta en lekplats som passar barnets ålder och dagens behov. Med taggar, betyg och erfarenheter från andra besökare ska det bli lättare att hitta till exempel en inhägnad lekplats med skugga eller en plats som passar en tvååring.

**Status · PR 3 av 8 klar.** Utforska lekplatser i Trollhättan och Vänersborg, skapa konto och spara favoriter.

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

I Compose serverar API-containern webbappen från `wwwroot`. Under utveckling skickar Vite vidare `/api`, `/media`, `/health` och Googles callback `/signin-google` till API:t på port 5080.

## Datakällor och licenser

Lekplatsdata kommer från OpenStreetMap (ODbL) och kommunala öppna data med dokumenterad licens för varje källa. Kartan och platskortet visar **© OpenStreetMap contributors**. Projektkoden har [MIT-licens](LICENSE).

Projektet avstår från Google Places som datakälla eftersom villkoren för lagring och användning som kartkatalog enligt projektets utredning är oförenliga med en beständig lekplatsdatabas. Se [beslutet om Google Places](docs/google-places-decision.md) och [projektplanen](docs/plan.md).

## Kör lokalt

### Hela appen med Docker Compose

```sh
docker compose up --build
```

Öppna [localhost:8080](http://localhost:8080). Compose väntar tills PostGIS är tillgängligt. API:t väntar också på att engångstjänsten `storage-init` har skapat fotobucketerna och tillämpar sedan migrationerna genom `Database__MigrateOnStartup=true`.

Docker-imagen skapar `/app/App_Data/mail` och `/app/App_Data/uploads` med appanvändaren (`$APP_UID`) som ägare. Compose monterar den namngivna volymen `app-data` på `/app/App_Data`. Sökvägarna kan ändras med `Email__PickupDirectory` och `Storage__FileSystem__Root`. Om bekräftelsemejlet vid registrering misslyckas rullas kontot och dess roll tillbaka. Registreringen svarar med HTTP 503 och användaren kan försöka igen med samma adress.

Databastjänsten `db` har `platform: linux/amd64` eftersom avbilden `postgis/postgis:17-3.5` saknar arm64-variant. På Mac med Apple Silicon körs den därför via emulering (Rosetta i Docker Desktop).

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

## Konton och inloggning

Skapa konto med e-post och lösenord, bekräfta adressen och logga in. Inloggningssidan har även återställning av lösenord och Google-inloggning när Google är konfigurerat. Båda registreringsflödena kräver godkända villkor och en bekräftelse på att användaren fyllt 18 år. Från en inloggad profil går det att koppla ett Google-konto med samma bekräftade e-postadress. Den som bara använder Google behöver inte något lösenord för Lekplatskartan.

- `user` tilldelas nya konton och kan använda profil och favoriter.
- `moderator` och `admin` kommer åt `GET /api/moderation/ping`. `admin` kan dessutom lista konton via `GET /api/admin/users?page=1&pageSize=25` och ändra roller med `PUT /api/admin/users/{id}/roles`.
- Lägg till administratörers e-postadresser i konfigurationsarrayen `Auth:AdminEmails`. Vid lyckad inloggning får matchande, e-postbekräftade konton rollen `admin`. Vid registrering med Google sker tilldelningen direkt efter att kontot skapats. För att återkalla rollen, ta först bort adressen ur konfigurationen och ändra sedan kontots roller via admin-API:t.

```sh
dotnet user-secrets set "Auth:AdminEmails:0" "admin@example.test" --project src/Lekplatskartan.Api
```

Miljövariabeln för första adressen är `Auth__AdminEmails__0`. Google och SMTP konfigureras med .NET User Secrets lokalt och via driftmiljöns hemligheter i produktion.

### E-post och HTTPS

Utvecklingsmejl sparas som JSON i `src/Lekplatskartan.Api/App_Data/mail` när API:t startas med projektet som arbetskatalog. Länken loggas också lokalt. Sätt `Email:PickupDirectory` eller `Email__PickupDirectory` för en annan katalog. Rensa lokala testmejl efter användning. E-postbekräftelse är aktiverad som standard. `Auth:RequireConfirmedEmail=false` kan bara användas i Development eller E2E, och admin-bootstrap kräver fortfarande en bekräftad adress.

I produktion används SMTP med STARTTLS. Konfigurera `Email:Smtp:Host`, `Port` (standard 587), `From`, `User` och `Password`. Sätt `Auth:PublicOrigin` till den publika HTTPS-origin som ska användas i bekräftelse- och återställningslänkar. Dela och beständiggör ASP.NET Cores Data Protection-nycklar vid flera repliker eller omstarter för att behålla cookies och utestående länkar.

### Säkerhet och personuppgifter

- Sessionscookien `__Host-lekplatskartan` är `HttpOnly`, `Secure` och `SameSite=Lax`, med glidande 14 dagars giltighet. Den lokala HTTP-profilen och Compose sätter uttryckligen `Auth:AllowHttp=true` och använder `lekplatskartan` med `SecurePolicy=SameAsRequest`.
- Webbappen hämtar en token från `GET /api/auth/csrf` och skickar den som `X-XSRF-TOKEN` för varje muterande API-anrop. API:t svarar med 401 vid utebliven inloggning, 403 vid otillräcklig behörighet och 400 vid ogiltig token för ett anrop som har passerat behörighetskontrollen.
- Identity lagrar lösenord som PBKDF2-hashar. Fem misslyckade lösenordsförsök låser kontot i 15 minuter. Anrop begränsas per klient-IP till 10 känsliga kontoanrop och 600 API-anrop per minut. Den strikta IP-gränsen gäller även om samma klient byter e-postadress. Justera med `RateLimits:AuthPerMinute` och `RateLimits:ApiPerMinute`. Svar vid uppnådd gräns är 429 med `Retry-After`.
- Content Security Policy tillåter skript från samma origin, blockerar inramning och tillåter MapLibres worker från samma origin eller `blob:`. Kartbiblioteket använder inline-stilar för kartans layout och kontroller, så `style-src` inkluderar `'unsafe-inline'`. CSP tillåter OpenFreeMap och Protomaps kartresurser. Lägg till exakta HTTPS-origins i `Map:CspOrigins` vid annan tile-, stil- eller PMTiles-värd.
- Profilsidan exporterar kontouppgifter, roller, kopplade inloggningar, favoriter och tidsstämplar i JSON. Radering tar bort kontot och dess kopplingar i databasen och avslutar sessionen. `/integritet` och `/villkor` är svenska utkast. Kontaktuppgifter, personuppgiftsbiträden och lagringstider ska fastställas före lansering. [IMY om rättigheter](https://www.imy.se/privatperson/dataskydd/dina-rattigheter/)

### Skapa Google OAuth-klient

1. Öppna Google Cloud Console och skapa eller välj projektet för Lekplatskartan.
2. Öppna **APIs & Services → OAuth consent screen** eller **Google Auth Platform**. Under **Branding**, ange appnamnet **Lekplatskartan** samt supportadress och kontaktadress. Välj **External** under **Audience** och lägg till de Google-konton som ska testa medan appen har status **Testing**. Använd bara `openid`, e-post och profil under **Data Access**. [Googles konfigurationsguide](https://developers.google.com/identity/oauth2/web/guides/get-google-api-clientid)
3. Under **Clients** väljer du **Create client → Web application**. Lägg till `http://localhost:5173`, `http://localhost:5080` och senare `https://<production-domain>` under **Authorized JavaScript origins**.
4. Lägg till exakt följande under **Authorized redirect URIs**. Port 5173 går via Vites proxy till API:t. [Googles guide för webbserverflödet](https://developers.google.com/identity/protocols/oauth2/web-server)

   - `http://localhost:5080/signin-google`
   - `http://localhost:5173/signin-google`
   - `https://<production-domain>/signin-google` när produktionsdomänen finns

5. Kopiera klient-ID och klienthemlighet till API-projektets User Secrets och starta om API:t. Båda krävs för att knappen **Fortsätt med Google** ska aktiveras.

   ```sh
   dotnet user-secrets set "Authentication:Google:ClientId" "..." --project src/Lekplatskartan.Api
   dotnet user-secrets set "Authentication:Google:ClientSecret" "..." --project src/Lekplatskartan.Api
   ```

6. I produktion lägger du in båda som Fly-hemligheter. Ställ in `Proxy__UseFlyHeaders=true` för Flys rubriker och lägg in den betrodda proxyns IP-adress eller nät i `Proxy__KnownProxies__0` eller `Proxy__KnownNetworks__0`. Ange produktionsdomänen i `AllowedHosts` och se till att proxyn behåller den publika `Host`-rubriken. API:t behöver se det ursprungliga HTTPS-schemat för att skicka rätt OAuth-callback till Google. Kontrollera `redirect_uri` i webbläsaren efter driftsättning. [Microsofts guide för betrodda proxyservrar](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0)

   ```sh
   fly secrets set Authentication__Google__ClientId="..." Authentication__Google__ClientSecret="..."
   ```

### Webbläsartester för konton och foton

Kör från reporoten. Kommandona nedan använder en separat lokal testdatabas. Importen från OSM-fixturen kör migrationerna först.

```sh
timeout 30 createdb -h localhost -U lekplatskartan lekplatskartan_e2e
export ConnectionStrings__Default='Host=localhost;Port=5432;Database=lekplatskartan_e2e;Username=lekplatskartan;Password=lekplatskartan-dev'
export ASPNETCORE_ENVIRONMENT=E2E Auth__AllowHttp=true Auth__RequireConfirmedEmail=true RateLimits__AuthPerMinute=100
export Auth__AdminEmails__0="foto-admin-$(timeout 5 date +%s)@example.test"
export Email__PickupDirectory="$(timeout 10 mktemp -d)"
export Storage__FileSystem__Root="$(timeout 10 mktemp -d)"
timeout 300 dotnet build -c Release
timeout 120 dotnet run -c Release --no-build --project src/Lekplatskartan.Importer -- osm --file tests/fixtures/pilot-sample.osm
timeout 120 npm --prefix web ci
timeout 120 npm --prefix web run build
timeout 120 npm --prefix web exec -- playwright install chromium

nohup timeout 300 dotnet src/Lekplatskartan.Api/bin/Release/net10.0/Lekplatskartan.Api.dll --urls http://localhost:5080 --webroot "$PWD/web/dist" > /tmp/lekplatskartan-e2e-api.log 2>&1 &
api_pid=$!
nohup timeout 300 dotnet tests/Lekplatskartan.E2E.Host/bin/Release/net10.0/Lekplatskartan.E2E.Host.dll "$PWD/web/dist" > /tmp/lekplatskartan-e2e-google.log 2>&1 &
google_api_pid=$!
trap 'kill "$api_pid" "$google_api_pid" 2>/dev/null || true' EXIT
timeout 45 curl --retry 30 --retry-connrefused --retry-delay 1 --fail http://localhost:5080/health/ready
timeout 45 curl --retry 30 --retry-connrefused --retry-delay 1 --fail http://localhost:5081/health/ready
timeout 240 npm --prefix web run test:e2e
kill "$api_pid" "$google_api_pid"
```

E-postflödet använder bekräftelselänken från testkatalogen. Testvärden på port 5081 kör samma API och simulerar Googles HTTP-svar i testmiljön. Playwright går igenom Googles inloggningsknapp, callback, registrering och förnyad inloggning. Ett test med ett riktigt Google-konto kräver en OAuth-klient från stegen ovan.

## Taggar, betyg och recensioner

Kartans filter kan kombineras, till exempel `tags=fenced,toilet,shade,swings,age_0_2&minRating=4`. En plats måste matcha varje vald tagg. En bekräftad användartagg eller en tydlig OSM-uppgift kan ge en träff. Platskortet visar uppgifterna på varsin rad, **Enligt OSM** och **Enligt användare**.

Varje konto har högst en röst per tagg och plats och en recension per plats. Konsensus blir **ja** när minst två röstar ja och ja-rösterna utgör minst 70 procent av alla ja- och nej-röster. Samma regel gäller för **nej**. Konsensus blir blandad när det finns röster och ingen sida når gränsen. Utan röster saknas konsensus. I ”7 av 8 bekräftar” räknas bara ja- och nej-röster in i nämnaren. Betyget beräknas från publicerade recensioner.

Sammanställningen uppdateras i samma transaktion som rösten eller recensionen. Ett bakgrundsjobb räknar om den var tionde minut. Intervallet styrs med `Aggregation__IntervalMinutes`. Kör importörens `aggregate` för en manuell omräkning.

Kör följande mot den lokala utvecklingsdatabasen efter pilotimporten. Kommandot kör eventuella migrationer och lägger till bidrag från fiktiva demokonton på upp till 16 pilotplatser.

```sh
dotnet run --project src/Lekplatskartan.Importer -- seed-demo --users 8
```

## Foton

Inloggade användare godkänner fotovillkoren innan de väljer en bild. Uppladdningslänken är bunden till användaren, platsen, filtypen och storleken och gäller i tio minuter som standard. Originalet laddas upp till karantän. Uppladdningsanropen är begränsade per konto och API-anrop som ändrar data skyddas med antiforgery.

Arbetaren kontrollerar MIME-typ, filsignatur, storlek och pixelantal. Den accepterar stillbilder i JPEG, PNG och WebP. SkiaSharp (MIT) använder EXIF för att rätta orienteringen och kodar om pixlarna till WebP utan metadata. Galleriet använder bredder på upp till 320, 800 och 1600 px, beräknade efter längsta sidan, och visar en blurhash medan bilden laddas. Den inbyggda Linux-varianten `SkiaSharp.NativeAssets.Linux.NoDependencies` används i Docker.

Bearbetningen körs av en `BackgroundService` via `IPhotoProcessor`. PostgreSQL låser ett jobb åt gången per arbetare med `FOR UPDATE SKIP LOCKED`. Tillfälliga fel sparas med antal försök och senaste fel och kan provas igen. Det ger en färre driftberoende tjänst och dashboard. Hangfire planeras för PR 8 och kan återanvända samma processor. Ett separat jobb städar karantänen. Originalet tas bort direkt när bearbetningen slutförts. Kvarvarande original tas bort inom den inställda lagringstiden (högst 24 timmar vid tillgänglig lagring och arbetare). Misslyckade borttagningar av bearbetade filer köas för nya försök.

### Ansiktskontroll och granskning

YuNet körs lokalt med Microsoft.ML.OnnxRuntime (MIT). Modellen `face_detection_yunet_2023mar.onnx` finns i `models/` tillsammans med sin MIT-licens. SHA-256 är `8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4`. Testet använder en beskuren bild av NASA:s Eileen Collins från public domain och en genererad bild utan människor. [OpenCV Zoos YuNet-modell och licens](https://github.com/opencv/opencv_zoo/tree/main/models/face_detection_yunet), [testbildens ursprung](tests/fixtures/face-eileen-collins.md)

- `Review` skickar träffar till manuell granskning. `Blur` gör upptäckta ansikten oskarpa med marginal före eventuell publicering och sparar träffen i metadata.
- Minst tre godkända foton krävs som standard för automatisk publicering. Nya användare och foton med okänt detektionsresultat behöver godkännas manuellt. Det inkluderar fall där modellfilen saknas.
- Moderatorer och administratörer har fotogranskning på `/moderering/foton`. Förhandsvisningen kräver behörighet. En anmälan om barn döljer fotot direkt och visar det i kön för dolda foton. Den som laddat upp bilden ser status för sina egna foton och kan ta bort dem i profilen.
- Kontoexport inkluderar fotonas metadata. Vid kontoradering tas foton, uppladdningar och tillhörande filer bort.

| Inställning | Standard / värden |
| --- | --- |
| `Photos:MaxBytes` | `10485760` (10 MB) |
| `Photos:MaxPixels` | `40000000` |
| `Photos:UploadMinutes` | `10` |
| `Photos:RetentionHours` | `24`, kan sänkas |
| `Photos:TrustedApprovals` | `3` |
| `Photos:FacePolicy` | `Review` eller `Blur` |
| `Photos:ModelPath` | Modellfilen som följer med bygget |
| `Photos:PollSeconds` | `2` |
| `RateLimits:PhotoUploadsPerMinute` | `30` |

### Fillagring och mediadomän

- **FileSystem** är standard i utveckling, tester och CI. `Storage:FileSystem:Root` väljer filkatalogen (standard `App_Data/uploads` från API:ts innehållsrot). PUT-länken går via API:t och använder en tidsbegränsad Data Protection-token. Filerna ligger i separata kataloger för karantän och publicerade bilder.
- **S3** använder AWSSDK.S3. Ställ in `Storage:Provider=S3`, `Storage:QuarantineBucket`, `Storage:PublicBucket`, `Storage:S3:ServiceUrl`, `Storage:S3:AccessKey`, `Storage:S3:SecretKey` och `Storage:S3:Region` (`auto` för R2, `us-east-1` i Compose). `Storage:S3:ForcePathStyle` är `true` som standard. `Storage:S3:UploadUrl` kan ange webbläsarens S3-adress om den skiljer sig från API:ts interna adress. I R2 används S3-API-domänen för signerade PUT-länkar. Sätt karantänbucketens CORS så att webbappens origin får använda `PUT` med `Content-Type` och `If-None-Match`. En R2-livscykelregel för prefixet `originals/` kan städa efter ett längre driftavbrott. [R2:s signerade URL:er](https://developers.cloudflare.com/r2/api/s3/presigned-urls/), [R2:s CORS-konfiguration](https://developers.cloudflare.com/r2/buckets/cors/)
- **Compose** använder SeaweedFS 4.57 som S3-gateway med bilder för Linux amd64 och arm64. MinIO Community distribueras som källkod och dess äldre bilder får inga uppdateringar. Engångstjänsten `storage-init` skapar `photo-quarantine` och `photo-public`. API:t ansluter via `http://storage:8333`, webbläsaren laddar upp via `http://localhost:8333`. Båda bucketerna är privata i Compose och API:t levererar godkända foton. [SeaweedFS](https://github.com/seaweedfs/seaweedfs/tree/4.57), [MinIO Community](https://github.com/minio/minio#install-from-source)
- **CDN** väljs med `Media:BaseUrl`. Standard är API:s `/media`. Sätt exempelvis `Media__BaseUrl=https://img.lekplatskartan.se` och koppla domänen till den separata publiceringsbucketen när R2 används. API:t lägger in media-origin i CSP:s `img-src` och S3-uppladdningsadressen i `connect-src`. Låt CDN respektera `Cache-Control: no-store` på bilderna så att en radering eller barnrapport får genomslag även via mediadomänen.

### Demofoton

Kör efter pilotimporten. Använd samma absoluta lagringssökväg eller S3-inställningar för importören och API:t.

```sh
export Storage__FileSystem__Root="$PWD/src/Lekplatskartan.Api/App_Data/uploads"
timeout 120 dotnet run -c Release --project src/Lekplatskartan.Importer -- seed-demo-photos
```

Importören genererar illustrationer av lekutrustning utan människor och släpper dem under CC0. De går genom bildbearbetningen och visas på upp till sex pilotplatser, inklusive Ravinen när den finns i databasen. Ett ytterligare foto lämnas i granskningskön. Kommandot kan köras igen utan att dubbletter skapas.

## Community och moderering

### Lägg till plats
Inloggade användare väljer **Lägg till plats** på kartan, sätter en nål (tryck på kartan, dra nålen, "Använd min position" eller skriv latitud/longitud med tangentbordet) och fyller i namn, typ, beskrivning och valfria taggar. `GET /api/places/duplicates?lat=&lon=` letar efter aktiva eller väntande platser inom **40 meter** (PostGIS `ST_DWithin` på `geography`). Finns det träffar visas en varning med länkar, och användaren måste kryssa i "Det är en ny plats". Servern gör samma kontroll vid `POST /api/places` och svarar `409` utan `confirmNotDuplicate=true`.

Platser från nya användare får status `pending` och syns inte på kartan, i sök eller i sitemap förrän en moderator har godkänt dem. Den som skickade platsen ser den under "Mina bidrag". Betrodda användare publiceras direkt men loggas och granskas i efterhand.

### ODbL-separation
Användarnas platser sparas i `places` med `source = user` och `source_license = user-contrib`, men skrivs aldrig till `place_source_facts`. Det användaren har skrivit (namn, typ, beskrivning, taggar) ligger i `place_submissions`. Rättelser ligger i `edit_suggestions` och ändrar aldrig importerade OSM-fakta. ODbL-exporten innehåller bara data från OSM.

### Rättelser
**Föreslå ändring** på platskortet (`POST /api/places/{id}/suggestions`). Ett godkänt förslag gör följande:
- `name`: byter visningsnamnet. Det importerade namnet sparas i `imported_name`.
- `wrong_location`: flyttar visningspositionen. Den importerade positionen sparas i `imported_location`.
- `closed`: sätter status `closed`.
- `duplicate`: sätter status `merged` och `merged_into_id`.
- `tag`: publiceras som en community-röst i `tag_votes`.
- `other`: hanteras manuellt.

Om tre oberoende betrodda användare lämnar samma förslag godkänns det automatiskt, och det loggas med systemet som aktör.

### Tillitsnivåer
En användare blir betrodd när kontot är minst `Community:TrustedAccountAgeDays` dagar gammalt (standard 7) och har tillräckligt många godkända bidrag (`Community:TrustedApprovals`, standard samma som för foton, 3). Varje rapport mot användaren som moderatorn håller med om drar av `Community:UpheldReportPenalty` (standard 2). En moderator kan stänga av en användare i 1–365 dagar (`banned_until`), och avstängda användare får `403` när de försöker skapa innehåll.

### Rapporter (DSA)
Alla rapporter går till tabellen `reports` (`target_type` review | photo | place | user) via `POST /api/reports`. Rapportknappar finns på recensioner, foton, platser och användare och använder samma tillgängliga dialog. Den publika sidan **/rapportera** ("Rapportera innehåll") är anmälningsmekanismen enligt DSA art. 16. Där kan även anonyma anmäla innehåll, med länk, beskrivning, valfri e-postadress och ett intygande om god tro. Sidan beskriver också kontaktpunkten och vad som händer sedan (svarsmål 24 h, motivering).

Automatiska regler:
- Rapporter från minst tre olika användare döljer innehållet tillfälligt och loggas i `moderation_actions` med systemet som aktör.
- En användare kan bara rapportera samma innehåll en gång.
- `visar_barn` på ett foto döljer fotot direkt.

### Moderatorgränssnitt och audit-logg
`/moderering` har en gemensam kö (`GET /api/moderation/queue`) som sorteras på risk: rapporter om barn först, sedan foton med ansikten, nya platser, rättelser och övriga rapporter. `/moderering/foton` finns kvar, och `/moderering/logg` visar audit-loggen (`GET /api/moderation/actions`). Ett beslut (`POST /api/moderation/{type}/{id}/decision`) kräver en motivering på minst 10 tecken. Varje beslut skrivs till `moderation_actions` och stänger relaterade rapporter med `statement_of_reasons`. Alla moderationsendpoints kräver rollen moderator eller admin. Vanliga användare får `403` och anonyma `401`.

### Notiser
När innehåll tas bort, avvisas eller döljs (även automatiskt), eller när någon stängs av, får ägaren en notis i appen på **/notiser**, med en badge för olästa i kontomenyn. Notisen innehåller motiveringen och information om hur man överklagar (DSA art. 17). Ett mejl skickas också via den vanliga e-posttjänsten. Om mejlet misslyckas gäller beslutet ändå, och felet loggas. Notiser, rapporter, inskickade platser och rättelser ingår i GDPR-exporten. När ett konto raderas tas notiserna bort och rapporterna anonymiseras.

### Demodata
`dotnet run --project src/Lekplatskartan.Importer -- seed-demo-community` lägger till några väntande platser, en rättelse och en öppen rapport i den lokala databasen, så att moderatorkön har innehåll.

## SEO

Platser har adressen `/lekplats/{kommun-slug}/{plats-slug}` och kommunsidor har adressen `/lekplatser/{kommun-slug}`. När API:t serverar den byggda webbappen får startsidan, plats- och kommunsidorna egen titel, beskrivning, canonical, Open Graph, Twitter-metadata och JSON-LD. Okända plats- och kommunsidor svarar med HTTP 404 och `noindex`. Under utveckling med Vite uppdateras sidtiteln i webbläsaren.

Ange den publika adressen i `Site:BaseUrl` eller miljövariabeln `Site__BaseUrl`, till exempel `https://lekplatskartan.example`. Standardvärdet är `http://localhost:8080`. `/sitemap.xml` listar startsidan, kommunerna och aktiva platser. När listan överskrider 50 000 adresser länkar den till delkartor. `/robots.txt` länkar till webbplatskartan och undantar API- och kontosidor.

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
- [x] PR 3 · Konton, roller och favoriter
- [x] PR 4 · Taggar, betyg, recensioner och SEO-sidor
- [x] PR 5 · Foton
- [x] PR 6 · Nya platser, rättelser, rapporter och moderering
- [ ] PR 7 · PWA, tillgänglighet och prestanda
- [ ] PR 8 · Drift, observabilitet, lansering och eventuella Google-tillägg

## Bidra

Håll varje PR till en milstolpe och beskriv vad du verifierat i PR-mallen. Alexander Karlsson författar och skapar projektets commits.
