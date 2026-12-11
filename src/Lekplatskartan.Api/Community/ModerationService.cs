using System.Net.Mail;
using System.Text.Json;
using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Photos;
using Lekplatskartan.Api.Seo;
using Lekplatskartan.Domain;
using Microsoft.EntityFrameworkCore;
using static Lekplatskartan.Api.Community.CommunityContributions;

namespace Lekplatskartan.Api.Community;

internal sealed record ReportInput(string? TargetType, Guid? TargetId, string? Reason, string? Text,
    string? Email, bool Declaration, string? ContentUrl);
internal sealed record DecisionInput(string? Decision, string? Reason, string? StatementOfReasons, int? DurationDays);

internal sealed class ModerationService(AppDbContext db, Aggregation aggregation, CommunityContributions contributions,
    PhotoModeration photos, PhotoCleanup cleanup, ModerationMessages messages, TimeProvider clock, SiteUrls urls)
{
    private static readonly string[] TargetTypes = ["review", "photo", "place", "user"];
    internal static readonly string[] Reasons =
        ["olagligt", "visar_barn", "personuppgifter", "upphovsratt", "spam", "felaktig_info", "olampligt", "annat"];

    internal async Task<IResult> Report(ReportInput input, Guid? reporter, string requestOrigin, CancellationToken ct)
    {
        var type = input.TargetType;
        var text = input.Text?.Trim();
        var email = input.Email?.Trim();
        var url = input.ContentUrl?.Trim();
        if (type is not null && !TargetTypes.Contains(type) || !Reasons.Contains(input.Reason) || text is { Length: > 2000 } || text?.Contains('\0') == true ||
            url is { Length: > 2000 } || url?.Any(char.IsControl) == true || email is { Length: > 254 } || email?.Any(char.IsControl) == true ||
            !string.IsNullOrEmpty(email) && (!MailAddress.TryCreate(email, out var address) || address.Address != email) ||
            (reporter is null || input.Reason == "olagligt" || !string.IsNullOrEmpty(url)) &&
                (!input.Declaration || string.IsNullOrEmpty(text)))
            return Problem(400, "Välj en anledning och beskriv innehållet. Bekräfta uppgifterna och kontrollera e-postadressen.");

        if (!string.IsNullOrEmpty(url) &&
            (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme is not ("http" or "https") || parsed.UserInfo.Length > 0))
            return Problem(400, "Ange en giltig länk som börjar med https:// eller http://.");

        var id = input.TargetId.GetValueOrDefault();
        if (id == Guid.Empty && !string.IsNullOrEmpty(url))
        {
            var resolved = await ResolveContent(url, requestOrigin, ct);
            if (resolved is { } match) (type, id) = match;
        }
        type ??= "place";
        if (id == Guid.Empty && (string.IsNullOrEmpty(url) || type is not ("place" or "user")))
            return Problem(400, "Ange vilket innehåll du vill rapportera.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var target = id == Guid.Empty ? null : await LockTarget(type, id, reporter, ct);
        if (id != Guid.Empty && target is null) return Results.NotFound();
        if (id == Guid.Empty && reporter is Guid authenticated && !await aggregation.LockUser(authenticated, false, ct))
            return Results.Unauthorized();

        var now = clock.GetUtcNow();
        var report = new ContentReport
        {
            Id = Guid.NewGuid(),
            TargetType = type,
            TargetId = id,
            TargetOwnerId = target?.Owner,
            ReporterId = reporter,
            ReporterEmail = reporter is null && email is { Length: > 0 } ? email : null,
            ContentUrl = url,
            Declaration = input.Declaration,
            Reason = input.Reason!,
            Text = text,
            CreatedAt = now
        };
        if (id == Guid.Empty) report.TargetId = report.Id;
        var related = db.Reports.Where(r => r.TargetType == type && r.TargetId == report.TargetId);
        if (reporter.HasValue && await related.AnyAsync(r => r.ReporterId == reporter, ct))
            return Problem(409, "Du har redan rapporterat innehållet.");

        db.Reports.Add(report);
        await db.SaveChangesAsync(ct);
        ModerationMessages.Mail? ownerEmail = null;
        var count = await related.CountAsync(r => r.Status == "open" && r.ReporterId != null, ct);
        if (target is not null && (count >= 3 || type == "photo" && input.Reason == "visar_barn") &&
            await TemporarilyHide(target, ct))
        {
            var reason = count >= 3 ? "Minst tre olika användare har rapporterat innehållet."
                : "Ett foto har rapporterats för att det kan visa barn.";
            const string title = "Ditt innehåll har dolts tillfälligt";
            var statement = messages.Statement(title + " i väntan på granskning.", $"Automatiskt beslut. {reason}", id);
            Audit(db, null, "auto_hide", type, id, reason, now, new { reportCount = count, reportId = report.Id });
            ownerEmail = await messages.Notify(target.Owner, title, statement, now, ct);
        }
        await db.SaveChangesAsync(ct);
        if (target?.Review is { } review) await aggregation.Refresh([review.PlaceId], null, ct);
        await tx.CommitAsync(ct);
        if (target?.Photo is { Status: "hidden" } photo) await cleanup.Drain(photo.StorageKey, ct);
        await messages.Send(ownerEmail);
        await messages.Send(await ReporterMail(report, "Vi har tagit emot din rapport",
            $"Vi granskar din rapport och återkommer när vi har fattat ett beslut. Ärende {report.Id}.", ct));
        return Results.NoContent();
    }

    internal async Task<IResult> Decide(string type, Guid id, Guid actor, DecisionInput input, CancellationToken ct)
    {
        var action = input.Decision;
        var reason = input.Reason?.Trim();
        if (reason is not { Length: >= 10 and <= 1000 } || reason.Contains('\0') || input.StatementOfReasons is { Length: > 2000 } ||
            input.StatementOfReasons?.Contains('\0') == true)
            return Problem(400, "Skriv en motivering på 10–1 000 tecken. Användarens motivering får vara högst 2 000 tecken.");
        if (!Allowed(type, action) || action == "ban" && (input.DurationDays is not (>= 1 and <= 365) || id == actor))
            return Problem(400, "Välj ett beslut som gäller för innehållet. En avstängning måste gälla i 1–365 dagar.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var target = await LockTarget(type, id, actor, ct);
        if (target is null) return Results.NotFound();

        var related = await db.Reports.Where(r => r.Status == "open" &&
            (type == "report" ? r.Id == id : r.TargetType == type && r.TargetId == id)).ToListAsync(ct);
        if (action == "dismiss" && related.Count == 0) return Problem(409, "Det finns inga öppna rapporter att avvisa.");
        var status = target.Status;
        if (!await Apply(target, action!, actor, reason, now, input.DurationDays, ct))
            return Problem(409, "Beslutet kan inte användas i innehållets nuvarande läge.");

        var subject = action switch
        {
            "ban" => "Ditt konto har stängts av från att bidra",
            "reject" => "Ditt innehåll har avvisats",
            "hide" => "Ditt innehåll har dolts",
            "restore" => "Innehållet har återställts",
            "dismiss" => "Rapporten har avvisats",
            "blur" => "Ansikten i fotot har maskerats",
            _ => "Innehållet har godkänts"
        };
        var description = action == "ban" ? $"{subject} i {input.DurationDays} dagar." : subject + ".";
        var statement = messages.Statement(description,
            string.IsNullOrWhiteSpace(input.StatementOfReasons) ? reason : input.StatementOfReasons.Trim(), id);

        // Blurring prepares a review image. It leaves the underlying report decision open.
        if (action != "blur")
        {
            foreach (var report in related)
            {
                report.Status = action is "hide" or "reject" or "ban" ? "actioned" : "dismissed";
                report.HandledBy = actor;
                report.HandledAt = now;
                report.StatementOfReasons = statement;
            }
        }

        Audit(db, actor, action!, type, id, reason, now, new
        {
            statementOfReasons = statement,
            previousStatus = status,
            reportCount = related.Count,
            input.DurationDays
        });
        var ownerEmail = action is "hide" or "reject" or "ban"
            ? await messages.Notify(target.Owner, subject, statement, now, ct) : null;

        await db.SaveChangesAsync(ct);
        if (target.Review is not null || target.Suggestion?.Kind == "tag" || target.Submission is not null)
            await aggregation.Refresh([target.PlaceId!.Value], now, ct);
        await tx.CommitAsync(ct);
        if (target.Photo is { } photo) await cleanup.Drain(photo.StorageKey, ct);
        await messages.Send(ownerEmail);
        if (action != "blur")
        {
            foreach (var report in related)
                await messages.Send(await ReporterMail(report, "Beslut om din rapport", statement, ct));
        }
        return Results.NoContent();
    }

    private static bool Allowed(string type, string? action) => type switch
    {
        "place" or "review" => action is "approve" or "reject" or "hide" or "restore" or "dismiss",
        "photo" => action is "approve" or "reject" or "hide" or "restore" or "dismiss" or "blur",
        "suggestion" => action is "approve" or "reject",
        "user" => action is "ban" or "restore" or "dismiss",
        "report" => action is "dismiss" or "hide" or "reject",
        _ => false
    };

    private async Task<bool> Apply(Target target, string action, Guid actor, string reason, DateTimeOffset now,
        int? durationDays, CancellationToken ct)
    {
        if (target.Suggestion is { } suggestion)
        {
            if (suggestion.Status != "pending") return false;
            if (action == "approve")
            {
                var place = await db.Places.SingleAsync(p => p.Id == suggestion.PlaceId, ct);
                var correction = JsonSerializer.Deserialize<Correction>(suggestion.Payload, Json)!;
                if (place.Status != PlaceStatus.Active || correction.DuplicateOf is Guid other &&
                    !await db.Places.AnyAsync(p => p.Id == other && p.Status == PlaceStatus.Active, ct)) return false;
                await contributions.ApplyCorrection(place, suggestion, correction, now, ct);
            }
            ReviewSuggestion(suggestion, action == "approve", actor, now, reason);
        }

        if (target.Place is { } item)
        {
            if (item.Status is PlaceStatus.Closed or PlaceStatus.Merged) return action == "dismiss";
            if (action == "dismiss" && item.Status == PlaceStatus.TemporarilyHidden)
                item.Status = PlaceStatus.Active;
            if (action is "approve" or "restore" or "hide" or "reject")
            {
                item.Status = action is "approve" or "restore" ? PlaceStatus.Active : PlaceStatus.Hidden;
                item.ModerationHidden = item.Status == PlaceStatus.Hidden;
                if (target.Submission is { } submission && (action is "approve" or "restore" || submission.Status is "pending" or "post_moderation"))
                {
                    if (item.Status == PlaceStatus.Active && submission.Status != "accepted")
                        await contributions.ApplySubmissionTags(submission, now, ct);
                    submission.Status = item.Status == PlaceStatus.Active ? "accepted" : "rejected";
                    submission.ReviewedAt = now;
                    submission.ReviewedBy = actor;
                    submission.Reason = reason;
                }
            }
            item.UpdatedAt = now;
        }
        if (target.Review is { } review)
        {
            review.Status = action switch
            {
                "approve" or "restore" => "published",
                "reject" or "hide" => "hidden",
                "dismiss" when review.Status == "temporarily_hidden" => "published",
                _ => review.Status
            };
        }
        if (target.Photo is { } photo)
        {
            var photoAction = action == "dismiss"
                ? target.Status == "hidden" && await LastActionWasAutomatic("photo", photo.Id, ct) ? "restore" : null
                : action;
            if (photoAction is not null && !await photos.Apply(photo, photoAction, reason, ct)) return false;
            photo.ModeratedAt = now;
            photo.ModeratedBy = actor;
        }
        if (target.User is { } user)
        {
            if (action == "ban") user.BannedUntil = now.AddDays(durationDays!.Value);
            if (action == "restore") user.BannedUntil = null;
            user.TemporarilyHidden = false;
        }
        return true;
    }

    private async Task<bool> LastActionWasAutomatic(string type, Guid id, CancellationToken ct) =>
        await db.ModerationActions.Where(a => a.TargetType == type && a.TargetId == id &&
            (a.Action == "auto_hide" || a.Action == "hide")).OrderByDescending(a => a.CreatedAt)
            .Select(a => a.Action).FirstOrDefaultAsync(ct) == "auto_hide";

    private async Task<bool> TemporarilyHide(Target target, CancellationToken ct)
    {
        if (target.Review is { Status: "published" } review) review.Status = "temporarily_hidden";
        else if (target.Place is { Status: PlaceStatus.Active } place)
        {
            place.Status = PlaceStatus.TemporarilyHidden;
            place.UpdatedAt = clock.GetUtcNow();
        }
        else if (target.Photo is { Status: "approved" } photo) return await photos.Apply(photo, "hide", "", ct);
        else if (target.User is { TemporarilyHidden: false } user) user.TemporarilyHidden = true;
        else return false;
        return true;
    }

    private async Task<Target?> LockTarget(string type, Guid id, Guid? actor, CancellationToken ct)
    {
        var key = $"{type}:{id}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 610006))", ct);
        var pointer = type switch
        {
            "place" => await db.Places.Where(p => p.Id == id).Select(p => new Pointer(p.CreatedBy, p.Id, null)).SingleOrDefaultAsync(ct),
            "suggestion" => await db.EditSuggestions.Where(p => p.Id == id)
                .Select(p => new Pointer(p.UserId, p.PlaceId, p.Payload)).SingleOrDefaultAsync(ct),
            "review" => await db.Reviews.Where(p => p.Id == id).Select(p => new Pointer(p.UserId, p.PlaceId, null)).SingleOrDefaultAsync(ct),
            "photo" => await db.Photos.Where(p => p.Id == id).Select(p => new Pointer(p.UserId, p.PlaceId, null)).SingleOrDefaultAsync(ct),
            "user" => new Pointer(id, null, null),
            "report" => await db.Reports.Where(p => p.Id == id).Select(p => new Pointer(null, null, null)).SingleOrDefaultAsync(ct),
            _ => null
        };
        if (pointer is null) return null;
        foreach (var user in new[] { actor, pointer.Owner }.OfType<Guid>().Distinct().Order())
            if (!await aggregation.LockUser(user, false, ct)) return null;

        if (pointer.PlaceId is Guid placeId)
        {
            var duplicate = pointer.Payload is null ? null : JsonSerializer.Deserialize<Correction>(pointer.Payload, Json)?.DuplicateOf;
            var locked = await aggregation.LockPlaces(duplicate is Guid other ? [placeId, other] : [placeId], ct);
            if (!locked.Contains(placeId)) return null;
        }

        var target = new Target(pointer.Owner, pointer.PlaceId);
        switch (type)
        {
            case "place":
                target.Place = await db.Places.SingleOrDefaultAsync(p => p.Id == id, ct);
                target.Submission = await db.PlaceSubmissions.SingleOrDefaultAsync(p => p.PlaceId == id, ct);
                break;
            case "suggestion":
                target.Suggestion = await db.EditSuggestions.SingleOrDefaultAsync(p => p.Id == id, ct);
                break;
            case "review":
                target.Review = await db.Reviews.SingleOrDefaultAsync(p => p.Id == id, ct);
                break;
            case "photo":
                target.Photo = await PhotoModeration.Lock(db, id, ct);
                break;
            case "user":
                target.User = (await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE id = {id} FOR NO KEY UPDATE")
                    .ToListAsync(ct)).SingleOrDefault();
                break;
            case "report":
                return target;
        }
        return target.Status is null ? null : target;
    }

    private async Task<(string Type, Guid Id)?> ResolveContent(string value, string requestOrigin, CancellationToken ct)
    {
        var url = new Uri(value);
        var origin = url.GetLeftPart(UriPartial.Authority);
        if (origin != requestOrigin && origin != urls.Absolute("")) return null;
        var parts = url.AbsolutePath.Trim('/').Split('/');
        if (parts is ["lekplats", _, var slug])
        {
            if (Guid.TryParse(url.Fragment.Replace("#foto-", "", StringComparison.Ordinal), out var photoId) &&
                await db.Photos.AnyAsync(p => p.Id == photoId && p.Place.Slug == slug, ct))
                return ("photo", photoId);

            var place = await db.Places.Where(p => p.Slug == slug).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct);
            if (place.HasValue) return ("place", place.Value);
        }
        if (parts is ["media", var storageKey, var publication, _] && Guid.TryParse(storageKey, out var key) &&
            Guid.TryParse(publication, out var revision))
        {
            var photo = await db.Photos.Where(p => p.StorageKey == key && p.Publication == revision)
                .Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct);
            if (photo.HasValue) return ("photo", photo.Value);
        }
        return null;
    }

    private async Task<ModerationMessages.Mail?> ReporterMail(ContentReport report, string subject, string body, CancellationToken ct)
    {
        var email = report.ReporterEmail;
        if (report.ReporterId is Guid reporter)
            email = await db.Users.Where(u => u.Id == reporter && u.EmailConfirmed).Select(u => u.Email).SingleOrDefaultAsync(ct);
        return email is null ? null : new(email, subject, body);
    }

    private sealed record Pointer(Guid? Owner, Guid? PlaceId, string? Payload);

    private sealed record Target(Guid? Owner, Guid? PlaceId)
    {
        public Place? Place { get; set; }
        public PlaceSubmission? Submission { get; set; }
        public EditSuggestion? Suggestion { get; set; }
        public Review? Review { get; set; }
        public Photo? Photo { get; set; }
        public AppUser? User { get; set; }
        public string? Status => Place is not null ? Endpoints.PlaceEndpoints.Wire(Place.Status)
            : Suggestion?.Status ?? Review?.Status ?? Photo?.Status ??
              (User is null ? null : User.TemporarilyHidden ? "temporarily_hidden" : "active");
    }
}
