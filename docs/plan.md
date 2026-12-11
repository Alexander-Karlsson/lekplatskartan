# Lekplatskartan – projektplan

**Författare:** Sven/CODY (planering) för Alexander Karlsson
**Datum:** 11 december 2026
**Status:** Endast research och plan. Ingenting är byggt och ingen kod är skriven.

> Jag är ingen jurist. Villkorsgenomgången nedan bygger på Googles, OpenStreetMaps och kommunernas egna texter, som jag läst den 11 december 2026. Allt som inte gått att verifiera är markerat med **[Verifiera]**. Innan appen lanseras publikt bör du läsa villkoren en gång till, eftersom de ändras ofta.

---

## 0. Sammanfattning (läs den här först)

**Idén:** En karta över lekplatser och barnaktiviteter i Sverige där föräldrar betygsätter, fotar och taggar platser (inhägnad, toalett, skugga, café nära, ålder 0–2 / 2–4 / 5+, tillgänglighet, gungor, sandlåda, vattenlek). Det finns favoriter, "nära mig" och en community som lägger till saknade lekplatser och föreslår rättelser.

**Det viktigaste beslutet: Google Maps-villkoren.** Du vill hämta data från Google Maps API. Efter Spotify-erfarenheten kollade jag villkoren först. Kortversionen:

| Fråga | Svar |
|---|---|
| Får vi bygga vår lekplatsdatabas av Googles Places-data (namn, koordinater, betyg, foton)? | **Nej.** Googles villkor förbjuder att man hämtar, lagrar eller indexerar Places-innehåll i förväg. Bara `place_id` får sparas hur länge som helst. Koordinater får bara cachas i högst 30 dagar. |
| Får vi spara `place_id` och koppla det till våra egna betyg, taggar och foton? | **Ja.** `place_id` är uttryckligen undantaget från cachningsförbudet. Egna användardata får lagras fritt. |
| Gäller strängare regler för dig? | **Ja, och det är avgörande.** Har ditt faktureringskonto en adress i Sverige (EES) gäller Googles EES-villkor. Då får Places API-innehåll (utom koordinater och `place_id`) **inte användas tillsammans med någon karta alls**, inte ens Googles egen. Dessutom är tillåtna användningar en uttömmande lista, och "en lekplatskatalog" finns inte med. |
| Måste Places-data visas på en Google-karta? | Utanför EES: ja, och aldrig på en annan karta. I EES: det är ännu strängare, se ovan. |
| Förbud mot konkurrerande databas? | Villkoren förbjuder att man använder Google-tjänsterna i en "listing or directory service", att skrapa och att bygga ett index av Googles innehåll. En lekplatskatalog som drivs av Google-data ligger rakt i skottgluggen. |
| Finns typen "playground" i Places API? | **Ja** (`playground`, i Table A, filtrerbar i Nearby Search och Text Search). Men det hjälper inte, eftersom vi inte får bygga databasen av resultaten. |

**Slutsats:** Google Places ska inte vara datakälla. Spotify-scenariot upprepas alltså delvis, men här finns ett riktigt bra alternativ som är gratis och lagligt: **OpenStreetMap (ODbL) plus kommunala öppna data som grund, våra egna användardata ovanpå, och Google där det är tillåtet och ger verkligt värde.**

**Rekommenderad datastrategi (kort):**

1. **Bas:** Lekplatser från OpenStreetMap (`leisure=playground`, ca 21 000 i Sverige enligt lekplats.eu) plus kommunala öppna data där licensen är tydlig (t.ex. Malmö, Oxelösund). Importen sker från Geofabrik-dumpen, inte från den publika Overpass-servern.
2. **Community-lagret:** Betyg, taggröster, foton, favoriter och rättelser lagras i vår egen databas, tydligt skilda från importerad data, med proveniens på varje rad. Det håller ODbL:s share-alike utanför våra användardata.
3. **Karta:** MapLibre GL JS med Protomaps/OSM-basemap (nära noll kostnad) som standard. Google Maps JS API är ett fullt möjligt alternativ för *enbart visning* av vår egen data, men det kostar mycket vid tillväxt (se avsnitt 2.4) och har en villkorsgråzon.
4. **Google används där det är tillåtet och smart:** Inloggning med Google, "Öppna i Google Maps"-länkar och färdbeskrivningar (Maps URLs, gratis och utan nyckel), `place_id`-koppling som valfri tilläggsfunktion, och eventuellt Places UI Kit för ortssökning och "café i närheten" (ett undantag från EES-reglerna, men märkt Experimental i dokumentationen).

**Stack:** .NET 10 + ASP.NET Core (minimal API), EF Core + Npgsql + NetTopologySuite, PostgreSQL + PostGIS, React + TypeScript + Vite, MapLibre GL JS, ASP.NET Core Identity med Google-inloggning, Cloudflare R2 för bilder, Fly.io (Stockholm) för drift. Testning med xUnit + Testcontainers (PostGIS), Vitest + RTL och Playwright.

**Uppskattad driftkostnad:** ca 10–18 USD/mån vid 1 000 användare per månad, ca 25–55 USD vid 10 000 och ca 100–270 USD vid 100 000. Med Google Maps som baskarta tillkommer ca 0 / 140 / 1 750 USD per månad. Se avsnitt 5.

**Milstolpar:** 8 PR:er (avsnitt 6). **Beslut du måste fatta:** avsnitt 7.

**Konkurrens att känna till:** Det finns redan **lekplats.eu** (21 195 lekplatser från OSM, inga konton, favoriter sparas lokalt i webbläsaren) och **Fritidskartan.se** (OSM + kommunal data, bredare fritidsutbud). Ingen av dem har betyg, foton, ålderstaggar eller community. Där ligger vår egen nisch, men det betyder också att startsträckan (kall start) är projektets största risk.

---

## 1. Produkt

### 1.1 Beskrivning

Lekplatskartan är en mobilanpassad webbapp (PWA) där småbarnsföräldrar hittar och bedömer lekplatser och barnaktiviteter. Skillnaden mot en vanlig lekplatskarta är det föräldrarna vet men ingen databas har: "Det finns skugga på eftermiddagen", "Staketet har en glugg vid grinden", "Toaletten på caféet 200 m bort är öppen hela vintern", "Passar 2–4 år, men gungorna är för höga för 0–2".

**Målgrupp:** Föräldrar och mor-/farföräldrar med barn 0–8 år, dagmammor, turister med barn och föräldrar som flyttat till en ny stad.

**Värdeerbjudande:** Hitta rätt lekplats för *just mitt barns ålder och dagens behov* på 20 sekunder, och bidra själv på 30 sekunder.

### 1.2 Kärnflöden

1. **Hitta:** Öppna appen, tryck "Nära mig" (platsåtkomst först efter tryck) eller sök en ort. Kartan visar lekplatser med klustring. Filtrera på taggar och åldersgrupp. Tryck på en nål och få ett kort med betyg, taggar, foton och avstånd.
2. **Besluta:** Öppna platssidan. Se betyg, taggar (med "x av y bekräftar"), senaste recensioner, foton, karta och "Öppna i Google Maps" för färdbeskrivning.
3. **Bidra (inloggad):** Betygsätt och skriv en kort recension, bekräfta eller ifrågasätt taggar med ett tryck, ladda upp foton, spara som favorit.
4. **Lägg till plats:** Sätt en nål på kartan, välj typ, fyll i taggar, valfritt foto. Platsen granskas om användaren är ny.
5. **Föreslå rättelse:** "Fel plats", "stängd", "dubblett", "fel tagg". Går till moderatorkön eller auto-godkänns om flera betrodda användare håller med.
6. **Rapportera:** Varje recension, foto och plats har en rapportknapp (laglig anmälan, se avsnitt 3.9).
7. **Moderera (moderator/admin):** Kö för nya foton, nya platser, rapporter och rättelser.

### 1.3 MVP kontra utökat

| MVP (milstolpe 1–6) | Utökat (efter MVP) |
|---|---|
| Karta, klustring, "nära mig", ortssök | PWA offline (kartcache, favoriter offline) |
| OSM + kommunal import, proveniens | Events/kalas-ställen (tema: födelsedagsfirande, lekland) |
| Konto (e-post + Google), favoriter | Vädersugestioner ("regnar? här är inomhus-alternativ") |
| Taggar med röster, betyg och recensioner | "Lekplatsrunda": ruttförslag mellan flera lekplatser |
| Foton med EXIF-rensning och granskning | Öppet-data-export (ODbL-delen) som CC-licensierat arkiv |
| Lägg till plats, föreslå rättelse, rapportera | Push-notiser, "nytt i ditt område" |
| Moderatorvy, roller | Skicka rättelser tillbaka till OSM (OAuth mot OSM) |
| SEO-sidor per lekplats och kommun | Engelska och fler språk |
| Drift, CI/CD, GDPR-sidor | Google-tillägg: Places UI Kit-sök, `place_id`-koppling |

**Skärlinjen:** Om tiden tar slut efter milstolpe 6 är produkten fortfarande användbar och imponerande. Milstolpe 7–8 är lack och lansering.

### 1.4 Stretchfunktioner kort

- **Lekplatsrunda:** Välj 3–5 lekplatser i närheten, sortera med närmaste-granne och exportera till en Google Maps-URL med waypoints (Maps URLs är gratis och kräver ingen nyckel, se källor). Egen ruttmotor (Valhalla/OSRM) är ett senare steg.
- **Väder:** SMHI:s öppna data eller Open-Meteo. Open-Meteo kräver abonnemang för kommersiell användning **[Verifiera]**; SMHI:s öppna data är normalt CC BY 4.0 **[Verifiera]**.
- **Offline-PWA:** Service worker med Workbox. Det är lätt med egen PMTiles-baskarta (filen kan cachas i bitar) och i praktiken omöjligt med Google-tiles.

---

## 2. API- och villkorsutredning (huvuddelen av risken)

### 2.1 Google Maps Platform: vad står det egentligen?

**Vilka villkor gäller dig?** Har faktureringskontot en adress i EES (Sverige) gäller **Google Maps Platform EEA Terms of Service** och **EEA Service Specific Terms** sedan 8 juli 2025. Gäller inte detta (annan adress) gäller de vanliga villkoren. Eftersom du bor och fakturerar i Sverige utgår jag från EES-villkoren, men jag redogör för båda.

