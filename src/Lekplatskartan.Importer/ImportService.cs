using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Importer;

public sealed partial class ImportService(AppDbContext db)
{
    public const string OsmAttribution = "© OpenStreetMap contributors";
    public const string OsmLicense = "ODbL";
    public const int MergeDistanceMeters = 40;

    public async Task<ImportRun> ImportOsm(string path, IReadOnlySet<string> scope, bool dryRun = false)
    {
        var run = await NewRun("osm", scope.Count == 0 ? "*" : string.Join(',', scope.Order()), path);
        var snapshot = OsmReader.Read(path, scope);
        run.Skipped = snapshot.Skipped;

        if (dryRun)
        {
            run.Notes = $"Provkörning: {snapshot.Places.Count} platser, {snapshot.Municipalities.Count} kommungränser.";
            run.FinishedAt = DateTimeOffset.UtcNow;
            return run;
        }

        await db.Database.MigrateAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await LockImports();
        var existingBoundaries = await db.Municipalities.ToDictionaryAsync(m => m.Code);
        foreach (var municipality in snapshot.Municipalities)
        {
            if (existingBoundaries.TryGetValue(municipality.Code, out var existing))
            {
                if (existing.Name == municipality.Name && existing.SourceRef == municipality.SourceRef &&
                    existing.Geometry.EqualsExact(municipality.Geometry))
                {
                    continue;
                }

                existing.Name = municipality.Name;
                existing.SourceRef = municipality.SourceRef;
                existing.Geometry = municipality.Geometry;
                existing.ImportedAt = run.StartedAt;
            }
            else
            {
                municipality.ImportedAt = run.StartedAt;
                db.Municipalities.Add(municipality);
            }
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var slugOwners = await SlugOwners();
        var names = snapshot.Municipalities.ToDictionary(m => m.Code, m => m.Name);
        foreach (var batch in snapshot.Places.OrderBy(p => p.SourceRef, StringComparer.Ordinal).Chunk(500))
        {
            var references = batch.Select(p => p.SourceRef).ToArray();
            var existing = await db.Places.Where(p => p.Source == PlaceSource.Osm && references.Contains(p.SourceRef))
                .Include(p => p.Facts.Where(fact => fact.Source == "osm"))
                .ToDictionaryAsync(place => place.SourceRef!);
            foreach (var candidate in batch)
            {
                Upsert(candidate, existing.GetValueOrDefault(candidate.SourceRef), PlaceSource.Osm, "osm",
                    OsmLicense, OsmAttribution, names.GetValueOrDefault(candidate.MunicipalityCode), slugOwners, run);
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        var seen = snapshot.Places.Select(place => place.SourceRef).ToArray();
        var codes = scope.ToArray();
        run.Hidden = await db.Places
            .Where(p => p.Source == PlaceSource.Osm && p.Status == PlaceStatus.Active &&
                (codes.Length == 0 || codes.Contains(p.MunicipalityCode)) && !seen.Contains(p.SourceRef))
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.Status, PlaceStatus.Hidden)
                .SetProperty(p => p.UpdatedAt, run.StartedAt));
        await Finish(run);
        await transaction.CommitAsync();
        return run;
    }

    public async Task<ImportRun> ImportMunicipal(string path, string key, string license, string attribution,
        string code = "", Action<string>? reportSkip = null)
    {
        if (!SourceKey().IsMatch(key) || key == "osm" || license is not ("CC0" or "CC-BY-4.0") ||
            string.IsNullOrWhiteSpace(attribution) || (code.Length > 0 && !IsMunicipalityCode(code)))
        {
            throw new ArgumentException("Ogiltig källnyckel, licens, attribution eller kommunkod.");
        }

        var run = await NewRun(key, code.Length == 0 ? "*" : code, path);
        await db.Database.MigrateAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await LockImports();
        var slugOwners = await SlugOwners();
        var boundaries = await db.Municipalities.AsNoTracking().ToListAsync();
        var index = new MunicipalityIndex(boundaries);
        var names = boundaries.ToDictionary(m => m.Code, m => m.Name);
        using var file = File.OpenText(path);
        var seen = new List<string>();
        foreach (var batch in MunicipalCsv.Read(file, key, code).Chunk(500))
        {
            foreach (var (row, error) in batch)
            {
                if (row is null)
                {
                    run.Skipped++;
                    reportSkip?.Invoke(error!);
                    continue;
                }

                var candidate = code.Length == 0 ? row with { MunicipalityCode = index.Find(row.Location) } : row;
                seen.Add(candidate.SourceRef);
                var existing = await db.Places.Include(p => p.Facts.Where(f => f.Source == key))
                    .SingleOrDefaultAsync(p => p.Source == PlaceSource.Municipal && p.SourceRef == candidate.SourceRef);
                var location = candidate.Location;
                var match = await db.Places.AsNoTracking()
                    .Where(p => p.Source == PlaceSource.Osm && p.Status == PlaceStatus.Active &&
                        p.Kind == candidate.Kind && p.Location.IsWithinDistance(location, MergeDistanceMeters))
                    .OrderBy(p => p.Location.Distance(location)).ThenBy(p => p.Id)
                    .Select(p => (Guid?)p.Id).FirstOrDefaultAsync();

                var oldFacts = await db.PlaceSourceFacts.Where(f => f.Source == key && f.SourceRef == candidate.SourceRef)
                    .ToListAsync();
                var target = match ?? existing?.Id;
                db.PlaceSourceFacts.RemoveRange(oldFacts.Where(f => f.PlaceId != target));

                if (match is { } osmId)
                {
                    if (existing is { Status: PlaceStatus.Active })
                    {
                        existing.Status = PlaceStatus.Hidden;
                        existing.UpdatedAt = run.StartedAt;
                        run.Hidden++;
                    }

                    SyncFacts(osmId, candidate, oldFacts.Where(f => f.PlaceId == osmId), key, license, attribution, run.StartedAt);
                    run.Merged++;
                }
                else
                {
                    Upsert(candidate, existing, PlaceSource.Municipal, key, license, attribution,
                        names.GetValueOrDefault(candidate.MunicipalityCode), slugOwners, run);
                }
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        // A malformed row may represent a previously imported place. Reconcile absences only
        // after a clean snapshot, so a bad coordinate cannot hide an otherwise valid place.
        if (run.Skipped == 0)
        {
            run.Hidden += await db.Places.Where(p => p.Source == PlaceSource.Municipal &&
                    p.SourceRef!.StartsWith(key + ":") && p.Status == PlaceStatus.Active &&
                    (code == "" || p.MunicipalityCode == code) && !seen.Contains(p.SourceRef))
                .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.Status, PlaceStatus.Hidden)
                    .SetProperty(p => p.UpdatedAt, run.StartedAt));
            await db.PlaceSourceFacts.Where(f => f.Source == key && !seen.Contains(f.SourceRef) &&
                db.Places.Any(p => p.Id == f.PlaceId && p.Source == PlaceSource.Osm &&
                    (code == "" || p.MunicipalityCode == code))).ExecuteDeleteAsync();
        }

        await Finish(run);
        await transaction.CommitAsync();
        return run;
    }

    public async Task ExportOdbl(Stream output)
    {
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        writer.WriteString("type", "FeatureCollection");
        writer.WriteString("license", OsmLicense);
        writer.WriteString("licenseUrl", "https://opendatacommons.org/licenses/odbl/1-0/");
        writer.WriteString("attribution", OsmAttribution);
        writer.WriteStartArray("features");
        var places = db.Places.AsNoTracking().Where(p => p.Source == PlaceSource.Osm &&
            (p.Status == PlaceStatus.Active || p.Status == PlaceStatus.Closed || p.Status == PlaceStatus.Merged ||
             p.Status == PlaceStatus.TemporarilyHidden || p.ModerationHidden))
            .Include(p => p.Facts.Where(f => f.Source == "osm")).OrderBy(p => p.Id).AsAsyncEnumerable();
        await foreach (var place in places)
        {
            var sourceLocation = place.ImportedLocation ?? place.Location;
            JsonSerializer.Serialize(writer, new
            {
                type = "Feature",
                id = place.SourceRef,
                geometry = new { type = "Point", coordinates = new[] { sourceLocation.X, sourceLocation.Y } },
                properties = new
                {
                    place.Slug,
                    name = place.ImportedName ?? place.Name,
                    kind = JsonNamingPolicy.SnakeCaseLower.ConvertName(place.Kind.ToString()),
                    municipalityCode = place.MunicipalityCode,
                    sourceRef = place.SourceRef,
                    importedAt = place.SourceImportedAt,
                    facts = place.Facts.ToDictionary(f => f.Key, f => f.Value),
                    area = place.Area is { } polygon ? Enumerable.Range(-1, polygon.NumInteriorRings)
                        .Select(i => (i < 0 ? polygon.ExteriorRing : polygon.GetInteriorRingN(i)).Coordinates
                            .Select(point => new[] { point.X, point.Y })) : null
                }
            }, JsonSerializerOptions.Web);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        await writer.FlushAsync();
    }

    private void Upsert(ImportPlace candidate, Place? place, PlaceSource source, string key, string license,
        string attribution, string? municipality, Dictionary<string, Guid> slugOwners, ImportRun run)
    {
        var inserted = place is null;
        place ??= new Place
        {
            Id = Guid.NewGuid(),
            Slug = "",
            Name = candidate.Name,
            Location = candidate.Location,
            MunicipalityCode = candidate.MunicipalityCode,
            Source = source,
            SourceRef = candidate.SourceRef,
            SourceLicense = license,
            SourceAttribution = attribution,
            CreatedAt = run.StartedAt
        };
        var sourceName = place.ImportedName ?? place.Name;
        var sourceLocation = place.ImportedLocation ?? place.Location;
        var slug = sourceName != candidate.Name || place.MunicipalityCode != candidate.MunicipalityCode ||
            place.Slug.Length == 0
            ? UniqueSlug(candidate.Name, municipality, candidate.SourceRef, value =>
                slugOwners.TryGetValue(value, out var owner) && owner != place.Id)
            : place.Slug;

        var sourceHidden = place.Status == PlaceStatus.Hidden && !place.ModerationHidden;
        var changed = inserted || sourceHidden || sourceName != candidate.Name ||
            place.Kind != candidate.Kind || !sourceLocation.EqualsExact(candidate.Location) ||
            !(place.Area?.EqualsExact(candidate.Area) ?? candidate.Area is null) ||
            place.MunicipalityCode != candidate.MunicipalityCode || place.SourceLicense != license ||
            place.SourceAttribution != attribution;

        if (inserted)
        {
            db.Places.Add(place);
        }

        var factsChanged = SyncFacts(place.Id, candidate, place.Facts, key, license, attribution, run.StartedAt);
        if (!changed && !factsChanged)
        {
            run.Unchanged++;
            return;
        }

        slugOwners[slug] = place.Id;
        place.Slug = slug;
        if (place.ImportedName is null) place.Name = candidate.Name;
        else place.ImportedName = candidate.Name;
        place.Kind = candidate.Kind;
        if (place.ImportedLocation is null) place.Location = candidate.Location;
        else place.ImportedLocation = candidate.Location;
        place.Area = candidate.Area;
        place.MunicipalityCode = candidate.MunicipalityCode;
        if (sourceHidden) place.Status = PlaceStatus.Active;
        place.SourceLicense = license;
        place.SourceAttribution = attribution;
        place.SourceImportedAt = run.StartedAt;
        place.UpdatedAt = run.StartedAt;
        if (inserted)
        {
            run.Inserted++;
        }
        else
        {
            run.Updated++;
        }
    }

    private bool SyncFacts(Guid placeId, ImportPlace candidate, IEnumerable<PlaceSourceFact> existing,
        string source, string license, string attribution, DateTimeOffset importedAt)
    {
        var byKey = existing.Where(f => f.Source == source && f.SourceRef == candidate.SourceRef)
            .ToDictionary(f => f.Key);
        var changed = false;
        foreach (var (key, value) in candidate.Facts)
        {
            if (!byKey.Remove(key, out var fact))
            {
                db.PlaceSourceFacts.Add(new PlaceSourceFact
                {
                    PlaceId = placeId,
                    Key = key,
                    Value = value,
                    Source = source,
                    SourceRef = candidate.SourceRef,
                    License = license,
                    Attribution = attribution,
                    ImportedAt = importedAt
                });
                changed = true;
            }
            else if (fact.Value != value || fact.License != license || fact.Attribution != attribution)
            {
                fact.Value = value;
                fact.License = license;
                fact.Attribution = attribution;
                fact.ImportedAt = importedAt;
                changed = true;
            }
        }

        db.PlaceSourceFacts.RemoveRange(byKey.Values);
        return changed || byKey.Count > 0;
    }

    private Task LockImports() => db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(14871488)");

    private async Task<Dictionary<string, Guid>> SlugOwners() => await db.Places.AsNoTracking()
        .Select(p => new { p.Slug, p.Id }).ToDictionaryAsync(p => p.Slug, p => p.Id);

    private async Task Finish(ImportRun run)
    {
        run.FinishedAt = DateTimeOffset.UtcNow;
        db.ImportRuns.Add(run);
        await db.SaveChangesAsync();
    }

    private static async Task<ImportRun> NewRun(string source, string scope, string path)
    {
        var started = DateTimeOffset.UtcNow;
        await using var stream = File.OpenRead(path);
        return new ImportRun
        {
            Source = source,
            StartedAt = started,
            Scope = scope,
            Checksum = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream))
        };
    }

    public static bool IsMunicipalityCode(string value) => value.Length == 4 && value.All(char.IsAsciiDigit);

    public static string Slugify(string value)
    {
        var ascii = new string(value.Normalize(NormalizationForm.FormD).ToLowerInvariant()
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        var slug = NonSlugCharacters().Replace(ascii, "-").Trim('-');
        return slug.Length == 0 ? "lekplats" : slug;
    }

    public static string UniqueSlug(string name, string? municipality, string reference, Func<string, bool> exists)
    {
        var slug = municipality is null ? Slugify(name) : $"{Slugify(name)}-{Slugify(municipality)}";
        if (!exists(slug))
        {
            return slug;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(reference)));
        var hashed = $"{slug}-{hash[..8]}";
        var unique = hashed;
        for (var index = 2; exists(unique); index++)
        {
            unique = FormattableString.Invariant($"{hashed}-{index}");
        }
        return unique;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugCharacters();

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]*$")]
    private static partial Regex SourceKey();
}
