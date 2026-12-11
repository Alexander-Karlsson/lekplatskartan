using System.Text.Json;
using Lekplatskartan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Community;

public sealed class Aggregation(AppDbContext db)
{
    public static Dictionary<string, Consensus> Read(string? data) =>
        data is null ? [] : JsonSerializer.Deserialize<Dictionary<string, Consensus>>(data, JsonSerializerOptions.Web)!;

    public static Consensus ForTag(IReadOnlyDictionary<string, Consensus> tags, string key) =>
        tags.GetValueOrDefault(key) ?? Consensus.Calculate(0, 0, 0);

    // Every contribution change takes the user's lock first, then the place lock.
    // Account deletion takes an exclusive user lock before finding all affected places.
    public async Task<bool> LockUser(Guid userId, bool deleting, CancellationToken ct)
    {
        var rows = deleting
            ? await db.Database.SqlQuery<Guid>($"SELECT id FROM users WHERE id = {userId} FOR UPDATE").ToListAsync(ct)
            : await db.Database.SqlQuery<Guid>($"SELECT id FROM users WHERE id = {userId} FOR KEY SHARE").ToListAsync(ct);
        return rows.Count != 0;
    }

    public Task<List<Guid>> LockPlaces(Guid[] ids, CancellationToken ct, bool activeOnly = false) =>
        db.Database.SqlQuery<Guid>($"""
            SELECT id FROM places WHERE id = ANY({ids}) AND (NOT {activeOnly} OR status = 'active')
            ORDER BY id FOR UPDATE
            """).ToListAsync(ct);

    // Call inside a transaction after acquiring the place locks and saving contribution changes.
    public async Task<Dictionary<Guid, PlaceAggregate>> Refresh(Guid[] ids, DateTimeOffset? activity, CancellationToken ct)
    {
        var votes = await db.TagVotes.Where(v => ids.Contains(v.PlaceId))
            .GroupBy(v => new { v.PlaceId, v.TagKey })
            .Select(g => new
            {
                g.Key.PlaceId,
                g.Key.TagKey,
                Yes = g.Count(v => v.Value == "yes"),
                No = g.Count(v => v.Value == "no"),
                Unknown = g.Count(v => v.Value == "unknown"),
                Last = g.Max(v => v.UpdatedAt)
            }).ToListAsync(ct);
        var ratings = await db.Reviews.Where(r => ids.Contains(r.PlaceId) && r.Status == "published")
            .GroupBy(r => r.PlaceId)
            .Select(g => new
            {
                PlaceId = g.Key,
                Count = g.Count(),
                Average = g.Average(r => (decimal)r.Rating),
                Last = g.Max(r => r.EditedAt ?? r.CreatedAt)
            }).ToDictionaryAsync(r => r.PlaceId, ct);
        var byPlace = votes.ToLookup(v => v.PlaceId);
        var aggregates = await db.PlaceAggregates.Where(a => ids.Contains(a.PlaceId)).ToDictionaryAsync(a => a.PlaceId, ct);

        foreach (var id in ids)
        {
            var tags = byPlace[id];
            var rating = ratings.GetValueOrDefault(id);
            if (!aggregates.TryGetValue(id, out var aggregate))
            {
                aggregate = new PlaceAggregate { PlaceId = id };
                aggregates.Add(id, aggregate);
                db.PlaceAggregates.Add(aggregate);
            }
            aggregate.RatingCount = rating?.Count ?? 0;
            aggregate.RatingAvg = rating is null ? null : Math.Round(rating.Average, 3, MidpointRounding.AwayFromZero);
            aggregate.TagConsensus = JsonSerializer.Serialize(tags.ToDictionary(
                v => v.TagKey, v => Consensus.Calculate(v.Yes, v.No, v.Unknown)), JsonSerializerOptions.Web);
            aggregate.LastActivityAt = new[] { aggregate.LastActivityAt, activity, rating?.Last,
                tags.Max(v => (DateTimeOffset?)v.Last) }.Max();
        }

        await db.SaveChangesAsync(ct);
        return aggregates;
    }

    public async Task<int> RefreshAll(CancellationToken ct = default)
    {
        // Places without activity have an implicit empty aggregate. Include old aggregates so that
        // changes made outside the API (for example moderation) can clear previously cached values.
        var ids = await db.PlaceAggregates.Select(a => a.PlaceId).Union(db.TagVotes.Select(v => v.PlaceId))
            .Union(db.Reviews.Where(r => r.Status == "published").Select(r => r.PlaceId)).ToArrayAsync(ct);
        foreach (var batch in ids.Order().Chunk(200))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var locked = await LockPlaces(batch, ct);
            var refreshed = await Refresh([.. locked], null, ct);
            await tx.CommitAsync(ct);
            foreach (var aggregate in refreshed.Values)
            {
                db.Entry(aggregate).State = EntityState.Detached;
            }
        }
        return ids.Length;
    }
}

public sealed class AggregationJob(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<AggregationJob> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = configuration.GetValue("Aggregation:IntervalMinutes", 10d);
        if (minutes <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunOnce(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "Could not refresh place aggregates.");
            }
        }
    }

    public async Task<int> RunOnce(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<Aggregation>().RefreshAll(ct);
    }
}