#### 2.1.1 Lagring och cachning

Från Places API-policyn (senast uppdaterad 2026-12-09) och villkorets avsnitt 3.2.3:

- Man får inte hämta, indexera, lagra, dela vidare eller skrapa Google Maps-innehåll utanför tjänsterna. Det omfattar uttryckligen "places information", att "bulk download" och att "copy and save business names, addresses, or user reviews".
- Man får inte cacha Google-innehåll förutom där Service Specific Terms uttryckligen tillåter det.
- **`place_id` får lagras obegränsat.** Google rekommenderar att ID:n äldre än 12 månader uppdateras (gratis via Place Details med bara fältet `id`).
- **Latitud/longitud från Places API får cachas högst 30 sammanhängande kalenderdagar,** sedan måste de raderas.
- Man får inte skapa innehåll baserat på Google-innehåll, till exempel använda Places-koordinater som indata till punkt-i-polygon-analys, eller använda Google-innehåll för att träna eller förbättra ML/AI-modeller (3.2.3(c)).
- Man får inte "recreate Google products" eller använda Core Services "in a listings or directory service" (3.2.3(d)).

**Konsekvens:** En permanent lekplatsdatabas byggd på Places-resultat är förbjuden. Det gäller både vid EES- och icke-EES-villkor.

#### 2.1.2 Kombinera egna data med `place_id`

Det här är tillåtet och är det normala mönstret: spara `place_id` i vår databas, och lägg *våra egna* betyg, taggar och foton bredvid. Vid behov hämtas färsk Google-data i realtid via `place_id` och visas med rätt attribution, utan att sparas. Våra egna användardata är inte Google-innehåll och omfattas inte av cachningsförbudet.

#### 2.1.3 Måste Places-data visas på en Google-karta?

- **Icke-EES:** Places-innehåll får användas utan karta (15.1), men får **inte** användas tillsammans med en icke-Google-karta (15.2). Visas innehållet på en karta måste det vara en Google-karta, med Googles attribution.
- **EES (ditt fall):** Avsnitt 15.1 säger att **utöver latitud, longitud och `place_id` får Places-innehåll inte användas "With any Map"**, vilket definieras som att visa det på, bredvid, eller visuellt kopplat till *vilken karta som helst*, inklusive Googles egen, eller att länka det till en karta. Avsnitt 15.2 säger att annat Places-innehåll bara får användas för de tillåtna användningarna i **"Places API EEA Permitted Uses"**. Listan är uttömmande ("may only"):
  1. adressuppslag och autokomplettering,
  2. visa information om kundens egna butiker, kontor eller servicepunkter,
  3. säljteam och kunder,
  4. kopplade uppgifter/anteckningar i produktivitets- eller anteckningsappar,
  5. närliggande intressepunkter som *kontext till en bostadsannons*,
  6. information om en plats kopplad till en finansiell transaktion,
  7. platser som mål i ett spel,
  8. tagga eller dela en plats i inlägg på en social plattform,
  9. platskontext för smarta hem-rutiner.

  **"Lekplatskatalog/karta över lekplatser" finns inte med.** Punkt 8 (tagga en plats i ett inlägg) skulle möjligen kunna täcka att en användare *väljer* ett café via sökning, men det är inte det vi bygger.
- **Undantag:** **Places UI Kit** (färdiga webbkomponenter från Google) omfattas *inte* av dessa EES-begränsningar och får användas med eller utan karta, även en annan karta (15.3 i EES-villkoren, 16.1 utanför EES). Men UI Kit-översikten i dokumentationen är i skrivande stund märkt **Experimental (pre-GA)**. Då gäller villkorets Pre-GA-text: funktionen kan ändras eller tas bort utan förvarning.

#### 2.1.4 Attribution

Google Maps-innehåll ska märkas med Google Maps-logotyp eller texten "Google Maps" (inte översatt, `translate="no"`), logotypens höjd 16–19 dp, tydligt skild från annat innehåll. Foton och recensioner ska alltid ha författar-attribution och länk till källan (`googleMapsUri`). Visas Google-innehåll i samma ruta som vårt eget måste de visuellt skiljas åt, och vi får inte presentera våra data som Googles. Om vi blandar vår egen data med Google-data ansvarar vi för att göra det tydligt vad som kommer varifrån (EES-villkorets avsnitt 2).

#### 2.1.5 Icke-Google-karta och Google-data

Båda villkorsversionerna förbjuder Places-innehåll tillsammans med en icke-Google-karta (utom UI Kit och, i EES, koordinater/`place_id`). Det betyder: **MapLibre/OSM-karta + Google Places-data = nej.** Det är därför "OSM-data + egen karta" och "Google Places-data" aldrig ska blandas i samma vy.

#### 2.1.6 Googles karta som ren visningsyta för *våra* data

Maps JavaScript API (Dynamic Maps) kan visa våra egna markörer (från vår databas) på Googles baskarta. Det är standardanvändning. Två reservationer:

- Villkorets 3.2.3(d)(iii) förbjuder att använda Core Services "in a listings or directory service". En lekplatskarta liknar en platskatalog. Googles egen Store Locator-lösning visar att egna platser på Googles karta är en normal användning, men jag kan inte avgöra exakt var gränsen mot "directory" går. **[Verifiera med Googles support/sales om du vill gå den vägen.]**
- Kostnad (avsnitt 2.4) och ODbL (avsnitt 2.3, OSM-data på Google-karta kräver ändå OSM-attribution).

#### 2.1.7 Täckning i Sverige för Google Places

Typen `playground` finns i Places types Table A (kategorin "Sports") och kan användas som filter i Nearby Search och Text Search (`includedTypes`). `indoor_playground` finns också, men som Table B (bara i svar, inte som filter). Hur *komplett* Googles täckning av svenska lekplatser är kan jag inte verifiera utan API-nyckel. Min arbetshypotes, som måste testas innan den används som argument: Google har namn och foton på stora och kända lekplatser, men saknar många små närlekplatser utan namn, medan OSM och kommundata har fler punkter. Det är oväsentligt för beslutet, eftersom vi ändå inte får bygga databasen på Places, men en enkel stickprovskontroll på 20 kända lekplatser i din ort kan göras som del av spiken (PR 1).

### 2.2 Slutsats för Google

| Användning | Tillåtet? | Rekommendation |
|---|---|---|
| Places API (Nearby/Text Search) som datakälla för vår databas | Nej (förbud mot lagring och skrapning, EES-listan) | **Gör det inte** |
| Spara `place_id` ihop med egna data | Ja | Valfritt tillägg (PR 8) |
| Hämta ID-endast via Text Search Essentials (IDs Only) | Ja, SKU:n är gratis och obegränsad | Används för att länka platser till Google om vi vill |
| Visa Googles betyg, foton, öppettider i appen | Bara via Places UI Kit eller (utanför EES) på Googles karta, med attribution | Valfritt, stretch |
| Google Maps JS API som baskarta för våra egna markörer | Ja, men "directory"-gråzon och kostnad | Alternativ, inte förstahandsval |
| Maps URLs ("Öppna i Google Maps", vägbeskrivning, waypoints) | Ja, gratis, ingen nyckel | **Ja, från dag 1** |
| Logga in med Google (OAuth) | Ja, separat produkt | **Ja** |
| Geocoding API för ortssök | Går (EES: inget Geocoding-innehåll på karta utöver koordinater/`place_id`) | Undvik, använd egen ortslista + ev. MapTiler/Stadia |

### 2.3 OpenStreetMap och ODbL

**Data:** `leisure=playground` finns i OSM. Lekplats.eu visar 21 195 lekplatser i 289 av 290 kommuner (bland andra Stockholm 1 316, Göteborg 1 289, Malmö 764, Linköping 705, Helsingborg 635, Uppsala 585), uppdaterat varje söndag från Geofabrik. Fritidskartan visar 1 272 för Stockholm och 1 322 för Göteborg. Taggtäckningen (inhägnad, toalett, tillgänglighet, lekutrustning) är ojämn: lekplats.eu skriver "uppgift saknas" när attribut saknas. Det är en förutsättning för vår nisch, eftersom community-röster fyller luckorna.

**Licens:** ODbL 1.0. Skyldigheter:

1. **Attribution:** "© OpenStreetMap contributors" synligt på kartan och i datavisningen.
2. **Share-alike:** Om vi skapar en *härledd databas* (Derivative Database) av OSM-data och använder den publikt, ska den härledda databasen (eller en ändringsfil) kunna erbjudas under ODbL. En "Produced Work" (t.ex. en karta eller ett kort) får ha valfri licens, men databasen bakom ska då kunna tillhandahållas (OSMF:s Produced Work-riktlinje, kopplad till ODbL 4.6).
3. **Våra användardata:** OSMF:s *Collective Database-riktlinje* (godkänd av OSMF-styrelsen 2016) säger att en OSM-datamängd och en icke-OSM-datamängd i samma databas räknas som oberoende, och då utlöses ingen share-alike för icke-OSM-delen, så länge *datatypen för en viss egenskap hos en viss primär entitet kommer enbart från OSM eller enbart från icke-OSM* inom samma regionutsnitt. Exemplet i riktlinjen (restaurangtelefonnummer från oss kopplade till OSM-restauranger via referens) är nästan identiskt med vårt fall. OSM-wikins förslag *Metadata Layers* ger samma intuition: recensioner och användarposter som bara länkas via nycklar behöver inte släppas.
4. **Så designar vi för att vara säkra:**
   - OSM-härledda fält ligger i egna tabeller/kolumner (`place_source_facts`), med proveniens.
   - Användarnas taggröster, betyg, recensioner och foton ligger i *egna* tabeller som refererar till `place.id`. Vi skriver **aldrig** in användarröster i OSM-härledda fält, och vi slår **inte** ihop dem till ett enda värde i samma kolumn (visa "Enligt OSM: inhägnad" och "Enligt användare: 7 av 8 bekräftar" som två rader).
   - Vi publicerar OSM-delen (platser + OSM-härledda attribut) som en öppen ODbL-export (t.ex. GeoJSON varje natt) och länkar till den. Det uppfyller 4.6 i praktiken och är en bra portfolio-poäng.
   - Platser som användare lägger till är vår egen data (användarna ger oss licens i villkoren). De deduplikeras mot OSM med avståndströskel, men vi kopierar inte OSM-attribut in i dem.
