using Lekplatskartan.Domain;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Polygonize;
using OsmSharp;
using OsmSharp.Streams;
using OsmSharp.Tags;

namespace Lekplatskartan.Importer;

public sealed record ImportPlace(string SourceRef, string Name, PlaceKind Kind, Point Location,
    Polygon? Area, string MunicipalityCode, IReadOnlyDictionary<string, string> Facts);

public sealed record OsmSnapshot(IReadOnlyList<ImportPlace> Places, IReadOnlyList<Municipality> Municipalities, int Skipped);

public static class OsmReader
{
    internal static readonly GeometryFactory Factory = new(new PrecisionModel(), 4326);
    private static readonly HashSet<string> FactKeys = new(StringComparer.Ordinal)
    {
        "name", "operator", "access", "surface", "wheelchair", "lit", "fee", "opening_hours", "website",
        "description", "min_age", "max_age", "barrier", "fenced", "playground", "shade", "toilets", "bench", "covered", "check_date"
    };

    public static PlaceKind? Kind(TagsCollectionBase tags)
    {
        if (tags.Contains("leisure", "indoor_play") || tags.Contains("playground", "indoor"))
        {
            return PlaceKind.IndoorPlay;
        }

        if (tags.Contains("playground", "splash_pad") || tags.Contains("leisure", "splash_pad") ||
            tags.Contains("amenity", "splash_pad"))
        {
            return PlaceKind.SplashPad;
        }

        return tags.Contains("leisure", "playground") ? PlaceKind.Playground : null;
    }

    public static bool IsPrivate(TagsCollectionBase tags) =>
        tags.Contains("access", "private") || tags.Contains("access", "no");

    public static Dictionary<string, string> Facts(TagsCollectionBase tags) => tags
        .Where(tag => FactKeys.Contains(tag.Key) || tag.Key.StartsWith("playground:", StringComparison.Ordinal))
        .ToDictionary(tag => tag.Key, tag => tag.Value);

    private static string? Tag(TagsCollectionBase tags, string key) =>
        tags.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static string? Code(TagsCollectionBase tags) => new[] { "ref:scb", "ref:se:kommun", "ref:se:scb" }
        .Select(key => Tag(tags, key)).FirstOrDefault(code => code is { Length: 4 } && code.All(char.IsAsciiDigit));

    public static OsmSnapshot Read(string path, IReadOnlySet<string> scope)
    {
        var candidates = new List<(OsmGeo Object, PlaceKind Kind)>();
        var boundaries = new List<(Relation Relation, string Code)>();
        var ways = new Dictionary<long, long[]>();
        var wayIds = new HashSet<long>();
        var skipped = 0;

        foreach (var element in Stream(path))
        {
            if (element.Tags is not { Count: > 0 } tags)
            {
                continue;
            }

            if (element is Relation boundary && tags.Contains("boundary", "administrative") &&
                tags.Contains("admin_level", "7") && Code(tags) is { } code && (scope.Count == 0 || scope.Contains(code)))
            {
                boundaries.Add((boundary, code));
                wayIds.UnionWith(Members(boundary).Select(member => member.Id));
            }

            if (Kind(tags) is not { } kind)
            {
                continue;
            }

            if (IsPrivate(tags) || element is Relation && !tags.Contains("type", "multipolygon"))
            {
                skipped++;
                continue;
            }

            candidates.Add((element, kind));
            if (element is Way way)
            {
                ways.Add(way.Id!.Value, way.Nodes);
            }
            if (element is Relation relation)
            {
                wayIds.UnionWith(Members(relation).Select(member => member.Id));
            }
        }

        wayIds.ExceptWith(ways.Keys);
        if (wayIds.Count > 0)
        {
            foreach (var element in Stream(path, ignoreNodes: true))
            {
                if (element is Way way && wayIds.Remove(way.Id!.Value))
                {
                    ways.Add(way.Id.Value, way.Nodes);
                    if (wayIds.Count == 0)
                    {
                        break;
                    }
                }
            }
        }

        var nodeIds = ways.Values.SelectMany(ids => ids).ToHashSet();
        var coordinates = new Dictionary<long, Coordinate>(nodeIds.Count);
        if (nodeIds.Count > 0)
        {
            foreach (var element in Stream(path, nodesOnly: true))
            {
                if (element is Node node && nodeIds.Remove(node.Id!.Value))
                {
                    coordinates.Add(node.Id.Value, CoordinateOf(node));
                    if (nodeIds.Count == 0)
                    {
                        break;
                    }
                }
            }
        }

        LineString? Line(long id)
        {
            if (!ways.TryGetValue(id, out var ids) || ids.Length < 2)
            {
                return null;
            }

            var points = new Coordinate[ids.Length];
            for (var i = 0; i < ids.Length; i++)
            {
                if (!coordinates.TryGetValue(ids[i], out var point))
                {
                    return null;
                }
                points[i] = point;
            }
            return Factory.CreateLineString(points);
        }

        var municipalities = new List<Municipality>();
        foreach (var (relation, code) in boundaries.OrderBy(boundary => boundary.Relation.Id))
        {
            var geometry = Assemble(relation, Line);
            if (geometry is null)
            {
                skipped++;
                continue;
            }

            if (municipalities.Any(municipality => municipality.Code == code))
            {
                skipped++;
                continue;
            }

            municipalities.Add(new Municipality
            {
                Code = code,
                Name = Tag(relation.Tags, "name") ?? code,
                Geometry = geometry,
                SourceRef = Reference(relation)
            });
        }

        if (scope.Except(municipalities.Select(municipality => municipality.Code)).Any())
        {
            throw new InvalidDataException("Kommungräns saknas eller är ofullständig för den valda importen.");
        }

        var index = new MunicipalityIndex(municipalities);
        var places = new List<ImportPlace>();
        foreach (var (element, kind) in candidates)
        {
            Polygon? area = null;
            Point? location;
            switch (element)
            {
                case Node node:
                    location = Factory.CreatePoint(CoordinateOf(node));
                    break;
                case Way way when Line(way.Id!.Value) is { } line:
                    area = Area(line);
                    location = area?.InteriorPoint ?? line.InteriorPoint;
                    break;
                case Relation relation:
                    area = Assemble(relation, Line)?.Geometries.Cast<Polygon>().MaxBy(polygon => polygon.Area);
                    location = area?.InteriorPoint;
                    break;
                default:
                    location = null;
                    break;
            }

            if (location is null || location.IsEmpty)
            {
                skipped++;
                continue;
            }

            var code = index.Find(location);
            if (scope.Count > 0 && !scope.Contains(code))
            {
                skipped++;
                continue;
            }

            var tags = element.Tags;
            var name = Tag(tags, "name") ?? (Tag(tags, "addr:street") is { } street
                ? $"Lekplats {street}" : "Namnlös lekplats");
            places.Add(new ImportPlace(Reference(element), name, kind, location, area, code, Facts(tags)));
        }

        return new OsmSnapshot(places, municipalities, skipped);
    }

