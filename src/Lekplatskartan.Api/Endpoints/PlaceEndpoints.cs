using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Lekplatskartan.Api.Endpoints;

public static class PlaceEndpoints
{
    private static readonly Dictionary<string, PlaceKind> Kinds = Enum.GetValues<PlaceKind>()
        .ToDictionary(kind => Wire(kind), StringComparer.Ordinal);
    private static readonly string[] FilterFacts = ["wheelchair", "lit"];

    public static void MapPlaceEndpoints(this WebApplication app)
    {
        app.MapGet("/api/places", InBounds);
        app.MapGet("/api/places/nearby", Nearby);
        app.MapGet("/api/places/search", Search);
        app.MapGet("/api/places/{idOrSlug}", Details);
        app.MapGet("/api/municipalities", Municipalities);
        app.MapGet("/api/municipalities/{slug}", PlaceCatalog.MunicipalityDetails);
    }

    private static async Task<IResult> Search(string? q, AppDbContext db, CancellationToken ct)
    {
        if (q?.Trim() is not { Length: >= 2 and <= 120 } query || query.Contains('\0')) return Results.Ok(Array.Empty<object>());
        var term = query.ToLowerInvariant();
        var rows = await PlaceCatalog.ActivePlaces(db)
            .Where(p => p.Place.Name.ToLower().Contains(term) || p.Place.Slug == query ||
                p.MunicipalityName != null && p.MunicipalityName.ToLower().Contains(term))
            .OrderByDescending(p => p.Place.Slug == query || p.Place.Name.ToLower() == term)
            .ThenBy(p => p.Place.Name).ThenBy(p => p.Place.Id).Take(20)
            .Select(p => new
            {
                p.Place.Id,
                p.Place.Name,
                p.Place.Slug,
                p.Place.MunicipalityCode,
                p.MunicipalityName,
                p.MunicipalitySlug
            }).ToListAsync(ct);
        return Results.Ok(rows.Select(p => new
        {
            p.Id,
            p.Name,
            p.Slug,
            Municipality = p.MunicipalityName,
            url = PlaceCatalog.PlacePath(PlaceCatalog.MunicipalitySlug(p.MunicipalitySlug, p.MunicipalityCode), p.Slug)
        }));
    }

    private static async Task<IResult> InBounds(AppDbContext db, string? bbox, string? kinds, string? facts,
        string? limit, string? zoom, string? tags, string? minRating, CancellationToken ct)
    {
        if (!TryBounds(bbox, out var bounds))
        {
            return Invalid("bbox", "Ange minLon,minLat,maxLon,maxLat i WGS84.");
        }
        if (!TryLimit(limit, 2000, out var count))
        {
            return Invalid("limit", "Ange ett positivt heltal.");
        }
        if (zoom is not null && (!Number(zoom, out var level) || level is < 0 or > 24))
        {
            return Invalid("zoom", "Ange en zoomnivå mellan 0 och 24.");
        }
        if (!TryFilters(kinds, facts, out var selectedKinds, out var selectedFacts))
        {
            return Invalid("filters", "Okänd platstyp eller källuppgift.");
        }

        if (!TryCommunityFilters(tags, minRating, out var selectedTags, out var rating))
        {
            return Invalid("filters", "Ange giltiga taggar och en betygsgräns mellan 1 och 5.");
        }

        // Cast to planar WGS84 geometry to support rectangular bounds across wide views.
        // AddImport creates a matching expression GiST index.
        var spatial = db.Places.FromSql($"""
            SELECT * FROM places
            WHERE location::geometry && ST_MakeEnvelope({bounds.MinLon}, {bounds.MinLat}, {bounds.MaxLon}, {bounds.MaxLat}, 4326)
            """);
        var rows = await ListPlaces(db, spatial, selectedKinds, selectedFacts, selectedTags, rating)
            .OrderBy(p => p.Id).Take(count + 1).ToListAsync(ct);
        var visible = rows.Take(count).ToArray();
        var osm = await MatchedFacts(db, visible, selectedTags, ct);
        var features = visible.Select(p => new PlaceFeature("Feature", p.Id,
            new PointGeometry("Point", [p.Location.X, p.Location.Y]), Properties(p, selectedTags, osm[p.Id])));
        return Results.Ok(new PlaceCollection("FeatureCollection", features, rows.Count > count));
    }

