using NetTopologySuite.Geometries;

namespace Lekplatskartan.Domain;

public sealed class Place
{
    public Guid Id { get; set; }
    public ICollection<PlaceSourceFact> Facts { get; } = new List<PlaceSourceFact>();
    public required string Slug { get; set; }
    public required string Name { get; set; }
    public PlaceKind Kind { get; set; } = PlaceKind.Playground;
    public required Point Location { get; set; }
    public string? ImportedName { get; set; }
    public Point? ImportedLocation { get; set; }
    public bool ModerationHidden { get; set; }
    public Polygon? Area { get; set; }
    public required string MunicipalityCode { get; set; }
    public string? AddressText { get; set; }
    public PlaceStatus Status { get; set; } = PlaceStatus.Active;
    public Guid? MergedIntoId { get; set; }
    public required PlaceSource Source { get; set; }
    public string? SourceRef { get; set; }
    public required string SourceLicense { get; set; }
    public required string SourceAttribution { get; set; }
    public DateTimeOffset? SourceImportedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? GooglePlaceId { get; set; }
    public DateTimeOffset? GooglePlaceIdCheckedAt { get; set; }
}

public enum PlaceKind
{
    Playground,
    IndoorPlay,
    SplashPad,
    Activity
}

public enum PlaceStatus
{
    Active,
    Pending,
    Hidden,
    TemporarilyHidden,
    Closed,
    Merged
}

public enum PlaceSource
{
    Osm,
    Municipal,
    User
}
