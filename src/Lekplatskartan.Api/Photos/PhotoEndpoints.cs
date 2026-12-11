using System.Security.Claims;
using System.Text.Json;
using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Photos;

internal static class PhotoEndpoints
{
    private sealed record UploadInput(Guid PlaceId, string? ContentType, long Size, bool AcceptTerms);
    private sealed record SubmitInput(Guid PlaceId, Guid Key, bool AcceptTerms);
    private sealed record ReportInput(string? Reason, string? Text);
    private sealed record RejectInput(string? Reason);

    public static void MapPhotoEndpoints(this WebApplication app)
    {
        app.MapGet("/api/photos/limits", (PhotoOptions options) => Results.Ok(new { options.MaxBytes }));
        var uploads = app.MapGroup("/api/photos").RequireAuthorization().RequireRateLimiting("photo-uploads");
        uploads.MapPost("/upload-url", UploadUrl);
        uploads.MapPut("/uploads/{key:guid}", PutUpload);
        uploads.MapPost("", Submit);
        app.MapGet("/api/places/{id:guid}/photos", PlacePhotos);
        app.MapGet("/api/me/photos", MyPhotos).RequireAuthorization();
        app.MapDelete("/api/photos/{id:guid}", DeletePhoto).RequireAuthorization();
        app.MapPost("/api/photos/{id:guid}/reports", Report).RequireRateLimiting(AccountServices.ContributionLimit);

        var moderation = app.MapGroup("/api/moderation/photos").RequireAuthorization(AccountRoles.RequireModerator);
        moderation.MapGet("", ModerationQueue);
        moderation.MapGet("/{id:guid}/preview", ModeratorPreview);
        moderation.MapPost("/{id:guid}/approve", (Guid id, HttpContext ctx, PhotoModeration service, CancellationToken ct) =>
            service.Decide(id, UserId(ctx)!.Value, "approve", null, ct));
        moderation.MapPost("/{id:guid}/reject", (Guid id, RejectInput? input, HttpContext ctx, PhotoModeration service, CancellationToken ct) =>
            service.Decide(id, UserId(ctx)!.Value, "reject", input?.Reason, ct));
        moderation.MapPost("/{id:guid}/blur", (Guid id, HttpContext ctx, PhotoModeration service, CancellationToken ct) =>
            service.Decide(id, UserId(ctx)!.Value, "blur", null, ct));

        if (app.Services.GetRequiredService<PhotoMedia>().ServeLocally)
        {
            app.MapGet("/media/{key:guid}/{publication:guid}/{size:int}.webp", LocalMedia);
        }
    }