    private static async Task<IResult> Nearby(AppDbContext db, string? lat, string? lon, string? radius,
        string? limit, string? kinds, string? facts, string? tags, string? minRating, CancellationToken ct)
    {
        if (!TryNearby(lat, lon, radius, out var location, out var meters))
        {
            return Invalid("location", "Ange latitud och longitud i WGS84 och en radie mellan 0 och 25 000 meter.");
        }
        if (!TryLimit(limit, 50, out var count))
        {
            return Invalid("limit", "Ange ett positivt heltal.");
        }
        if (!TryFilters(kinds, facts, out var selectedKinds, out var selectedFacts))
        {
            return Invalid("filters", "Okänd platstyp eller källuppgift.");
        }

        if (!TryCommunityFilters(tags, minRating, out var selectedTags, out var rating))
        {
            return Invalid("filters", "Ange giltiga taggar och en betygsgräns mellan 1 och 5.");
        }

        var rows = await ListPlaces(db, db.Places.Where(p => p.Location.IsWithinDistance(location, meters)),
            selectedKinds, selectedFacts, selectedTags, rating)
            .OrderBy(p => p.Location.Distance(location)).ThenBy(p => p.Id).Take(count)
            .Select(p => new { Place = p, Distance = p.Location.Distance(location) }).ToListAsync(ct);
        var osm = await MatchedFacts(db, rows.Select(row => row.Place), selectedTags, ct);
        return Results.Ok(rows.Select(row =>
        {
            var p = row.Place;
            var properties = Properties(p, selectedTags, osm[p.Id]);
            return new
            {
                properties.Id,
                properties.Slug,
                properties.Name,
                properties.Kind,
                properties.MunicipalityCode,
                properties.Source,
                properties.MunicipalitySlug,
                properties.TagMatches,
                rating_avg = properties.RatingAvg,
                rating_count = properties.RatingCount,
                lat = p.Location.Y,
                lon = p.Location.X,
                distanceMeters = row.Distance
            };
        }));
    }

    private static async Task<IResult> Details(AppDbContext db, HttpContext ctx, string idOrSlug,
        string? municipality, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "private, no-store";
        var query = PlaceCatalog.ActivePlaces(db);
        query = Guid.TryParse(idOrSlug, out var id)
            ? query.Where(p => p.Place.Id == id || p.Place.Slug == idOrSlug).OrderByDescending(p => p.Place.Id == id)
            : query.Where(p => p.Place.Slug == idOrSlug);
        var place = await query.FirstOrDefaultAsync(ct);

        if (place is null)
        {
            return Results.NotFound();
        }

        var p = place.Place;
        var municipalitySlug = PlaceCatalog.MunicipalitySlug(place.MunicipalitySlug, p.MunicipalityCode);
        if (municipality is not null && (municipality != municipalitySlug || idOrSlug != p.Slug))
        {
            return Results.NotFound();
        }

        var facts = await db.PlaceSourceFacts.AsNoTracking().Where(f => f.PlaceId == p.Id)
            .OrderBy(f => f.Source).ThenBy(f => f.SourceRef).ThenBy(f => f.Key).ToListAsync(ct);
        var groups = facts.GroupBy(f => new { f.Source, f.SourceRef, f.License, f.Attribution })
            .Select(group => new FactGroup(group.Key.Source, group.Key.SourceRef, group.Key.License,
                group.Key.Attribution, group.Max(f => f.ImportedAt),
                group.Select(f => new FactValue(f.Key, f.Value, f.ImportedAt))));
        var osm = TagTaxonomy.SourceFacts(facts);
        var consensus = Aggregation.Read(place.Aggregate?.TagConsensus);
        var userId = CommunityEndpoints.UserId(ctx);

        return Results.Ok(new
        {
            p.Id,
            p.Slug,
            p.Name,
            kind = Wire(p.Kind),
            lat = p.Location.Y,
            lon = p.Location.X,
            p.MunicipalityCode,
            municipalitySlug,
            place.MunicipalityName,
            p.AddressText,
            description = p.Source == PlaceSource.User ? await db.PlaceSubmissions.Where(s => s.PlaceId == p.Id)
                .Select(s => s.Payload).SingleOrDefaultAsync(ct) is { } submission
                    ? JsonSerializer.Deserialize<DescriptionPayload>(submission, JsonSerializerOptions.Web)?.Description : null : null,
            source = Wire(p.Source),
            p.SourceRef,
            p.SourceLicense,
            p.SourceAttribution,
            p.SourceImportedAt,
            url = PlaceCatalog.PlacePath(municipalitySlug, p.Slug),
            directionsUrl = FormattableString.Invariant(
                $"https://www.google.com/maps/dir/?api=1&destination={p.Location.Y},{p.Location.X}"),
            facts = groups,
            tags = TagTaxonomy.All.Select(t => new TagRow(t.Key, t.LabelSv, t.Group, TagTaxonomy.OsmValue(t.Key, osm),
                Aggregation.ForTag(consensus, t.Key))),
            rating_avg = place.Aggregate?.RatingAvg,
            rating_count = place.Aggregate?.RatingCount ?? 0,
            myVotes = userId == Guid.Empty ? null : await CommunityEndpoints.OwnVotes(db, p.Id, userId, ct),
            myReview = userId == Guid.Empty ? null : await CommunityEndpoints.OwnReview(db, p.Id, userId, ct)
        });
    }

