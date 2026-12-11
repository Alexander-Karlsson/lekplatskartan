using System.Text.Json.Nodes;
using Lekplatskartan.Api.Data;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace Lekplatskartan.Api.Photos;

public sealed class PhotoModeration(IBlobStorage storage, PhotoCleanup cleanup, IFaceDetector detector)
{
    internal static async Task<Photo?> Lock(AppDbContext db, Guid id, CancellationToken ct) =>
        (await db.Photos.FromSqlInterpolated($"""
            SELECT * FROM photos WHERE id = {id} FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault();

    internal async Task<bool> Apply(Photo photo, string action, string reason, CancellationToken ct)
    {
        if (photo.ProcessedAt is null || photo.Status is "rejected" or "processing")
        {
            return false;
        }
        switch (action)
        {
            case "approve" or "restore" when photo.Blurhash is not null:
                if (photo.Status != "approved") await PhotoProcessor.Publish(photo, storage, ct);
                photo.Status = "approved";
                return true;
            case "reject":
                cleanup.QueueVariants(photo, includePrivate: true);
                photo.Status = "rejected";
                photo.RejectionReason = reason;
                return true;
            case "hide" when photo.Status is "approved" or "hidden":
                if (photo.Status == "approved")
                {
                    cleanup.QueueVariants(photo, includePrivate: false);
                    photo.Publication = Guid.NewGuid();
                }
                photo.Status = "hidden";
                return true;
            case "blur" when photo.Status is "pending" or "hidden" && photo.Blurhash is not null:
                return await Blur(photo, ct);
            default:
                return false;
        }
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
