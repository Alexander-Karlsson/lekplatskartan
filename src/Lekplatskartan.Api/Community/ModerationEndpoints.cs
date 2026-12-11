using System.Text.Json;
using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Endpoints;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Api.Community;

internal static class ModerationEndpoints
{
    internal static void MapModerationEndpoints(this WebApplication app)
    {
        app.MapGet("/api/places/duplicates", async (double lat, double lon, HttpContext ctx, CommunityContributions service, CancellationToken ct) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return CommunityContributions.Coordinates(lat, lon)
                ? Results.Ok(await service.Duplicates(CommunityContributions.Point(lat, lon), CommunityEndpoints.UserId(ctx), ct))
                : CommunityContributions.Problem(400, "Ange giltiga koordinater.");
        }).RequireAuthorization();
        app.MapPost("/api/places", (PlaceInput input, HttpContext ctx, CommunityContributions service, CancellationToken ct) =>
            service.Add(input, CommunityEndpoints.UserId(ctx), ct)).RequireAuthorization().RequireRateLimiting(AccountServices.ContributionLimit);
        app.MapPost("/api/places/{id:guid}/suggestions", (Guid id, SuggestionInput input, HttpContext ctx,
            CommunityContributions service, CancellationToken ct) =>
            service.Suggest(id, CommunityEndpoints.UserId(ctx), input, ct)).RequireAuthorization().RequireRateLimiting(AccountServices.ContributionLimit);
        app.MapPost("/api/reports", (ReportInput input, HttpContext ctx, ModerationService service, CancellationToken ct) =>
            service.Report(input, Reporter(ctx), Origin(ctx), ct)).RequireRateLimiting(AccountServices.ContributionLimit);
        app.MapGet("/api/reports/contact", (ModerationMessages messages) => Results.Ok(new { email = messages.Contact }));

        var moderator = app.MapGroup("/api/moderation").RequireAuthorization(AccountRoles.RequireModerator);
        moderator.MapGet("/queue", Queue);
        moderator.MapGet("/actions", Actions);
        moderator.MapPost("/{type}/{id:guid}/decision", (string type, Guid id, DecisionInput input,
            HttpContext ctx, ModerationService service, CancellationToken ct) =>
            type is "place" or "photo" or "review" or "user" or "suggestion" or "report" or "photos"
                ? service.Decide(type == "photos" ? "photo" : type, id, CommunityEndpoints.UserId(ctx), input, ct)
                : Task.FromResult(Results.NotFound()));

