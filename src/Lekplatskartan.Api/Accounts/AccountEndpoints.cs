using System.Text.Json;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Endpoints;
using Lekplatskartan.Domain;
using Lekplatskartan.Api.Photos;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Accounts;

internal static class AccountEndpoints
{
    private sealed record DisplayNameInput(string? DisplayName);
    private sealed record DeleteInput(string? Password, string? Confirmation);

    public static void MapAccountEndpoints(this WebApplication app)
    {
        var me = app.MapGroup("/api/me").RequireAuthorization();
        me.MapGet("", GetProfile);
        me.MapPut("", UpdateProfile);
        me.MapGet("/export", Export);
        me.MapDelete("", DeleteAccount).RequireRateLimiting(AccountServices.AuthLimit);
        me.MapGet("/favorites", Favorites);
        me.MapPut("/favorites/{placeId:guid}", AddFavorite);
        me.MapDelete("/favorites/{placeId:guid}", RemoveFavorite);
    }

    private static async Task<IResult> GetProfile(HttpContext ctx, UserManager<AppUser> users) =>
        await users.GetUserAsync(ctx.User) is { } user ? Results.Ok(await Profile(user, users)) : Results.Unauthorized();

    private static async Task<IResult> UpdateProfile(DisplayNameInput input, HttpContext ctx, UserManager<AppUser> users)
    {
        if (!AuthEndpoints.ValidDisplayName(input.DisplayName))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["displayName"] = ["Enter a display name of 1 to 80 characters."] });
        }
        if (await users.GetUserAsync(ctx.User) is not { } user)
        {
            return Results.Unauthorized();
        }
        user.DisplayName = input.DisplayName!.Trim();
        var result = await users.UpdateAsync(user);
        return result.Succeeded ? Results.Ok(await Profile(user, users)) : AuthEndpoints.IdentityError(result);
    }

    private static async Task<IResult> Export(HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
        TimeProvider clock, CancellationToken ct)
    {
        if (await users.GetUserAsync(ctx.User) is not { } user)
        {
            return Results.Unauthorized();
        }
        var data = new
        {
            profile = await Profile(user, users),
            user.AcceptedTermsAt,
            user.ConfirmedAdultAt,
            externalLogins = (await users.GetLoginsAsync(user)).Select(login => new { provider = login.LoginProvider, login.ProviderKey }),
            favorites = await db.Favorites.AsNoTracking().Where(f => f.UserId == user.Id).OrderBy(f => f.CreatedAt)
                .Select(f => new { f.PlaceId, f.Place.Name, f.CreatedAt }).ToListAsync(ct),
            tagVotes = await db.TagVotes.AsNoTracking().Where(v => v.UserId == user.Id).OrderBy(v => v.CreatedAt)
                .Select(v => new { v.Id, v.PlaceId, v.TagKey, v.Value, v.CreatedAt, v.UpdatedAt }).ToListAsync(ct),
            reviews = await db.Reviews.AsNoTracking().Where(r => r.UserId == user.Id).OrderBy(r => r.CreatedAt)
                .Select(r => new { r.Id, r.PlaceId, r.Rating, r.Text, r.VisitedOn, r.ChildAgeGroup, r.Status, r.CreatedAt, r.EditedAt })
                .ToListAsync(ct),
            photos = await db.Photos.AsNoTracking().Where(p => p.UserId == user.Id).OrderBy(p => p.CreatedAt)
                .Select(p => new
                {
                    p.Id,
                    p.PlaceId,
                    p.ReviewId,
                    p.Status,
                    p.Width,
                    p.Height,
                    p.ContentType,
                    p.Size,
                    p.FaceDetected,
                    p.CreatedAt,
                    p.ProcessedAt,
                    p.ModeratedAt,
                    p.RejectionReason
                }).ToListAsync(ct),
            submissions = (await db.PlaceSubmissions.AsNoTracking().Where(s => s.UserId == user.Id).ToListAsync(ct))
                .Select(s => new { s.PlaceId, s.Status, s.CreatedAt, s.ReviewedAt, s.Reason, payload = JsonSerializer.Deserialize<JsonElement>(s.Payload) }),
            suggestions = (await db.EditSuggestions.AsNoTracking().Where(s => s.UserId == user.Id).ToListAsync(ct))
                .Select(s => new
                {
                    s.Id,
                    s.PlaceId,
                    s.Kind,
                    s.Status,
                    s.Comment,
                    s.CreatedAt,
                    s.ReviewedAt,
                    s.Reason,
                    payload = JsonSerializer.Deserialize<JsonElement>(s.Payload)
                }),
            reports = await db.Reports.AsNoTracking().Where(r => r.ReporterId == user.Id).OrderBy(r => r.CreatedAt)
                .Select(r => new
                {
                    r.Id,
                    r.TargetType,
                    r.TargetId,
                    r.Reason,
                    r.Text,
                    r.ContentUrl,
                    r.Declaration,
                    r.Status,
                    r.CreatedAt,
                    r.HandledAt,
                    r.StatementOfReasons
                }).ToListAsync(ct),
            notifications = await db.Notifications.AsNoTracking().Where(n => n.UserId == user.Id).OrderBy(n => n.CreatedAt).ToListAsync(ct),
            exportedAt = clock.GetUtcNow()
        };
        return Results.File(JsonSerializer.SerializeToUtf8Bytes(data, JsonSerializerOptions.Web),
            "application/json", "lekplatskartan-mina-data.json");
    }

    private static async Task<IResult> DeleteAccount([FromBody] DeleteInput input, HttpContext ctx,
        UserManager<AppUser> users, SignInManager<AppUser> signIn, AppDbContext db, Aggregation aggregation, PhotoCleanup photoCleanup,
        TimeProvider clock, CancellationToken ct)
    {
        if (await users.GetUserAsync(ctx.User) is not { } user)
        {
            return Results.Unauthorized();
        }
        var verified = await users.HasPasswordAsync(user)
            ? input.Password is { Length: > 0 and <= 256 } && await users.CheckPasswordAsync(user, input.Password)
            : input.Confirmation == "RADERA";
        if (!verified)
        {
            return Results.Problem(statusCode: 400, title: "Invalid account deletion confirmation");
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await aggregation.LockUser(user.Id, true, ct))
        {
            return Results.Unauthorized();
        }
        var placeIds = await db.TagVotes.Where(v => v.UserId == user.Id).Select(v => v.PlaceId)
            .Union(db.Reviews.Where(r => r.UserId == user.Id).Select(r => r.PlaceId))
            .Union(db.Places.Where(p => p.CreatedBy == user.Id).Select(p => p.Id)).ToArrayAsync(ct);
        var locked = await aggregation.LockPlaces(placeIds, ct);
        await photoCleanup.DeleteAccountPhotos(user.Id, ct);
        await db.Places.Where(p => p.CreatedBy == user.Id && p.Status == PlaceStatus.Pending).ExecuteDeleteAsync(ct);
        await db.Reports.Where(r => r.ReporterId == user.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.ReporterId, (Guid?)null)
                .SetProperty(r => r.Text, (string?)null).SetProperty(r => r.ReporterEmail, (string?)null)
                .SetProperty(r => r.ContentUrl, (string?)null), ct);
        var result = await users.DeleteAsync(user);
        if (!result.Succeeded)
        {
            return AuthEndpoints.IdentityError(result);
        }
        if (locked.Count > 0)
        {
            var retained = await db.Places.Where(p => locked.Contains(p.Id)).Select(p => p.Id).ToArrayAsync(ct);
            if (retained.Length != 0) await aggregation.Refresh(retained, clock.GetUtcNow(), ct);
        }
        await tx.CommitAsync(ct);
        await signIn.SignOutAsync();
        await photoCleanup.Drain(null, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Favorites(HttpContext ctx, UserManager<AppUser> users, AppDbContext db, CancellationToken ct)
    {
        var userId = UserId(ctx, users);
        const string accountHeader = "X-Lekplatskartan-Account";
        var accountId = userId.ToString();
        if (ctx.Request.Headers.TryGetValue(accountHeader, out var requestedAccount) &&
            !string.Equals(requestedAccount.ToString(), accountId, StringComparison.Ordinal))
        {
            return Results.Forbid();
        }
        // The service worker verifies the response owner before storing an offline copy.
        ctx.Response.Headers[accountHeader] = accountId;
        var favorites = await db.Favorites.AsNoTracking().Where(f => f.UserId == userId && f.Place.Status == PlaceStatus.Active)
            .OrderByDescending(f => f.CreatedAt).ThenBy(f => f.PlaceId)
            .Select(f => new
            {
                f.Place.Id,
                f.Place.Slug,
                f.Place.Name,
                f.Place.Kind,
                f.Place.MunicipalityCode,
                municipality = db.Municipalities.Where(m => m.Code == f.Place.MunicipalityCode).Select(m => m.Name).FirstOrDefault(),
                MunicipalitySlug = PlaceCatalog.MunicipalityRoutes(db).Where(m => m.Code == f.Place.MunicipalityCode)
                    .Select(m => m.Slug).FirstOrDefault(),
                f.Place.Location,
                f.CreatedAt
            }).ToListAsync(ct);
        return Results.Ok(favorites.Select(f => new
        {
            f.Id,
            f.Slug,
            f.Name,
            kind = JsonNamingPolicy.SnakeCaseLower.ConvertName(f.Kind.ToString()),
            f.MunicipalityCode,
            f.municipality,
            url = PlaceCatalog.PlacePath(PlaceCatalog.MunicipalitySlug(f.MunicipalitySlug, f.MunicipalityCode), f.Slug),
            lat = f.Location.Y,
            lon = f.Location.X,
            f.CreatedAt
        }));
    }

    private static async Task<IResult> AddFavorite(Guid placeId, HttpContext ctx, UserManager<AppUser> users,
        AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var userId = UserId(ctx, users);
        // Select the active place and upsert in one statement, including simultaneous retries.
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO favorites (user_id, place_id, created_at)
            SELECT {userId}, id, {clock.GetUtcNow()} FROM places WHERE id = {placeId} AND status = 'active'
            ON CONFLICT (user_id, place_id) DO NOTHING
            """, ct);
        if (inserted > 0 || await db.Places.AnyAsync(p => p.Id == placeId && p.Status == PlaceStatus.Active, ct))
        {
            return Results.NoContent();
        }
        return Results.Problem(statusCode: 404, title: "Place not found");
    }

    private static async Task<IResult> RemoveFavorite(Guid placeId, HttpContext ctx, UserManager<AppUser> users,
        AppDbContext db, CancellationToken ct)
    {
        var userId = UserId(ctx, users);
        await db.Favorites.Where(f => f.UserId == userId && f.PlaceId == placeId).ExecuteDeleteAsync(ct);
        return Results.NoContent();
    }

    private static Guid UserId(HttpContext ctx, UserManager<AppUser> users) => Guid.Parse(users.GetUserId(ctx.User)!);

    internal static async Task<object> Profile(AppUser user, UserManager<AppUser> users) => new
    {
        user.Id,
        user.Email,
        user.DisplayName,
        roles = (await users.GetRolesAsync(user)).Order(StringComparer.Ordinal),
        user.CreatedAt,
        user.EmailConfirmed,
        hasPassword = user.PasswordHash is not null,
        externalLogins = (await users.GetLoginsAsync(user)).Select(login => new { provider = login.LoginProvider, name = login.ProviderDisplayName })
    };
}
