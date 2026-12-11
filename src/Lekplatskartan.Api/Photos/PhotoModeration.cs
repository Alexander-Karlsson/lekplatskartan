using System.Text.Json.Nodes;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Community;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace Lekplatskartan.Api.Photos;

public sealed class PhotoModeration(
    AppDbContext db, IBlobStorage storage, PhotoCleanup cleanup, IFaceDetector detector, TimeProvider clock, Aggregation aggregation)
{
    internal static async Task<Photo?> Lock(AppDbContext db, Guid id, CancellationToken ct) =>
        (await db.Photos.FromSqlInterpolated($"""
            SELECT * FROM photos WHERE id = {id} FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault();

    public async Task<IResult> Decide(Guid id, Guid moderator, string action, string? reason, CancellationToken ct)
    {
        if (reason is { Length: > 1000 })
        {
            return Results.Problem(statusCode: 400, title: "Motiveringen får innehålla högst 1 000 tecken.");
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await aggregation.LockUser(moderator, false, ct))
        {
            return Results.Unauthorized();
        }
        var photo = await Lock(db, id, ct);
        if (photo is null)
        {
            return Results.NotFound();
        }
        if (photo.Status == "approved" && action == "approve" || photo.Status == "rejected" && action == "reject")
        {
            return Results.NoContent();
        }
        if (photo is not { ProcessedAt: not null, Blurhash: not null, Status: "pending" or "hidden" })
        {
            return Results.Problem(statusCode: 409, title: "Fotot kan inte granskas i sitt nuvarande läge.");
        }

        switch (action)
        {
            case "approve":
                await PhotoProcessor.Publish(photo, storage, ct);
                photo.Status = "approved";
                break;
            case "reject":
                cleanup.QueueVariants(photo, includePrivate: true);
                photo.Status = "rejected";
                photo.RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Fotot godkändes inte." : reason.Trim();
                break;
            case "blur":
                if (!await Blur(photo, ct))
                {
                    return Results.Problem(statusCode: 409, title: "Inga ansikten kunde hittas för oskärpa.");
                }
                break;
        }

        photo.ModeratedBy = moderator;
        photo.ModeratedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (action is "reject" or "blur")
        {
            await cleanup.Drain(photo.StorageKey, ct);
        }
        return Results.NoContent();
    }

    private async Task<bool> Blur(Photo photo, CancellationToken ct)
    {
        var flags = JsonNode.Parse(photo.Flags)!.AsObject();
        if (flags["blurred"]?.GetValue<bool>() is true)
        {
            return true;
        }

        using var stream = await PhotoImages.ReadVariant(storage, photo, 1600, ct);
        using var bitmap = SKBitmap.Decode(stream);
        if (bitmap is null || detector.Detect(bitmap) is not { Count: > 0 } faces)
        {
            return false;
        }
        PhotoImages.Blur(bitmap, faces);
        cleanup.QueueReview(photo);
        photo.ReviewRevision++;
        await PhotoImages.WriteVariants(storage, photo, bitmap, ct);
        flags["blurred"] = true;
        flags["faceCheckUnknown"] = false;
        photo.Flags = flags.ToJsonString();
        photo.FaceDetected = true;
        return true;
    }
}
