using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Endpoints;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Seo;

internal sealed class SiteUrls(IConfiguration configuration)
{
    private readonly string _origin = ParseOrigin(configuration["Site:BaseUrl"] ?? "http://localhost:8080");

    public string Absolute(string path) => _origin + path;

    private static string ParseOrigin(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https") ||
            url.AbsolutePath != "/" || url.Query.Length != 0 || url.Fragment.Length != 0 || url.UserInfo.Length != 0)
        {
            throw new InvalidOperationException("Site:BaseUrl must be an absolute HTTP(S) origin.");
        }
        return url.GetLeftPart(UriPartial.Authority);
    }
}

internal static class SitemapEndpoints
{
    private static readonly XNamespace Namespace = "http://www.sitemaps.org/schemas/sitemap/0.9";

    internal static void MapSitemap(this WebApplication app)
    {
        app.MapGet("/robots.txt", (SiteUrls urls) => Results.Text($"""
            User-agent: *
            Allow: /
            Disallow: /api/
            Disallow: /logga-in
            Disallow: /registrera
            Disallow: /bekrafta-epost
            Disallow: /glomt-losenord
            Disallow: /aterstall-losenord
            Disallow: /profil
            Disallow: /favoriter
            Disallow: /moderering
            Disallow: /mina-bidrag
            Disallow: /notiser
            Sitemap: {urls.Absolute("/sitemap.xml")}

            """, "text/plain", Encoding.UTF8));
        app.MapGet("/sitemap.xml", (AppDbContext db, SiteUrls urls, IConfiguration config, CancellationToken ct) =>
            Sitemap(db, urls, config, null, ct));
        app.MapGet("/sitemap-{page:int}.xml", (AppDbContext db, SiteUrls urls, IConfiguration config, int page, CancellationToken ct) =>
            Sitemap(db, urls, config, page, ct));
    }

    private static async Task<IResult> Sitemap(AppDbContext db, SiteUrls urls, IConfiguration config, int? page, CancellationToken ct)
    {
        var limit = Math.Clamp(config.GetValue("Site:SitemapPageSize", 50_000), 1, 50_000);
        // Keep counts and page slices from the same database snapshot during an import.
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var municipalityCount = await db.Municipalities.CountAsync(ct);
        var placeCount = await db.Places.CountAsync(p => p.Status == PlaceStatus.Active, ct);
        string[] staticPaths = ["/", "/rapportera"];
        var total = staticPaths.Length + municipalityCount + placeCount;
        var pages = (total - 1) / limit + 1;
        if (page.HasValue && (page.Value < 1 || page.Value > pages))
        {
            return Results.NotFound();
        }
        if (pages > 1 && page is null)
        {
            return Xml(new XElement(Namespace + "sitemapindex", Enumerable.Range(1, pages).Select(i =>
                new XElement(Namespace + "sitemap", new XElement(Namespace + "loc", urls.Absolute($"/sitemap-{i}.xml"))))));
        }

        var offset = ((page ?? 1) - 1) * limit;
        var entries = new List<XElement>(limit);
        entries.AddRange(staticPaths.Skip(offset).Take(limit).Select(path => Entry(urls.Absolute(path), null)));
        var skipMunicipalities = Math.Max(0, offset - staticPaths.Length);
        if (skipMunicipalities < municipalityCount && entries.Count < limit)
        {
            var towns = await PlaceCatalog.MunicipalityRoutes(db).OrderBy(m => m.Code).Skip(skipMunicipalities)
                .Take(limit - entries.Count).Select(m => new
                {
                    m.Slug,
                    m.ImportedAt,
                    Updated = db.Places.Where(p => p.Status == PlaceStatus.Active && p.MunicipalityCode == m.Code)
                        .Max(p => (DateTimeOffset?)p.UpdatedAt),
                    Activity = (from place in db.Places
                                join aggregate in db.PlaceAggregates on place.Id equals aggregate.PlaceId
                                where place.Status == PlaceStatus.Active && place.MunicipalityCode == m.Code
                                select aggregate.LastActivityAt).Max()
                }).ToListAsync(ct);
            entries.AddRange(towns.Select(m => Entry(urls.Absolute(PlaceCatalog.MunicipalityPath(m.Slug)),
                new[] { m.ImportedAt, m.Updated, m.Activity }.Max())));
        }
        if (entries.Count < limit)
        {
            var places = await PlaceCatalog.ActivePlaces(db).OrderBy(p => p.Place.Id)
                .Skip(Math.Max(0, offset - staticPaths.Length - municipalityCount)).Take(limit - entries.Count)
                .Select(p => new
                {
                    p.Place.Slug,
                    p.Place.MunicipalityCode,
                    p.Place.UpdatedAt,
                    Municipality = p.Municipality!.Slug,
                    Activity = p.Aggregate == null ? null : p.Aggregate.LastActivityAt
                }).ToListAsync(ct);
            entries.AddRange(places.Select(p => Entry(urls.Absolute(PlaceCatalog.PlacePath(
                PlaceCatalog.MunicipalitySlug(p.Municipality, p.MunicipalityCode), p.Slug)),
                p.Activity > p.UpdatedAt ? p.Activity : p.UpdatedAt)));
        }
        await tx.CommitAsync(ct);
        return Xml(new XElement(Namespace + "urlset", entries));
    }

    private static XElement Entry(string url, DateTimeOffset? updated) =>
        new(Namespace + "url", new XElement(Namespace + "loc", url),
            updated.HasValue ? new XElement(Namespace + "lastmod", updated.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) : null);

    private static IResult Xml(XElement root) =>
        Results.Text("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + root.ToString(), "application/xml", Encoding.UTF8);
}
