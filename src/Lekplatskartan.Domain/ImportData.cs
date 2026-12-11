using NetTopologySuite.Geometries;

namespace Lekplatskartan.Domain;

public sealed class PlaceSourceFact
{
    public Guid Id { get; set; }
    public Guid PlaceId { get; set; }
    public required string Key { get; set; }
    public required string Value { get; set; }
    public required string Source { get; set; }
    public required string SourceRef { get; set; }
    public required string License { get; set; }
    public required string Attribution { get; set; }
    public DateTimeOffset ImportedAt { get; set; }
}

public sealed class Municipality
{
    public string Slug { get; private set; } = null!;
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required MultiPolygon Geometry { get; set; }
    public required string SourceRef { get; set; }
    public DateTimeOffset ImportedAt { get; set; }
}

public sealed class ImportRun
{
    public Guid Id { get; set; }
    public required string Source { get; set; }
    public required string Scope { get; set; }
    public required string Checksum { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public int Inserted { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }
    public int Hidden { get; set; }
    public int Skipped { get; set; }
    public int Merged { get; set; }
}