5. **Avstånd till jurist:** Gränsdragningen mellan härledd och kollektiv databas är känd som svår. Designen ovan följer OSMF:s riktlinjer, men den är inget juridiskt råd. **[Verifiera vid lansering, gärna via OSMF:s licensfrågelista.]**

**Överpass-policy:** Den publika Overpass API:n är för små projekt och kan överbelastas. Riktlinjen är högst ca 10 000 anrop och ca 1 GB per dag, och en app som använder den publika instansen som backend för fler än OSM-redigerare räknas som problematiskt beteende ("Setting up an app for more than just OSM mappers and relying on the public instances as backend"). Därför: **importera från Geofabrik-dumpen (sweden-latest.osm.pbf, ca 1,0 GB, uppdateras dagligen) och använd aldrig Overpass i produktion.** Overpass är bra för utveckling och spikar.

**Tiles:** OSM:s egna tileserver (`tile.openstreetmap.org`) har strikta regler: korrekt User-Agent och Referer, minst 7 dagars cache, inget bulknedladdande eller offline-läge, och åtkomsten kan stängas utan förvarning, särskilt för kommersiella tjänster. **Använd den inte i produktion.** Alternativen är nedan.

### 2.4 Kartrendering och tiles

| Alternativ | Pris (verifierat 2026-12-11) | Kommentar |
|---|---|---|
| **MapLibre GL JS + Protomaps (egen PMTiles-fil på R2/CDN)** | Lagring enligt R2: 10 GB gratis, därefter 0,0185 USD/GB-månad, egress gratis, 10 M läsningar gratis | Nästan noll kostnad. Egen kontroll, offline möjligt, ODbL-attribution. Mer jobb i uppstart. |
| MapLibre + **MapTiler Cloud** | Free 5k sessioner/mån (avsedd för test, personligt eller icke-kommersiellt bruk), **Flex 30 USD/mån** inkl. 25k sessioner, därefter 2,50 USD/1k | Enkelt, bra stilar. Dyrt vid 100k användare (ca 700 USD). |
| MapLibre + **Stadia Maps** | Free (ej kommersiell), **Starter 20 USD/mån = 1 M krediter**, Standard 80 USD/mån = 7,5 M | 1 kredit per vektortile. Kommersiell användning kräver betalplan. |
| **Google Maps JavaScript API (Dynamic Maps)** | **10 000 gratis laddningar/mån**, därefter **7,00 USD/1000** (till 100k), 5,60 (100k–500k) | Mest välbekant, satellitvy, men dyrast vid tillväxt, ingen offline, "directory"-gråzon. |
| Leaflet + raster-tiles | – | Utesluten: sämre prestanda med tusentals markörer, ingen vektor/klustring på GPU. |

**Rekommenderat:** MapLibre GL JS med Protomaps-basemap för Sverige som en PMTiles-fil (Sverige-utsnitt via `pmtiles extract`) på Cloudflare R2 med CDN. Under utveckling duger MapTiler Free eller Stadia Free.

**Kostnad för baskartan** (förutsättning: 3 kartladdningar per aktiv användare och månad):

| Aktiva användare/mån | Kartladdningar | Google Dynamic Maps | MapTiler Flex | Stadia | Protomaps på R2 |
|---|---|---|---|---|---|
| 1 000 | 3 000 | **0 USD** (under 10k gratis) | 0 (Free) / 30 | 0–20 | ca 0 |
| 10 000 | 30 000 | **140 USD** (20 000 × 7/1000) | ca 42,50 | ca 20 | ca 0–1 |
| 100 000 | 300 000 | **ca 1 750 USD** (90 000 × 7 + 200 000 × 5,60, per 1000) | ca 717 | ca 80 | ca 2–5 |

*Antaganden:* Google-siffran gäller bara Dynamic Maps, enligt prislistans tier-struktur (10k gratis, 10 001–100 000 à 7,00 USD/1000, 100 001–500 000 à 5,60 USD/1000). MapTiler = 30 USD + (sessioner − 25 000) × 2,50/1000. Stadia = ca 20 vektortiles per laddning (1 kredit/tile). R2-uppskattning: ca 20–60 range-läsningar per laddning, och CDN-cachen tar bort det mesta. Priserna är i USD exklusive moms.

### 2.5 Kommunala öppna data och ett nationellt dataset

- **Nationell specifikation finns:** *Lekplatser* (Länkade Data / Sveriges dataportal, publicerad 2022 av Västra Götalands regionala samordning). En CSV-modell med 31 attribut; obligatoriska är de sex första (organisationsnummer, id, namn, typ [när-, område- eller stadsdelslekplats], lat, lon i WGS84). Specifikationen **rekommenderar starkt CC0** som licens. Internetstiftelsen listar lekplatser som nummer 28 bland "särskilt viktiga datamängder" för kommuner.
- **Men det finns inget fullständigt nationellt dataset.** Varje kommun publicerar själv, och många gör det inte. Lekplats.eu skriver att Malmö, Eslöv, Uppsala, Göteborg och Stockholm är "under licensgranskning" hos dem, vilket visar att licensbilden är rörig.
- **Läget per kommun (så långt jag kunde verifiera):**
  - **Malmö:** Dataset "Playgrounds" på Malmös öppna dataportal, följer den nationella specifikationen, uppdaterad 6 december 2026. Licensen visades inte i den sammanfattning jag kunde läsa. **[Verifiera licens i datasetets distribution, förväntat CC0.]**
  - **Oxelösund:** CSV "Kommunala lekplatser", följer specifikationen, uppdateras årligen.
  - **Uppsala:** Dataset "Lekplatser" (158 poster, polygoner, 2024) men "No License Provided" – **kan inte användas utan tillstånd**.
  - **Göteborg:** Stadens text säger att öppna data är "fritt att använda, utan avgifter eller licenser", men det finns inget lekplatsdataset som Fritidskartan kunde hämta (de använder OSM). Staden har en lekplatssida med ca 286–300 lekplatser och lekutbud på webben (inte öppna data).
  - **Stockholm:** Lekplatser finns via Hitta Service API (394 poster enligt Fritidskartan), men Fritidskartans granskning visar "licens saknas" på 19 av 19 datamängder.
- **Slutsats:** Kommundata är **bonus, inte grund.** Börja med OSM för täckning. Lägg till kommuner där licensen är tydlig (CC0/CC BY). För de övriga: maila kommunen (kontaktpunkt anges i datasetet) och fråga om tillstånd. Det är också en tydlig portfolio-historia: "Jag kontaktade tre kommuner och fick Malmös data integrerad."
- **Sammanslagning:** OSM och kommundata deduplikeras på avstånd (t.ex. 40 m) och typ. Där en källa är bättre sparas bådas proveniens, men vi blandar inte attribut per egenskap (se ODbL-resonemanget ovan).

### 2.6 Rekommenderad kombination och motivering

**Val: "OSM + kommundata som bas, egen databas för community, MapLibre/Protomaps för kartan, Google där det är tillåtet och smart."**

Varför, ur alla vinklar:

| Kriterium | OSM/kommun + MapLibre (rek.) | Google Places som data | Google Maps som baskarta för egen data |
|---|---|---|---|
| Laglighet | Tydlig (ODbL, attribution) | **Förbjudet** i praktiken (EES) | Troligen OK, directory-gråzon |
| Täckning i Sverige | ca 21 000 lekplatser | Okänd, troligen luckor | Samma som vår data |
| Kostnad vid tillväxt | ca 0–5 USD kartor | Hög + otillåtet | **140 USD/1 750 USD** per mån vid 10k/100k |
| Offline/PWA | Ja (PMTiles) | Nej | Nej |
| Portfolio-värde | Hög (PostGIS, vektortiles, ODbL-hantering) | Lågt | Medel |
| Risk att "dras ur kontakten" (jfr Spotify) | Låg | Hög | Medel |

Dina önskemål om Google respekteras genom (1) Google-inloggning, (2) Maps URLs för färdbeskrivning och lekplatsrunda, (3) en tydlig valfri integration för `place_id`-koppling och Places UI Kit (PR 8), och (4) möjligheten att byta baskarta till Google Maps via ett `MapView`-gränssnitt om du hellre vill det trots kostnaden.

### 2.7 Kostnadskontroll hos Google (om du använder något Google-API)

Enligt Googles guide *Manage Google Maps Platform costs*:

- **Budgetvarningar stoppar inte kostnader**, de meddelar bara. Det som sätter tak är att **sänka dagskvoten per API** (kvoter nollställs midnatt Pacific). Dela gratisgränsen med 31 och avrunda ned för att aldrig lämna gratisnivån.
- **Begränsa API-nycklar** (HTTP-referrer plus tillåtna API:er). Du är ekonomiskt ansvarig vid missbruk av obegränsade nycklar.
- Använd fältmasker, undvik `*`, ta bara de fält du behöver (kostnaden bestäms av högsta SKU bland begärda fält).
- Sätt budgetvarning på t.ex. 5, 20 och 50 USD, plus daglig kvot som motsvarar budgeten.

**Aktuella priser (Places, per 1 000 händelser, USD):** Autocomplete Requests 10k gratis, sedan 2,83; Place Details Essentials 10k gratis, sedan 5,00; Nearby/Text Search Pro 5k gratis, sedan 32,00; Place Details Pro 17,00; Place Details Photos (Enterprise) 1k gratis, sedan 7,00; Text Search Essentials (IDs Only) och Place Details Essentials (IDs Only) obegränsat gratis; Places UI Kit Pro 5k gratis, sedan 5,00; Places UI Kit Autocomplete Per Session 10k gratis, sedan 10,00; Geocoding 10k gratis, sedan 5,00.

---

## 3. Stack och motiveringar

### 3.1 Översikt

