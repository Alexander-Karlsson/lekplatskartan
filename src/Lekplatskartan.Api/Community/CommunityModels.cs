using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Domain;

namespace Lekplatskartan.Api.Community;

public sealed record Tag(string Key, string LabelSv, string LabelEn, string Group, string ValueType, int SortOrder);

public sealed class TagVote
{
    public Guid Id { get; set; }
    public Guid PlaceId { get; set; }
    public required string TagKey { get; set; }
    public Guid UserId { get; set; }
    public required string Value { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class Review
{
    public Guid Id { get; set; }
    public Guid PlaceId { get; set; }
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public int Rating { get; set; }
    public required string Text { get; set; }
    public DateOnly? VisitedOn { get; set; }
    public string? ChildAgeGroup { get; set; }
    public string Status { get; set; } = "published";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EditedAt { get; set; }
}

public sealed class PlaceAggregate
{
    public Guid PlaceId { get; set; }
    public decimal? RatingAvg { get; set; }
    public int RatingCount { get; set; }
    public string TagConsensus { get; set; } = "{}";
    public DateTimeOffset? LastActivityAt { get; set; }
}

public sealed record Consensus(int Yes, int No, int Unknown, int Total, string Outcome)
{
    [System.Text.Json.Serialization.JsonPropertyName("consensus")]
    public string Outcome { get; init; } = Outcome;

    public static Consensus Calculate(int yes, int no, int unknown)
    {
        var answered = (long)yes + no;
        var total = yes + no + unknown;
        var outcome = total == 0 ? "none"
            : yes >= 2 && yes * 10L >= answered * 7 ? "yes"
            : no >= 2 && no * 10L >= answered * 7 ? "no"
            : "mixed";
        return new(yes, no, unknown, total, outcome);
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public int Answered => Yes + No;
}

public sealed record TagRow(string Key, string LabelSv, string Group, string? Osm, Consensus Users);

public static class TagTaxonomy
{
    private const string Facilities = "Faciliteter";
    private const string Age = "Ålder";
    private const string Equipment = "Utrustning";
    private const string Access = "Tillgänglighet";

    public static IReadOnlyList<Tag> All { get; } =
    [
        new("fenced", "Inhägnad", "Fenced", Facilities, "boolean", 1),
        new("toilet", "Toalett", "Toilet", Facilities, "boolean", 2),
        new("shade", "Skugga", "Shade", Facilities, "boolean", 3),
        new("cafe_nearby", "Café i närheten", "Café nearby", Facilities, "boolean", 4),
        new("age_0_2", "Ålder 0–2", "Age 0–2", Age, "boolean", 5),
        new("age_2_4", "Ålder 2–4", "Age 2–4", Age, "boolean", 6),
        new("age_5_plus", "Ålder 5+", "Age 5+", Age, "boolean", 7),
        new("accessible", "Tillgänglig", "Accessible", Access, "boolean", 8),
        new("swings", "Gungor", "Swings", Equipment, "boolean", 9),
        new("sandbox", "Sandlåda", "Sandbox", Equipment, "boolean", 10),
        new("splash_pad", "Vattenlek", "Splash pad", Equipment, "boolean", 11),
        new("slide", "Rutschkana", "Slide", Equipment, "boolean", 12),
        new("climbing", "Klätterställning", "Climbing frame", Equipment, "boolean", 13),
        new("benches", "Sittplatser", "Seating", Facilities, "boolean", 14),
        new("parking", "Parkering nära", "Parking nearby", Access, "boolean", 15),
        new("lit", "Belysning", "Lighting", Access, "boolean", 16)
    ];

    private static readonly HashSet<string> Keys = All.Select(tag => tag.Key).ToHashSet(StringComparer.Ordinal);

    public static bool Contains(string key) => Keys.Contains(key);

    // Inference uses explicit source facts, including equipment mapped on the playground itself.
    private static readonly Dictionary<string, (string[] Yes, string[] No)> OsmRules = new()
    {
        ["fenced"] = (["fenced=yes", "barrier=fence"], ["fenced=no"]),
        ["toilet"] = (["toilets=yes"], ["toilets=no"]),
        ["shade"] = (["shade=yes"], ["shade=no"]),
        ["accessible"] = (["wheelchair=yes"], ["wheelchair=no"]),
        ["swings"] = EquipmentRules("swing"),
        ["sandbox"] = EquipmentRules("sandpit"),
        ["splash_pad"] = EquipmentRules("splash_pad"),
        ["slide"] = EquipmentRules("slide"),
        ["climbing"] = EquipmentRules("climbingframe"),
        ["benches"] = (["bench=yes"], ["bench=no"]),
        ["lit"] = (["lit=yes"], ["lit=no"])
    };

    private static (string[], string[]) EquipmentRules(string key) =>
        (["playground=" + key, "playground:" + key + "=yes"], ["playground:" + key + "=no"]);

    public static (string[] Yes, string[] No) OsmFacts(string tag) => OsmRules.GetValueOrDefault(tag, ([], []));

    public static string? OsmValue(string tag, IReadOnlySet<string> facts)
    {
        var (yes, no) = OsmFacts(tag);
        return no.Any(facts.Contains) ? "no" : yes.Any(facts.Contains) ? "yes" : null;
    }

    public static HashSet<string> SourceFacts(IEnumerable<PlaceSourceFact> facts) =>
        facts.Where(fact => fact.Source == "osm").Select(fact => fact.Key + "=" + fact.Value).ToHashSet(StringComparer.Ordinal);
}
