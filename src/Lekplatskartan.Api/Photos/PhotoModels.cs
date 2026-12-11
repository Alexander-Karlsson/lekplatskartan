using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Photos;

public sealed class Photo
{
    public Guid Id { get; set; }
    public Guid PlaceId { get; set; }
    public Guid UserId { get; set; }
    public Guid? ReviewId { get; set; }
    public Guid UploadKey { get; set; }
    public Guid StorageKey { get; set; }
    public int ReviewRevision { get; set; }
    public Guid Publication { get; set; } = Guid.NewGuid();
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string? Blurhash { get; set; }
    public string Status { get; set; } = "pending";
    public bool? FaceDetected { get; set; }
    public string Flags { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public Guid? ModeratedBy { get; set; }
    public DateTimeOffset? ModeratedAt { get; set; }
    public string? RejectionReason { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? RetryAt { get; set; }
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public Place Place { get; set; } = null!;
}

public sealed class PhotoUpload
{
    public Guid Key { get; set; }
    public Guid PlaceId { get; set; }
    public Guid UserId { get; set; }
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
}

public sealed class PhotoReport
{
    public Guid Id { get; set; }
    public Guid PhotoId { get; set; }
    public Guid? UserId { get; set; }
    public string Reason { get; set; } = "";
    public string? Text { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class PhotoBlobDeletion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PhotoKey { get; set; }
    public string ObjectKey { get; set; } = "";
    public bool Public { get; set; }
    public DateTimeOffset? RetryAt { get; set; }
}

internal static class PhotoModelConfiguration
{
    public static void ConfigurePhotos(this ModelBuilder builder)
    {
        var photo = builder.Entity<Photo>();
        photo.ToTable("photos", table => table.HasCheckConstraint("ck_photos_status",
            "status IN ('pending', 'processing', 'approved', 'rejected', 'hidden')"));
        photo.HasOne(p => p.Place).WithMany().HasForeignKey(p => p.PlaceId).OnDelete(DeleteBehavior.Restrict);
        photo.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        photo.HasOne<AppUser>().WithMany().HasForeignKey(p => p.ModeratedBy).OnDelete(DeleteBehavior.SetNull);
        photo.HasOne<Review>().WithMany().HasForeignKey(p => p.ReviewId).OnDelete(DeleteBehavior.SetNull);
        photo.Property(p => p.Flags).HasColumnType("jsonb");
        photo.HasIndex(p => p.StorageKey).IsUnique();
        photo.HasIndex(p => p.UploadKey).IsUnique();
        photo.HasIndex(p => new { p.PlaceId, p.Status, p.CreatedAt });
        photo.HasIndex(p => new { p.UserId, p.Status });
        photo.HasIndex(p => new { p.Status, p.CreatedAt }).HasFilter("processed_at IS NULL");

        var upload = builder.Entity<PhotoUpload>();
        upload.ToTable("photo_uploads");
        upload.HasKey(p => p.Key);
        upload.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        upload.HasOne<Place>().WithMany().HasForeignKey(p => p.PlaceId).OnDelete(DeleteBehavior.Cascade);
        upload.HasIndex(p => p.ExpiresAt);

        var report = builder.Entity<PhotoReport>();
        report.ToTable("photo_reports");
        report.HasOne<Photo>().WithMany().HasForeignKey(r => r.PhotoId).OnDelete(DeleteBehavior.Cascade);
        report.HasOne<AppUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.SetNull);

        var deletion = builder.Entity<PhotoBlobDeletion>();
        deletion.ToTable("photo_blob_deletions");
        deletion.HasIndex(d => d.PhotoKey);
    }
}

public sealed class PhotoOptions
{
    public long MaxBytes { get; set; } = 10 * 1024 * 1024;
    public long MaxPixels { get; set; } = 40_000_000;
    public int TrustedApprovals { get; set; } = 3;
    public string FacePolicy { get; set; } = "Review";
    public string? ModelPath { get; set; }
    public int UploadMinutes { get; set; } = 10;
    public double RetentionHours { get; set; } = 24;
    public double PollSeconds { get; set; } = 2;
}

public sealed class PhotoMedia
{
    private readonly string _baseUrl;

    public PhotoMedia(IConfiguration config)
    {
        _baseUrl = (config["Media:BaseUrl"] ?? "/media").TrimEnd('/');
        Origin = _baseUrl == "/media" ? null : HttpOrigin(_baseUrl);
    }

    public string? Origin { get; }
    public bool ServeLocally => Origin is null;

    internal static string HttpOrigin(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            (uri.Scheme == "http" && !uri.IsLoopback))
        {
            throw new InvalidOperationException("An HTTP loopback or HTTPS URL is required for photo storage.");
        }
        return uri.GetLeftPart(UriPartial.Authority);
    }

    public string Url(Photo photo, int variant) => $"{_baseUrl}/{PublicKey(photo, variant)}";
    public static string PublicKey(Photo photo, int variant) => $"{photo.StorageKey:N}/{photo.Publication:N}/{variant}.webp";
    public static string ReviewKey(Photo photo, int variant, int? revision = null) => $"review/{photo.StorageKey:N}/{revision ?? photo.ReviewRevision}/{variant}.webp";
    public static string OriginalKey(Guid key) => $"originals/{key:N}";
}
