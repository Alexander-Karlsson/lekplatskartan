using System.Text.Json;
using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Domain;
using Lekplatskartan.Api.Photos;
using Lekplatskartan.Api.Community;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Lekplatskartan.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Place> Places => Set<Place>();

    public DbSet<PlaceSourceFact> PlaceSourceFacts => Set<PlaceSourceFact>();
    public DbSet<Municipality> Municipalities => Set<Municipality>();
    public DbSet<ImportRun> ImportRuns => Set<ImportRun>();

    public DbSet<Favorite> Favorites => Set<Favorite>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<TagVote> TagVotes => Set<TagVote>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<PlaceAggregate> PlaceAggregates => Set<PlaceAggregate>();

    public DbSet<Photo> Photos => Set<Photo>();
    public DbSet<PhotoUpload> PhotoUploads => Set<PhotoUpload>();
    public DbSet<PlaceSubmission> PlaceSubmissions => Set<PlaceSubmission>();
    public DbSet<EditSuggestion> EditSuggestions => Set<EditSuggestion>();
    public DbSet<ContentReport> Reports => Set<ContentReport>();
    public DbSet<ModerationAction> ModerationActions => Set<ModerationAction>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<PhotoBlobDeletion> PhotoBlobDeletions => Set<PhotoBlobDeletion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<DataProtectionKey>().ToTable("data_protection_keys");

        var user = modelBuilder.Entity<AppUser>();
        user.ToTable("users");
        user.Property(u => u.DisplayName).HasMaxLength(80);
        user.HasIndex(u => u.NormalizedEmail).IsUnique();
        var role = modelBuilder.Entity<IdentityRole<Guid>>();
        role.ToTable("roles");
        role.HasData(
            new IdentityRole<Guid> { Id = Guid.Parse("10000000-0000-0000-0000-000000000001"), Name = AccountRoles.User, NormalizedName = "USER", ConcurrencyStamp = "e1ae873a-c326-47f4-8de6-ef6a1a2d0770" },
            new IdentityRole<Guid> { Id = Guid.Parse("10000000-0000-0000-0000-000000000002"), Name = AccountRoles.Moderator, NormalizedName = "MODERATOR", ConcurrencyStamp = "18e1685f-9994-4136-bb25-60f5433f8df6" },
            new IdentityRole<Guid> { Id = Guid.Parse("10000000-0000-0000-0000-000000000003"), Name = AccountRoles.Admin, NormalizedName = "ADMIN", ConcurrencyStamp = "32845e46-5b30-4429-b798-18fd85d12f29" });
        modelBuilder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        modelBuilder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        modelBuilder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        modelBuilder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        modelBuilder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");

        var favorite = modelBuilder.Entity<Favorite>();
        favorite.ToTable("favorites");
        favorite.HasKey(f => new { f.UserId, f.PlaceId });
        favorite.HasOne<AppUser>().WithMany().HasForeignKey(f => f.UserId).OnDelete(DeleteBehavior.Cascade);
        favorite.HasOne(f => f.Place).WithMany().HasForeignKey(f => f.PlaceId).OnDelete(DeleteBehavior.Cascade);

        modelBuilder.HasPostgresExtension("postgis");

        var place = modelBuilder.Entity<Place>();
        place.ToTable("places");
        place.HasKey(p => p.Id);
        place.Property(p => p.Kind).HasConversion(CreateEnumConverter<PlaceKind>());
        place.Property(p => p.Status).HasConversion(CreateEnumConverter<PlaceStatus>());
        place.Property(p => p.Source).HasConversion(CreateEnumConverter<PlaceSource>());
        place.Property(p => p.Location).HasColumnType("geography(Point,4326)");
        place.Property(p => p.ImportedLocation).HasColumnType("geography(Point,4326)");
        place.HasOne<AppUser>().WithMany().HasForeignKey(p => p.CreatedBy).OnDelete(DeleteBehavior.SetNull);
        place.Property(p => p.Area).HasColumnType("geometry(Polygon,4326)");

        place.HasOne<Place>().WithMany().HasForeignKey(p => p.MergedIntoId).OnDelete(DeleteBehavior.Restrict);
        place.HasIndex(p => p.Location).HasMethod("gist");
        place.HasIndex(p => new { p.MunicipalityCode, p.Status });
        place.HasIndex(p => p.Slug).IsUnique();
        place.HasIndex(p => new { p.Source, p.SourceRef }).IsUnique().HasFilter("source_ref IS NOT NULL");
        var fact = modelBuilder.Entity<PlaceSourceFact>();
        fact.ToTable("place_source_facts");
        fact.HasOne<Place>().WithMany(p => p.Facts).HasForeignKey(f => f.PlaceId).OnDelete(DeleteBehavior.Cascade);
        fact.HasIndex(f => f.PlaceId);
        fact.HasIndex(f => new { f.PlaceId, f.Source, f.SourceRef, f.Key }).IsUnique();
        fact.HasIndex(f => new { f.Source, f.SourceRef });

        var municipality = modelBuilder.Entity<Municipality>();
        municipality.ToTable("municipalities");
        municipality.HasKey(m => m.Code);
        municipality.Property(m => m.Code).HasColumnType("char(4)");
        municipality.Property(m => m.Geometry).HasColumnType("geometry(MultiPolygon,4326)");
        municipality.Property(m => m.Slug).HasComputedColumnSql("""
            CASE code
                WHEN '1487' THEN 'vanersborg'
                WHEN '1488' THEN 'trollhattan'
                ELSE COALESCE(NULLIF(trim(both '-' from regexp_replace(
                    translate(lower(regexp_replace(name, ' (kommun|stad)$', '', 'i')), 'åäöéü', 'aaoeu'),
                    '[^a-z0-9]+', '-', 'g')), ''), trim(code))
            END
            """, stored: true);
        municipality.HasIndex(m => m.Slug);
        municipality.HasIndex(m => m.Geometry).HasMethod("gist");
        modelBuilder.Entity<ImportRun>().ToTable("import_runs");

        modelBuilder.ConfigureCommunity();
        modelBuilder.ConfigurePhotos();
        modelBuilder.ConfigureModeration();

        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties()))
        {
            property.SetColumnName(JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name));
        }
    }

    private static ValueConverter<T, string> CreateEnumConverter<T>() where T : struct, Enum =>
        new(
            value => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()),
            value => Enum.Parse<T>(value.Replace("_", ""), true));
}
