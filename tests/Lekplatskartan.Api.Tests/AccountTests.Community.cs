using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Lekplatskartan.Api.Tests;

public sealed partial class AccountTests
{
    [DockerFact]
    public async Task Taxonomy_is_seeded_and_sorted()
    {
        await using var app = await Start();
        using var client = Client(app);

        var tags = Assert.IsType<Tag[]>(await client.GetFromJsonAsync<Tag[]>("/api/tags", Ct));
        Assert.Equal(new[]
        {
            "fenced", "toilet", "shade", "cafe_nearby", "age_0_2", "age_2_4", "age_5_plus", "accessible",
            "swings", "sandbox", "splash_pad", "slide", "climbing", "benches", "parking", "lit"
        }, tags.Select(t => t.Key));
        Assert.Equal(Enumerable.Range(1, tags.Length), tags.Select(t => t.SortOrder));
        Assert.Equal(new[] { "Faciliteter", "Tillgänglighet", "Utrustning", "Ålder" },
            tags.Select(t => t.Group).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal("Inhägnad", tags[0].LabelSv);
        Assert.Equal("Fenced", tags[0].LabelEn);
    }

    [DockerFact]
    public async Task Vote_upserts_one_row_per_user_and_tag_and_can_be_retracted()
    {
        await using var app = await Start();
        using var client = Client(app);
        using var other = Client(app);
        var user = await RegisterAndLogin(client, app, Email());
        await RegisterAndLogin(other, app, Email());
        var place = NewPlace(PlaceStatus.Active);
        await AddPlaces(app, place);
        var route = $"/api/places/{place.Id}/tag-votes/fenced";

        using var missingToken = await client.PutAsJsonAsync(route, new { value = "yes" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        using var invalid = await Mutate(client, HttpMethod.Put, route, new { value = "maybe" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var first = await Mutate(client, HttpMethod.Put, route, new { value = "yes" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(Consensus.Calculate(1, 0, 0), await first.Content.ReadFromJsonAsync<Consensus>(Ct));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var original = Assert.Single(await db.TagVotes.AsNoTracking().Where(v => v.PlaceId == place.Id).ToListAsync(Ct));

        using var second = await Mutate(other, HttpMethod.Put, route, new { value = "yes" });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(Consensus.Calculate(2, 0, 0), await second.Content.ReadFromJsonAsync<Consensus>(Ct));
        using var revote = await Mutate(client, HttpMethod.Put, route, new { value = "no" });
        Assert.Equal(HttpStatusCode.OK, revote.StatusCode);
        Assert.Equal(Consensus.Calculate(1, 1, 0), await revote.Content.ReadFromJsonAsync<Consensus>(Ct));
        using var retry = await Mutate(client, HttpMethod.Put, route, new { value = "no" });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(Consensus.Calculate(1, 1, 0), await retry.Content.ReadFromJsonAsync<Consensus>(Ct));

        var rows = await db.TagVotes.AsNoTracking().Where(v => v.PlaceId == place.Id).ToListAsync(Ct);
        Assert.Equal(2, rows.Count);
        var changed = Assert.Single(rows, v => v.UserId == user);
        Assert.Equal(original.Id, changed.Id);
        Assert.Equal(original.CreatedAt, changed.CreatedAt);
        Assert.Equal("no", changed.Value);
        Assert.Equal("no", (await client.GetFromJsonAsync<Dictionary<string, string>>($"/api/places/{place.Id}/tag-votes/me", Ct))!["fenced"]);

        using var retract = await Mutate(client, HttpMethod.Delete, route);
        Assert.Equal(HttpStatusCode.OK, retract.StatusCode);
        Assert.Equal(Consensus.Calculate(1, 0, 0), await retract.Content.ReadFromJsonAsync<Consensus>(Ct));
        Assert.False(await db.TagVotes.AnyAsync(v => v.PlaceId == place.Id && v.UserId == user, Ct));
    }

    [DockerFact]
    public async Task Reviews_validate_input_and_allow_only_the_owner_to_edit_or_delete()
    {
        await using var app = await Start();
        using var owner = Client(app);
        using var other = Client(app);
        using var anonymous = Client(app);
        var email = Email();
        await RegisterAndLogin(owner, app, email);
        await RegisterAndLogin(other, app, Email());
        var place = NewPlace(PlaceStatus.Active);
        await AddPlaces(app, place);
        var route = $"/api/places/{place.Id}/reviews";

        using var invalid = await Mutate(owner, HttpMethod.Post, route,
            new { rating = 6, text = new string('x', 2001), visitedOn = "9999-12-31", childAgeGroup = "invalid" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = (await Json(invalid)).GetProperty("errors");
        Assert.Equal(new[] { "childAgeGroup", "rating", "text", "visitedOn" },
            errors.EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));

        var input = new { rating = 4, text = "  Bra gungor  ", childAgeGroup = "mixed", visitedOn = "2024-06-08" };
        using var created = await Mutate(owner, HttpMethod.Post, route, input);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = await Json(created);
        Assert.Equal("Bra gungor", saved.GetProperty("text").GetString());
        var reviewId = saved.GetProperty("id").GetGuid();
        var ownRoute = $"{route}/{reviewId}";
        using var duplicate = await Mutate(owner, HttpMethod.Post, route, input);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var forbiddenEdit = await Mutate(other, HttpMethod.Put, ownRoute, input);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenEdit.StatusCode);
        using var forbiddenDelete = await Mutate(other, HttpMethod.Delete, ownRoute);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenDelete.StatusCode);

        using var updated = await Mutate(owner, HttpMethod.Put, ownRoute, input with { rating = 5, text = "Nya gungor" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var edit = await Json(updated);
        Assert.Equal(reviewId, edit.GetProperty("id").GetGuid());
        Assert.Equal(5, edit.GetProperty("rating").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, edit.GetProperty("editedAt").ValueKind);
        using var list = await anonymous.GetAsync($"{route}?page=1&pageSize=1", Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = await Json(list);
        Assert.False(page.GetProperty("hasMore").GetBoolean());
        var published = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal("Nya gungor", published.GetProperty("text").GetString());
        Assert.Equal("Testkonto", published.GetProperty("displayName").GetString());
        Assert.DoesNotContain(email, published.GetRawText());

        using var deleted = await Mutate(owner, HttpMethod.Delete, ownRoute);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var empty = await anonymous.GetAsync(route, Ct);
        Assert.Empty((await Json(empty)).GetProperty("items").EnumerateArray());
    }

    [DockerFact]
    public async Task Five_tag_filter_requires_each_tag_and_minimum_rating_with_separate_provenance()
    {
        await using var app = await Start();
        using var client = Client(app);
        using var second = Client(app);
        var firstUser = await RegisterAndLogin(client, app, Email());
        var secondUser = await RegisterAndLogin(second, app, Email());

        var match = NewPlace(PlaceStatus.Active);
        var lowRated = NewPlace(PlaceStatus.Active);
        var singleVote = NewPlace(PlaceStatus.Active);
        var hidden = NewPlace(PlaceStatus.Hidden);
        var outside = NewPlace(PlaceStatus.Active);
        outside.Location = new(13.4, 59.1) { SRID = 4326 };
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTimeOffset.UtcNow;
            foreach (var place in new[] { match, lowRated, singleVote, hidden, outside })
            {
                place.Facts.Add(OsmFact("barrier", "fence"));
                place.Facts.Add(OsmFact("toilets", "yes"));
                place.Facts.Add(OsmFact("playground:swing", "yes"));
                db.Places.Add(place);
                db.Reviews.Add(new Review
                {
                    PlaceId = place.Id,
                    UserId = firstUser,
                    Rating = place == lowRated ? 3 : 4,
                    Text = "Bra",
                    CreatedAt = now
                });
                foreach (var tag in new[] { "shade", "age_0_2" })
                {
                    db.TagVotes.Add(new TagVote
                    {
                        PlaceId = place.Id,
                        TagKey = tag,
                        UserId = firstUser,
                        Value = "yes",
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                    db.TagVotes.Add(new TagVote
                    {
                        PlaceId = place.Id,
                        TagKey = tag,
                        UserId = secondUser,
                        Value = place == singleVote && tag == "age_0_2" ? "unknown" : "yes",
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                }
            }
            await db.SaveChangesAsync(Ct);
            await scope.ServiceProvider.GetRequiredService<Aggregation>().RefreshAll(Ct);
        }

        const string query = "/api/places?bbox=12.1,58.2,12.5,58.46&tags=fenced,toilet,swings,shade,age_0_2";
        using var tagsOnly = await client.GetAsync(query, Ct);
        Assert.Equal(HttpStatusCode.OK, tagsOnly.StatusCode);
        var tagMatches = (await Json(tagsOnly)).GetProperty("features").EnumerateArray().Select(p => p.GetProperty("id").GetGuid());
        Assert.Equal(new[] { match.Id, lowRated.Id }.Order(), tagMatches.Order());

        using var withRating = await client.GetAsync(query + "&minRating=4", Ct);
        Assert.Equal(HttpStatusCode.OK, withRating.StatusCode);
        var feature = Assert.Single((await Json(withRating)).GetProperty("features").EnumerateArray());
        Assert.Equal(match.Id, feature.GetProperty("id").GetGuid());
        var properties = feature.GetProperty("properties");
        Assert.Equal(4m, properties.GetProperty("rating_avg").GetDecimal());
        Assert.Equal(1, properties.GetProperty("rating_count").GetInt32());
        var sources = properties.GetProperty("tagMatches");
        Assert.Equal(5, sources.EnumerateObject().Count());
        foreach (var (tag, osm) in new[] { ("fenced", true), ("toilet", true), ("swings", true), ("shade", false), ("age_0_2", false) })
        {
            Assert.Equal(osm, sources.GetProperty(tag).GetProperty("osm").GetBoolean());
            Assert.Equal(!osm, sources.GetProperty(tag).GetProperty("users").GetBoolean());
        }
    }

    [DockerFact]
    public async Task Aggregation_job_repairs_stale_ratings_and_votes()
    {
        await using var app = await Start();
        using var client = Client(app);
        await RegisterAndLogin(client, app, Email());
        var place = NewPlace(PlaceStatus.Active);
        await AddPlaces(app, place);
        var route = $"/api/places/{place.Id}";
        using var vote = await Mutate(client, HttpMethod.Put, route + "/tag-votes/fenced", new { value = "yes" });
        Assert.Equal(HttpStatusCode.OK, vote.StatusCode);
        using var review = await Mutate(client, HttpMethod.Post, route + "/reviews", new { rating = 5, text = "Bra" });
        Assert.Equal(HttpStatusCode.Created, review.StatusCode);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Reviews.Where(r => r.PlaceId == place.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Status, "hidden"), Ct));
        Assert.Equal(1, await db.TagVotes.Where(v => v.PlaceId == place.Id).ExecuteDeleteAsync(Ct));
        var stale = await db.PlaceAggregates.AsNoTracking().SingleAsync(a => a.PlaceId == place.Id, Ct);
        Assert.Equal(1, stale.RatingCount);
        Assert.Equal(1, Aggregation.Read(stale.TagConsensus)["fenced"].Yes);

        var job = Assert.Single(app.Services.GetServices<IHostedService>().OfType<AggregationJob>());
        Assert.True(await job.RunOnce(Ct) > 0);

        var refreshed = await db.PlaceAggregates.AsNoTracking().SingleAsync(a => a.PlaceId == place.Id, Ct);
        Assert.Equal(0, refreshed.RatingCount);
        Assert.Null(refreshed.RatingAvg);
        Assert.Empty(Aggregation.Read(refreshed.TagConsensus));
        Assert.Equal(stale.LastActivityAt, refreshed.LastActivityAt);
    }

    private static async Task AddPlaces(WebApplicationFactory<Program> app, params Place[] places)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Places.AddRange(places);
        await db.SaveChangesAsync(Ct);
    }

    private static PlaceSourceFact OsmFact(string key, string value) => new()
    {
        Key = key,
        Value = value,
        Source = "osm",
        SourceRef = "node/1",
        License = "ODbL",
        Attribution = "OpenStreetMap"
    };
}