        var me = app.MapGroup("/api/me").RequireAuthorization();
        me.MapGet("/contributions", Contributions);
        me.MapGet("/notifications", Notifications);
        me.MapPost("/notifications/{id:guid}/read", async (Guid id, HttpContext ctx, AppDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var user = CommunityEndpoints.UserId(ctx);
            var now = clock.GetUtcNow();
            var changed = await db.Notifications.Where(n => n.Id == id && n.UserId == user)
                .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.ReadAt, n => n.ReadAt ?? now), ct);
            return changed == 0 ? Results.NotFound() : Results.NoContent();
        });
    }

    internal static Guid? Reporter(HttpContext ctx) => CommunityEndpoints.UserId(ctx) is var id && id != Guid.Empty ? id : null;
    internal static string Origin(HttpContext ctx) => $"{ctx.Request.Scheme}://{ctx.Request.Host}";

    private static async Task<IResult> Queue(string? type, string? status, int? page, HttpContext ctx, AppDbContext db, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (type is not (null or "place" or "photo" or "suggestion" or "review" or "user" or "report") ||
            status is not (null or "open" or "pending" or "hidden" or "temporarily_hidden" or "post_moderation" or "active" or
                "published" or "accepted" or "rejected" or "approved" or "actioned" or "dismissed") || !ValidPage(page))
            return CommunityContributions.Problem(400, "Okänt filter för moderatorkön.");

        var results = await db.Database.SqlQuery<QueueItem>($"""
            WITH reports_by_target AS (
                SELECT target_type, target_id,
                    count(*) FILTER (WHERE status = 'open')::int AS report_count,
                    count(*)::int AS total_count,
                    bool_or(reason = 'visar_barn' AND status = 'open') AS children,
                    bool_or(status = {status}::text) AS has_status,
                    min(created_at) AS created_at
                FROM reports GROUP BY target_type, target_id
            ), candidates AS (
                SELECT 'place' AS type, p.id, p.status, p.name AS title,
                    coalesce(s.payload->>'description', '') AS preview, p.id AS place_id,
                    coalesce(s.created_at, p.created_at) AS created_at,
                    2 AS risk, s.status AS workflow, false AS photo_preview
                FROM places p LEFT JOIN place_submissions s ON p.id = s.place_id
                WHERE s.place_id IS NOT NULL OR EXISTS (SELECT 1 FROM reports_by_target r WHERE r.target_type = 'place' AND r.target_id = p.id)
                UNION ALL
                SELECT 'suggestion', s.id, s.status, p.name, coalesce(s.payload->>'name', s.payload->>'text', s.comment, s.kind),
                    s.place_id, s.created_at, 3, s.status, false
                FROM edit_suggestions s JOIN places p ON p.id = s.place_id
                UNION ALL
                SELECT 'photo', f.id, f.status, p.name, '', f.place_id, f.created_at, CASE WHEN f.face_detected THEN 1 ELSE 4 END,
                    f.status, f.blurhash IS NOT NULL AND f.status <> 'rejected'
                FROM photos f JOIN places p ON p.id = f.place_id WHERE f.processed_at IS NOT NULL
                UNION ALL
                SELECT 'review', v.id, v.status, p.name, v.text, v.place_id, v.created_at, 4, v.status, false
                FROM reviews v JOIN places p ON p.id = v.place_id
                WHERE EXISTS (SELECT 1 FROM reports_by_target r WHERE r.target_type = 'review' AND r.target_id = v.id)
                UNION ALL
                SELECT 'user', u.id, CASE WHEN u.temporarily_hidden THEN 'temporarily_hidden' ELSE 'active' END,
                    u.display_name, '', NULL, u.created_at, 4, NULL, false
                FROM users u WHERE EXISTS (SELECT 1 FROM reports_by_target r WHERE r.target_type = 'user' AND r.target_id = u.id)
            ), queue AS (
                SELECT c.type, c.id, c.status, c.title, c.preview, c.place_id, c.created_at, c.photo_preview,
                    coalesce(r.report_count, 0) AS report_count, CASE WHEN r.children THEN 0 ELSE c.risk END AS risk
                FROM candidates c LEFT JOIN reports_by_target r ON r.target_type = c.type AND r.target_id = c.id
                WHERE (({status}::text IS NULL OR {status}::text = 'open') AND (
                    c.workflow IN ('pending', 'post_moderation') OR (c.type = 'photo' AND c.status = 'hidden') OR r.report_count > 0))
                    OR ({status}::text <> 'open' AND (c.status = {status}::text OR c.workflow = {status}::text OR r.has_status))
                UNION ALL
                SELECT 'report', r.id, r.status, 'Rapport från anmälningssidan', coalesce(r.text, ''), NULL, r.created_at, false,
                    CASE WHEN r.status = 'open' THEN 1 ELSE 0 END, CASE WHEN r.reason = 'visar_barn' THEN 0 ELSE 4 END
                FROM reports r
                WHERE NOT EXISTS (SELECT 1 FROM candidates c WHERE c.type = r.target_type AND c.id = r.target_id)
                    AND r.status = coalesce({status}::text, 'open')
            )
            SELECT type AS "Type", id AS "Id", status AS "Status", title AS "Title", preview AS "Preview",
                place_id AS "PlaceId", created_at AS "CreatedAt", photo_preview AS "PhotoPreview", report_count AS "ReportCount"
            FROM queue WHERE ({type}::text IS NULL OR type = {type}::text)
            ORDER BY risk, created_at, id OFFSET {Offset(page)} LIMIT 51
            """).ToListAsync(ct);
        var pageRows = results.Take(50).ToArray();
        var ids = pageRows.Select(r => r.Id).ToArray();
        var reports = await db.Reports.AsNoTracking().Where(r => ids.Contains(r.TargetId) || ids.Contains(r.Id))
            .Where(r => status == "dismissed" || status == "actioned" ? r.Status == status : r.Status == "open")
            .OrderByDescending(r => r.Reason == "visar_barn").ThenBy(r => r.CreatedAt)
            .Select(r => new { r.Id, r.TargetType, r.TargetId, r.Reason, r.Text, r.ContentUrl, r.Status }).ToListAsync(ct);
        var suggestions = await db.EditSuggestions.AsNoTracking().Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.Kind, s.Payload, s.Comment }).ToDictionaryAsync(s => s.Id, ct);
        return Results.Ok(new
        {
            items = pageRows.Select(row => new
            {
                row.Type,
                row.Id,
                row.Status,
                row.Title,
                row.Preview,
                row.PlaceId,
                row.CreatedAt,
                row.ReportCount,
                previewUrl = row.PhotoPreview ? $"/api/moderation/photos/{row.Id}/preview" : null,
                suggestion = suggestions.TryGetValue(row.Id, out var s)
                    ? new { s.Kind, payload = JsonSerializer.Deserialize<JsonElement>(s.Payload), s.Comment } : null,
                reports = reports.Where(r => row.Type == "report" ? r.Id == row.Id : r.TargetType == row.Type && r.TargetId == row.Id).Take(20)
            }),
            hasMore = results.Count > 50
        });
    }

    private static async Task<IResult> Actions(int? page, HttpContext ctx, AppDbContext db, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (!ValidPage(page)) return CommunityContributions.Problem(400, "Ogiltig sida.");
        var rows = await db.ModerationActions.AsNoTracking().OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Skip(Offset(page)).Take(51).ToListAsync(ct);
        return Results.Ok(new
        {
            items = rows.Take(50).Select(a => new
            {
                a.Id,
                a.ActorId,
                a.Action,
                a.TargetType,
                a.TargetId,
                a.Reason,
                a.CreatedAt,
                details = JsonSerializer.Deserialize<JsonElement>(a.Details)
            }),
            hasMore = rows.Count > 50
        });
    }

    private static bool ValidPage(int? page) => page is null or (>= 1 and <= 1_000_000);
    private static int Offset(int? page) => ((page ?? 1) - 1) * 50;

    private static async Task<IResult> Notifications(int? page, HttpContext ctx, AppDbContext db, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (!ValidPage(page)) return CommunityContributions.Problem(400, "Ogiltig sida.");
        var user = CommunityEndpoints.UserId(ctx);
        var own = db.Notifications.AsNoTracking().Where(n => n.UserId == user);
        var unread = await own.CountAsync(n => n.ReadAt == null, ct);
        var rows = await own.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Skip(Offset(page)).Take(51).ToListAsync(ct);
        return Results.Ok(new { items = rows.Take(50), unread, hasMore = rows.Count > 50 });
    }

    private static async Task<IResult> Contributions(HttpContext ctx, AppDbContext db, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var user = CommunityEndpoints.UserId(ctx);
        var submissions = await db.PlaceSubmissions.AsNoTracking().Where(s => s.UserId == user)
            .OrderByDescending(s => s.CreatedAt).Select(s => new
            {
                s.PlaceId,
                s.Place.Name,
                s.Place.Slug,
                s.Place.MunicipalityCode,
                s.Status,
                s.Reason,
                s.CreatedAt,
                PlaceStatus = s.Place.Status,
                Municipality = PlaceCatalog.MunicipalityRoutes(db).Where(m => m.Code == s.Place.MunicipalityCode)
                    .Select(m => m.Slug).FirstOrDefault()
            }).ToListAsync(ct);
        var suggestions = await db.EditSuggestions.AsNoTracking().Where(s => s.UserId == user)
            .OrderByDescending(s => s.CreatedAt).Select(s => new { s.Id, s.Place.Name, s.Kind, s.Status, s.Reason, s.CreatedAt }).ToListAsync(ct);
        return Results.Ok(new
        {
            places = submissions.Select(p => new
            {
                id = p.PlaceId,
                p.Name,
                p.Status,
                p.Reason,
                p.CreatedAt,
                url = p.PlaceStatus == PlaceStatus.Active
                    ? PlaceCatalog.PlacePath(PlaceCatalog.MunicipalitySlug(p.Municipality, p.MunicipalityCode), p.Slug) : null
            }),
            suggestions
        });
    }

    private sealed record QueueItem(string Type, Guid Id, string Status, string Title, string Preview, Guid? PlaceId,
        DateTimeOffset CreatedAt, bool PhotoPreview, int ReportCount);
}
