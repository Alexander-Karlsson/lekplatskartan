using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Photos;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Community;

public sealed class CommunityTrust(AppDbContext db, TimeProvider clock, IConfiguration config, PhotoOptions photos)
{
    internal async Task<int> Level(Guid id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);
        var now = clock.GetUtcNow();
        if (user is null || user.BannedUntil > now || user.TemporarilyHidden)
        {
            return 0;
        }
        if (await (from membership in db.UserRoles
                   join role in db.Roles on membership.RoleId equals role.Id
                   where membership.UserId == id && (role.Name == AccountRoles.Admin || role.Name == AccountRoles.Moderator)
                   select role.Id).AnyAsync(ct))
        {
            return 2;
        }
        if (user.CreatedAt > now.AddDays(-Math.Clamp(config.GetValue("Community:TrustedAccountAgeDays", 7), 0, 3650)))
        {
            return 0;
        }

        var reviews = await db.Photos.CountAsync(p => p.UserId == id && p.Status == "approved" && p.ModeratedAt != null, ct)
            + await db.PlaceSubmissions.CountAsync(p => p.UserId == id && p.Status == "accepted", ct)
            + await db.EditSuggestions.CountAsync(s => s.UserId == id && s.Status == "accepted", ct);
        var upheld = await db.Reports.Where(r => r.TargetOwnerId == id && r.Status == "actioned")
            .Select(r => new { r.TargetType, r.TargetId }).Distinct().CountAsync(ct);
        var penalty = Math.Clamp(config.GetValue("Community:UpheldReportPenalty", 2), 1, 100);
        return (long)reviews - (long)upheld * penalty >= Math.Max(1, config.GetValue("Community:TrustedApprovals", photos.TrustedApprovals)) ? 1 : 0;
    }

    internal Task<bool> IsBanned(Guid id, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.Id == id && (u.BannedUntil > clock.GetUtcNow() || u.TemporarilyHidden), ct);

    internal static IResult Banned() => Results.Problem(statusCode: 403, title: "Ditt konto får för närvarande inte bidra.");
}
