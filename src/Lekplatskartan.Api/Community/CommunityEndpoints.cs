using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Community;

internal static class CommunityEndpoints
{
    private sealed record VoteInput(string? Value);
    private sealed record ReviewInput(int Rating, string? Text, DateOnly? VisitedOn, string? ChildAgeGroup);
    private static readonly TimeZoneInfo SwedishTime = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    public static void MapCommunityEndpoints(this WebApplication app)
    {
        app.MapGet("/api/tags", (AppDbContext db, CancellationToken ct) =>
            db.Tags.AsNoTracking().OrderBy(tag => tag.SortOrder).ToListAsync(ct));

        var votes = app.MapGroup("/api/places/{id:guid}/tag-votes").RequireAuthorization();
        votes.MapGet("/me", async (Guid id, HttpContext ctx, AppDbContext db, CancellationToken ct) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            return await IsActive(db, id, ct) ? Results.Ok(await OwnVotes(db, id, UserId(ctx), ct)) : Results.NotFound();
        });
        votes.MapPut("/{tagKey}", PutVote).RequireRateLimiting(AccountServices.ContributionLimit);
        votes.MapDelete("/{tagKey}", DeleteVote).RequireRateLimiting(AccountServices.ContributionLimit);

        var reviews = app.MapGroup("/api/places/{id:guid}/reviews");
        reviews.MapGet("", ListReviews);
        reviews.MapPost("", CreateReview).RequireAuthorization().RequireRateLimiting(AccountServices.ContributionLimit);
        reviews.MapPut("", EditReview).RequireAuthorization().RequireRateLimiting(AccountServices.ContributionLimit);
        reviews.MapPut("/{reviewId:guid}", EditReview).RequireAuthorization().RequireRateLimiting(AccountServices.ContributionLimit);
        reviews.MapDelete("", DeleteReview).RequireAuthorization().RequireRateLimiting(AccountServices.ContributionLimit);
        reviews.MapDelete("/{reviewId:guid}", DeleteReview).RequireAuthorization().RequireRateLimiting(AccountServices.ContributionLimit);
    }

    private static Task<IResult> PutVote(Guid id, string tagKey, VoteInput input, HttpContext ctx,
        AppDbContext db, Aggregation aggregation, TimeProvider clock, CancellationToken ct) =>
        input.Value is "yes" or "no" or "unknown"
            ? ChangeVote(id, tagKey, input.Value, ctx, db, aggregation, clock, ct)
            : Task.FromResult(Invalid("value", "Välj ja, nej eller vet inte."));

    private static Task<IResult> DeleteVote(Guid id, string tagKey, HttpContext ctx,
        AppDbContext db, Aggregation aggregation, TimeProvider clock, CancellationToken ct) =>
        ChangeVote(id, tagKey, null, ctx, db, aggregation, clock, ct);

    private static async Task<IResult> ChangeVote(Guid id, string tagKey, string? value, HttpContext ctx,
        AppDbContext db, Aggregation aggregation, TimeProvider clock, CancellationToken ct)
    {
        if (!TagTaxonomy.Contains(tagKey))
        {
            return Results.NotFound();
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var userId = UserId(ctx);
        if (!await aggregation.LockUser(userId, false, ct))
        {
            return Results.Unauthorized();
        }
        if (value is not null && await ctx.RequestServices.GetRequiredService<CommunityTrust>().IsBanned(userId, ct))
            return CommunityTrust.Banned();
        if ((await aggregation.LockPlaces([id], ct, activeOnly: true)).Count == 0)
        {
            return Results.NotFound();
        }

        var now = clock.GetUtcNow();
        var existing = await db.TagVotes.SingleOrDefaultAsync(v => v.PlaceId == id && v.TagKey == tagKey && v.UserId == userId, ct);
        if (existing is null && value is not null)
        {
            db.TagVotes.Add(new TagVote
            {
                Id = Guid.NewGuid(),
                PlaceId = id,
                TagKey = tagKey,
                UserId = userId,
                Value = value,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else if (existing is not null && value is null)
        {
            db.TagVotes.Remove(existing);
        }
        else if (existing is not null && value != existing.Value)
        {
            existing.Value = value!;
            existing.UpdatedAt = now;
        }
        var changes = await db.SaveChangesAsync(ct);
        var aggregate = (await aggregation.Refresh([id], changes == 0 ? null : now, ct))[id];
        await tx.CommitAsync(ct);
        return Results.Ok(Aggregation.ForTag(Aggregation.Read(aggregate.TagConsensus), tagKey));
    }

    private static async Task<IResult> ListReviews(Guid id, int? page, int? pageSize, AppDbContext db, CancellationToken ct)
    {
        var current = page ?? 1;
        var size = pageSize ?? 10;
        if (current < 1 || size is < 1 or > 50 || (long)(current - 1) * size > int.MaxValue)
        {
            return Invalid("page", "Ange en giltig sida och en sidstorlek mellan 1 och 50.");
        }
        if (!await IsActive(db, id, ct))
        {
            return Results.NotFound();
        }

        var rows = await ProjectReviews(db.Reviews.AsNoTracking().Where(r => r.PlaceId == id && r.Status == "published")
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Skip((current - 1) * size).Take(size + 1))
            .ToListAsync(ct);
        return Results.Ok(new { items = rows.Take(size), page = current, pageSize = size, hasMore = rows.Count > size });
    }

    private static Task<IResult> CreateReview(Guid id, ReviewInput input, HttpContext ctx,
        AppDbContext db, Aggregation aggregation, TimeProvider clock, CancellationToken ct) =>
        ChangeReview(id, null, input, HttpMethods.Post, ctx, db, aggregation, clock, ct);

    private static Task<IResult> EditReview(Guid id, Guid? reviewId, ReviewInput input, HttpContext ctx,
        AppDbContext db, Aggregation aggregation, TimeProvider clock, CancellationToken ct) =>
        ChangeReview(id, reviewId, input, HttpMethods.Put, ctx, db, aggregation, clock, ct);

    private static Task<IResult> DeleteReview(Guid id, Guid? reviewId, HttpContext ctx,
        AppDbContext db, Aggregation aggregation, TimeProvider clock, CancellationToken ct) =>
        ChangeReview(id, reviewId, null, HttpMethods.Delete, ctx, db, aggregation, clock, ct);

    private static async Task<IResult> ChangeReview(Guid id, Guid? reviewId, ReviewInput? input, string method,
        HttpContext ctx, AppDbContext db, Aggregation aggregation, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var userId = UserId(ctx);
        if (!await aggregation.LockUser(userId, false, ct))
        {
            return Results.Unauthorized();
        }
        if (input is not null && await ctx.RequestServices.GetRequiredService<CommunityTrust>().IsBanned(userId, ct))
            return CommunityTrust.Banned();
        if ((await aggregation.LockPlaces([id], ct, activeOnly: true)).Count == 0)
        {
            return Results.NotFound();
        }

        var review = await db.Reviews.SingleOrDefaultAsync(r => r.PlaceId == id &&
            (reviewId.HasValue ? r.Id == reviewId : r.UserId == userId), ct);

        if (HttpMethods.IsPost(method))
        {
            if (review is not null)
            {
                return Results.Problem(statusCode: 409, title: "Du har redan recenserat den här platsen.");
            }
            review = new Review { Id = Guid.NewGuid(), PlaceId = id, UserId = userId, CreatedAt = now, Text = "" };
            db.Reviews.Add(review);
        }
        else if (review is null)
        {
            return Results.NotFound();
        }
        else if (review.UserId != userId)
        {
            return Results.Forbid();
        }

        if (input is not null && Validate(input, now) is { } invalid)
        {
            return invalid;
        }
        if (input is null)
        {
            db.Reviews.Remove(review);
        }
        else
        {
            review.Rating = input.Rating;
            review.Text = input.Text!.Trim();
            review.VisitedOn = input.VisitedOn;
            review.ChildAgeGroup = input.ChildAgeGroup;
            review.EditedAt = HttpMethods.IsPut(method) ? now : null;
        }

        await db.SaveChangesAsync(ct);
        await aggregation.Refresh([id], now, ct);
        var saved = input is null ? null : await OwnReview(db, id, userId, ct);
        await tx.CommitAsync(ct);
        return HttpMethods.IsPost(method) ? Results.Json(saved, statusCode: 201)
            : saved is null ? Results.NoContent() : Results.Ok(saved);
    }

    private static IResult? Validate(ReviewInput input, DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>();
        if (input.Rating is < 1 or > 5)
        {
            errors["rating"] = ["Välj ett betyg mellan 1 och 5."];
        }
        if (input.Text is not { Length: <= 2000 } || string.IsNullOrWhiteSpace(input.Text) || input.Text.Contains('\0'))
        {
            errors["text"] = ["Skriv en recension på 1–2 000 tecken."];
        }
        if (input.ChildAgeGroup is not (null or "0_2" or "2_4" or "5_plus" or "mixed"))
        {
            errors["childAgeGroup"] = ["Välj en giltig åldersgrupp."];
        }
        if (input.VisitedOn > DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, SwedishTime).DateTime))
        {
            errors["visitedOn"] = ["Besöksdatumet kan inte vara i framtiden."];
        }
        return errors.Count == 0 ? null : Results.ValidationProblem(errors);
    }

    internal static Guid UserId(HttpContext ctx) =>
        Guid.TryParse(ctx.RequestServices.GetRequiredService<UserManager<AppUser>>().GetUserId(ctx.User), out var id) ? id : Guid.Empty;

    internal static Task<Dictionary<string, string>> OwnVotes(AppDbContext db, Guid id, Guid userId, CancellationToken ct) =>
        db.TagVotes.AsNoTracking().Where(v => v.PlaceId == id && v.UserId == userId)
            .ToDictionaryAsync(v => v.TagKey, v => v.Value, ct);

    internal static Task<ReviewItem?> OwnReview(AppDbContext db, Guid id, Guid userId, CancellationToken ct) =>
        ProjectReviews(db.Reviews.AsNoTracking().Where(r => r.PlaceId == id && r.UserId == userId)).SingleOrDefaultAsync(ct);

    private static IQueryable<ReviewItem> ProjectReviews(IQueryable<Review> query) =>
        query.Select(r => new ReviewItem(r.Id, r.Rating, r.Text, r.VisitedOn, r.ChildAgeGroup, r.Status,
            r.CreatedAt, r.EditedAt, r.User.TemporarilyHidden ? "Anonym användare" : r.User.DisplayName,
            r.User.TemporarilyHidden ? null : r.UserId));

    private static Task<bool> IsActive(AppDbContext db, Guid id, CancellationToken ct) =>
        db.Places.AnyAsync(p => p.Id == id && p.Status == Domain.PlaceStatus.Active, ct);

    private static IResult Invalid(string key, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [key] = [message] });

    internal sealed record ReviewItem(Guid Id, int Rating, string Text, DateOnly? VisitedOn,
        string? ChildAgeGroup, string Status, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, string DisplayName, Guid? UserId);
}
