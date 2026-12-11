using System.Security.Cryptography;
using System.Text.Json;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Endpoints;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Lekplatskartan.Api.Community;

internal sealed record PlaceInput(string? Name, string? Kind, double? Lat, double? Lon, string? Description,
    bool ConfirmNotDuplicate, Dictionary<string, string>? Tags);
internal sealed record SuggestionInput(string? Kind, JsonElement Payload, string? Comment);
internal sealed record Correction(string? Name = null, double? Lat = null, double? Lon = null,
    Guid? DuplicateOf = null, string? TagKey = null, string? Value = null, string? Text = null);

internal sealed class CommunityContributions(AppDbContext db, Aggregation aggregation, CommunityTrust trust, TimeProvider clock)
{
    internal static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    internal static bool Coordinates(double? lat, double? lon) => lat is >= -90 and <= 90 && lon is >= -180 and <= 180;
    internal static Point Point(double lat, double lon) => new(lon, lat) { SRID = 4326 };

    internal async Task<object[]> Duplicates(Point point, Guid user, CancellationToken ct)
    {
        const double radius = 40;
        var rows = await db.Places.AsNoTracking().Where(p => (p.Status == PlaceStatus.Active || p.Status == PlaceStatus.Pending) &&
                p.Location.IsWithinDistance(point, radius) && p.Location.Distance(point) < radius)
            .OrderBy(p => p.Location.Distance(point)).ThenBy(p => p.Id).Take(20)
            .Select(p => new
            {
                p.Id,
                p.Slug,
                p.Name,
                p.Status,
                p.CreatedBy,
                p.MunicipalityCode,
                Municipality = PlaceCatalog.MunicipalityRoutes(db).Where(m => m.Code == p.MunicipalityCode)
                    .Select(m => m.Slug).FirstOrDefault(),
                Distance = p.Location.Distance(point)
            }).ToListAsync(ct);
        return rows.Select(p => (object)new
        {
            id = p.Status == PlaceStatus.Active || p.CreatedBy == user ? (Guid?)p.Id : null,
            name = p.Status == PlaceStatus.Active || p.CreatedBy == user ? p.Name : "Plats som granskas",
            status = PlaceEndpoints.Wire(p.Status),
            distance = Math.Round(p.Distance, 1),
            url = p.Status == PlaceStatus.Active
                ? PlaceCatalog.PlacePath(PlaceCatalog.MunicipalitySlug(p.Municipality, p.MunicipalityCode), p.Slug)
                : p.CreatedBy == user ? "/mina-bidrag" : null
        }).ToArray();
    }

