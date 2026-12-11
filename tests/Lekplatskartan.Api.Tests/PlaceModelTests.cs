using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NetTopologySuite.Geometries;

namespace Lekplatskartan.Api.Tests;

public sealed class PlaceModelTests
{
    [Fact]
    public void Place_model_has_spatial_columns_and_indexes()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", postgres => postgres.UseNetTopologySuite())
            .Options;
        using var db = new AppDbContext(options);
        var place = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Place))!;

        Assert.Equal("places", place.GetTableName());
        Assert.Equal("geography(Point,4326)", place.FindProperty(nameof(Place.Location))!.GetColumnType());
        Assert.Equal("geometry(Polygon,4326)", place.FindProperty(nameof(Place.Area))!.GetColumnType());
        Assert.Contains(place.GetIndexes(), index => index.GetMethod() == "gist" &&
            index.Properties.Select(p => p.Name).SequenceEqual([nameof(Place.Location)]));
        Assert.Contains(place.GetIndexes(), index => index.IsUnique &&
            index.Properties.Select(p => p.Name).SequenceEqual([nameof(Place.Slug)]));
        Assert.Contains(place.GetIndexes(), index => index.IsUnique && index.GetFilter() == "source_ref IS NOT NULL" &&
            index.Properties.Select(p => p.Name).SequenceEqual([nameof(Place.Source), nameof(Place.SourceRef)]));
    }

    [Fact]
    public void New_place_defaults_to_active_playground()
    {
        var place = new Place
        {
            Slug = "testparken",
            Name = "Testparken",
            Location = new Point(12.22, 58.31) { SRID = 4326 },
            MunicipalityCode = "1488",
            Source = PlaceSource.User,
            SourceLicense = "user-contrib",
            SourceAttribution = "Test"
        };

        Assert.Equal(PlaceKind.Playground, place.Kind);
        Assert.Equal(PlaceStatus.Active, place.Status);
        Assert.Equal(TimeSpan.Zero, place.CreatedAt.Offset);
        Assert.True(place.UpdatedAt >= place.CreatedAt);
    }
}
