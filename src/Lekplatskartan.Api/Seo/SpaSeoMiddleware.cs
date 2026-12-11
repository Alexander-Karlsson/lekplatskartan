using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Endpoints;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Seo;

internal sealed class SpaTemplate(IWebHostEnvironment environment)
{
    private readonly Lazy<Task<string>> _html = new(async () =>
    {
        await using var stream = environment.WebRootFileProvider.GetFileInfo("index.html").CreateReadStream();
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    });

    public Task<string> Read() => _html.Value;
}

internal sealed class SpaSeoMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, SpaTemplate template, SiteUrls urls, AppDbContext db)
    {
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
        {
            await next(ctx);
            return;
        }

        var path = ctx.Request.Path.Value!.TrimEnd('/');
        var segments = path.Split('/');
        var ct = ctx.RequestAborted;
        var page = segments switch
        {
            [""] => HomePage(urls),
            ["", "rapportera"] => new Page("Rapportera innehåll | Lekplatskartan",
                "Anmäl olagligt eller olämpligt innehåll på Lekplatskartan.", "/rapportera", "Rapportera innehåll", null),
            ["", "lekplats", var municipality, var place] => await PlacePage(db, urls, municipality, place, ct),
            ["", "lekplatser", var municipality] => await MunicipalityPage(db, urls, municipality, ct),
            _ => null
        };
        if (page is null)
        {
            await next(ctx);
            return;
        }

        var html = await template.Read();
        var head = new StringBuilder().Append("<title>").Append(Encode(page.Title)).AppendLine("</title>");
        Meta(head, "name", "description", page.Description);
        if (page.Path is null)
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            Meta(head, "name", "robots", "noindex");
            ctx.Response.Headers["X-Robots-Tag"] = "noindex";
        }
        else
        {
            var canonical = urls.Absolute(page.Path);
            head.Append("<link rel=\"canonical\" href=\"").Append(Encode(canonical)).AppendLine("\">");
            Meta(head, "property", "og:type", "website");
            Meta(head, "property", "og:locale", "sv_SE");
            Meta(head, "property", "og:site_name", "Lekplatskartan");
            Meta(head, "property", "og:title", page.Title);
            Meta(head, "property", "og:description", page.Description);
            Meta(head, "property", "og:url", canonical);
            Meta(head, "name", "twitter:card", "summary");
            Meta(head, "name", "twitter:title", page.Title);
            Meta(head, "name", "twitter:description", page.Description);
        }

        if (page.StructuredData is not null)
        {
            // The default JSON encoder escapes HTML-sensitive characters, including '<'.
            // Hash only this data block so the policy remains strict on browsers that check its CSP.
            var json = JsonSerializer.Serialize(page.StructuredData);
            var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
            var csp = ctx.Response.Headers.ContentSecurityPolicy.ToString();
            ctx.Response.Headers.ContentSecurityPolicy =
                csp.Replace("script-src 'self';", $"script-src 'self' 'sha256-{hash}';", StringComparison.Ordinal);
            head.Append("<script type=\"application/ld+json\">").Append(json).AppendLine("</script>");
        }

        var summary = $"<noscript><main><h1>{Encode(page.Heading ?? page.Title)}</h1><p>{Encode(page.Description)}</p></main></noscript>";
        ctx.Response.ContentType = "text/html; charset=utf-8";
        if (!HttpMethods.IsHead(ctx.Request.Method))
        {
            await ctx.Response.WriteAsync(html.Replace("<title>Lekplatskartan</title>", head.ToString(), StringComparison.Ordinal)
                .Replace("</body>", summary + "</body>", StringComparison.Ordinal), ct);
        }
    }

    private static async Task<Page> PlacePage(AppDbContext db, SiteUrls urls, string municipality, string slug, CancellationToken ct)
    {
        var row = await PlaceCatalog.ActivePlaces(db).FirstOrDefaultAsync(p => p.Place.Slug == slug, ct);
        if (row is null || PlaceCatalog.MunicipalitySlug(row.Municipality?.Slug, row.Place.MunicipalityCode) != municipality)
        {
            return Missing("Lekplatsen hittades inte", "Platsen kan ha flyttats eller tagits bort.");
        }

        var place = row.Place;
        var location = row.Municipality?.Name ?? (municipality == "okand" ? "okänd kommun" : $"kommun {municipality}");
        var facts = await db.PlaceSourceFacts.AsNoTracking().Where(f => f.PlaceId == place.Id && f.Source == "osm").ToListAsync(ct);
        var osm = TagTaxonomy.SourceFacts(facts);
        var consensus = Aggregation.Read(row.Aggregate?.TagConsensus);
        var rating = row.Aggregate;
        var confirmed = TagTaxonomy.All.Where(tag => Aggregation.ForTag(consensus, tag.Key).Outcome == "yes").ToArray();
        var description = $"{place.Name} är en {KindLabel(place.Kind)} i {location}.";
        if (place.AddressText is { Length: > 0 } address)
        {
            description += $" Adress {address}.";
        }
        if (confirmed.Length > 0)
        {
            description += $" Bekräftat av användare: {string.Join(", ", confirmed.Take(4).Select(tag => tag.LabelSv.ToLowerInvariant()))}.";
        }
        if (rating is { RatingCount: > 0, RatingAvg: { } average })
        {
            description += $" Betyg {average.ToString("0.#", CultureInfo.GetCultureInfo("sv-SE"))} av 5 från {rating.RatingCount} {(rating.RatingCount == 1 ? "recension" : "recensioner")}.";
        }
        else
        {
            description += " Se platsen på kartan och läs om utrustning och tillgänglighet.";
        }

        var duplicateName = await db.Places.AnyAsync(p => p.Id != place.Id && p.Status == PlaceStatus.Active &&
            p.Name == place.Name && p.MunicipalityCode == place.MunicipalityCode, ct);
        var label = duplicateName ? $"{place.Name} · {place.Slug}" : place.Name;
        if (duplicateName)
        {
            description += $" Platsreferens {place.Slug}.";
        }

        var path = PlaceCatalog.PlacePath(municipality, slug);
        var json = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Playground",
            ["name"] = place.Name,
            ["description"] = description,
            ["url"] = urls.Absolute(path),
            ["geo"] = new Dictionary<string, object>
            {
                ["@type"] = "GeoCoordinates",
                ["latitude"] = place.Location.Y,
                ["longitude"] = place.Location.X
            },
            ["containedInPlace"] = row.Municipality is null ? null : new Dictionary<string, object>
            {
                ["@type"] = "AdministrativeArea",
                ["name"] = row.Municipality.Name,
                ["url"] = urls.Absolute(PlaceCatalog.MunicipalityPath(municipality))
            },
            ["address"] = new Dictionary<string, object?>
            {
                ["@type"] = "PostalAddress",
                ["streetAddress"] = place.AddressText,
                ["addressLocality"] = row.Municipality?.Name,
                ["addressCountry"] = "SE"
            },
            ["amenityFeature"] = TagTaxonomy.All.SelectMany(tag => Amenities(tag, osm, consensus))
        };
        if (osm.Contains("fee=yes") != osm.Contains("fee=no"))
        {
            json["isAccessibleForFree"] = osm.Contains("fee=no");
        }
        if (rating is { RatingCount: > 0, RatingAvg: not null })
        {
            json["aggregateRating"] = new Dictionary<string, object?>
            {
                ["@type"] = "AggregateRating",
                ["ratingValue"] = rating.RatingAvg,
                ["reviewCount"] = rating.RatingCount,
                ["ratingCount"] = rating.RatingCount,
                ["bestRating"] = 5,
                ["worstRating"] = 1
            };
        }
        return new($"{label} i {location} | Lekplatskartan", description, path, place.Name, json);
    }

    private static IEnumerable<Dictionary<string, object>> Amenities(Tag tag, IReadOnlySet<string> facts,
        IReadOnlyDictionary<string, Consensus> consensus)
    {
        if (TagTaxonomy.OsmValue(tag.Key, facts) is { } osm)
        {
            yield return Amenity(tag, osm == "yes", "Enligt OSM");
        }
        var vote = Aggregation.ForTag(consensus, tag.Key).Outcome;
        if (vote is "yes" or "no")
        {
            yield return Amenity(tag, vote == "yes", "Enligt användare");
        }
    }

    private static Dictionary<string, object> Amenity(Tag tag, bool value, string source) => new()
    {
        ["@type"] = "LocationFeatureSpecification",
        ["name"] = tag.LabelSv,
        ["value"] = value,
        ["description"] = source
    };

    private static async Task<Page> MunicipalityPage(AppDbContext db, SiteUrls urls, string slug, CancellationToken ct)
    {
        var municipality = await PlaceCatalog.MunicipalityRoutes(db).FirstOrDefaultAsync(m => m.Slug == slug, ct);
        if (municipality is null)
        {
            return Missing("Kommunen hittades inte", "Kommunen kunde inte hittas på Lekplatskartan.");
        }

        var places = PlaceCatalog.ActivePlaces(db).Where(p => p.Place.MunicipalityCode == municipality.Code);
        var count = await places.CountAsync(ct);
        var featured = await PlaceCatalog.Summaries(places.OrderByDescending(p =>
            p.Aggregate != null && p.Aggregate.RatingCount >= PlaceCatalog.TopRatedMinimum ? p.Aggregate.RatingAvg ?? 0 : 0)
            .ThenBy(p => p.Place.Name).ThenBy(p => p.Place.Id).Take(20)).ToListAsync(ct);
        var heading = $"Lekplatser i {municipality.Name}";
        var description = $"Hitta {count} {(count == 1 ? "plats" : "platser")} i {municipality.Name}. Se högst betygsatta lekplatser, senaste recensioner och alla platser i kommunen.";
        var path = PlaceCatalog.MunicipalityPath(slug);
        return new($"{heading} | Lekplatskartan", description, path, heading, new Dictionary<string, object>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "CollectionPage",
            ["name"] = heading,
            ["description"] = description,
            ["url"] = urls.Absolute(path),
            ["mainEntity"] = new Dictionary<string, object>
            {
                ["@type"] = "ItemList",
                ["numberOfItems"] = count,
                ["itemListElement"] = featured.Select((p, index) => new Dictionary<string, object>
                {
                    ["@type"] = "ListItem",
                    ["position"] = index + 1,
                    ["name"] = p.Name,
                    ["url"] = urls.Absolute(PlaceCatalog.PlacePath(slug, p.Slug))
                })
            }
        });
    }

    private static Page HomePage(SiteUrls urls) => new("Lekplatskartan",
        "Hitta lekplatser i Sverige på kartan. Filtrera efter utrustning, ålder och betyg.", "/", StructuredData:
        new Dictionary<string, object>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "WebSite",
            ["name"] = "Lekplatskartan",
            ["url"] = urls.Absolute("/")
        });

    private static Page Missing(string heading, string description) => new($"{heading} | Lekplatskartan", description, null, heading);

    private static string KindLabel(PlaceKind kind) => kind switch
    {
        PlaceKind.IndoorPlay => "lekplats inomhus",
        PlaceKind.SplashPad => "plats för vattenlek",
        PlaceKind.Activity => "aktivitetsplats",
        _ => "lekplats"
    };

    private static string Encode(string value) => HtmlEncoder.Default.Encode(value);

    private static void Meta(StringBuilder head, string attribute, string key, string value) =>
        head.Append("<meta ").Append(attribute).Append("=\"").Append(key)
            .Append("\" content=\"").Append(Encode(value)).AppendLine("\">");

    private sealed record Page(string Title, string Description, string? Path, string? Heading = null, object? StructuredData = null);
}
