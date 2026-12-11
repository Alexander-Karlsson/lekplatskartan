using System.Text.Json;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Lekplatskartan.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Place> Places => Set<Place>();

    public DbSet<PlaceSourceFact> PlaceSourceFacts => Set<PlaceSourceFact>();
    public DbSet<Municipality> Municipalities => Set<Municipality>();
    public DbSet<ImportRun> ImportRuns => Set<ImportRun>();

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

        place.HasOne<Place>().WithMany().HasForeignKey(p => p.MergedIntoId).OnDelete(DeleteBehavior.Restrict);
        place.HasIndex(p => p.Location).HasMethod("gist");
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
        municipality.HasIndex(m => m.Geometry).HasMethod("gist");
        modelBuilder.Entity<ImportRun>().ToTable("import_runs");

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