| Lager | Val | Främsta skäl |
|---|---|---|
| Backend | **.NET 10 (LTS), ASP.NET Core minimal API**, Hangfire för bakgrundsjobb | Samma stack som ToDo-appen och Hogia, bra prestanda, ger tydlig portfolio-signal |
| ORM | **EF Core 10 + Npgsql + NetTopologySuite** | Geometritabeller som C#-typer, migrations, LINQ för `Distance`, `IsWithinDistance` |
| Databas | **PostgreSQL 17/18 + PostGIS** | Branschstandard för geo, GiST-index, `ST_DWithin`, `ST_ClusterDBSCAN`, `ST_AsMVT`, osm2pgsql/ogr2ogr-ekosystem |
| Frontend | **React 19 + TypeScript + Vite**, TanStack Query, React Router, react-i18next | Samma som ToDo-appen |
| Karta | **MapLibre GL JS** (via `react-map-gl/maplibre`) | Öppen källkod, vektor, inbyggd klustring av GeoJSON-källor, offline möjligt |
| Auth | **ASP.NET Core Identity** + cookie-auth + externa inloggningar (Google, senare Apple) | Full kontroll, ingen månadsavgift, visar kompetens |
| Bildlagring | **Cloudflare R2** (S3-kompatibel), CDN framför | Gratis egress, 10 GB gratis lagring |
| Bildbehandling | **ImageSharp** (eller SkiaSharp) | Omkodning rensar EXIF, miniatyrer, orientering |
| Drift | **Fly.io (arn/Stockholm) + Fly Managed Postgres med PostGIS** (alt. Neon eller Azure) | Billigt, containers, enkel CI/CD |
| CI/CD | **GitHub Actions** | GITY hanterar repo/PR/merge |

### 3.2 Databas: PostgreSQL + PostGIS (valt) kontra alternativ

| Alternativ | Bedömning |
|---|---|
| **PostgreSQL + PostGIS** | **Vald.** Mogen geo-funktionalitet, rätt verktyg för OSM-import, bra .NET-stöd, finns hos Fly, Neon, Azure och Supabase. Testcontainers kör `postgis/postgis` identiskt lokalt och i CI. |
| SQL Server (spatial) | Utesluten som förstaval. Fungerar med EF Core och NTS, men färre geo-funktioner (inget motsvarande `ST_AsMVT`/`ST_ClusterDBSCAN`), dyrare hosting och svagare OSM-verktyg. En poäng för CV: Hogia är .NET-/Microsoft-orienterat, men det är ett sidospår. |
| SQLite + SpatiaLite | Utesluten. EF Core-stödet är svagt, samtidiga skrivningar är begränsade och produktion kräver persistent disk. Var bra för ToDo-appen, fel för detta. |
| MongoDB (geo) | Utesluten. Relationsdata (betyg, röster, moderering) passar relationsdatabas. |

**Geografityp:** `geography(Point,4326)` för avstånd i meter och `geometry(Point,4326)` + GiST för bbox-sökning. I EF Core-modellen: `Point Location` med `HasColumnType("geography (point)")`. För kartlager (MVT) används `geometry` (EPSG:3857 via `ST_Transform`) eller direkt `ST_AsMVTGeom`.

### 3.3 Autentisering

| Alternativ | Bedömning |
|---|---|
| **ASP.NET Core Identity + Google-inloggning** | **Vald.** Kontroll över användardata (viktigt för GDPR), cookie-baserad session (HttpOnly, SameSite=Lax, same-origin med SPA via BFF-mönstret) och ingen kostnad per användare. Googles OAuth är en tillåten, separat produkt. |
| Entra External ID | Realistiskt, bra CV-signal, men mer konfiguration och beroende av Microsofts plan- och prisändringar **[Verifiera gratisnivå]**. |
| Auth0 / Clerk | Snabbast att komma igång, men månadskostnad vid tillväxt, leverantörsbindning och sämre portfolio-bevis på att du kan bygga säkerhet själv. |

Detaljer: e-post + lösenord med bekräftelsemail, Google-inloggning, lösenord hashat av Identity, brute-force-skydd (lockout), rate limiting (`AddRateLimiter`), CSRF-skydd (antiforgery för cookie-baserade mutationer), minimiålder 18 vid registrering (föräldrar, undviker barnreglerna i GDPR), borttagning av konto och data-export (artikel 15/17/20).

### 3.4 Bilder

- **Uppladdning:** Klienten ber API:t om en **förinloggad URL** (presigned PUT) till en *karantänbucket*; filen valideras (MIME, storlek ≤ 10 MB, magic bytes).
- **Bearbetning (Hangfire-jobb):** Läs EXIF (endast för att *valfritt* verifiera att fotot är taget nära platsen, ≤ 300 m), **kasta all metadata** (omkoda till ny fil utan EXIF/XMP/IPTC), rätta orientering, skala till max 1600 px, skapa miniatyrer (320 px, 800 px) i WebP/AVIF, beräkna blurhash, kör moderering (avsnitt 3.9) och flytta till publik bucket bakom CDN på `img.lekplatskartan.se`.
- **Bibliotek:** ImageSharp är bekvämt och rent .NET, men licensen (Six Labors Split License) har villkor för kommersiell användning över en omsättningsgräns. **[Verifiera licensen vid lansering.]** SkiaSharp (MIT) är en bra reservplan.
- **Lagringsalternativ:** R2 (vald, gratis egress, S3-API via `AWSSDK.S3`), Azure Blob (naturligt om du kör Azure), S3 (bred, men egress kostar). Byte mellan dem sker bakom en `IBlobStorage`-abstraktion.
- **Kostnad:** 10 GB gratis. Med ca 300 KB per bearbetat foto (inklusive miniatyrer) blir 10 000 foton ca 3 GB och 100 000 foton ca 30 GB, alltså ca 0,40 USD/mån vid 100 000 foton.

### 3.5 Kartan i frontenden

- **MapLibre GL JS** med `react-map-gl/maplibre`. Basemap från Protomaps (PMTiles via `pmtiles`-protokollet) på R2.
- **Klustring:** För låga zoomnivåer använder vi MapLibres inbyggda klustring på en GeoJSON-källa (`cluster: true`), matad från API:t. Om datamängden växer går vi över till serverrenderade vektortiles (MVT), se avsnitt 4.5.
- **Kartlager:** Våra markörer (färgade efter betyg), "min plats", valt kort.
- **Attribution:** "© OpenStreetMap contributors" + eventuell Protomaps-attribution + vår egen proveniensvisning. Dold attribution är ett licensbrott.
- **Abstraktion:** Ett smalt gränssnitt (`MapView`) så att ett byte till Google Maps JS kan göras utan att röra resten av appen.

### 3.6 Mobilförst och PWA

- Mobilförst layout med bottenpaneler (som kartappar), stora tryckytor, ett-handsbruk.
- `vite-plugin-pwa` (Workbox): installerbar, app-shell offline, cache av senast sedda platser och favoriter.
- Lighthouse-mål: PWA, Performance ≥ 90 på mobil, Accessibility ≥ 95.
- WCAG 2.2 AA som mål (viktigt eftersom appen innehåller tillgänglighetsinformation). Axe-tester i Playwright.

### 3.7 SEO

En ren SPA ger svag SEO för platssidor. Lösning: ASP.NET Core serverar `index.html` med **per-route meta-injektion** (title, description, canonical, Open Graph, JSON-LD) för `/lekplats/{kommun}/{slug}`, plus `sitemap.xml` (index för ca 21 000 URL:er, under 50 000-gränsen per fil), `robots.txt` och förrenderat grundinnehåll för crawlers. Strukturerad data: schema.org `Playground` med `AggregateRating` baserat **enbart på våra egna recensioner** (aldrig Google-betyg). Kommunsidor (`/lekplatser/goteborg`) ska ha unikt innehåll (antal platser, högst betygsatta, senaste foton) så att de inte blir tunna sidor. Alternativ som React Router framework-läge med SSR på Node avvisas för att slippa en andra runtime.

### 3.8 Bakgrundsjobb, cache, rate limiting

- **Hangfire + PostgreSQL-lagring** för bildbearbetning, aggregeringar, OSM-import och nattlig export. (Alternativ: egen jobbtabell med `FOR UPDATE SKIP LOCKED`.)
- **Cache:** `HybridCache`/in-memory för taggtaxonomi och kommunlistor, HTTP-cache (ETag + `Cache-Control`) för geo-svar, Cloudflare CDN framför statiska tillgångar och foton.
- **Rate limiting:** per IP och per användare på skriv-endpoints, strängare på uppladdning och registrering.

### 3.9 Moderering, GDPR och bilder på barn

**Rollfördelning enligt GDPR:** Vi är personuppgiftsansvariga för konton, recensioner, foton och loggar. Det kräver integritetspolicy, villkor, kontaktuppgift, personuppgiftsbiträdesavtal med hosting- och lagringsleverantörer (Fly, Cloudflare, e-posttjänst), EU-baserad lagring och en tydlig radera-/exportfunktion.

**Bilder är personuppgifter:** IMY skriver att bilder och filmer är personuppgifter när de visar identifierbara personer och att den som publicerar måste ha rättslig grund, ge information och respektera rätten att invända och radera. Barn kräver extra försiktighet. Vår lösning är *förebyggande design*:

1. **Tydlig regel i uppladdningsflödet:** "Ladda bara upp bilder på platsen och utrustningen. Ta inte bilder där barn eller vuxna syns tydligt." Kryssruta som bekräftar att man äger bilden och inte visar identifierbara personer.
2. **Automatisk ansiktsdetektering** på servern (lätt ONNX-modell, t.ex. YuNet/UltraFace via `Microsoft.ML.OnnxRuntime`). Vid träff: **antingen oskärpa över ansiktet automatiskt, eller hold + manuell granskning** (rekommenderat: hold för nya användare, auto-blur för betrodda). Detektionen körs lokalt i vårt eget jobb, inget skickas till tredje part.
3. **Förgranskning:** Alla foton från nya användare ligger i moderatorkö (status `pending`) tills användaren nått en tillitsnivå (t.ex. 3 godkända foton). Betrodda användare får efterhandsmoderering.
4. **Innehållsfilter** för olagligt eller olämpligt innehåll: valfri tjänst som Azure AI Content Safety eller Google Cloud Vision SafeSearch **[Verifiera pris och dataflöde]**; startar utan och förlitar sig på kö + rapportering. Skicka inte barnbilder till externa AI-tjänster utan att ha bedömt det mot GDPR.
5. **EXIF/GPS-rensning:** Alltid. Se avsnitt 3.4. Ingen originalfil lagras i publik bucket. Originalet i karantänbucketen raderas efter bearbetning (retention ≤ 24 h).
6. **Rapportering och snabb borttagning:** Rapportknapp på varje foto ("visar barn", "olämpligt", "mitt foto", "annat"). Rapporter om barn prioriteras och foto göms direkt vid anmälan i väntan på granskning (försiktighetsprincip). Svarstid-mål 24 h.
7. **Upphovsrätt:** Användaren ger oss en icke-exklusiv licens att visa bilden i tjänsten; vi tar bort vid befogad anmälan.
8. **Foto-licens för användaren:** Användaren behåller upphovsrätten.

