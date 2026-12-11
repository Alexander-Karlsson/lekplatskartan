using System.Text.Json.Nodes;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Community;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Photos;

public interface IPhotoProcessor
{
    Task<bool> ProcessNext(CancellationToken ct);
    Task<bool> ProcessPhoto(Guid id, CancellationToken ct);
}

public sealed class PhotoProcessor(
    AppDbContext db, IBlobStorage storage, PhotoImages images, IFaceDetector detector, PhotoOptions options,
    PhotoCleanup cleanup, CommunityTrust trust, TimeProvider clock, ILogger<PhotoProcessor> logger) : IPhotoProcessor
{
    private const string MissingOriginalReason = "Originalfilen saknas eller har gått ut.";

    public Task<bool> ProcessNext(CancellationToken ct) => ProcessQueued(null, ct);

    public Task<bool> ProcessPhoto(Guid id, CancellationToken ct) => ProcessQueued(id, ct);

    private async Task<bool> ProcessQueued(Guid? id, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var batch = await db.Photos.FromSqlInterpolated($"""
            SELECT * FROM photos
            WHERE status = 'pending' AND processed_at IS NULL AND (retry_at IS NULL OR retry_at <= {now})
                AND ({id}::uuid IS NULL OR id = {id})
            ORDER BY created_at, id LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        if (batch.Count == 0)
        {
            return false;
        }
        var photo = batch[0];
        photo.Attempts++;
        photo.Status = "processing";
        await db.SaveChangesAsync(ct);

        try
        {
            await Process(photo, ct);
            photo.ProcessedAt = clock.GetUtcNow();
            photo.LastError = null;
        }
        catch (InvalidPhotoException error)
        {
            Reject(photo, error.Message);
        }
        catch (MissingOriginalException)
        {
            logger.LogWarning("Original missing for photo {PhotoId}, attempt {Attempt}.", photo.Id, photo.Attempts);
            RetryOrReject(photo, "OriginalMissing", MissingOriginalReason);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            logger.LogError(error, "Photo job failed for {PhotoId}, attempt {Attempt}.", photo.Id, photo.Attempts);
            RetryOrReject(photo, error.GetType().Name, "Bilden kunde inte bearbetas.");
        }

        if (photo.ProcessedAt is not null)
        {
            cleanup.QueueOriginal(photo.UploadKey, photo.StorageKey);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await cleanup.Drain(photo.StorageKey, ct);
        return true;
    }

    private async Task Process(Photo photo, CancellationToken ct)
    {
        var originalKey = PhotoMedia.OriginalKey(photo.UploadKey);
        var metadata = await storage.Stat(false, originalKey, ct);
        if (metadata is null)
        {
            throw MissingOriginal(photo);
        }
        if (photo.Size <= 0 || photo.Size > options.MaxBytes || metadata.Size != photo.Size ||
            (metadata.ContentType is not null && metadata.ContentType != photo.ContentType))
        {
            throw new InvalidPhotoException("Filens storlek eller typ stämmer inte med uppladdningen.");
        }
        await using var source = await storage.Read(false, originalKey, ct)
            ?? throw MissingOriginal(photo);
        using var bytes = await PhotoImages.ReadBounded(source, metadata.Size, ct);
        using var bitmap = images.Decode(bytes, photo.ContentType, metadata.Size);
        var faces = detector.Detect(bitmap);
        photo.FaceDetected = faces is null ? null : faces.Count > 0;
        var blurred = options.FacePolicy == "Blur" && photo.FaceDetected is true;
        if (blurred)
        {
            PhotoImages.Blur(bitmap, faces!);
        }
        var flags = JsonNode.Parse(photo.Flags)!.AsObject();
        flags["faceCheckUnknown"] = faces is null;
        flags["blurred"] = blurred;
        photo.Flags = flags.ToJsonString();
        await PhotoImages.WriteVariants(storage, photo, bitmap, ct);
        var approved = faces is not null && (faces.Count == 0 || blurred) &&
            await trust.Level(photo.UserId, ct) > 0;
        if (approved)
        {
            await Publish(photo, storage, ct);
        }
        photo.Status = approved ? "approved" : "pending";
    }

    private Exception MissingOriginal(Photo photo) =>
        photo.CreatedAt + TimeSpan.FromHours(options.RetentionHours) <= clock.GetUtcNow()
            ? new InvalidPhotoException(MissingOriginalReason)
            : new MissingOriginalException();

    private void RetryOrReject(Photo photo, string error, string rejectionReason)
    {
        photo.LastError = error;
        photo.Status = "pending";
        photo.RetryAt = clock.GetUtcNow().AddSeconds(photo.Attempts * 10);
        if (photo.Attempts >= 3)
        {
            Reject(photo, rejectionReason);
            cleanup.QueueVariants(photo, includePrivate: true);
        }
    }

    private void Reject(Photo photo, string reason)
    {
        photo.Status = "rejected";
        photo.ProcessedAt = clock.GetUtcNow();
        photo.RejectionReason = reason;
    }

    public static async Task Publish(Photo photo, IBlobStorage storage, CancellationToken ct)
    {
        foreach (var size in PhotoImages.Variants)
        {
            using var bytes = await PhotoImages.ReadVariant(storage, photo, size, ct);
            await storage.Write(true, PhotoMedia.PublicKey(photo, size), bytes, "image/webp", ct);
        }
    }
}

internal sealed class MissingOriginalException : Exception;

public sealed class PhotoCleanup(
    AppDbContext db, IBlobStorage storage, PhotoOptions options, TimeProvider clock, ILogger<PhotoCleanup> logger)
{
    internal static TimeSpan Interval(PhotoOptions options) =>
        TimeSpan.FromSeconds(Math.Min(60, options.RetentionHours * 3600 / 4));

    public void QueueOriginal(Guid uploadKey, Guid? photoKey = null) =>
        Queue(photoKey ?? uploadKey, PhotoMedia.OriginalKey(uploadKey), false);

    public void QueueVariants(Photo photo, bool includePrivate)
    {
        foreach (var size in PhotoImages.Variants)
        {
            Queue(photo.StorageKey, PhotoMedia.PublicKey(photo, size), true);
            if (includePrivate)
            {
                Queue(photo.StorageKey, PhotoMedia.ReviewKey(photo, size), false);
                Queue(photo.StorageKey, PhotoMedia.ReviewKey(photo, size, photo.ReviewRevision + 1), false);
            }
        }
    }

    public void QueueReview(Photo photo)
    {
        foreach (var size in PhotoImages.Variants)
        {
            Queue(photo.StorageKey, PhotoMedia.ReviewKey(photo, size), false);
        }
    }

    private void Queue(Guid key, string objectKey, bool isPublic) =>
        db.PhotoBlobDeletions.Add(new PhotoBlobDeletion { PhotoKey = key, ObjectKey = objectKey, Public = isPublic });

    public async Task DeleteAccountPhotos(Guid userId, CancellationToken ct)
    {
        var photos = await db.Photos.FromSqlInterpolated($"""
            SELECT * FROM photos WHERE user_id = {userId} ORDER BY id FOR UPDATE
            """).ToListAsync(ct);
        var uploads = await db.PhotoUploads.Where(u => u.UserId == userId).ToListAsync(ct);
        foreach (var upload in uploads)
        {
            QueueOriginal(upload.Key);
        }
        foreach (var photo in photos)
        {
            QueueOriginal(photo.UploadKey, photo.StorageKey);
            QueueVariants(photo, includePrivate: true);
        }
        db.Photos.RemoveRange(photos);
        db.PhotoUploads.RemoveRange(uploads);
        await db.SaveChangesAsync(ct);
    }

    public async Task Sweep(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        // Sweep one interval early so even files created just after a tick stay within retention.
        var interval = Interval(options);
        var cutoff = now - TimeSpan.FromHours(options.RetentionHours) + interval;
        await foreach (var item in storage.Originals(ct).WithCancellation(ct))
        {
            if (item.ModifiedAt <= cutoff ||
                (item.ModifiedAt <= now - interval && await IsAbandoned(item.Key, now, ct)))
            {
                await storage.Delete(false, item.Key, ct);
            }
        }
        await db.PhotoUploads.Where(u => u.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        await Drain(null, ct);
    }

    private async Task<bool> IsAbandoned(string objectKey, DateTimeOffset now, CancellationToken ct)
    {
        // A signed S3 URL can still be used until it expires, even after its owner or photo was deleted.
        return Guid.TryParseExact(Path.GetFileName(objectKey), "N", out var key) &&
            !await db.PhotoUploads.AnyAsync(u => u.Key == key && u.SubmittedAt == null && u.ExpiresAt > now, ct) &&
            !await db.Photos.AnyAsync(p => p.UploadKey == key && p.ProcessedAt == null, ct);
    }

    public async Task Drain(Guid? key, CancellationToken ct)
    {
        // Copies stay queued on storage failure or on a crash after the database transaction commits.
        while (true)
        {
            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var batch = await db.PhotoBlobDeletions.FromSqlInterpolated($"""
                SELECT * FROM photo_blob_deletions
                WHERE ({key}::uuid IS NULL OR photo_key = {key}) AND (retry_at IS NULL OR retry_at <= {now})
                ORDER BY id LIMIT 100 FOR UPDATE SKIP LOCKED
                """).ToListAsync(ct);
            foreach (var job in batch)
            {
                try
                {
                    await storage.Delete(job.Public, job.ObjectKey, ct);
                    db.PhotoBlobDeletions.Remove(job);
                }
                catch (Exception error) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(error, "Could not delete a photo blob. It will be retried.");
                    job.RetryAt = now.AddMinutes(1);
                }
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (batch.Count < 100)
            {
                return;
            }
        }
    }
}

internal sealed class PhotoProcessingJob(
    IServiceScopeFactory scopes, PhotoOptions options, ILogger<PhotoProcessingJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.PollSeconds));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                bool found;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    found = await scope.ServiceProvider.GetRequiredService<IPhotoProcessor>().ProcessNext(ct);
                }
                while (found && !ct.IsCancellationRequested);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogError(error, "Could not run photo queue.");
            }
        }
    }
}

internal sealed class PhotoCleanupJob(
    IServiceScopeFactory scopes, PhotoOptions options, ILogger<PhotoCleanupJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(PhotoCleanup.Interval(options));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<PhotoCleanup>().Sweep(ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogError(error, "Could not clean up photo storage.");
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }
}
