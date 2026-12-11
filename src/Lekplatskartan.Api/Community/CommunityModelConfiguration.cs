using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Community;

internal static class CommunityModelConfiguration
{
    public static void ConfigureCommunity(this ModelBuilder builder)
    {
        var tag = builder.Entity<Tag>();
        tag.ToTable("tags");
        tag.HasKey(t => t.Key);
        tag.HasData(TagTaxonomy.All);

        var vote = builder.Entity<TagVote>();
        vote.ToTable("tag_votes", table => table.HasCheckConstraint("ck_tag_votes_value", "value IN ('yes', 'no', 'unknown')"));
        vote.HasIndex(v => new { v.PlaceId, v.TagKey, v.UserId }).IsUnique();
        vote.HasOne<Place>().WithMany().HasForeignKey(v => v.PlaceId).OnDelete(DeleteBehavior.Cascade);
        vote.HasOne<Tag>().WithMany().HasForeignKey(v => v.TagKey).OnDelete(DeleteBehavior.Restrict);
        vote.HasOne<AppUser>().WithMany().HasForeignKey(v => v.UserId).OnDelete(DeleteBehavior.Cascade);

        var review = builder.Entity<Review>();
        review.ToTable("reviews", table =>
        {
            table.HasCheckConstraint("ck_reviews_rating", "rating BETWEEN 1 AND 5");
            table.HasCheckConstraint("ck_reviews_child_age_group", "child_age_group IN ('0_2', '2_4', '5_plus', 'mixed')");
            table.HasCheckConstraint("ck_reviews_status", "status IN ('published', 'hidden', 'temporarily_hidden')");
        });
        review.Property(r => r.Text).HasMaxLength(2000);
        review.HasIndex(r => new { r.PlaceId, r.UserId }).IsUnique();
        review.HasIndex(r => new { r.PlaceId, r.CreatedAt, r.Id }).IsDescending(false, true, true)
            .HasFilter("status = 'published'");
        review.HasOne<Place>().WithMany().HasForeignKey(r => r.PlaceId).OnDelete(DeleteBehavior.Cascade);
        review.HasOne(r => r.User).WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);

        var aggregate = builder.Entity<PlaceAggregate>();
        aggregate.ToTable("place_aggregates");
        aggregate.HasKey(a => a.PlaceId);
        aggregate.Property(a => a.RatingAvg).HasPrecision(4, 3);
        aggregate.Property(a => a.TagConsensus).HasColumnType("jsonb");
        aggregate.HasIndex(a => a.RatingAvg).HasFilter("rating_count > 0");
        aggregate.HasOne<Place>().WithOne().HasForeignKey<PlaceAggregate>(a => a.PlaceId).OnDelete(DeleteBehavior.Cascade);
    }
}