**Rättsliga skyldigheter att läsa upp inför lansering [Verifiera båda]:**

- **Digital Services Act (EU 2022/2065):** Som värdtjänst med användarinnehåll ska vi ha en kontaktpunkt, en mekanism för anmälan av olagligt innehåll (notice-and-action) och motivering vid borttagning. Vissa skyldigheter för onlineplattformar har undantag för mikro- och småföretag, men anmälningsmekanismen gäller värdtjänster generellt. Källa: EUR-Lex.
- **Lag (1998:112) om ansvar för elektroniska anslagstavlor:** Den som tillhandahåller en tjänst där användare lägger upp meddelanden ska ha uppsikt och ta bort uppenbart olagligt innehåll. Källa: riksdagen.se.
- **Åldersgräns:** I Sverige är 13 år gränsen för digitalt samtycke **[Verifiera]**, men vi sätter 18 års gräns för konton, eftersom målgruppen är föräldrar.
- **Cookies och analys:** Använd cookiefri analys (t.ex. Plausible/Umami självhostat) för att slippa samtyckesbanner. Endast nödvändiga cookies (session).

---

## 4. Arkitektur

### 4.1 Översikt (mermaid)

```mermaid
flowchart LR
    subgraph Client["Klient (PWA)"]
        SPA["React + TS + Vite<br/>MapLibre GL JS"]
        SW["Service Worker<br/>(Workbox)"]
    end

    subgraph Edge["Cloudflare"]
        CDN["CDN / WAF / rate limit"]
        R2T["R2: PMTiles<br/>(Protomaps basemap)"]
        R2P["R2: publika foton<br/>img.lekplatskartan.se"]
        R2Q["R2: karantän-bucket"]
    end

    subgraph App["Fly.io (arn) - ASP.NET Core 10"]
        API["Minimal API<br/>Identity + cookie-auth<br/>meta-injektion/SEO"]
        JOBS["Hangfire-jobb<br/>bild, import, aggregering"]
    end

    DB[("PostgreSQL + PostGIS")]
    OSM["Geofabrik<br/>sweden-latest.osm.pbf"]
    MUN["Kommunala CSV/GeoJSON<br/>(CC0/CC BY)"]
    GOOG["Google (valfritt)<br/>OAuth-inloggning, Maps URLs,<br/>Places UI Kit"]

    SPA -->|"HTTPS /api/*"| CDN --> API
    SPA -->|"basemap-tiles"| R2T
    SPA -->|"foton"| R2P
    SPA -->|"presigned PUT"| R2Q
    SPA <--> SW
    API --> DB
    API -->|"presigned URL"| R2Q
    JOBS --> DB
    JOBS -->|"läs karantän"| R2Q
    JOBS -->|"rensad bild"| R2P
    JOBS -->|"nattlig import"| OSM
    JOBS -->|"import"| MUN
    SPA -.->|"inloggning, länkar"| GOOG
```

### 4.2 Dataflöde: från data till pin

```mermaid
flowchart TD
    A["OSM-dump (Geofabrik)"] --> B["osmium filter<br/>leisure=playground m.fl."]
    M["Kommun-CSV (nationell spec)"] --> C
    B --> C["Normalisera + dedupe (avstånd, typ)"]
    C --> D[("places + place_source_facts<br/>proveniens + licens")]
    U["Användare: ny plats / rättelse"] --> Q["Moderationskö"]
    Q -->|"godkänd"| D
    V["Taggröster, betyg, recensioner"] --> E[("tag_votes, reviews")]
    D --> F["Aggregering (jobb):<br/>betyg, taggkonsensus"]
    E --> F
    F --> G[("place_aggregates")]
    G --> H["API: bbox / radius / filter"]
    D --> H
    H --> I["MapLibre: kluster + pins"]
```

### 4.3 Dataflöde: foto

```mermaid
sequenceDiagram
    participant U as Användare
    participant API as ASP.NET API
    participant Q as R2 karantän
    participant J as Hangfire-jobb
    participant P as R2 publik
    participant M as Moderator
    U->>API: POST /api/photos/upload-url
    API-->>U: presigned PUT-URL (kort giltighet)
    U->>Q: PUT original
    U->>API: POST /api/photos (storage key, place)
    API->>J: köa bearbetning (status pending)
    J->>Q: hämta original
    J->>J: validera, rensa EXIF, skala, ansiktsdetektering
    alt ansikte/osäkert eller ny användare
        J->>M: moderationskö
        M-->>J: godkänn / blura / avvisa
    end
    J->>P: skriv bearbetade varianter
    J->>API: status approved, visa i platsen
```

### 4.4 Rollerna

| Roll | Rättigheter |
|---|---|
| Besökare | Läsa allt publikt, söka, filtrera |
| Användare | Betyg, recensioner, taggröster, foton (kö först), favoriter, föreslå plats/rättelse, rapportera |
| Betrodd användare | Som användare, men efterhandsmoderering, kan bekräfta rättelser |
| Moderator | Hantera kön (foton, platser, rapporter, rättelser), dölja/återställa innehåll, varna användare |
| Admin | Allt, plus roller, bannlysning, import, system |

### 4.5 Geofrågor och klustring

- **Bounding box (kartvy):** `WHERE geom && ST_MakeEnvelope(minLon, minLat, maxLon, maxLat, 4326)` med GiST-index, ofta kombinerat med filter. LIMIT och zoomtrösklar.
- **Radie ("nära mig"):** `ST_DWithin(geog, ST_SetSRID(ST_MakePoint(lon, lat),4326)::geography, meters)` sorterat med `<->` (KNN) eller `ST_Distance`. I EF Core: `p.Location.IsWithinDistance(point, meters)` med geografityp.
- **Klustring:**
  1. *Enklast:* Klienten får punkter för aktuell vy (≤ 2 000) som GeoJSON och MapLibre klustrar själv.
  2. *Vid lägre zoom:* Servern aggregerar i rutnät (`ST_SnapToGrid`/`ST_GeoHash`) och returnerar kluster med antal och snittbetyg.
  3. *Senare steg:* **Vektortiles direkt från PostGIS** via endpoint `/api/tiles/{z}/{x}/{y}.pbf` med `ST_AsMVT`/`ST_AsMVTGeom`, cache (CDN + ETag). Det är den mest imponerande lösningen och skalar bäst, men tillför komplexitet (stilar, attributfiltrering). Bra stretchmål.
- **Enklaste alternativ som övervägdes:** Servera hela landets ca 21 000 punkter som en cachad, komprimerad GeoJSON eller FlatGeobuf (ca 0,4–2 MB) och filtrera helt på klienten. Mycket billigt och snabbt vid 21 000 punkter, men skalar sämre för dynamiska betyg och användarskapade platser och är mindre portfolio-intressant. Behålls som reservplan.

### 4.6 Datamodell (förenklad)

```text
users (ASP.NET Identity)
  id, email, display_name, avatar_url, role, trust_level, created_at, banned_until, deleted_at

places
  id (uuid), slug, name, kind (playground | indoor_play | splash_pad | activity | ...),
  location geography(Point,4326), area geometry(Polygon,4326) null,
  municipality_code, address_text,
  status (active | pending | hidden | closed | merged), merged_into_id null,
  source (osm | municipal | user), source_ref (t.ex. "osm:way/12345", "malmo:playgrounds/42"),
  source_license (ODbL | CC0 | CC-BY | user-contrib), source_attribution (text),
  source_imported_at, created_by null, created_at, updated_at,
  google_place_id null, google_place_id_checked_at null     -- valfritt, endast ID

place_source_facts            -- importerade (OSM/kommun) attribut, aldrig blandade med community
  place_id, key, value, source, source_ref, imported_at

tags                          -- taxonomi
  key (fenced, toilet, shade, cafe_nearby, age_0_2, age_2_4, age_5_plus, accessible,
       swings, sandbox, splash_pad, ...), label_sv, label_en, group, value_type

tag_votes                     -- community
  id, place_id, tag_key, user_id, value (yes | no), created_at, updated_at
  unique (place_id, tag_key, user_id)

place_aggregates              -- beräknade i jobb, cache
  place_id, rating_avg, rating_count, tag_consensus jsonb, photo_count, last_activity_at

reviews
  id, place_id, user_id, rating (1-5), text, visited_on, child_age_group, status, created_at, edited_at
  unique (place_id, user_id)

photos
  id, place_id, user_id, review_id null, storage_key, width, height, blurhash,
  status (pending | approved | rejected | hidden), face_detected bool, flags jsonb, created_at

favorites
  user_id, place_id, created_at

edit_suggestions
  id, place_id, user_id, kind (wrong_location | closed | duplicate | tag | name | other),
  payload jsonb, status (pending | accepted | rejected), reviewed_by, reviewed_at

reports
  id, target_type (review | photo | place | user), target_id, reporter_id null, reason, text,
  status (open | actioned | dismissed), handled_by, handled_at, statement_of_reasons

moderation_actions (audit log)
  id, actor_id, action, target_type, target_id, details jsonb, created_at

import_runs
  id, source, started_at, finished_at, inserted, updated, skipped, checksum, notes
```

**Proveniensfält på `places`** (`source`, `source_ref`, `source_license`, `source_attribution`, `source_imported_at`) möjliggör (1) korrekt attribution på platssidan, (2) ODbL-export av enbart OSM-härledd data, (3) raderingar när en källa tas bort, och (4) auditbarhet.

### 4.7 API-endpoints (utdrag)