    private static async Task<IResult> Municipalities(AppDbContext db, CancellationToken ct) =>
        Results.Ok(await PlaceCatalog.MunicipalityRoutes(db).OrderBy(m => m.Name)
            .Select(m => new
            {
                m.Code,
                m.Name,
                m.Slug,
                placeCount = db.Places.Count(p => p.MunicipalityCode == m.Code && p.Status == PlaceStatus.Active)
            }).ToListAsync(ct));

    private static IQueryable<PlacePoint> ListPlaces(AppDbContext db, IQueryable<Place> query, PlaceKind[] kinds,
        string[] facts, string[] tags, decimal? rating)
    {
        query = query.AsNoTracking().Where(p => p.Status == PlaceStatus.Active);
        if (kinds.Length > 0)
        {
            query = query.Where(p => kinds.Contains(p.Kind));
        }
        foreach (var fact in facts)
        {
            query = query.Where(p => p.Facts.Any(f => f.Source == "osm" && f.Key == fact && f.Value == "yes"));
        }

        var scored = from p in query
                     join a in db.PlaceAggregates on p.Id equals a.PlaceId into aggregates
                     from a in aggregates.DefaultIfEmpty()
                     select new { Place = p, Aggregate = a };
        if (rating is { } threshold)
        {
            scored = scored.Where(row => row.Aggregate!.RatingCount > 0 && row.Aggregate.RatingAvg >= threshold);
        }
        foreach (var tag in tags)
        {
            var (yes, no) = TagTaxonomy.OsmFacts(tag);
            var expected = JsonSerializer.Serialize(new Dictionary<string, object> { [tag] = new { consensus = "yes" } });
            scored = yes.Length == 0
                ? scored.Where(row => EF.Functions.JsonContains(row.Aggregate!.TagConsensus, expected))
                : scored.Where(row => EF.Functions.JsonContains(row.Aggregate!.TagConsensus, expected) ||
                    (row.Place.Facts.Any(f => f.Source == "osm" && yes.Contains(f.Key + "=" + f.Value)) &&
                     !row.Place.Facts.Any(f => f.Source == "osm" && no.Contains(f.Key + "=" + f.Value))));
        }
        var includeConsensus = tags.Length > 0;
        return from row in scored
               join m in PlaceCatalog.MunicipalityRoutes(db) on row.Place.MunicipalityCode equals m.Code into municipalities
               from m in municipalities.DefaultIfEmpty()
               select new PlacePoint
               {
                   Id = row.Place.Id,
                   Slug = row.Place.Slug,
                   Name = row.Place.Name,
                   Kind = row.Place.Kind,
                   MunicipalityCode = row.Place.MunicipalityCode,
                   MunicipalitySlug = m!.Slug,
                   Source = row.Place.Source,
                   Location = row.Place.Location,
                   RatingAvg = row.Aggregate!.RatingAvg,
                   RatingCount = row.Aggregate == null ? 0 : row.Aggregate.RatingCount,
                   TagConsensus = includeConsensus ? row.Aggregate!.TagConsensus : null
               };
    }

    private static async Task<ILookup<Guid, string>> MatchedFacts(AppDbContext db, IEnumerable<PlacePoint> places,
        string[] tags, CancellationToken ct)
    {
        var keys = tags.SelectMany(tag =>
        {
            var (yes, no) = TagTaxonomy.OsmFacts(tag);
            return yes.Concat(no).Select(rule => rule.Split('=')[0]);
        }).Distinct().ToArray();
        var ids = places.Select(p => p.Id).ToArray();
        if (keys.Length == 0 || ids.Length == 0)
        {
            return Array.Empty<Guid>().ToLookup(id => id, _ => "");
        }
        var rows = await db.PlaceSourceFacts.AsNoTracking().Where(f => ids.Contains(f.PlaceId) && f.Source == "osm" && keys.Contains(f.Key))
            .Select(f => new { f.PlaceId, Fact = f.Key + "=" + f.Value }).ToListAsync(ct);
        return rows.ToLookup(f => f.PlaceId, f => f.Fact);
    }

