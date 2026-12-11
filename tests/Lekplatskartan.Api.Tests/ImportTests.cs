using Lekplatskartan.Api.Endpoints;
using Lekplatskartan.Domain;
using Lekplatskartan.Importer;
using NetTopologySuite.Geometries;
using OsmSharp.Tags;

namespace Lekplatskartan.Api.Tests;

public sealed class ImportTests
{
    internal static string Fixture(string file) => Path.Combine(AppContext.BaseDirectory, "fixtures", file);
    internal static HashSet<string> Pilot() => ["1487", "1488"];

    [Theory]
    [InlineData("leisure", "playground", PlaceKind.Playground)]
    [InlineData("leisure", "indoor_play", PlaceKind.IndoorPlay)]
    [InlineData("playground", "indoor", PlaceKind.IndoorPlay)]
    [InlineData("playground", "splash_pad", PlaceKind.SplashPad)]
    [InlineData("leisure", "splash_pad", PlaceKind.SplashPad)]
    [InlineData("amenity", "splash_pad", PlaceKind.SplashPad)]
    [InlineData("leisure", "water_park", null)]
    public void Maps_only_explicit_playground_types(string key, string value, PlaceKind? expected) =>
        Assert.Equal(expected, OsmReader.Kind(new TagsCollection { { key, value } }));

    [Fact]
    public void Filters_OSM_facts_and_checks_access()
    {
        var tags = new TagsCollection
        {
            { "name", "Lekplats" }, { "access", "private" }, { "playground:swing", "yes" },
            { "covered", "no" }, { "leisure", "playground" }, { "unrelated", "value" }
        };
        Assert.True(OsmReader.IsPrivate(tags));
        Assert.Equal(new[] { "access", "covered", "name", "playground:swing" }, OsmReader.Facts(tags).Keys.Order());
        tags.AddOrReplace("access", "no");
        Assert.True(OsmReader.IsPrivate(tags));
        tags.AddOrReplace("access", "yes");
        Assert.False(OsmReader.IsPrivate(tags));
    }

    [Fact]
    public void Slugs_are_Swedish_ASCII_and_have_stable_collision_suffixes()
    {
        Assert.Equal("angs-oarnas-lek", ImportService.Slugify("  Ängs & Öarnas lek! "));
        var slug = ImportService.UniqueSlug("Ängen", "Trollhättan", "osm:node/1", value => value == "angen-trollhattan");
        Assert.Matches("^angen-trollhattan-[a-f0-9]{8}$", slug);
        Assert.Equal(slug, ImportService.UniqueSlug("Ängen", "Trollhättan", "osm:node/1", value => value == "angen-trollhattan"));
    }

    [Theory]
    [InlineData("pilot-sample.osm")]
    [InlineData("pilot-sample.osm.pbf")]
    public void Fixture_assembles_closed_ways_and_split_rings_with_holes(string name)
    {
        var snapshot = OsmReader.Read(Fixture(name), Pilot());
        Assert.Equal(6, snapshot.Places.Count);
        Assert.Equal(2, snapshot.Skipped);
        Assert.Equal(2, snapshot.Municipalities.Count);
        var way = Assert.Single(snapshot.Places, p => p.SourceRef == "osm:way/203");
        var relation = Assert.Single(snapshot.Places, p => p.SourceRef == "osm:relation/303");
        Assert.True(way.Area!.Contains(way.Location));
        Assert.True(relation.Area!.Contains(relation.Location));
        Assert.Equal(1, relation.Area.NumInteriorRings);
        Assert.False(relation.Area.Covers(new Point(12.315, 58.415)));
        Assert.Equal("1488", way.MunicipalityCode);
        Assert.Equal("1487", relation.MunicipalityCode);
        Assert.Equal("Lekplats Provvägen", way.Name);
        var index = new MunicipalityIndex(snapshot.Municipalities);
        Assert.Equal("1487", index.Find(new Point(12.11, 58.35)));
        Assert.Equal("", index.Find(new Point(12.60, 58.60)));
    }

    [Fact]
    public void CSV_accepts_reordered_case_insensitive_headers_decimal_commas_and_quotes()
    {
        using var sample = File.OpenText(Fixture("lekplatser-sample.csv"));
        var rows = MunicipalCsv.Read(sample, "sample", "1488").ToList();
        var place = rows[0].Place!;
        Assert.Equal(58.3101, place.Location.Y);
        Assert.Equal(12.2201, place.Location.X);
        Assert.Equal("Fiktiva testdata; sammanslagning", place.Facts["beskrivning"]);

        using var alternate = new StringReader("""
            ID, Typ, LAT, Lon, Organisationsnummer, NAMN, ÖPPETTIDER
            12,Närlekplats,58.31,12.22,000000-0000,"Fiktiv, med gunga","måndag
            tisdag"
            13,Närlekplats,58.31,12.22,000000-0000,,
            """);
        var parsed = MunicipalCsv.Read(alternate, "sample", "").ToArray();
        Assert.Equal("Fiktiv, med gunga", parsed[0].Place!.Name);
        Assert.Contains("tisdag", parsed[0].Place!.Facts["öppettider"]);
        Assert.Null(parsed[1].Place);
        Assert.Contains("namn saknas", parsed[1].Error);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("12.1,58.2,12.5,58.46", true)]
    [InlineData("12.5,58.2,12.1,58.46", false)]
    [InlineData("12,58,12,59", false)]
    [InlineData("12,58,13,91", false)]
    [InlineData("NaN,58,13,59", false)]
    [InlineData("12,58,13", false)]
    public void Bbox_validation(string? value, bool valid) =>
        Assert.Equal(valid, PlaceEndpoints.TryBounds(value, out _));

    [Theory]
    [InlineData("58", "12", null, true)]
    [InlineData("58", "12", "25000", true)]
    [InlineData("58", "12", "25001", false)]
    [InlineData("58", "12", "0", false)]
    [InlineData("91", "12", "1500", false)]
    [InlineData("58", "181", "1500", false)]
    [InlineData("58", "12", "Infinity", false)]
    public void Nearby_validation(string lat, string lon, string? radius, bool valid) =>
        Assert.Equal(valid, PlaceEndpoints.TryNearby(lat, lon, radius, out _, out _));
}