| Metod | Sökväg | Beskrivning |
|---|---|---|
| GET | `/api/places?bbox=&zoom=&filters=` | Platser i kartvy (GeoJSON, klustrade vid låg zoom) |
| GET | `/api/places/nearby?lat=&lon=&radius=&filters=` | "Nära mig", sorterat på avstånd |
| GET | `/api/places/{id or slug}` | Platsdetaljer, taggkonsensus, betyg, foton, proveniens |
| GET | `/api/places/search?q=` | Namn-/ortssök (trigram + ortslista) |
| GET | `/api/tiles/{z}/{x}/{y}.pbf` | (stretch) vektortiles |
| POST | `/api/places` | Föreslå ny plats (kö) |
| POST | `/api/places/{id}/suggestions` | Rättelseförslag |
| PUT | `/api/places/{id}/tag-votes/{tag}` | Rösta på tagg |
| GET/POST/PUT/DELETE | `/api/places/{id}/reviews` | Recensioner (en per användare) |
| POST | `/api/photos/upload-url`, `/api/photos` | Presigned uppladdning, registrera foto |
| GET/PUT/DELETE | `/api/me/favorites/{placeId}` | Favoriter |
| POST | `/api/reports` | Rapportera innehåll |
| GET | `/api/me`, `/api/me/export`, `DELETE /api/me` | Profil, dataexport, radera konto |
| GET | `/api/moderation/queue`, POST `/api/moderation/{id}/decision` | Moderatorflöden |
| POST | `/api/admin/import/{source}` | Starta import |
| GET | `/sitemap.xml`, `/robots.txt`, `/lekplats/{kommun}/{slug}` | SEO |

### 4.8 Moderationsflöde

1. Innehåll skapas med status `pending` (nya användare) eller `approved` (betrodda, efterhandsgranskas).
2. Moderatorkön sorteras på risk: rapporter om barn först, därefter foton med ansikten, nya platser, rättelser.
3. Beslut loggas i `moderation_actions` med motivering. Användaren meddelas vid borttagning (DSA: motivering).
4. Automatiska regler: ≥ 3 rapporter döljer innehållet tillfälligt. ≥ 3 oberoende betrodda användare som bekräftar en rättelse godkänner den automatiskt.
5. Upprepade överträdelser sänker tillitsnivån, kan leda till `banned_until`.

### 4.9 Säkerhet

- Cookie-auth (HttpOnly, Secure, SameSite=Lax), antiforgery på muterande anrop, `Content-Security-Policy` utan `unsafe-inline`, kontroll av uppladdad MIME mot magic bytes, begränsad storlek, rate limiting, hemligheter via Fly secrets (aldrig i repo), beroendeskanning (Dependabot, CodeQL), OWASP ASVS-nivå 1 som checklista.

---

## 5. Test, CI/CD, drift och kostnad

### 5.1 Test

| Nivå | Verktyg | Täcker |
|---|---|---|
| Enhet (backend) | xUnit | Domänlogik: taggkonsensus, tillitsnivåer, dedupe, slug-generering |
| Integration (backend) | xUnit + `WebApplicationFactory` + **Testcontainers (postgis/postgis)** | EF-migrations, geo-queries (bbox, radie, klustring), endpoints, auth, import |
| Enhet/komponent (frontend) | **Vitest + React Testing Library** | Filterpaneler, kort, formulär, hooks (utan riktig karta; MapLibre mockas) |
| E2E | **Playwright** (docker compose med API + PostGIS + seeddata) | Hitta lekplats, logga in, rösta, ladda upp foto, moderera. Inkluderar mobilvy och axe-tillgänglighet |
| Icke-funktionellt | Lighthouse CI, k6 (liten lasttest av geo-endpoints) | PWA, prestanda, svarstid på `/api/places` |

### 5.2 CI (GitHub Actions)

- `ci.yml` på PR: `dotnet build/test` (inkl. Testcontainers, som fungerar på `ubuntu-latest`), `npm ci && npm run lint && npm test && npm run build`, Playwright-jobb, CodeQL, Dependabot, format-kontroll.
- `deploy.yml` på merge till `main`: bygg Docker-image, kör migrations, `flyctl deploy`. Skyddad miljö (`production`) med manuell godkännande-gate vid behov.
- PR-mallar och brancnamn: `feat/…`, `fix/…`, en milstolpe per PR.

### 5.3 Hosting-alternativ

| Alternativ | App | Databas | Uppskattad kostnad (småskala) | Kommentar |
|---|---|---|---|---|
| **A. Fly.io (rek.)** | Machine shared-cpu-1x 512 MB–1 GB (ca 3,70–6,70 USD/mån i billigaste regionerna; Stockholm kan vara dyrare **[Verifiera]**) | **Fly Managed Postgres med PostGIS** (Developer från ca 4 USD/mån enligt prislistan, **[Verifiera att nivån räcker och att PostGIS aktiveras vid skapande]**) | **ca 10–18 USD/mån** | Enkelt, EU-region (arn), Docker. |
| B. Neon + valfri app | App på Fly/Container Apps | **Neon** (PostGIS stöds, Free 100 CU-timmar och 1 GB/projekt, Launch 0,106 USD per CU-timme) | ca 10–20 USD | Scale-to-zero ger kall start, bra för utveckling/staging. |
| C. Azure | **Container Apps** (Consumption: 180 000 vCPU-sek, 360 000 GiB-sek, 2 M anrop/mån gratis) eller App Service B1 | **Azure Database for PostgreSQL Flexible Server** (B1ms från ca 12 USD/mån, PostGIS) | ca 25–45 USD | Starkaste CV-signalen om du siktar på Microsoft-miljöer, men dyrare och mer konfiguration. |
| D. Supabase | – | Hanterad Postgres + PostGIS | – | Bra, men funktionerna (auth, storage) överlappar det vi bygger själva. |

**Frontend:** Serveras av samma ASP.NET Core-container (enklare cookies och SEO, inga CORS-problem) bakom Cloudflare CDN. Ren statisk hosting (Cloudflare Pages) avvisas för att meta-injektion per sida kräver servern.

**Övrigt:**

- **Domän:** ca 100–250 SEK/år för `.se` **[Verifiera tillgänglighet och pris på `lekplatskartan.se`]**.
- **E-post (bekräftelse, återställning):** transaktionstjänst med gratisnivå (Resend, Brevo, Postmark) **[Verifiera]**.
- **Övervakning:** OpenTelemetry → Grafana Cloud Free eller Application Insights; Sentry Free för fel. Uptime-ping.
- **Säkerhetskopior:** Managed Postgres PITR, plus nattlig `pg_dump` till R2. Testa återställning en gång.
- **Cloudflare (Free):** DNS, CDN, grundläggande WAF, rate limiting.

### 5.4 Kostnadsprognos (månad, USD, exkl. moms)

**Antaganden:** 3 besök (= 3 kartladdningar) per aktiv användare och månad, 10 % av användarna laddar upp foton, ca 300 KB per bearbetat foto, 1–2 % av platserna får nya recensioner varje månad. Det här är grova uppskattningar för att jämföra alternativ, inte en offert.

| Post | 1 000 användare | 10 000 användare | 100 000 användare |
|---|---|---|---|
| App (Fly) | 4–7 | 7–15 (1–2 maskiner) | 30–80 (2–4 maskiner) |
| Databas (Managed Postgres) | 4–10 | 15–30 | 60–150 |
| Bilder (R2) | ≈ 0 | ≈ 0–0,50 | 0,50–2 |
| Baskarta (Protomaps/R2) | ≈ 0 | ≈ 0–1 | 2–5 |
| E-post, övervakning (gratisnivåer) | 0 | 0–10 | 10–30 |
| Domän | ≈ 1 | ≈ 1 | ≈ 1 |
| **Summa utan Google-karta** | **ca 10–18** | **ca 25–55** | **ca 100–270** |
| *Tillägg: Google Dynamic Maps som baskarta* | +0 | **+140** | **+1 750** |
| *Tillägg: Google Places UI Kit-sök (20 % av besöken söker)* | +0 | +0 | ca +500 |
| *Tillägg: MapTiler Flex som baskarta* | +0–30 | +43 | +717 |

Slutsats: Utan Google-kartan är projektet i praktiken gratis att hålla vid låg trafik och förblir billigt även vid hundratusen användare. Med Google-kartan blir kartan den dominerande kostnaden redan vid 10 000 användare.

---

## 6. Milstolpar (8 PR:er)

*Allt byggs med Codex CLI. Commits författas och commitas endast av Alexander Karlsson (GitHub: Alexander-Karlsson), inga bot-författare eller medförfattare. GITY skapar repo och branch, hanterar PR och squash-merge efter ditt "merga" i chatten. Varje PR får rapport med commit-författare, tester och skärmdumpar.*

Tidsuppskattning (kvällar/dagar, inkl. granskning) gäller för dig som studerar eller har LIA parallellt, ca 2–3 timmar per kväll.

### PR 1 – Skelett, CI och karta (ca 2–3 kvällar)

**Innehåll:**
- Repo: `Lekplatskartan.slnx` (`Api`, `Api.Tests`, `Domain`), `web/` (Vite + React TS), `docker-compose.yml` med PostGIS.
- EF Core + Npgsql + NetTopologySuite, första migration (`places`), health-endpoint.
- React-skal med MapLibre, Protomaps-basemap (dev: MapTiler/Stadia gratisnyckel), tom lista, i18n-grund (sv).
- GitHub Actions: build + test + lint, Dependabot, CodeQL.
- README med arkitekturdiagram och villkorsbeslut (denna plan som `docs/plan.md`).
- **Spik:** Stickprov på Googles `playground`-täckning (valfritt, max 20 platser, ingen lagring) för att dokumentera varför vi inte använder den.

**Acceptanskriterier:** `docker compose up` ger en körande app med karta över Sverige; CI grön; Testcontainers-test startar PostGIS och kör migrationen; `GET /health` svarar; OSM-attribution syns på kartan.

### PR 2 – Dataimport (OSM + kommun) och geo-API (ca 4–5 kvällar)