    internal async Task<IResult> Add(PlaceInput input, Guid user, CancellationToken ct)
    {
        var name = input.Name?.Trim();
        var kind = Enum.GetValues<PlaceKind>().FirstOrDefault(k => PlaceEndpoints.Wire(k) == input.Kind);
        if (name is not { Length: > 0 and <= 120 } || name.Any(char.IsControl) ||
            PlaceEndpoints.Wire(kind) != input.Kind || !Coordinates(input.Lat, input.Lon) ||
            input.Description is { Length: > 2000 } || input.Description?.Contains('\0') == true || input.Tags?.Any(t =>
                !TagTaxonomy.Contains(t.Key) || t.Value is not ("yes" or "no" or "unknown")) == true)
        {
            return Problem(400, "Ange ett namn, en platstyp och giltiga koordinater och kontrollera taggarna.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await aggregation.LockUser(user, false, ct)) return Results.Unauthorized();
        if (await trust.IsBanned(user, ct)) return CommunityTrust.Banned();

        // Serialize the proximity check with other community inserts, including overlapping searches.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(610006, 1)", ct);
        var point = Point(input.Lat!.Value, input.Lon!.Value);
        var duplicates = await Duplicates(point, user, ct);
        if (duplicates.Length > 0 && !input.ConfirmNotDuplicate)
        {
            return Results.Problem(statusCode: 409, title: "Det finns redan platser i närheten.",
                extensions: new Dictionary<string, object?> { ["duplicates"] = duplicates });
        }

        var municipality = await db.Municipalities.Where(m => m.Geometry.Covers(point))
            .OrderBy(m => m.Code).Select(m => m.Code).FirstOrDefaultAsync(ct);
        var level = await trust.Level(user, ct);
        var timestamp = clock.GetUtcNow();
        var id = Guid.NewGuid();
        var place = new Place
        {
            Id = id,
            Slug = "plats-" + id.ToString("N"),
            Name = name,
            Kind = kind,
            Location = point,
            Source = PlaceSource.User,
            SourceLicense = "user-contrib",
            SourceAttribution = "Lekplatskartans användare",
            MunicipalityCode = municipality ?? "",
            CreatedBy = user,
            CreatedAt = timestamp,
            UpdatedAt = timestamp,
            Status = level > 0 ? PlaceStatus.Active : PlaceStatus.Pending
        };
        db.Places.Add(place);
        db.PlaceSubmissions.Add(new PlaceSubmission
        {
            PlaceId = id,
            UserId = user,
            Status = level > 0 ? "post_moderation" : "pending",
            CreatedAt = timestamp,
            Payload = JsonSerializer.Serialize(new
            {
                name,
                kind = input.Kind,
                input.Lat,
                input.Lon,
                description = input.Description?.Trim(),
                tags = input.Tags
            }, Json)
        });
        if (level > 0)
        {
            await PublishTags(id, user, input.Tags, timestamp, ct);
            Audit(db, null, "auto_publish", "place", id, "Platsen publicerades för efterhandsgranskning.", timestamp);
        }
        await db.SaveChangesAsync(ct);
        if (level > 0 && input.Tags?.Count > 0) await aggregation.Refresh([id], timestamp, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/places/{id}", new { id, status = PlaceEndpoints.Wire(place.Status), duplicates });
    }

    internal async Task<IResult> Suggest(Guid id, Guid user, SuggestionInput input, CancellationToken ct)
    {
        if (input.Comment is { Length: > 2000 } || input.Comment?.Contains('\0') == true || !TryCorrection(input, out var correction))
            return Problem(400, "Kontrollera uppgifterna i ändringsförslaget.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await aggregation.LockUser(user, false, ct)) return Results.Unauthorized();
        if (await trust.IsBanned(user, ct)) return CommunityTrust.Banned();

        Guid[] ids = correction.DuplicateOf is Guid other ? [id, other] : [id];
        var places = await aggregation.LockPlaces(ids, ct, activeOnly: true);
        if (!places.Contains(id)) return Results.NotFound();
        if (correction.DuplicateOf is Guid duplicate && (duplicate == id || !places.Contains(duplicate)))
            return Problem(400, "Välj en annan aktiv plats.");

        var payload = JsonSerializer.Serialize(correction, Json);
        var matchKey = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(correction with
        {
            Name = correction.Name?.ToUpperInvariant(),
            Text = correction.Text?.ToUpperInvariant()
        }, Json)));
        var existing = await db.EditSuggestions.Where(s => s.PlaceId == id && s.Kind == input.Kind && s.MatchKey == matchKey &&
            s.Status == "pending").OrderBy(s => s.CreatedAt).ThenBy(s => s.Id).ToListAsync(ct);
        if (existing.Any(s => s.UserId == user))
            return Problem(409, "Du har redan lämnat samma ändringsförslag.");

        var now = clock.GetUtcNow();
        var suggestion = new EditSuggestion
        {
            Id = Guid.NewGuid(),
            PlaceId = id,
            UserId = user,
            Kind = input.Kind!,
            Payload = payload,
            MatchKey = matchKey,
            Comment = input.Comment?.Trim(),
            CreatedAt = now
        };
        db.EditSuggestions.Add(suggestion);

        if (await trust.Level(user, ct) > 0)
        {
            var trusted = 1;
            foreach (var otherUser in existing.Select(s => s.UserId).Distinct())
            {
                if (await trust.Level(otherUser, ct) > 0 && ++trusted == 3) break;
            }
            if (trusted >= 3)
            {
                var place = await db.Places.SingleAsync(p => p.Id == id, ct);
                const string reason = "Tre betrodda användare lämnade samma ändringsförslag.";
                await ApplyCorrection(place, suggestion, correction, now, ct);
                foreach (var item in existing.Append(suggestion))
                {
                    ReviewSuggestion(item, true, null, now, reason);
                    Audit(db, null, "auto_accept", "suggestion", item.Id, reason, now);
                }
            }
        }
        await db.SaveChangesAsync(ct);
        if (suggestion.Status == "accepted" && suggestion.Kind == "tag") await aggregation.Refresh([id], now, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/places/{id}/suggestions", new { suggestion.Id, suggestion.Status });
    }

    internal async Task ApplyCorrection(Place place, EditSuggestion suggestion, Correction correction, DateTimeOffset now,
        CancellationToken ct)
    {
        switch (suggestion.Kind)
        {
            case "name":
                if (place.Source != PlaceSource.User) place.ImportedName ??= place.Name;
                place.Name = correction.Name!;
                break;
            case "wrong_location":
                if (place.Source != PlaceSource.User) place.ImportedLocation ??= place.Location;
                place.Location = Point(correction.Lat!.Value, correction.Lon!.Value);
                break;
            case "closed":
                place.Status = PlaceStatus.Closed;
                break;
            case "duplicate":
                place.Status = PlaceStatus.Merged;
                place.MergedIntoId = correction.DuplicateOf;
                break;
            case "tag":
                await PublishTags(place.Id, suggestion.UserId, new Dictionary<string, string>
                {
                    [correction.TagKey!] = correction.Value!
                }, now, ct);
                break;
        }
        place.UpdatedAt = now;
    }

    internal static void ReviewSuggestion(EditSuggestion item, bool approve, Guid? actor, DateTimeOffset now, string reason)
    {
        item.Status = approve ? "accepted" : "rejected";
        item.ReviewedBy = actor;
        item.ReviewedAt = now;
        item.Reason = reason;
    }

    private async Task PublishTags(Guid id, Guid user, Dictionary<string, string>? tags, DateTimeOffset now, CancellationToken ct)
    {
        if (tags is null || tags.Count == 0) return;
        var votes = await db.TagVotes.Where(v => v.PlaceId == id && v.UserId == user).ToDictionaryAsync(v => v.TagKey, ct);
        foreach (var (key, value) in tags)
        {
            if (votes.TryGetValue(key, out var vote))
            {
                vote.Value = value;
                vote.UpdatedAt = now;
                continue;
            }
            db.TagVotes.Add(new TagVote
            {
                Id = Guid.NewGuid(),
                PlaceId = id,
                UserId = user,
                TagKey = key,
                Value = value,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
    }

    internal Task ApplySubmissionTags(PlaceSubmission submission, DateTimeOffset now, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(submission.Payload);
        var tags = payload.RootElement.TryGetProperty("tags", out var value)
            ? value.Deserialize<Dictionary<string, string>>(Json) : null;
        return PublishTags(submission.PlaceId, submission.UserId, tags, now, ct);
    }

    private static bool TryCorrection(SuggestionInput input, out Correction correction)
    {
        correction = new();
        if (input.Payload.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object)) return false;
        try
        {
            var data = input.Payload.ValueKind == JsonValueKind.Object ? input.Payload.Deserialize<Correction>(Json)! : new();
            switch (input.Kind)
            {
                case "name" when data.Name?.Trim() is { Length: > 0 and <= 120 } name && !name.Any(char.IsControl):
                    correction = new(Name: name.Normalize());
                    return true;
                case "wrong_location" when Coordinates(data.Lat, data.Lon):
                    correction = new(Lat: RoundCoordinate(data.Lat!.Value), Lon: RoundCoordinate(data.Lon!.Value));
                    return true;
                case "closed":
                    return true;
                case "duplicate" when data.DuplicateOf is not null:
                    correction = new(DuplicateOf: data.DuplicateOf);
                    return true;
                case "tag" when data.TagKey is { } key && TagTaxonomy.Contains(key) && data.Value is "yes" or "no" or "unknown":
                    correction = new(TagKey: key, Value: data.Value);
                    return true;
                case "other" when data.Text?.Trim() is { Length: > 0 and <= 2000 } details && !details.Contains('\0'):
                    correction = new(Text: details.Normalize());
                    return true;
                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static double RoundCoordinate(double value) => Math.Round(value, 5) + 0d;

    internal static void Audit(AppDbContext db, Guid? actor, string action, string type, Guid target,
        string reason, DateTimeOffset now, object? details = null) =>
        db.ModerationActions.Add(new ModerationAction
        {
            Id = Guid.NewGuid(),
            ActorId = actor,
            Action = action,
            TargetType = type,
            TargetId = target,
            Reason = reason,
            CreatedAt = now,
            Details = details is null ? "{}" : JsonSerializer.Serialize(details, Json)
        });

    internal static IResult Problem(int status, string message) => Results.Problem(statusCode: status, title: message);
}
