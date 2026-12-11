using System.Net;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;

namespace Lekplatskartan.Api.Tests;

public sealed class PostgisTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    [DockerFact]
    public async Task Migration_supports_spatial_queries_and_api_readiness()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = await postgis.StartAsync(cancellationToken);
        using var host = new WebApplicationFactory<Program>();
        using var app = host.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Default", connectionString)
            .UseSetting("Database:MigrateOnStartup", "false"));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        Assert.True(await db.Database.SqlQuery<bool>(
            $"""SELECT to_regclass('public.places') IS NOT NULL AS "Value" """).SingleAsync(cancellationToken));
        Assert.True(await db.Database.SqlQuery<bool>(
            $"""SELECT EXISTS (SELECT FROM pg_extension WHERE extname = 'postgis') AS "Value" """)
            .SingleAsync(cancellationToken));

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
        db.Places.Add(place);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        var nearby = new Point(12.221, 58.31) { SRID = 4326 };
        var match = await db.Places.SingleAsync(p => p.Location.IsWithinDistance(nearby, 100), cancellationToken);
        Assert.Equal(place.Id, match.Id);
        Assert.False(await db.Places.AnyAsync(p => p.Location.IsWithinDistance(nearby, 10), cancellationToken));

        using var client = app.CreateClient();
        using var response = await client.GetAsync("/health/ready", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