**Innehåll:**
- Importverktyg (CLI/Hangfire-jobb): Geofabrik-PBF → `osmium tags-filter` (`leisure=playground`, relevanta taggar) → normalisering → `places` + `place_source_facts`. Idempotent (`source_ref` som nyckel), `import_runs`.
- Kommun-importer för CSV enligt nationella specifikationen (Malmö, Oxelösund om licens bekräftas). Dedupe mot OSM (avstånd + typ).
- Proveniens- och licensfält, attributionstext.
- Endpoints: `GET /api/places` (bbox + zoom + filter), `GET /api/places/nearby`, `GET /api/places/{slug}`.
- Frontend: pins med klustring, platskort, "Nära mig" (platsåtkomst efter knapptryck), filter på OSM-härledda attribut.
- ODbL-export (GeoJSON, nattligt jobb) som första version.

**Acceptanskriterier:** ≥ 20 000 platser importeras och en omkörning ger 0 dubbletter; bbox- och radiefrågor svarar < 200 ms (p95) på sverigedata lokalt; attribution "© OpenStreetMap contributors" i kartan och på platskortet; integrationstester för geo-frågor; kommun-import har dokumenterad licens per källa.

### PR 3 – Konton, roller, favoriter (ca 3–4 kvällar)

**Innehåll:** ASP.NET Core Identity (e-post + lösenord, e-postbekräftelse), Google-inloggning, cookie-auth, roller (user/moderator/admin), favoriter, profilsida, rate limiting, antiforgery, kontoborttagning och dataexport (grund), integritetspolicy och villkor (utkast).

**Acceptanskriterier:** Registrering, inloggning (inkl. Google), utloggning fungerar i E2E; favorit sparas och visas; skyddade endpoints returnerar 401/403 korrekt; lösenord hashade; rate limit-test; kontoborttagning raderar personuppgifter.

### PR 4 – Taggar, betyg och recensioner + SEO-sidor (ca 4–5 kvällar)

**Innehåll:** Taggtaxonomi (inhägnad, toalett, skugga, café i närheten, ålder 0–2/2–4/5+, tillgängligt, gungor, sandlåda, vattenlek m.fl.), taggröster (ja/nej/vet inte, "bekräfta"), konsensusberäkning, recensioner (1–5 + text + åldersgrupp, en per användare), aggregeringsjobb, filter på taggar och betyg, platssida med proveniens ("Enligt OSM", "Enligt användare"). SEO: meta-injektion, JSON-LD, `sitemap.xml`, kommunsidor.

**Acceptanskriterier:** Filtrering med minst fem taggar fungerar mot databasen (testad med seed); konsensus visas som "x av y"; en användare kan inte rösta/recensera dubbelt; platssidor har unika title/description/canonical och giltig JSON-LD (Rich Results-testet); sitemap innehåller alla aktiva platser.

### PR 5 – Foton (ca 4–5 kvällar)

**Innehåll:** Presigned uppladdning till karantänbucket, Hangfire-jobb för validering, **EXIF/GPS-rensning**, skalning, miniatyrer (WebP), blurhash, ansiktsdetektering (ONNX), moderationsstatus, CDN-leverans, rapportknapp, uppladdningsvillkor ("inga identifierbara personer/barn").

**Acceptanskriterier:** Enhetstest bevisar att utdatafilen saknar EXIF/GPS (inkl. känd testbild med GPS); bild med ansikte hamnar i granskning eller blir blurrad enligt policy; nya användares bilder syns inte före godkännande; originalfilen raderas ≤ 24 h; filgränser och MIME-kontroll testade; bilder levereras från CDN-domänen.

### PR 6 – Community: lägg till plats, rättelser, rapporter, moderering (ca 5–6 kvällar)

**Innehåll:** "Lägg till plats" (nål + formulär + dubblettvarning), rättelseförslag, rapporter på recensioner/foton/platser/användare, moderatorgränssnitt (kö, beslut, motivering), `moderation_actions`, tillitsnivåer och automatiska regler (≥ 3 rapporter döljer tillfälligt), notiser till användaren vid borttagning, DSA-vänligt anmälningsflöde, sida "Rapportera innehåll".

**Acceptanskriterier:** En ny plats från en ny användare är `pending` tills moderator godkänner; dublettvarning vid < 40 m; rapport döljer innehåll vid tröskeln och loggas; moderatorbeslut har motivering och syns i audit-loggen; rollkontroller testade (användare når inte moderationsendpoints); E2E för hela flödet.

### PR 7 – PWA, tillgänglighet, prestanda, polering (ca 3–4 kvällar) ✅

**Innehåll:** `vite-plugin-pwa` (installerbar, app-shell offline, cache av favoriter/senaste platser), mobilpolish, mörkt läge, WCAG-genomgång (axe i Playwright), Lighthouse CI, felsidor, tomma tillstånd, engelska översättningar (valfritt), första stretch: **Lekplatsrunda** (Google Maps-URL med waypoints).

**Acceptanskriterier:** Lighthouse mobil: Performance ≥ 90, Accessibility ≥ 95, PWA installerbar; appen visar favoriter offline; inga axe-fel av typen "serious/critical"; E2E på mobilviewport grön.

Lighthouse CI kör mobilprofilen tre gånger per sida för kartan, Plaskdammen och inloggningen. Mediankörningen ska nå minst 0,95 i tillgänglighet på varje sida. Prestandamålet är 0,90. Under målet fallerar inloggningens kontroll, medan kartan och Plaskdammen ger en varning. Kartvyerna använder programvarurenderad WebGL i headless Chromium och hämtar kartrutor från OpenFreeMap, vilket gör mätningen beroende av körmiljön och det externa nätverket. HTML- och JSON-rapporter publiceras som CI-artefakten `lighthouse-report`.

Platslistan och platskortet kan visas innan MapLibre laddas. Kartan startar automatiskt efter första målningen när huvudtråden har ledig tid. När koordinaterna finns vid kartstart öppnas ett direktbesök på en plats i rätt zoomläge, vilket undviker flygningen från pilotområdet.

Lokala mobilmätningar av produktionsbygget med E2E-databasen, före och efter ändringen. Tabellen visar den representativa körningen som Lighthouse CI väljer med `median-run` bland tre mätningar per sida.

| Sida | Prestanda | FCP | LCP | TBT |
|---|---:|---:|---:|---:|
| Kartan | 0,46 → 0,64 | 0,76 → 0,75 s | 7,25 → 3,40 s | 3 960 → 1 799 ms |
| Plaskdammen | 0,46 → 0,64 | 0,75 → 0,75 s | 6,64 → 3,41 s | 8 190 → 1 738 ms |

Alla tre sidor fick 1,00 i tillgänglighet och inloggningen fick 0,96 i prestanda. Plaskdammens direkta kartstart minskade antalet anrop för vektorrutor från 32–34 till 6. De längsta uppgifterna på huvudtråden var fortfarande kopplade till MapLibre (0,83–1,14 s) under programvarurenderingen. Prestandakontrollerna för kartan och platsvyn ligger kvar på varningsnivå.

