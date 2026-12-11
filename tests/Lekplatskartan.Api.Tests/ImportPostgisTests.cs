using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Lekplatskartan.Importer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Tests;

public sealed class ImportPostgisTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    [DockerFact]
    public async Task Imports_reconciles_queries_and_exports_source_data()
    {
        var ct = TestContext.Current.CancellationToken;
        var connectionString = await postgis.StartAsync(ct);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString, postgres => postgres.UseNetTopologySuite()).Options);
        var service = new ImportService(db);
        var pilot = ImportTests.Pilot();
        var xml = ImportTests.Fixture("pilot-sample.osm");
        var first = await service.ImportOsm(xml, pilot);
        Assert.Equal(6, first.Inserted);
        Assert.Equal(2, first.Skipped);
        Assert.Equal(64, first.Checksum.Length);
        Assert.Equal("1487,1488", first.Scope);

        var second = await service.ImportOsm(ImportTests.Fixture("pilot-sample.osm.pbf"), pilot);
        Assert.Equal(0, second.Inserted);
        Assert.Equal(0, second.Updated);
        Assert.Equal(6, second.Unchanged);
        Assert.Equal(6, await db.Places.CountAsync(ct));
        Assert.False(await db.Places.AnyAsync(p => p.SourceRef == "osm:node/104", ct));

        var scopeAll = await service.ImportOsm(xml, new HashSet<string>());
        Assert.Equal(1, scopeAll.Inserted);
        Assert.Equal("*", scopeAll.Scope);

        var municipal = await service.ImportMunicipal(ImportTests.Fixture("lekplatser-sample.csv"),
            "fictional", "CC-BY-4.0", "Fiktiva kommunuppgifter", "1488");
        Assert.Equal(1, municipal.Merged);
        Assert.Equal(1, municipal.Inserted);
        var repeatedMunicipal = await service.ImportMunicipal(ImportTests.Fixture("lekplatser-sample.csv"),
            "fictional", "CC-BY-4.0", "Fiktiva kommunuppgifter", "1488");
        Assert.Equal(1, repeatedMunicipal.Merged);
        Assert.Equal(1, repeatedMunicipal.Unchanged);
        Assert.Equal(8, await db.Places.CountAsync(ct));

        // One same-kind point is just outside 40 m, and a closer point of a different kind
        // must never be treated as a match.
        var generated = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(generated, """
                organisationsnummer,id,namn,typ,latitud,longitud
                000000-0000,far,Fiktiv gränspunkt,Närlekplats,58.31037,12.22
                000000-0000,kind,Fiktiv plaskdamm,Plaskdamm,58.31,12.22
                """, ct);
            var distance = await service.ImportMunicipal(generated, "distance", "CC0", "Fiktiv");
            Assert.Equal(0, distance.Merged);
            Assert.Equal(2, distance.Inserted);

            var modified = XDocument.Load(xml);
            modified.Root!.Elements("node").Single(n => n.Attribute("id")!.Value == "106").Remove();
            var updated = modified.Root.Elements("node").Single(n => n.Attribute("id")!.Value == "101");
            updated.SetAttributeValue("lon", "12.22001");
            updated.Elements("tag").Single(t => t.Attribute("k")!.Value == "name").SetAttributeValue("v", "Ängens nya lekplats");
            updated.Elements("tag").Single(t => t.Attribute("k")!.Value == "lit").SetAttributeValue("v", "no");
            await File.WriteAllTextAsync(generated, modified.ToString(), ct);
            var refresh = await service.ImportOsm(generated, pilot);
            Assert.Equal(0, refresh.Inserted);
            Assert.Equal(1, refresh.Updated);
            Assert.Equal(1, refresh.Hidden);
            Assert.Equal(PlaceStatus.Active, await db.Places.Where(p => p.SourceRef == "osm:node/104").Select(p => p.Status).SingleAsync(ct));
        }
        finally
        {
            File.Delete(generated);
        }

        using var host = new WebApplicationFactory<Program>();
        using var app = host.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:Default", connectionString)
            .UseSetting("Database:MigrateOnStartup", "false"));
        using var client = app.CreateClient();
        using var bbox = JsonDocument.Parse(await client.GetStringAsync(
            "/api/places?bbox=12.1,58.2,12.5,58.46&kinds=playground,indoor_play&facts=wheelchair&zoom=13", ct));
        Assert.False(bbox.RootElement.GetProperty("truncated").GetBoolean());
        var feature = Assert.Single(bbox.RootElement.GetProperty("features").EnumerateArray());
        var id = feature.GetProperty("id").GetString();
        Assert.Equal(12.22001, feature.GetProperty("geometry").GetProperty("coordinates")[0].GetDouble());

        using var truncated = JsonDocument.Parse(await client.GetStringAsync("/api/places?bbox=12,58,13,59&limit=1", ct));
        Assert.True(truncated.RootElement.GetProperty("truncated").GetBoolean());

        using var nearby = JsonDocument.Parse(await client.GetStringAsync("/api/places/nearby?lat=58.31&lon=12.22&radius=1500", ct));
        var distances = nearby.RootElement.EnumerateArray().Select(p => p.GetProperty("distanceMeters").GetDouble()).ToArray();
        Assert.True(distances.Length > 2);
        Assert.InRange(distances[0], 0, 1);
        Assert.Equal(distances.Order(), distances);
        using var invalid = await client.GetAsync("/api/places/nearby?lat=58.31&lon=12.22&radius=25001", ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("application/problem+json", invalid.Content.Headers.ContentType!.MediaType);

        using var details = JsonDocument.Parse(await client.GetStringAsync($"/api/places/{id}", ct));
        var data = details.RootElement;
        Assert.Equal("Trollhättan", data.GetProperty("municipalityName").GetString());
        Assert.Contains("api=1&destination=58.31,12.22001", data.GetProperty("directionsUrl").GetString());
        var groups = data.GetProperty("facts").EnumerateArray().ToDictionary(group => group.GetProperty("source").GetString()!);
        Assert.Equal("CC-BY-4.0", groups["fictional"].GetProperty("license").GetString());
        Assert.Equal("ODbL", groups["osm"].GetProperty("license").GetString());
        Assert.Equal("no", groups["osm"].GetProperty("values").EnumerateArray().Single(
            fact => fact.GetProperty("key").GetString() == "lit").GetProperty("value").GetString());
        var slug = data.GetProperty("slug").GetString();
        using var bySlug = await client.GetAsync($"/api/places/{slug}", ct);
        Assert.Equal(HttpStatusCode.OK, bySlug.StatusCode);
        var hiddenId = await db.Places.Where(p => p.SourceRef == "osm:node/106").Select(p => p.Id).SingleAsync(ct);
        using var hidden = await client.GetAsync($"/api/places/{hiddenId}", ct);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var missing = await client.GetAsync("/api/places/helt-saknad", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using var municipalities = JsonDocument.Parse(await client.GetStringAsync("/api/municipalities", ct));
        Assert.Equal(2, municipalities.RootElement.GetArrayLength());

        using var export = new MemoryStream();
        await service.ExportOdbl(export);
        export.Position = 0;
        using var odbl = await JsonDocument.ParseAsync(export, cancellationToken: ct);
        Assert.Equal("ODbL", odbl.RootElement.GetProperty("license").GetString());
        var exported = odbl.RootElement.GetProperty("features");
        Assert.Equal(6, exported.GetArrayLength());
        Assert.DoesNotContain("fictional", odbl.RootElement.GetRawText());
        Assert.Contains("wheelchair", exported.GetRawText());
        Assert.Equal(7, await db.ImportRuns.CountAsync(ct));
    }
}
