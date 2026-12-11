using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using Lekplatskartan.Domain;

namespace Lekplatskartan.Importer;

public static class MunicipalCsv
{
    public static IEnumerable<(ImportPlace? Place, string? Error)> Read(TextReader input, string source, string code)
    {
        using var csv = new CsvReader(input, new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            DetectDelimiter = true,
            DetectDelimiterValues = [",", ";"],
            TrimOptions = TrimOptions.Trim,
            MissingFieldFound = null
        }, leaveOpen: true);

        if (!csv.Read())
        {
            throw new InvalidDataException("CSV-filen saknar kolumnrubriker.");
        }

        csv.ReadHeader();
        var headers = csv.HeaderRecord!.Select(header => header.Trim().ToLowerInvariant()).ToArray();
        if (headers.Any(string.IsNullOrEmpty) || headers.Distinct().Count() != headers.Length)
        {
            throw new InvalidDataException("CSV-filen har tomma eller dubbla kolumnrubriker.");
        }

        var mandatory = new[] { "organisationsnummer", "id", "namn", "typ" };
        var seen = new HashSet<string>();
        while (csv.Read())
        {
            var facts = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 0; index < headers.Length; index++)
            {
                if (csv.GetField(index) is { Length: > 0 } value)
                {
                    facts.Add(headers[index], value);
                }
            }

            var missing = mandatory.FirstOrDefault(key => !facts.ContainsKey(key));
            if (missing is not null)
            {
                yield return (null, $"Rad {csv.Parser.Row}: {missing} saknas.");
                continue;
            }

            if (!Coordinate(facts.GetValueOrDefault("latitud") ?? facts.GetValueOrDefault("lat"), 90, out var lat) ||
                !Coordinate(facts.GetValueOrDefault("longitud") ?? facts.GetValueOrDefault("lon"), 180, out var lon))
            {
                yield return (null, $"Rad {csv.Parser.Row}: latitud eller longitud saknas eller är ogiltig.");
                continue;
            }

            var reference = $"{source}:{facts["id"]}";
            if (!seen.Add(reference))
            {
                yield return (null, $"Rad {csv.Parser.Row}: dubbelt id.");
                continue;
            }

            var kind = facts["typ"].ToLowerInvariant() switch
            {
                "innelek" or "indoor_play" => PlaceKind.IndoorPlay,
                "plaskdamm" or "splash_pad" => PlaceKind.SplashPad,
                _ => PlaceKind.Playground
            };
            var point = OsmReader.Factory.CreatePoint(new NetTopologySuite.Geometries.Coordinate(lon, lat));
            yield return (new ImportPlace(reference, facts["namn"], kind, point, null, code, facts), null);
        }
    }

    private static bool Coordinate(string? value, double maximum, out double coordinate) =>
        double.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out coordinate)
        && Math.Abs(coordinate) <= maximum;
}
