using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;

namespace Lekplatskartan.Api.Tests;

public sealed class SeoTests
{
    private const string Origin = "https://lekplatser.example.test";
    private const string MunicipalityPath = "/lekplatser/trollhattan";
    private const string FirstPath = "/lekplats/trollhattan/solglantan";
    private const string SecondPath = "/lekplats/trollhattan/solglantan-vastra";
    private const string HiddenPath = "/lekplats/trollhattan/dold";
    private const string PlaceName = """Solgläntan "</script><script>alert(1)</script>" & lek""";
    private static readonly XNamespace SitemapXml = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [DockerFact]
    public async Task Place_and_municipality_routes_serve_escaped_metadata_and_structured_data()
    {
        await using var postgis = new PostgisFixture();
        var connection = await postgis.StartAsync(Ct);
        var webRoot = Directory.CreateTempSubdirectory("lekplatskartan-seo-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"),
                """<!doctype html><html lang="sv"><head><title>Lekplatskartan</title></head><body><div id="root"></div></body></html>""",
                Ct);
            await using var factory = new WebApplicationFactory<Program>();
            await using var app = factory.WithWebHostBuilder(builder => Configure(builder, connection).UseWebRoot(webRoot.FullName));
            using var client = app.CreateClient();
            await Seed(app);

            using var first = await client.GetAsync(FirstPath + "?tags=swings", Ct);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal("text/html", first.Content.Headers.ContentType?.MediaType);
            var firstHtml = await first.Content.ReadAsStringAsync(Ct);
            var secondHtml = await client.GetStringAsync(SecondPath, Ct);

            var firstTitle = ReadHtmlValue(firstHtml, "<title>([^<]+)</title>");
            Assert.Contains(PlaceName, firstTitle);
            Assert.NotEqual(firstTitle, ReadHtmlValue(secondHtml, "<title>([^<]+)</title>"));
            const string descriptionPattern = """<meta name="description" content="([^"]+)">""";
            var description = ReadHtmlValue(firstHtml, descriptionPattern);
            Assert.Contains(PlaceName, description);
            Assert.Contains("Trollhättan", description);
            Assert.NotEqual(description, ReadHtmlValue(secondHtml, descriptionPattern));
            const string canonicalPattern = """<link rel="canonical" href="([^"]+)">""";
            Assert.Equal(Origin + FirstPath, ReadHtmlValue(firstHtml, canonicalPattern));
            Assert.Equal(Origin + SecondPath, ReadHtmlValue(secondHtml, canonicalPattern));
            Assert.Equal(firstTitle, ReadHtmlValue(firstHtml, """<meta property="og:title" content="([^"]+)">"""));
            Assert.Contains("<noscript><main><h1>", firstHtml);
            Assert.DoesNotContain("<script>alert(1)</script>", firstHtml);
            Assert.Contains("&lt;/script&gt;", firstHtml);

