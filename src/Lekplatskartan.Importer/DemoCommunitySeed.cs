using System.Text.Json;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Lekplatskartan.Importer;

internal static class DemoCommunitySeed
{
    internal static async Task Seed(AppDbContext db)
    {
        await db.Database.MigrateAsync();
        var user = await db.Users.Where(u => u.NormalizedEmail == "DEMO1@EXAMPLE.TEST").Select(u => u.Id).SingleOrDefaultAsync();
        if (user == Guid.Empty)
        {
            await DemoSeed.Seed(db, 2);
            user = await db.Users.Where(u => u.NormalizedEmail == "DEMO1@EXAMPLE.TEST").Select(u => u.Id).SingleAsync();
        }

        var place = await db.Places.AsNoTracking().Where(p => p.Status == PlaceStatus.Active && p.Source != PlaceSource.User)
            .OrderByDescending(p => p.Name == "Ravinen").ThenBy(p => p.Slug).FirstOrDefaultAsync()
            ?? throw new InvalidOperationException("Importera platser innan du skapar exempel för moderatorkön.");
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(610006, 2)");
        var now = DateTimeOffset.UtcNow;
        var examples = new[]
        {
            (Guid.Parse("d0660000-0000-4000-8000-000000000001"), "Lekplats vid Ängsstigen", PlaceKind.Playground,
                "En liten lekplats med sandlåda och gungor.", 0.003),
            (Guid.Parse("d0660000-0000-4000-8000-000000000002"), "Vattenlek vid Björkängen", PlaceKind.SplashPad,
                "En grund plaskdamm vid gångvägen.", 0.006)
        };
        foreach (var (id, name, kind, description, offset) in examples)
        {
            if (await db.Places.AnyAsync(p => p.Id == id)) continue;

            var point = new Point(place.Location.X + offset, place.Location.Y - offset) { SRID = 4326 };
            var municipality = await db.Municipalities.Where(m => m.Geometry.Covers(point)).OrderBy(m => m.Code)
                .Select(m => m.Code).FirstOrDefaultAsync();
            db.Places.Add(new Place
            {
                Id = id,
                Slug = "plats-" + id.ToString("N"),
                Name = name,
                Kind = kind,
                Location = point,
                MunicipalityCode = municipality ?? "",
                Status = PlaceStatus.Pending,
                Source = PlaceSource.User,
                SourceLicense = "user-contrib",
                SourceAttribution = "Lekplatskartans användare",
                CreatedBy = user,
                CreatedAt = now,
                UpdatedAt = now
            });
            db.PlaceSubmissions.Add(new PlaceSubmission
            {
                PlaceId = id,
                UserId = user,
                CreatedAt = now,
                Payload = JsonSerializer.Serialize(new
                {
                    name,
                    kind = JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString()),
                    lat = point.Y,
                    lon = point.X,
                    description
                })
            });
        }

        var suggestion = Guid.Parse("d0660000-0000-4000-8000-000000000003");
        if (!await db.EditSuggestions.AnyAsync(s => s.Id == suggestion))
        {
            db.EditSuggestions.Add(new EditSuggestion
            {
                Id = suggestion,
                PlaceId = place.Id,
                UserId = user,
                Kind = "other",
                MatchKey = suggestion.ToString("N"),
                Payload = """{"text":"Lägg till uppgift om var entrén till lekplatsen finns."}""",
                CreatedAt = now
            });
        }
        var report = Guid.Parse("d0660000-0000-4000-8000-000000000004");
        if (!await db.Reports.AnyAsync(r => r.Id == report))
        {
            db.Reports.Add(new ContentReport
            {
                Id = report,
                TargetType = "place",
                TargetId = place.Id,
                ReporterId = user,
                Reason = "felaktig_info",
                Text = "Kontrollera uppgiften om var ingången ligger.",
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        Console.WriteLine("Exempel för moderatorkön finns i databasen.");
    }
}