    public static Polygon? Area(LineString line)
    {
        if (!line.IsClosed || line.NumPoints < 4)
        {
            return null;
        }
        var polygon = Factory.CreatePolygon(line.Coordinates);
        return polygon.IsValid && polygon.Area > 0 ? polygon : null;
    }

    public static MultiPolygon? Assemble(Relation relation, Func<long, LineString?> resolve)
    {
        // Polygonizer extracts shells and holes from the combined linework. Requiring all
        // boundary segments avoids silently importing a partial administrative boundary.
        var polygonizer = new Polygonizer(true);
        var members = Members(relation).ToArray();
        foreach (var member in members)
        {
            if (resolve(member.Id) is not { } line)
            {
                return null;
            }
            polygonizer.Add(line);
        }
        var polygons = polygonizer.GetPolygons().Cast<Polygon>().ToArray();
        if (polygons.Length == 0 || polygonizer.GetDangles().Count > 0 ||
            polygonizer.GetCutEdges().Count > 0 || polygonizer.GetInvalidRingLines().Count > 0)
        {
            return null;
        }

        var geometry = Factory.CreateMultiPolygon(polygons);
        return geometry.IsValid ? geometry : null;
    }

    private static IEnumerable<RelationMember> Members(Relation relation) => relation.Members.Where(member =>
        member.Type == OsmGeoType.Way && member.Role is "outer" or "inner" or "" or null);

    private static Coordinate CoordinateOf(Node node) =>
        new(Math.Round(node.Longitude!.Value, 7), Math.Round(node.Latitude!.Value, 7));

    private static string Reference(OsmGeo element) =>
        FormattableString.Invariant($"osm:{element.Type.ToString().ToLowerInvariant()}/{element.Id}");

    private static IEnumerable<OsmGeo> Stream(string path, bool ignoreNodes = false, bool nodesOnly = false)
    {
        using var file = File.OpenRead(path);
        OsmStreamSource source = path.EndsWith(".pbf", StringComparison.OrdinalIgnoreCase)
            ? new PBFOsmStreamSource(file) : new XmlOsmStreamSource(file);
        while (source.MoveNext(ignoreNodes, nodesOnly, nodesOnly || ignoreNodes))
        {
            yield return source.Current();
        }
    }
}

public sealed class MunicipalityIndex
{
    private readonly STRtree<(string Code, IPreparedGeometry Shape)> _index = new();

    public MunicipalityIndex(IEnumerable<Municipality> municipalities)
    {
        foreach (var municipality in municipalities)
        {
            _index.Insert(municipality.Geometry.EnvelopeInternal,
                (municipality.Code, PreparedGeometryFactory.Prepare(municipality.Geometry)));
        }
        _index.Build();
    }

    public string Find(Point location) => _index.Query(location.EnvelopeInternal)
        .Where(item => item.Shape.Covers(location)).Select(item => item.Code)
        .Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
}