            var firstJson = StructuredData(firstHtml);
            Assert.Contains(@"\u003C/script\u003E", firstJson);
            Assert.DoesNotContain("<", firstJson);
            var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(firstJson)));
            Assert.Contains($"script-src 'self' 'sha256-{hash}';", first.Headers.GetValues("Content-Security-Policy").Single());
            using var playground = JsonDocument.Parse(firstJson);
            var data = playground.RootElement;
            Assert.Equal("Playground", data.GetProperty("@type").GetString());
            Assert.Equal(PlaceName, data.GetProperty("name").GetString());
            Assert.Equal(Origin + FirstPath, data.GetProperty("url").GetString());
            Assert.Equal(58.31, data.GetProperty("geo").GetProperty("latitude").GetDouble());
            Assert.Equal("Trollhättan", data.GetProperty("containedInPlace").GetProperty("name").GetString());
            var rating = data.GetProperty("aggregateRating");
            Assert.Equal("AggregateRating", rating.GetProperty("@type").GetString());
            Assert.Equal(4m, rating.GetProperty("ratingValue").GetDecimal());
            Assert.Equal(1, rating.GetProperty("reviewCount").GetInt32());
            using var unrated = JsonDocument.Parse(StructuredData(secondHtml));
            Assert.False(unrated.RootElement.TryGetProperty("aggregateRating", out _));

            var municipalityHtml = await client.GetStringAsync(MunicipalityPath, Ct);
            Assert.Equal(Origin + MunicipalityPath, ReadHtmlValue(municipalityHtml, canonicalPattern));
            using var municipality = JsonDocument.Parse(StructuredData(municipalityHtml));
            Assert.Equal("CollectionPage", municipality.RootElement.GetProperty("@type").GetString());
            var items = municipality.RootElement.GetProperty("mainEntity");
            Assert.Equal("ItemList", items.GetProperty("@type").GetString());
            Assert.Equal(2, items.GetProperty("numberOfItems").GetInt32());

            foreach (var path in new[] { HiddenPath, "/lekplats/trollhattan/okand", "/lekplatser/okand" })
            {
                using var missing = await client.GetAsync(path, Ct);
                Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
                Assert.Equal("noindex", missing.Headers.GetValues("X-Robots-Tag").Single());
                var html = await missing.Content.ReadAsStringAsync(Ct);
                Assert.Contains("""<meta name="robots" content="noindex">""", html);
                Assert.DoesNotContain("<link rel=\"canonical\"", html);
            }

            using var unknownRoute = await client.GetAsync("/okand-sida", Ct);
            Assert.Equal(HttpStatusCode.NotFound, unknownRoute.StatusCode);
            Assert.Equal("noindex", unknownRoute.Headers.GetValues("X-Robots-Tag").Single());
            Assert.Contains("""<div id="root"></div>""", await unknownRoute.Content.ReadAsStringAsync(Ct));
            Assert.Contains("""<div id="root"></div>""", await client.GetStringAsync("/runda", Ct));
        }
        finally
        {
            webRoot.Delete(recursive: true);
        }
    }

    [DockerFact]
    public async Task Sitemap_contains_all_active_places_and_splits_into_bounded_pages()
    {
        await using var postgis = new PostgisFixture();
        var connection = await postgis.StartAsync(Ct);
        await using var factory = new WebApplicationFactory<Program>();
        await using var app = factory.WithWebHostBuilder(builder => Configure(builder, connection));
        using var client = app.CreateClient();
        await Seed(app);

        var sitemap = await Sitemap(client, "/sitemap.xml");
        Assert.Equal(SitemapXml + "urlset", sitemap.Name);
        var expected = new Dictionary<string, string?>
        {
            [Origin + "/"] = null,
            [Origin + "/rapportera"] = null,
            [Origin + MunicipalityPath] = "2024-06-08",
            [Origin + FirstPath] = "2024-06-08",
            [Origin + SecondPath] = "2024-06-02"
        };
        var urls = Links(sitemap).ToArray();
        Assert.Equal(expected.OrderBy(pair => pair.Key), urls.OrderBy(pair => pair.Key));

        await using var splitApp = factory.WithWebHostBuilder(builder =>
            Configure(builder, connection).UseSetting("Site:SitemapPageSize", "2"));
        using var splitClient = splitApp.CreateClient();
        var index = await Sitemap(splitClient, "/sitemap.xml");
        Assert.Equal(SitemapXml + "sitemapindex", index.Name);
        var links = index.Elements(SitemapXml + "sitemap")
            .Select(element => (string)element.Element(SitemapXml + "loc")!).ToArray();
        Assert.Equal(new[] { Origin + "/sitemap-1.xml", Origin + "/sitemap-2.xml", Origin + "/sitemap-3.xml" }, links);

        var all = new List<KeyValuePair<string, string?>>();
        foreach (var link in links)
        {
            var page = await Sitemap(splitClient, new Uri(link).AbsolutePath);
            Assert.Equal(SitemapXml + "urlset", page.Name);
            var entries = Links(page).ToArray();
            Assert.Equal(link.EndsWith("-3.xml", StringComparison.Ordinal) ? 1 : 2, entries.Length);
            all.AddRange(entries);
        }
        Assert.Equal(expected.OrderBy(pair => pair.Key), all.OrderBy(pair => pair.Key));
        using var outOfRange = await splitClient.GetAsync("/sitemap-4.xml", Ct);
        Assert.Equal(HttpStatusCode.NotFound, outOfRange.StatusCode);
    }

    [Fact]
    public async Task Robots_allows_public_pages_and_points_to_the_canonical_sitemap()
    {
        await using var factory = new WebApplicationFactory<Program>();
        await using var app = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Database:MigrateOnStartup", "false").UseSetting("Site:BaseUrl", Origin));
        using var client = app.CreateClient();
        using var response = await client.GetAsync("/robots.txt", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        var lines = (await response.Content.ReadAsStringAsync(Ct)).Split('\n', StringSplitOptions.TrimEntries);
        foreach (var line in new[] { "User-agent: *", "Allow: /", "Disallow: /api/", "Disallow: /logga-in",
            "Disallow: /registrera", "Disallow: /profil", "Disallow: /favoriter", $"Sitemap: {Origin}/sitemap.xml" })
        {
            Assert.Contains(line, lines);
        }
    }

    private static IWebHostBuilder Configure(IWebHostBuilder builder, string connection) => builder
        .UseSetting("ConnectionStrings:Default", connection)
        .UseSetting("Database:MigrateOnStartup", "true")
        .UseSetting("Site:BaseUrl", Origin);

    private static async Task Seed(WebApplicationFactory<Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new AppUser { Id = Guid.NewGuid(), DisplayName = "Testkonto" };
        var imported = new DateTimeOffset(2024, 6, 1, 0, 0, 0, TimeSpan.Zero);
        db.Municipalities.Add(new Municipality
        {
            Code = "1488",
            Name = "Trollhättan",
            SourceRef = "test",
            ImportedAt = imported,
            Geometry = new GeometryFactory(new PrecisionModel(), 4326).CreateMultiPolygon()
        });
        var first = Place("solglantan", PlaceStatus.Active, imported);
        var second = Place("solglantan-vastra", PlaceStatus.Active, imported.AddDays(1));
        var hidden = Place("dold", PlaceStatus.Hidden, imported.AddDays(30));
        db.Users.Add(user);
        db.Places.AddRange(first, second, hidden);
        db.Reviews.Add(new Review
        {
            PlaceId = first.Id,
            UserId = user.Id,
            Rating = 4,
            Text = "Fin plats",
            CreatedAt = imported.AddDays(7)
        });
        await db.SaveChangesAsync(Ct);
        await scope.ServiceProvider.GetRequiredService<Aggregation>().RefreshAll(Ct);
    }

    private static Place Place(string slug, PlaceStatus status, DateTimeOffset updated) => new()
    {
        Slug = slug,
        Name = PlaceName,
        Status = status,
        Location = new Point(12.22, 58.31) { SRID = 4326 },
        MunicipalityCode = "1488",
        Source = PlaceSource.User,
        SourceLicense = "user-contrib",
        SourceAttribution = "Test",
        CreatedAt = updated,
        UpdatedAt = updated
    };

    private static string ReadHtmlValue(string html, string pattern) => WebUtility.HtmlDecode(
        Assert.Single(Regex.Matches(html, pattern)).Groups[1].Value);

    private static string StructuredData(string html) => Assert.Single(
        Regex.Matches(html, """<script type="application/ld\+json">([^<]+)</script>""")).Groups[1].Value;

    private static async Task<XElement> Sitemap(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/xml", response.Content.Headers.ContentType?.MediaType);
        return XDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).Root!;
    }

    private static IEnumerable<KeyValuePair<string, string?>> Links(XElement urls) =>
        urls.Elements(SitemapXml + "url").Select(element => KeyValuePair.Create(
            (string)element.Element(SitemapXml + "loc")!, (string?)element.Element(SitemapXml + "lastmod")));
}