Lighthouse 12 tog bort PWA-kategorin. Playwright kontrollerar manifest, ikoner och aktiv service worker samt att en visad favorit och dess platsuppgifter går att öppna offline i båda webbläsarprojekten. [Chrome om PWA-kategorin](https://developer.chrome.com/blog/update-install-criteria)

### PR 8 – Drift, observabilitet, lansering, Google-tillägg (ca 3–4 kvällar)

**Innehåll:** Dockerfile (multi-stage), `fly.toml`, Managed Postgres med PostGIS, R2-buckets och CDN, secrets, `deploy.yml`, domän + TLS, OpenTelemetry/Sentry, backup-rutin och återställningstest, Cloudflare-regler, GDPR-sidor färdiga (integritetspolicy, villkor, cookie-info, kontaktuppgift), lanseringschecklista. **Valfritt Google-tillägg:** (a) `place_id`-koppling via Text Search (Essentials IDs Only) som körs som jobb mot egna platser, med uppdatering av ID äldre än 12 månader, (b) Places UI Kit-sök eller platsdetaljer bakom en funktionsflagga (respektera Experimental-status och attribution), (c) budgetvarningar och dagskvoter om något Google-API aktiveras.

**Acceptanskriterier:** Produktions-URL svarar över HTTPS; deploy sker automatiskt vid merge; återställning från backup testad; felspårning fångar ett testfel; alla attributioner och juridiska sidor finns; kostnads-/kvotvarningar konfigurerade; README beskriver körning, arkitektur, datakällor och licenser.

**Total uppskattning:** ca 28–36 kvällar (ca 3–4 månader vid 2–3 kvällar i veckan). Skärlinje: efter PR 6 är MVP klar.

---

## 7. Risker och beslut som du måste fatta

### 7.1 Risker (med åtgärder)

| Risk | Sannolikhet/effekt | Åtgärd |
|---|---|---|
| **Kall start:** tomma betyg och foton gör appen oanvändbar | Hög / hög | Seeda med OSM-data (redan 21k platser), börja i *en* kommun/ett område med lokal lansering (föräldragrupper, förskolor), gör taggar till ett-tryck-bekräftelser, gör kartan användbar *utan* community |
| **Konkurrens:** lekplats.eu och Fritidskartan.se finns | Hög / medel | Positionera på community (betyg, foton, ålderstaggar) och UX, inte på ren kartdata. Kontakta dem gärna om samarbete. |
| **Googles villkor ändras igen** (som Spotify) | Medel / medel | Google är inte kritisk beroende. Bara inloggning, länkar och valfria tillägg. |
| **ODbL-tolkning** | Låg–medel / medel | Separata tabeller, proveniens, öppen OSM-export. Fråga OSMF/licenslistan vid osäkerhet. |
| **Kommunlicenser oklara** | Hög / låg | Använd bara data med tydlig licens, maila övriga, fall tillbaka på OSM |
| **Bilder på barn / GDPR** | Medel / hög | Policy, ansiktsdetektering, förgranskning, snabb borttagning, EXIF-rensning, 18-årsgräns |
| **Modereringsbörda** | Medel / medel | Tillitsnivåer, automatiska regler, rapportprioritering, låg start (kö hanteras av dig) |
| **Missbruk/spam/falska betyg** | Medel / medel | Rate limiting, en recension per användare, rapporter, kontoålder före foton |
| **Ansvar som privatperson** för en publik tjänst med användarinnehåll | Medel / medel | Överväg enskild firma/AB, tydliga villkor och kontaktpunkt, DSA/BBS-lag (se 3.9). Läs på innan publik lansering. |
| **Scope creep** | Hög / medel | Håll skärlinjen efter PR 6, stretch bara om tid finns |
| **Kostnadsspik** (om Google-API används) | Låg / hög | Dagskvoter, begränsade nycklar, budgetvarningar, och aktivera inte Google-API:er i MVP |
| **Tredje parts tjänster ändras** (Fly, R2-priser höjs 2027, Neon, MapTiler) | Medel / låg | Docker + standardverktyg, abstraktioner för lagring och karta |
| **Kodlicenser (ImageSharp)** | Låg / låg | Läs licensen, ha SkiaSharp som reserv |

### 7.2 Beslut du behöver ta

| # | Beslut | Alternativ | Min rekommendation |
|---|---|---|---|
| 1 | **Datastrategi / Google** | (A) OSM + kommun som bas, Google bara för inloggning/länkar/valfria tillägg. (B) Som A men Google Maps JS som baskarta för våra data. | **A.** Villkorligt säkert, billigt, offline-möjligt. Välj B bara om du prioriterar Googles utseende/satellitvy över kostnad och portfolio-poäng. |
| 2 | **Baskarta (om A)** | Protomaps på R2 (egen), MapTiler Flex, Stadia | Protomaps; MapTiler/Stadia som snabbstart under utveckling |
| 3 | **Hosting** | Fly.io, Azure, Neon-kombination | Fly.io; Azure om du vill ha Microsoft på CV:t (räkna med ca 2–3× kostnad) |
| 4 | **Inloggning** | ASP.NET Identity + Google, Entra External ID, Auth0/Clerk | Identity + Google |
| 5 | **Fotopolicy vid lansering** | Foton från dag 1 med förgranskning; eller foton först efter betalsteg/tillitsnivå; eller lansera utan foton i MVP | Foton i PR 5 men **alltid förgranskade för nya användare** och med ansiktsdetektering |
| 6 | **Pilotområde** | En kommun/stad först, eller hela landet | Ett område för lansering, hela landet för data. (Fråga: var bor du? Där har du bäst koll och nätverk.) |
| 7 | **Namn och domän** | `lekplatskartan.se` eller annat | Kontrollera tillgänglighet och varumärke (PRV) innan du binder dig |
| 8 | **Öppen eller stängd repo** | Publik repo (portfolio) eller privat | Publik repo, inga hemligheter, tydlig README. Appens datalicenser dokumenteras. |
| 9 | **Juridisk form** | Privatperson, enskild firma eller bolag | Läs på om DSA/BBS-lagen och GDPR-ansvar; kolla med Skatteverket/Bolagsverket om verksamheten ska drivas kommersiellt |
| 10 | **Kontakta kommuner** | Mejla Malmö, Göteborg, Stockholm, Uppsala om lekplatsdata/licens | Ja. Ger både data och en portfolio-historia |
| 11 | **Kvalitetsbar för moderering** | Förmoderera allt, eller efterhandsmoderera för betrodda | Förmoderera nya användare, efterhand för betrodda |
| 12 | **Google-tillägg (PR 8)** | Hoppa över, bara `place_id`-koppling, eller UI Kit-sök | Börja med Maps URLs (gratis); UI Kit först när det lämnat Experimental |

### 7.3 Frågor till Google (om du vill vara säker)

Om du ändå vill använda Googles karta eller Places i större skala, skicka en fråga till Google Maps Platform Support/Sales och be om skriftligt svar på:

1. Är en användarbetygsatt lekplatskarta med egna markörer på Googles karta ett tillåtet användningsfall under "listing or directory service"-förbudet?
2. Får vi koppla `place_id` till egna platser och visa Places UI Kit-detaljer på en MapLibre-karta (EES-villkoren, avsnitt 15.3 / 16)?
3. Kan Places API-innehåll över huvud taget användas för en lekplatskarta under EES Permitted Uses?

---

## 8. Samarbete, arbetssätt och nästa steg

- **Roller:** Jag (Sven/CODY) planerar och bygger tillsammans med dig. **GITY | Github Manager** hanterar bara Git/GitHub (skapa repo och branches, PR, squash-merge).
- **Bygget:** Utvecklingen sker med **Codex CLI** (`codex exec`) som körs på boxen. Det är ditt beslut från 11 december 2026.
- **Commits:** Alla commits författas och committas **enbart av Alexander Karlsson** (GitHub: Alexander-Karlsson, Alexanderkarlsson3@gmail.com). Inga Cursor Agent-, bot- eller medförfattare, ingen `Co-authored-by`-rad. Varje brief till Codex och till GITY ska upprepa detta, och varje PR-rapport ska innehålla commit-författaren.
- **Flödet:** Du granskar, säger "merga", och jag ber GITY squash-merga med dig som författare.
- **Innan bygget börjar:** Ta besluten 1–6 i avsnitt 7.2. Resten kan tas under vägen.
- **Förslag på första steg efter ditt OK:** (1) Bekräfta datastrategi A, (2) kontakta Malmö (och en till kommun) om licens, (3) låt GITY skapa repot `lekplatskartan`, (4) starta PR 1.

---

## 9. Källor

**Google**
- Google Maps Platform Terms of Service (3.2.3 Restrictions Against Misusing the Services): https://cloud.google.com/maps-platform/terms
- Google Maps Platform Service Specific Terms (icke-EES; avsnitt 15 Places API): https://cloud.google.com/maps-platform/terms/maps-service-terms
- Google Maps Platform EEA Service Specific Terms (avsnitt 15, "No Use With any Map"): https://cloud.google.com/terms/maps-platform/eea/maps-service-terms
- Places API EEA Permitted Uses: https://cloud.google.com/terms/maps-platform/eea-places-api-permitted-uses
- Places API adjustments for EEA customers: https://developers.google.com/maps/comms/eea/places
- Policies and attributions for Places API (caching, attribution, uppdaterad 2026-12-09): https://developers.google.com/maps/documentation/places/web-service/policies
- Place IDs (lagring och uppdatering): https://developers.google.com/maps/documentation/places/web-service/place-id
- Place Types (`playground` i Table A): https://developers.google.com/maps/documentation/places/web-service/place-types
- Priser (Core services pricing list): https://developers.google.com/maps/billing-and-pricing/pricing
- Hantera kostnader (kvoter, budgetar, nycklar): https://developers.google.com/maps/billing-and-pricing/manage-costs
- Places UI Kit (Experimental): https://developers.google.com/maps/documentation/javascript/places-ui-kit/overview
- Maps URLs: https://developers.google.com/maps/documentation/urls/get-started

**OpenStreetMap och kartor**
- OSMF Collective Database Guideline: https://osmfoundation.org/wiki/Licence/Community_Guidelines/Collective_Database_Guideline_Guideline
- OSMF Produced Work Guideline: https://wiki.osmfoundation.org/wiki/Licence/Community_Guidelines/Produced_Work_-_Guideline
- OSM Metadata Layers Guideline: https://wiki.openstreetmap.org/wiki/Open_Data_License/Metadata_Layers_-_Guideline
- Overpass API (Commons/användarpolicy): https://dev.overpass-api.de/overpass-doc/en/preface/commons.html och https://wiki.openstreetmap.org/wiki/Overpass_API
- OSM Tile Usage Policy: https://operations.osmfoundation.org/policies/tiles/
- Geofabrik Sverige-extrakt: https://download.geofabrik.de/europe/sweden.html
- Protomaps: https://protomaps.com/
- MapTiler priser: https://www.maptiler.com/cloud/pricing/
- Stadia Maps priser: https://stadiamaps.com/pricing/

**Svenska öppna data och konkurrenter**
- Specifikation Lekplatser (Länkade Data): https://gitlab.com/lankadedata/spec/lekplatser och https://lankadedata.se/spec/lekplatser/
- Internetstiftelsen, datamängden Lekplats: https://internetstiftelsen.se/dataverkstaden/datamangder/lekplats/
- Malmö öppna data (Playgrounds): https://opendata.malmo.se/en
- Uppsala kommun, Lekplatser: https://data-uppsala-kommun.opendata.arcgis.com/datasets/lekplatser
- Oxelösunds kommun, öppna data: https://www.oxelosund.se/kommun-och-politik/kvalitet-resultat-och-jamforelser/oppna-data
- Göteborgs Stad, öppna data: https://goteborg.se/wps/portal/start/kommun-och-politik/sa-arbetar-goteborgs-stad-med/digitalisering/oppna-data
- Lekplats.eu (datakällor och licenser): https://lekplats.eu/datakallor/ och https://lekplats.eu/
- Fritidskartan: https://fritidskartan.se/stockholm/lekplatser/ och https://fritidskartan.se/goteborg/

**Drift och kostnad**
- Cloudflare R2: https://developers.cloudflare.com/r2/pricing/
- Neon: https://neon.com/pricing
- Fly.io: https://fly.io/docs/about/pricing/ och https://docs.fly.io/postgres/extensions
- Azure Container Apps: https://azure.microsoft.com/en-us/pricing/details/container-apps/
- Azure Database for PostgreSQL Flexible Server: https://azure.microsoft.com/en-us/pricing/details/postgresql/flexible-server/

**GDPR och juridik**
- IMY, publicera bilder, filmer och ljud på internet: https://www.imy.se/verksamhet/dataskydd/vi-guidar-dig/publicera-bilder-filmer-och-ljud-pa-internet
- IMY, ansvar för det man publicerar: https://www.imy.se/vanliga-fragor-och-svar/ar-jag-ansvarig-for-det-jag-publicerar-pa-sociala-medier/
- DSA (EU 2022/2065), **[Verifiera]**: https://eur-lex.europa.eu/eli/reg/2022/2065/oj
- Lag (1998:112) om ansvar för elektroniska anslagstavlor, **[Verifiera]**: https://www.riksdagen.se

**Verifierat den 11 december 2026.** Sidor som visade "senast uppdaterad": Places policies 2026-12-09, Service Specific Terms (icke-EES) 2026-12-09, Place IDs och Place Types 2026-11-19, Manage costs 2026-12-01, Maps URLs 2026-12-02.