    private static PlaceProperties Properties(PlacePoint p, string[] tags, IEnumerable<string> facts)
    {
        var osm = facts.ToHashSet(StringComparer.Ordinal);
        var consensus = tags.Length == 0 ? [] : Aggregation.Read(p.TagConsensus);
        var matches = tags.ToDictionary(tag => tag,
            tag => new TagMatch(TagTaxonomy.OsmValue(tag, osm) == "yes", Aggregation.ForTag(consensus, tag).Outcome == "yes"));
        return new(p.Id, p.Slug, p.Name, Wire(p.Kind), p.MunicipalityCode, Wire(p.Source),
            PlaceCatalog.MunicipalitySlug(p.MunicipalitySlug, p.MunicipalityCode), p.RatingAvg, p.RatingCount, matches);
    }

    private static bool TryCommunityFilters(string? tags, string? minRating, out string[] selectedTags, out decimal? rating)
    {
        selectedTags = Split(tags);
        rating = null;
        if (minRating is not null)
        {
            if (!decimal.TryParse(minRating, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) ||
                parsed is < 1 or > 5)
            {
                return false;
            }
            rating = parsed;
        }
        return selectedTags.All(TagTaxonomy.Contains);
    }

    private static bool TryFilters(string? kinds, string? facts, out PlaceKind[] selectedKinds, out string[] selectedFacts)
    {
        var kindValues = Split(kinds);
        selectedFacts = Split(facts);
        selectedKinds = kindValues.Where(Kinds.ContainsKey).Select(kind => Kinds[kind]).ToArray();
        return selectedKinds.Length == kindValues.Length && selectedFacts.All(FilterFacts.Contains);
    }

    private static string[] Split(string? value) => string.IsNullOrEmpty(value) ? [] :
        value.Split(',', StringSplitOptions.TrimEntries).Distinct().ToArray();

    public static bool TryBounds(string? value, out Bounds bounds)
    {
        bounds = default;
        var parts = value?.Split(',');
        if (parts is not { Length: 4 } ||
            !Number(parts[0], out var west) || !Number(parts[1], out var south) ||
            !Number(parts[2], out var east) || !Number(parts[3], out var north) ||
            west < -180 || east > 180 || south < -90 || north > 90 || west >= east || south >= north)
        {
            return false;
        }
        bounds = new Bounds(west, south, east, north);
        return true;
    }

    public static bool TryNearby(string? lat, string? lon, string? radius, out Point location, out double meters)
    {
        location = null!;
        meters = 1500;
        if (!Number(lat, out var y) || Math.Abs(y) > 90 || !Number(lon, out var x) || Math.Abs(x) > 180 ||
            (radius is not null && (!Number(radius, out meters) || meters is <= 0 or > 25000)))
        {
            return false;
        }
        location = new Point(x, y) { SRID = 4326 };
        return true;
    }

    private static bool TryLimit(string? value, int maximum, out int limit)
    {
        limit = maximum;
        if (value is null)
        {
            return true;
        }
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var requested) || requested < 1)
        {
            return false;
        }
        limit = Math.Min(requested, maximum);
        return true;
    }

    private static bool Number(string? value, out double number) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private static IResult Invalid(string key, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [key] = [message] });

    internal static string Wire<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    public readonly record struct Bounds(double MinLon, double MinLat, double MaxLon, double MaxLat);

    private sealed class PlacePoint
    {
        public Guid Id { get; init; }
        public required string Slug { get; init; }
        public required string Name { get; init; }
        public PlaceKind Kind { get; init; }
        public required string MunicipalityCode { get; init; }
        public string? MunicipalitySlug { get; init; }
        public PlaceSource Source { get; init; }
        public required Point Location { get; init; }
        public decimal? RatingAvg { get; init; }
        public int RatingCount { get; init; }
        public string? TagConsensus { get; init; }
    }

    private sealed record PlaceCollection(string Type, IEnumerable<PlaceFeature> Features, bool Truncated);
    private sealed record PlaceFeature(string Type, Guid Id, PointGeometry Geometry, PlaceProperties Properties);
    private sealed record PointGeometry(string Type, double[] Coordinates);
    private sealed record DescriptionPayload(string? Description);

    private sealed record PlaceProperties(Guid Id, string Slug, string Name, string Kind, string MunicipalityCode, string Source,
        string MunicipalitySlug, [property: JsonPropertyName("rating_avg")] decimal? RatingAvg,
        [property: JsonPropertyName("rating_count")] int RatingCount, IReadOnlyDictionary<string, TagMatch> TagMatches);
    private sealed record TagMatch(bool Osm, bool Users);
    private sealed record FactValue(string Key, string Value, DateTimeOffset ImportedAt);
    private sealed record FactGroup(string Source, string SourceRef, string License, string Attribution,
        DateTimeOffset ImportedAt, IEnumerable<FactValue> Values);
}
