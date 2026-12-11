using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Community;

public sealed class PlaceSubmission
{
    public Guid PlaceId { get; set; }
    public Guid UserId { get; set; }
    public string Payload { get; set; } = "{}";
    public string Status { get; set; } = "pending";
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? Reason { get; set; }
    public Place Place { get; set; } = null!;
}

public sealed class EditSuggestion
{
    public Guid Id { get; set; }
    public Guid PlaceId { get; set; }
    public Guid UserId { get; set; }
    public string Kind { get; set; } = "";
    public string Payload { get; set; } = "{}";
    public string MatchKey { get; set; } = "";
    public string? Comment { get; set; }
    public string Status { get; set; } = "pending";
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? Reason { get; set; }
    public Place Place { get; set; } = null!;
}

public sealed class ContentReport
{
    public Guid Id { get; set; }
    public string TargetType { get; set; } = "";
    public Guid TargetId { get; set; }
    public Guid? TargetOwnerId { get; set; }
    public Guid? ReporterId { get; set; }
    public string? ReporterEmail { get; set; }
    public string? ContentUrl { get; set; }
    public bool Declaration { get; set; }
    public string Reason { get; set; } = "";
    public string? Text { get; set; }
    public string Status { get; set; } = "open";
    public Guid? HandledBy { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    public string? StatementOfReasons { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ModerationAction
{
    public Guid Id { get; set; }
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string TargetType { get; set; } = "";
    public Guid TargetId { get; set; }
    public string Reason { get; set; } = "";
    public string Details { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Notification
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Link { get; set; } = "/rapportera";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

internal static class ModerationModels
{
    internal static void ConfigureModeration(this ModelBuilder builder)
    {
        var submission = builder.Entity<PlaceSubmission>();
        submission.ToTable("place_submissions").HasKey(s => s.PlaceId);
        submission.Property(s => s.Payload).HasColumnType("jsonb");
        submission.HasOne(s => s.Place).WithOne().HasForeignKey<PlaceSubmission>(s => s.PlaceId).OnDelete(DeleteBehavior.Cascade);
        submission.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        submission.HasOne<AppUser>().WithMany().HasForeignKey(s => s.ReviewedBy).OnDelete(DeleteBehavior.SetNull);
        submission.HasIndex(s => new { s.Status, s.CreatedAt });

        var suggestion = builder.Entity<EditSuggestion>();
        suggestion.ToTable("edit_suggestions");
        suggestion.Property(s => s.Payload).HasColumnType("jsonb");
        suggestion.HasOne(s => s.Place).WithMany().HasForeignKey(s => s.PlaceId).OnDelete(DeleteBehavior.Cascade);
        suggestion.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        suggestion.HasOne<AppUser>().WithMany().HasForeignKey(s => s.ReviewedBy).OnDelete(DeleteBehavior.SetNull);
        suggestion.HasIndex(s => new { s.PlaceId, s.Status, s.Kind, s.MatchKey });
        suggestion.HasIndex(s => new { s.Status, s.CreatedAt });

        var report = builder.Entity<ContentReport>();
        report.ToTable("reports");
        report.HasOne<AppUser>().WithMany().HasForeignKey(r => r.ReporterId).OnDelete(DeleteBehavior.SetNull);
        report.HasOne<AppUser>().WithMany().HasForeignKey(r => r.TargetOwnerId).OnDelete(DeleteBehavior.SetNull);
        report.HasOne<AppUser>().WithMany().HasForeignKey(r => r.HandledBy).OnDelete(DeleteBehavior.SetNull);
        report.HasIndex(r => new { r.TargetType, r.TargetId, r.ReporterId }).IsUnique().HasFilter("reporter_id IS NOT NULL");
        report.HasIndex(r => new { r.Status, r.TargetType, r.TargetId });

        var action = builder.Entity<ModerationAction>();
        action.ToTable("moderation_actions");
        action.Property(a => a.Details).HasColumnType("jsonb");
        action.HasOne<AppUser>().WithMany().HasForeignKey(a => a.ActorId).OnDelete(DeleteBehavior.SetNull);
        action.HasIndex(a => new { a.CreatedAt, a.Id });
        action.HasIndex(a => new { a.TargetType, a.TargetId, a.CreatedAt });

        var notification = builder.Entity<Notification>();
        notification.ToTable("notifications");
        notification.HasOne<AppUser>().WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
        notification.HasIndex(n => new { n.UserId, n.ReadAt, n.CreatedAt });
    }
}
