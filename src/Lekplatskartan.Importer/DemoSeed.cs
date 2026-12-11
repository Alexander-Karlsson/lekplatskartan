using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Importer;

internal static class DemoSeed
{
    internal static async Task Seed(AppDbContext db, int userCount)
    {
        await db.Database.MigrateAsync();
        var places = await db.Places.Where(p => p.Status == PlaceStatus.Active &&
                (p.MunicipalityCode == "1487" || p.MunicipalityCode == "1488"))
            .OrderByDescending(p => p.Name == "Ravinen").ThenBy(p => p.Slug).Take(16).Select(p => p.Id).ToArrayAsync();
        if (places.Length == 0)
        {
            throw new InvalidOperationException("Importera pilotplatserna innan du kör seed-demo.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(14871488)");
        var now = DateTimeOffset.UtcNow;
        var activity = now.AddDays(-1);
        var random = new Random(14871488);
        var aggregation = new Aggregation(db);

        var users = Enumerable.Range(1, userCount).Select(i => CreateUser(i, now)).ToArray();
        var userIds = users.Select(user => user.Id).ToArray();
        var existingUsers = await db.Users.Where(u => userIds.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        db.Users.AddRange(users.Where(user => !existingUsers.Contains(user.Id)));
        await db.SaveChangesAsync();

        foreach (var userId in userIds)
        {
            await aggregation.LockUser(userId, false, default);
        }
        var locked = await aggregation.LockPlaces(places, default, activeOnly: true);
        var votes = await db.TagVotes.Where(v => places.Contains(v.PlaceId) && userIds.Contains(v.UserId))
            .Select(v => new { v.PlaceId, v.UserId, v.TagKey }).ToListAsync();
        var existingVotes = votes.Select(v => (v.PlaceId, v.UserId, v.TagKey)).ToHashSet();
        var reviews = await db.Reviews.Where(r => places.Contains(r.PlaceId) && userIds.Contains(r.UserId))
            .Select(r => new { r.PlaceId, r.UserId }).ToListAsync();
        var existingReviews = reviews.Select(r => (r.PlaceId, r.UserId)).ToHashSet();

        string[] labels = ["fenced", "toilet", "shade", "swings", "sandbox", "age_0_2", "benches"];
        string[] comments =
        [
            "Demorecension. Vi stannade kvar länge och barnen ville leka en stund till.",
            "Demorecension. Ett trevligt stopp på promenaden med tid för både lek och fika.",
            "Demorecension. Barnen hittade snabbt något att göra på egen hand.",
            "Demorecension. En lugn stund utomhus som passade hela familjen."
        ];
        string[] ages = ["0_2", "2_4", "5_plus", "mixed"];
        var ravinen = locked.Contains(places[0]) ? places[0] : Guid.Empty;
        foreach (var placeId in places.Where(locked.Contains))
        {
            var contributors = placeId == ravinen ? userCount : random.Next(2, Math.Max(2, userCount) + 1);
            foreach (var (userId, index) in userIds.Take(contributors).Select((id, index) => (id, index)))
            {
                var visited = activity.AddDays(-random.Next(30));
                var rating = random.Next(4, 6);
                if (!existingReviews.Contains((placeId, userId)))
                {
                    db.Reviews.Add(new Review
                    {
                        Id = Guid.NewGuid(),
                        PlaceId = placeId,
                        UserId = userId,
                        Rating = rating,
                        Text = comments[index % comments.Length],
                        ChildAgeGroup = ages[index % ages.Length],
                        VisitedOn = DateOnly.FromDateTime(visited.UtcDateTime),
                        CreatedAt = visited
                    });
                }
                foreach (var tag in labels)
                {
                    var value = placeId == ravinen ? (index == 7 ? "no" : "yes") : random.Next(10) switch
                    {
                        0 => "no",
                        1 => "unknown",
                        _ => "yes"
                    };
                    if (!existingVotes.Contains((placeId, userId, tag)))
                    {
                        db.TagVotes.Add(new TagVote
                        {
                            Id = Guid.NewGuid(),
                            PlaceId = placeId,
                            UserId = userId,
                            TagKey = tag,
                            Value = value,
                            CreatedAt = visited,
                            UpdatedAt = visited
                        });
                    }
                }
            }
        }

        await db.SaveChangesAsync();
        await aggregation.Refresh([.. locked], null, default);
        await tx.CommitAsync();
        Console.WriteLine($"Demodata finns för {users.Length} demokonton och {locked.Count} pilotplatser.");
    }
    internal static AppUser CreateUser(int i, DateTimeOffset now) => new AppUser
    {
        Id = new Guid(i, 0x1487, 0x1488, 0x84, 0x72, 0x10, 0, 0, 0, 0, 1),
        UserName = $"demo{i}@example.test",
        Email = $"demo{i}@example.test",
        NormalizedUserName = $"DEMO{i}@EXAMPLE.TEST",
        NormalizedEmail = $"DEMO{i}@EXAMPLE.TEST",
        DisplayName = $"Demo {i}",
        SecurityStamp = Guid.NewGuid().ToString("N"),
        ConcurrencyStamp = Guid.NewGuid().ToString("N"),
        CreatedAt = now.AddDays(-42),
        AcceptedTermsAt = now.AddDays(-42),
        ConfirmedAdultAt = now.AddDays(-42)
    };
}
