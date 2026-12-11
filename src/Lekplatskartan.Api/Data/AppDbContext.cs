using System.Text.Json;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Lekplatskartan.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Place> Places => Set<Place>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("postgis");

        var place = modelBuilder.Entity<Place>();
        place.ToTable("places");
        place.HasKey(p => p.Id);
        place.Property(p => p.Kind).HasConversion(CreateEnumConverter<PlaceKind>());
        place.Property(p => p.Status).HasConversion(CreateEnumConverter<PlaceStatus>());
        place.Property(p => p.Source).HasConversion(CreateEnumConverter<PlaceSource>());
        place.Property(p => p.Location).HasColumnType("geography(Point,4326)");
        place.Property(p => p.Area).HasColumnType("geometry(Polygon,4326)");

        foreach (var property in place.Metadata.GetProperties())
        {
            property.SetColumnName(JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name));
        }

        place.HasOne<Place>().WithMany().HasForeignKey(p => p.MergedIntoId).OnDelete(DeleteBehavior.Restrict);
        place.HasIndex(p => p.Location).HasMethod("gist");
        place.HasIndex(p => p.Slug).IsUnique();
        place.HasIndex(p => new { p.Source, p.SourceRef }).IsUnique().HasFilter("source_ref IS NOT NULL");
    }

    private static ValueConverter<T, string> CreateEnumConverter<T>() where T : struct, Enum =>
        new(
            value => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()),
            value => Enum.Parse<T>(value.Replace("_", ""), true));
}
