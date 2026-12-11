using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Endpoints;

internal static class PlaceCatalog
{
    internal const int TopRatedMinimum = 2;

    internal static IQueryable<MunicipalityRoute> MunicipalityRoutes(AppDbContext db) =>
        db.Municipalities.AsNoTracking().Select(m => new MunicipalityRoute
        {
            Code = m.Code,
            Name = m.Name,
            ImportedAt = m.ImportedAt,
            Slug = db.Municipalities.Any(other => other.Code != m.Code && other.Slug == m.Slug)
                ? m.Slug + "-" + m.Code.Trim() : m.Slug
        });

    internal static IQueryable<CatalogPlace> ActivePlaces(AppDbContext db) =>
        from place in db.Places.AsNoTracking()
        where place.Status == PlaceStatus.Active
        join municipality in MunicipalityRoutes(db) on place.MunicipalityCode equals municipality.Code into municipalities
        from municipality in municipalities.DefaultIfEmpty()
        join aggregate in db.PlaceAggregates on place.Id equals aggregate.PlaceId into aggregates
        from aggregate in aggregates.DefaultIfEmpty()
        select new CatalogPlace
        {
            Place = place,
            MunicipalityName = municipality!.Name,
            MunicipalitySlug = municipality.Slug,
            Aggregate = aggregate
        };

    internal static string MunicipalitySlug(string? slug, string? code) =>
        slug ?? (string.IsNullOrWhiteSpace(code) ? "okand" : code.Trim());

    internal static string PlacePath(string municipality, string slug) =>
        $"/lekplats/{Uri.EscapeDataString(municipality)}/{Uri.EscapeDataString(slug)}";

    internal static string MunicipalityPath(string slug) => $"/lekplatser/{Uri.EscapeDataString(slug)}";

    internal static IQueryable<MunicipalityPlace> Summaries(IQueryable<CatalogPlace> query) =>
        query.Select(p => new MunicipalityPlace(p.Place.Id, p.Place.Slug, p.Place.Name, p.Place.Kind,
            p.Aggregate == null ? null : p.Aggregate.RatingAvg, p.Aggregate == null ? 0 : p.Aggregate.RatingCount));

    internal static async Task<IResult> MunicipalityDetails(AppDbContext db, string slug, CancellationToken ct)
    {
        var municipality = await MunicipalityRoutes(db).FirstOrDefaultAsync(m => m.Slug == slug, ct);
        if (municipality is null)
        {
            return Results.NotFound();
        }

        var query = ActivePlaces(db).Where(p => p.Place.MunicipalityCode == municipality.Code);
        var all = await Summaries(query.OrderBy(p => p.Place.Name).ThenBy(p => p.Place.Id)).ToListAsync(ct);
        var top = await Summaries(query.Where(p => p.Aggregate!.RatingCount >= TopRatedMinimum)
            .OrderByDescending(p => p.Aggregate!.RatingAvg).ThenByDescending(p => p.Aggregate!.RatingCount)
            .ThenBy(p => p.Place.Name).ThenBy(p => p.Place.Id).Take(5)).ToListAsync(ct);
        var recentlyReviewed = await (from review in db.Reviews.AsNoTracking()
                                      join place in query on review.PlaceId equals place.Place.Id
                                      where review.Status == "published"
                                      group review by review.PlaceId into reviews
                                      orderby reviews.Max(r => r.CreatedAt) descending, reviews.Key
                                      select reviews.Key).Take(5).ToListAsync(ct);
        var byId = all.ToDictionary(p => p.Id);

        object Wire(MunicipalityPlace p) => new
        {
            p.Id,
            p.Name,
            p.Slug,
            kind = PlaceEndpoints.Wire(p.Kind),
            p.RatingAvg,
            p.RatingCount,
            url = PlacePath(municipality.Slug, p.Slug)
        };
        return Results.Ok(new
        {
            municipality.Code,
            municipality.Name,
            municipality.Slug,
            placeCount = all.Count,
            topRated = top.Select(Wire),
            recentlyReviewed = recentlyReviewed.Where(byId.ContainsKey).Select(id => Wire(byId[id])),
            places = all.Select(Wire)
        });
    }

    internal sealed class CatalogPlace
    {
        public required Place Place { get; init; }
        public string? MunicipalityName { get; init; }
        public string? MunicipalitySlug { get; init; }
        public PlaceAggregate? Aggregate { get; init; }
    }

    internal sealed class MunicipalityRoute
    {
        public required string Code { get; init; }
        public required string Name { get; init; }
        public required string Slug { get; init; }
        public DateTimeOffset ImportedAt { get; init; }
    }

    internal sealed record MunicipalityPlace(Guid Id, string Slug, string Name, PlaceKind Kind, decimal? RatingAvg, int RatingCount);
}