    private static Guid? UserId(HttpContext ctx) =>
        Guid.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static async Task<IResult> UploadUrl(UploadInput input, HttpContext ctx, AppDbContext db, Aggregation aggregation,
        IBlobStorage storage, PhotoOptions options, TimeProvider clock, CancellationToken ct)
    {
        if (!input.AcceptTerms || !PhotoImages.Supported(input.ContentType) || input.Size <= 0 || input.Size > options.MaxBytes)
        {
            return Problem(400, "Godkänn fotovillkoren och välj en JPEG-, PNG- eller WebP-bild inom storleksgränsen.");
        }

        var userId = UserId(ctx)!.Value;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await aggregation.LockUser(userId, false, ct))
        {
            return Results.Unauthorized();
        }
        if (!await db.Places.AnyAsync(p => p.Id == input.PlaceId && p.Status == PlaceStatus.Active, ct))
        {
            return Results.NotFound();
        }
        var upload = new PhotoUpload
        {
            Key = Guid.NewGuid(),
            PlaceId = input.PlaceId,
            UserId = userId,
            ContentType = input.ContentType!,
            Size = input.Size,
            ExpiresAt = DateTimeOffset.FromUnixTimeSeconds(clock.GetUtcNow().AddMinutes(options.UploadMinutes).ToUnixTimeSeconds())
        };
        var uploadUrl = await storage.UploadUrl(upload);
        db.PhotoUploads.Add(upload);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { uploadUrl, upload.Key, upload.ExpiresAt });
    }

    private static async Task<IResult> PutUpload(Guid key, string? token, HttpContext ctx, AppDbContext db,
        Aggregation aggregation, IBlobStorage storage, PhotoOptions options, TimeProvider clock, CancellationToken ct)
    {
        if (storage is not FileBlobStorage files)
        {
            return Results.NotFound();
        }
        var userId = UserId(ctx)!.Value;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await aggregation.LockUser(userId, false, ct))
        {
            return Results.Unauthorized();
        }
        var upload = await LockUpload(db, key, userId, ct);
        if (upload is null || !files.ValidToken(upload, token, clock.GetUtcNow()))
        {
            return Problem(403, "Uppladdningslänken är ogiltig eller har gått ut.");
        }

        var path = PhotoMedia.OriginalKey(key);
        if (upload.SubmittedAt is not null || await storage.Stat(false, path, ct) is not null)
        {
            return Problem(409, "Filen har redan laddats upp.");
        }
        if (ctx.Request.ContentType != upload.ContentType || ctx.Request.ContentLength != upload.Size ||
            upload.Size <= 0 || upload.Size > options.MaxBytes)
        {
            return Problem(400, "Filens storlek eller typ stämmer inte med uppladdningen.");
        }
        var limit = ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false })
        {
            limit.MaxRequestBodySize = options.MaxBytes;
        }

        try
        {
            using var bytes = await PhotoImages.ReadBounded(ctx.Request.Body, upload.Size, ct);
            if (!PhotoImages.MatchesSignature(bytes.GetBuffer().AsSpan(0, (int)bytes.Length), upload.ContentType))
            {
                return Problem(415, "Filtypen stämmer inte med bilden.");
            }
            await storage.Write(false, path, bytes, upload.ContentType, ct);
        }
        catch (InvalidPhotoException error)
        {
            return Problem(400, error.Message);
        }
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Submit(SubmitInput input, HttpContext ctx, AppDbContext db, Aggregation aggregation,
        IBlobStorage storage, TimeProvider clock, CancellationToken ct)
    {
        if (!input.AcceptTerms)
        {
            return Problem(400, "Godkänn fotovillkoren.");
        }
        var userId = UserId(ctx)!.Value;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await aggregation.LockUser(userId, false, ct))
        {
            return Results.Unauthorized();
        }
        var upload = await LockUpload(db, input.Key, userId, ct);
        if (upload is null || upload.PlaceId != input.PlaceId)
        {
            return Results.NotFound();
        }
        var now = clock.GetUtcNow();
        if (upload.SubmittedAt is not null)
        {
            var existing = await db.Photos.Where(p => p.UploadKey == input.Key).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct);
            return existing is { } id ? Accepted(id) : Results.NotFound();
        }
        if (upload.ExpiresAt <= now)
        {
            return Problem(400, "Uppladdningslänken har gått ut.");
        }
        if (!await db.Places.AnyAsync(p => p.Id == input.PlaceId && p.Status == PlaceStatus.Active, ct))
        {
            return Results.NotFound();
        }
        var metadata = await storage.Stat(false, PhotoMedia.OriginalKey(upload.Key), ct);
        if (metadata is null || upload.Size != metadata.Size ||
            (metadata.ContentType is not null && metadata.ContentType != upload.ContentType))
        {
            return Problem(400, "Filen saknas eller har fel storlek eller typ.");
        }

        upload.SubmittedAt = now;
        var photo = new Photo
        {
            Id = Guid.NewGuid(),
            PlaceId = input.PlaceId,
            UserId = userId,
            UploadKey = input.Key,
            StorageKey = Guid.NewGuid(),
            CreatedAt = now,
            ContentType = upload.ContentType,
            Size = upload.Size
        };
        db.Photos.Add(photo);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Accepted(photo.Id);
    }

    private static IResult Accepted(Guid id) => Results.Accepted(value: new { id, status = "pending" });

    private static async Task<PhotoUpload?> LockUpload(AppDbContext db, Guid key, Guid userId, CancellationToken ct) =>
        (await db.PhotoUploads.FromSqlInterpolated($"""
            SELECT * FROM photo_uploads WHERE key = {key} AND user_id = {userId} FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault();

    private static async Task<IResult> PlacePhotos(Guid id, HttpContext ctx, AppDbContext db, PhotoMedia media, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (!await db.Places.AnyAsync(p => p.Id == id && p.Status == PlaceStatus.Active, ct))
        {
            return Results.NotFound();
        }
        var userId = UserId(ctx);
        var photos = await db.Photos.AsNoTracking().Where(p => p.PlaceId == id &&
                (p.Status == "approved" || p.UserId == userId))
            .OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).ToListAsync(ct);
        return Results.Ok(photos.Select(p => Listing(p, userId, media)));
    }

    private static async Task<IResult> MyPhotos(HttpContext ctx, AppDbContext db, PhotoMedia media, CancellationToken ct)
    {
        var userId = UserId(ctx);
        var photos = await db.Photos.AsNoTracking().Include(p => p.Place).Where(p => p.UserId == userId)
            .OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).ToListAsync(ct);
        return Results.Ok(photos.Select(p => Listing(p, userId, media)));
    }

    private static object Listing(Photo p, Guid? userId, PhotoMedia media)
    {
        var approved = p.Status == "approved" && (p.Place is null || p.Place.Status == PlaceStatus.Active);
        return new
        {
            p.Id,
            p.PlaceId,
            placeName = p.Place?.Name,
            p.Status,
            p.CreatedAt,
            p.ProcessedAt,
            owned = p.UserId == userId,
            width = approved ? p.Width : null,
            height = approved ? p.Height : null,
            blurhash = approved ? p.Blurhash : null,
            rejectionReason = p.UserId == userId ? p.RejectionReason : null,
            thumbnailUrl = approved ? media.Url(p, 320) : null,
            mediumUrl = approved ? media.Url(p, 800) : null,
            imageUrl = approved ? media.Url(p, 1600) : null
        };
    }

    private static async Task<IResult> DeletePhoto(Guid id, HttpContext ctx, AppDbContext db, PhotoCleanup cleanup, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var photo = await PhotoModeration.Lock(db, id, ct);
        if (photo is null || (photo.UserId != UserId(ctx) &&
            !ctx.User.IsInRole(AccountRoles.Moderator) && !ctx.User.IsInRole(AccountRoles.Admin)))
        {
            return Results.NotFound();
        }
        cleanup.QueueOriginal(photo.UploadKey, photo.StorageKey);
        cleanup.QueueVariants(photo, includePrivate: true);
        db.Photos.Remove(photo);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await cleanup.Drain(photo.StorageKey, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Report(Guid id, ReportInput input, HttpContext ctx, AppDbContext db,
        PhotoCleanup cleanup, Aggregation aggregation, TimeProvider clock, CancellationToken ct)
    {
        if (input.Reason is not ("visar_barn" or "olampligt" or "mitt_foto" or "annat") || input.Text is { Length: > 2000 })
        {
            return Problem(400, "Välj en anledning och skriv högst 2 000 tecken.");
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var reporter = UserId(ctx);
        if (reporter is { } userId && !await aggregation.LockUser(userId, false, ct))
        {
            return Results.Unauthorized();
        }
        var photo = await PhotoModeration.Lock(db, id, ct);
        if (photo is not { Status: "approved" })
        {
            return Results.NotFound();
        }

        db.PhotoReports.Add(new PhotoReport
        {
            Id = Guid.NewGuid(),
            PhotoId = id,
            UserId = reporter,
            Reason = input.Reason,
            Text = input.Text?.Trim(),
            CreatedAt = clock.GetUtcNow()
        });
        if (input.Reason == "visar_barn")
        {
            cleanup.QueueVariants(photo, includePrivate: false);
            photo.Status = "hidden";
            photo.Publication = Guid.NewGuid();
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (photo.Status == "hidden")
        {
            await cleanup.Drain(photo.StorageKey, ct);
        }
        return Results.NoContent();
    }

    private static async Task<IResult> ModerationQueue(string? status, HttpContext ctx, AppDbContext db, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        status ??= "pending";
        if (status is not ("pending" or "hidden" or "approved" or "rejected"))
        {
            return Problem(400, "Okänd granskningsstatus.");
        }
        var rows = await db.Photos.AsNoTracking().Where(p => p.Status == status && p.ProcessedAt != null)
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .Select(p => new
            {
                p.Id,
                p.PlaceId,
                placeName = p.Place.Name,
                p.Status,
                p.FaceDetected,
                p.CreatedAt,
                p.Flags,
                p.Blurhash,
                reports = db.PhotoReports.Where(r => r.PhotoId == p.Id).Select(r => new { r.Reason, r.Text }).ToList()
            })
            .ToListAsync(ct);
        return Results.Ok(rows.Select(p => new
        {
            p.Id,
            p.PlaceId,
            p.placeName,
            p.Status,
            p.FaceDetected,
            p.CreatedAt,
            p.reports,
            flags = JsonSerializer.Deserialize<JsonElement>(p.Flags),
            previewUrl = p.Blurhash is not null && p.Status != "rejected" ? $"/api/moderation/photos/{p.Id}/preview" : null
        }));
    }

    private static async Task<IResult> ModeratorPreview(Guid id, HttpContext ctx, AppDbContext db, IBlobStorage storage, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var photo = await db.Photos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id && p.Blurhash != null && p.Status != "rejected", ct);
        return photo is null ? Results.NotFound() : await Media(false, PhotoMedia.ReviewKey(photo, 800), storage, ct);
    }

    private static async Task<IResult> LocalMedia(Guid key, Guid publication, int size, HttpContext ctx, AppDbContext db,
        IBlobStorage storage, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var photo = PhotoImages.Variants.Contains(size)
            ? await db.Photos.AsNoTracking().SingleOrDefaultAsync(p => p.StorageKey == key && p.Publication == publication &&
                p.Status == "approved" && p.Place.Status == PlaceStatus.Active, ct)
            : null;
        return photo is null ? Results.NotFound() : await Media(true, PhotoMedia.PublicKey(photo, size), storage, ct);
    }

    private static async Task<IResult> Media(bool isPublic, string key, IBlobStorage storage, CancellationToken ct) =>
        await storage.Read(isPublic, key, ct) is { } stream ? Results.File(stream, "image/webp") : Results.NotFound();

    private static IResult Problem(int code, string title) => Results.Problem(statusCode: code, title: title);
}
