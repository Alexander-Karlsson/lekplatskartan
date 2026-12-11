using System.Globalization;
using System.Text.Json;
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
        app.MapGet("/api/places/{idOrSlug}", Details);
        app.MapGet("/api/municipalities", Municipalities);
    }

    private static async Task<IResult> InBounds(AppDbContext db, string? bbox, string? kinds, string? facts,
        string? limit, string? zoom, CancellationToken ct)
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

        // Cast to planar WGS84 geometry to support rectangular bounds across wide views.
        // AddImport creates a matching expression GiST index.
        var spatial = db.Places.FromSql($"""
            SELECT * FROM places
            WHERE location::geometry && ST_MakeEnvelope({bounds.MinLon}, {bounds.MinLat}, {bounds.MaxLon}, {bounds.MaxLat}, 4326)
            """);
        var rows = await Filter(spatial, selectedKinds, selectedFacts).OrderBy(place => place.Id)
            .Select(p => new PlacePoint(p.Id, p.Slug, p.Name, p.Kind, p.MunicipalityCode, p.Source, p.Location))
            .Take(count + 1).ToListAsync(ct);
        var features = rows.Take(count).Select(p => new PlaceFeature("Feature", p.Id,
            new PointGeometry("Point", [p.Location.X, p.Location.Y]),
            new PlaceProperties(p.Id, p.Slug, p.Name, Wire(p.Kind), p.MunicipalityCode, Wire(p.Source))));
        return Results.Ok(new PlaceCollection("FeatureCollection", features, rows.Count > count));
    }

    private static async Task<IResult> Nearby(AppDbContext db, string? lat, string? lon, string? radius,
        string? limit, string? kinds, string? facts, CancellationToken ct)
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

        var rows = await Filter(db.Places, selectedKinds, selectedFacts)
            .Where(p => p.Location.IsWithinDistance(location, meters))
            .Select(p => new
            {
                p.Id,
                p.Slug,
                p.Name,
                p.Kind,
                p.MunicipalityCode,
                p.Source,
                p.Location,
                Distance = p.Location.Distance(location)
            })
            .OrderBy(p => p.Distance).ThenBy(p => p.Id).Take(count).ToListAsync(ct);
        return Results.Ok(rows.Select(p => new NearbyPlace(p.Id, p.Slug, p.Name, Wire(p.Kind),
            p.MunicipalityCode, Wire(p.Source), p.Location.Y, p.Location.X, p.Distance)));
    }

    private static async Task<IResult> Details(AppDbContext db, string idOrSlug, CancellationToken ct)
    {
        var query = db.Places.AsNoTracking().Where(p => p.Status == PlaceStatus.Active);
        query = Guid.TryParse(idOrSlug, out var id)
            ? query.Where(p => p.Id == id || p.Slug == idOrSlug).OrderByDescending(p => p.Id == id)
            : query.Where(p => p.Slug == idOrSlug);
        var place = await query.Select(p => new
        {
            p.Id,
            p.Slug,
            p.Name,
            p.Kind,
            p.Location,
            p.MunicipalityCode,
            p.AddressText,
            p.Source,
            p.SourceRef,
            p.SourceLicense,
            p.SourceAttribution,
            p.SourceImportedAt,
            MunicipalityName = db.Municipalities.Where(m => m.Code == p.MunicipalityCode).Select(m => m.Name).FirstOrDefault()
        }).FirstOrDefaultAsync(ct);

        if (place is null)
        {
            return Results.NotFound();
        }

        var facts = await db.PlaceSourceFacts.AsNoTracking().Where(f => f.PlaceId == place.Id)
            .OrderBy(f => f.Source).ThenBy(f => f.SourceRef).ThenBy(f => f.Key)
            .Select(f => new { f.Source, f.SourceRef, f.License, f.Attribution, f.ImportedAt, f.Key, f.Value })
            .ToListAsync(ct);
        var groups = facts.GroupBy(f => new { f.Source, f.SourceRef, f.License, f.Attribution })
            .Select(group => new FactGroup(group.Key.Source, group.Key.SourceRef, group.Key.License,
                group.Key.Attribution, group.Max(f => f.ImportedAt),
                group.Select(f => new FactValue(f.Key, f.Value, f.ImportedAt))));
        var directions = FormattableString.Invariant(
            $"https://www.google.com/maps/dir/?api=1&destination={place.Location.Y},{place.Location.X}");
        return Results.Ok(new PlaceDetails(place.Id, place.Slug, place.Name, Wire(place.Kind),
            place.Location.Y, place.Location.X, place.MunicipalityCode, place.MunicipalityName, place.AddressText,
            Wire(place.Source), place.SourceRef, place.SourceLicense, place.SourceAttribution, place.SourceImportedAt,
            directions, groups));
    }

    private static async Task<IResult> Municipalities(AppDbContext db, CancellationToken ct) =>
        Results.Ok(await db.Municipalities.AsNoTracking().OrderBy(m => m.Name)
            .Select(m => new MunicipalitySummary(m.Code, m.Name,
                db.Places.Count(p => p.MunicipalityCode == m.Code && p.Status == PlaceStatus.Active))).ToListAsync(ct));

    private static IQueryable<Place> Filter(IQueryable<Place> query, PlaceKind[] kinds, string[] facts)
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
        return query;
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

    private static string Wire<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    public readonly record struct Bounds(double MinLon, double MinLat, double MaxLon, double MaxLat);

    private sealed record PlacePoint(Guid Id, string Slug, string Name, PlaceKind Kind, string MunicipalityCode,
        PlaceSource Source, Point Location);
    private sealed record PlaceCollection(string Type, IEnumerable<PlaceFeature> Features, bool Truncated);
    private sealed record PlaceFeature(string Type, Guid Id, PointGeometry Geometry, PlaceProperties Properties);
    private sealed record PointGeometry(string Type, double[] Coordinates);
    private sealed record PlaceProperties(Guid Id, string Slug, string Name, string Kind, string MunicipalityCode, string Source);
    private sealed record NearbyPlace(Guid Id, string Slug, string Name, string Kind, string MunicipalityCode, string Source,
        double Lat, double Lon, double DistanceMeters);
    private sealed record FactValue(string Key, string Value, DateTimeOffset ImportedAt);
    private sealed record FactGroup(string Source, string SourceRef, string License, string Attribution,
        DateTimeOffset ImportedAt, IEnumerable<FactValue> Values);
    private sealed record PlaceDetails(Guid Id, string Slug, string Name, string Kind, double Lat, double Lon,
        string MunicipalityCode, string? MunicipalityName, string? AddressText, string Source, string? SourceRef,
        string SourceLicense, string SourceAttribution, DateTimeOffset? SourceImportedAt, string DirectionsUrl,
        IEnumerable<FactGroup> Facts);
    private sealed record MunicipalitySummary(string Code, string Name, int PlaceCount);
}
