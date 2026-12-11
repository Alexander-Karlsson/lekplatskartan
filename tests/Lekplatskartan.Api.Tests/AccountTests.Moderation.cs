using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Photos;
using Lekplatskartan.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using SkiaSharp;

namespace Lekplatskartan.Api.Tests;

public sealed partial class AccountTests
{
    private const string DecisionReason = "Kontrollerat mot underlaget på platsen.";

    [DockerTheory]
    [InlineData("GET", "/api/moderation/queue")]
    [InlineData("GET", "/api/moderation/actions")]
    [InlineData("GET", "/api/moderation/photos")]
    [InlineData("GET", "/api/moderation/photos/{id}/preview")]
    [InlineData("POST", "/api/moderation/photos/{id}/approve")]
    [InlineData("POST", "/api/moderation/photos/{id}/reject")]
    [InlineData("POST", "/api/moderation/photos/{id}/blur")]
    [InlineData("POST", "/api/moderation/place/{id}/decision", "approve")]
    [InlineData("POST", "/api/moderation/photo/{id}/decision", "approve")]
    [InlineData("POST", "/api/moderation/suggestion/{id}/decision", "approve")]
    [InlineData("POST", "/api/moderation/review/{id}/decision", "hide")]
    [InlineData("POST", "/api/moderation/user/{id}/decision", "ban")]
    [InlineData("POST", "/api/moderation/report/{id}/decision", "dismiss")]
    public async Task Moderation_endpoints_require_roles(string method, string path, string? decision = null)
    {
        using var root = new PhotoRoot();
        await using var app = await StartPhotos(root, new FaceStub([new SKRect(36, 12, 92, 82)]),
            builder => builder.UseSetting("RateLimits:AuthPerMinute", "100"));
        using var visitor = Client(app);
        using var member = Client(app);
        using var moderator = Client(app);
        var memberId = await RegisterAndLogin(member, app, Email());
        await CommunityModerator(moderator, app);
        if (path.Contains("{id}", StringComparison.Ordinal))
        {
            var id = await ModerationTarget(app, member, memberId, path.Split('/')[3]);
            path = path.Replace("{id}", id.ToString(), StringComparison.Ordinal);
        }

        foreach (var (client, expected) in new[]
        {
            (visitor, HttpStatusCode.Unauthorized),
            (member, HttpStatusCode.Forbidden),
            (moderator, method == "POST" ? HttpStatusCode.NoContent : HttpStatusCode.OK)
        })
        {
            using var response = method == "POST"
                ? await Mutate(client, HttpMethod.Post, path, new { decision, reason = DecisionReason, durationDays = 7 })
                : await client.GetAsync(path, Ct);
            Assert.Equal(expected, response.StatusCode);
        }
    }

    private static async Task<Guid> ModerationTarget(WebApplicationFactory<Program> app, HttpClient member, Guid memberId, string type)
    {
        if (type == "user") return memberId;

        const double lat = 59.72;
        const double lon = 16.8;
        var place = await CommunityPlace(app, lat, lon);
        switch (type)
        {
            case "photo" or "photos":
                var (_, photo) = await SubmitPhoto(member, place, PhotoImageTests.Picture());
                await ProcessPhoto(app, photo);
                return photo;
            case "place":
                return (await PostCommunity(member, "/api/places", new { name = "Testplats", kind = "playground", lat = lat + .001, lon }))
                    .GetProperty("id").GetGuid();
            case "review":
                return (await PostCommunity(member, $"/api/places/{place}/reviews", new { rating = 4, text = "Bra gungor." }))
                    .GetProperty("id").GetGuid();
            case "suggestion":
                return (await PostCommunity(member, $"/api/places/{place}/suggestions", new { kind = "closed" }))
                    .GetProperty("id").GetGuid();
            case "report":
                using (var response = await Mutate(member, HttpMethod.Post, "/api/reports",
                    new { targetType = "place", targetId = place, reason = "felaktig_info" }))
                    Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
                await using (var scope = app.Services.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    return (await db.Reports.SingleAsync(r => r.TargetId == place, Ct)).Id;
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, null);
        }
    }

    [DockerFact]
    public async Task Pending_places_require_duplicate_confirmation_and_an_audited_approval()
    {
        await using var app = await Start();
        using var user = Client(app);
        using var moderator = Client(app);
        using var anonymous = Client(app);
        var owner = await RegisterAndLogin(user, app, Email());
        var actor = await CommunityModerator(moderator, app);
        const double lat = 57.120000;
        const double lon = 14.2;
        var existingId = await CommunityPlace(app, lat, lon);
        const string name = "Tillagd testlekplats";
        var body = new { name, kind = "playground", lat = lat + .00035, lon, description = "Nära stigen." };

        using (var noToken = await user.PostAsJsonAsync("/api/places", body, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        var near = await Get(user, FormattableString.Invariant($"/api/places/duplicates?lat={body.lat}&lon={lon}"));
        Assert.Equal(existingId, Assert.Single(near.EnumerateArray()).GetProperty("id").GetGuid());
        var far = await Get(user, FormattableString.Invariant($"/api/places/duplicates?lat={lat + .000361}&lon={lon}"));
        Assert.Empty(far.EnumerateArray());

        using var conflict = await Mutate(user, HttpMethod.Post, "/api/places", body);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Single((await Json(conflict)).GetProperty("duplicates").EnumerateArray());
        var created = await PostCommunity(user, "/api/places", new
        {
            body.name,
            body.kind,
            body.lat,
            body.lon,
            body.description,
            confirmNotDuplicate = true,
            tags = new { swings = "yes" }
        });
        Assert.Equal("pending", created.GetProperty("status").GetString());
        var id = created.GetProperty("id").GetGuid();
        await Status(anonymous, $"/api/places/{id}", HttpStatusCode.NotFound);
        var map = await Get(anonymous, "/api/places?bbox=14.19,57.11,14.21,57.13");
        Assert.DoesNotContain(map.GetProperty("features").EnumerateArray(), f => f.GetProperty("properties").GetProperty("id").GetGuid() == id);
        Assert.Empty((await Get(anonymous, "/api/places/search?q=Tillagd%20testlekplats")).EnumerateArray());
        Assert.DoesNotContain($"plats-{id:N}", await anonymous.GetStringAsync("/sitemap.xml", Ct));

        var own = await Get(user, "/api/me/contributions");
        Assert.Equal(id, Assert.Single(own.GetProperty("places").EnumerateArray()).GetProperty("id").GetGuid());
        var queue = await Get(moderator, "/api/moderation/queue?type=place&status=pending");
        Assert.Contains(queue.GetProperty("items").EnumerateArray(), row => row.GetProperty("id").GetGuid() == id);
        var path = $"/api/moderation/place/{id}/decision";
        using (var noToken = await moderator.PostAsJsonAsync(path, new { decision = "approve", reason = DecisionReason }, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        using (var noReason = await Mutate(moderator, HttpMethod.Post, path, new { decision = "approve" }))
            Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        await DecideCommunity(moderator, "place", id, "approve");

        var place = await Get(anonymous, $"/api/places/{id}");
        Assert.Equal(name, place.GetProperty("name").GetString());
        Assert.Equal(body.description, place.GetProperty("description").GetString());
        Assert.Equal("user-contrib", place.GetProperty("sourceLicense").GetString());
        Assert.Empty(place.GetProperty("facts").EnumerateArray());
        Assert.Equal(id, Assert.Single((await Get(anonymous, "/api/places/search?q=Tillagd%20testlekplats")).EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Contains($"plats-{id:N}", await anonymous.GetStringAsync("/sitemap.xml", Ct));
        var audit = await Get(moderator, "/api/moderation/actions?page=1");
        var entry = Assert.Single(audit.GetProperty("items").EnumerateArray(), a => a.GetProperty("targetId").GetGuid() == id);
        Assert.Equal(actor, entry.GetProperty("actorId").GetGuid());
        Assert.Equal(DecisionReason, entry.GetProperty("reason").GetString());
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Contains(await db.TagVotes.Where(v => v.PlaceId == id).ToListAsync(Ct), v => v.UserId == owner && v.TagKey == "swings");
    }

    [DockerFact]
    public async Task Trusted_accounts_publish_and_three_independent_corrections_are_accepted()
    {
        await using var app = await Start(builder => builder.UseSetting("RateLimits:AuthPerMinute", "100"));
        using var moderator = Client(app);
        using var first = Client(app);
        using var second = Client(app);
        using var third = Client(app);
        var place = await CommunityPlace(app, 55.8, 14.31);
        await CommunityModerator(moderator, app);
        foreach (var client in new[] { first, second, third })
        {
            var id = await RegisterAndLogin(client, app, Email());
            await TrustForModeration(app, id, place);
        }
        var published = await PostCommunity(first, "/api/places", new { name = "Betrodd plats", kind = "splash_pad", lat = 55.800361, lon = 14.31 });
        Assert.Equal("active", published.GetProperty("status").GetString());
        Assert.Empty(published.GetProperty("duplicates").EnumerateArray());
        var path = $"/api/places/{place}/suggestions";
        var original = new { kind = "name", payload = new { name = "  Ängslek  " } };
        Assert.Equal("pending", (await PostCommunity(first, path, original)).GetProperty("status").GetString());
        using (var retry = await Mutate(first, HttpMethod.Post, path, original))
            Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Equal("pending", (await PostCommunity(second, path,
            new { kind = "name", payload = new { name = "ängslek" } })).GetProperty("status").GetString());
        Assert.Equal("accepted", (await PostCommunity(third, path, original)).GetProperty("status").GetString());
        Assert.Equal("Ängslek", (await Get(first, $"/api/places/{place}")).GetProperty("name").GetString());

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(3, await db.EditSuggestions.CountAsync(s => s.PlaceId == place && s.Status == "accepted", Ct));
        var actions = await db.ModerationActions.Where(a => a.Action == "auto_accept" &&
            db.EditSuggestions.Any(s => s.PlaceId == place && s.Id == a.TargetId)).ToListAsync(Ct);
        Assert.Equal(3, actions.Count);
        Assert.All(actions, a => Assert.Null(a.ActorId));
        Assert.True(await db.ModerationActions.AnyAsync(a => a.Action == "auto_publish" &&
            a.TargetId == published.GetProperty("id").GetGuid() && a.ActorId == null, Ct));
    }

    [DockerFact]
    public async Task Corrections_change_the_catalog_and_keep_source_fields_and_facts()
    {
        await using var app = await Start();
        using var user = Client(app);
        using var moderator = Client(app);
        var owner = await RegisterAndLogin(user, app, Email());
        await CommunityModerator(moderator, app);
        var id = await CommunityPlace(app, 56.0, 14.66);
        var closed = await CommunityPlace(app, 56.1, 14.66);
        var duplicate = await CommunityPlace(app, 56.2, 14.66);
        var path = $"/api/places/{id}/suggestions";
        using (var noToken = await user.PostAsJsonAsync(path, new { kind = "closed" }, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        await SuggestAndApprove(id, "other", new { text = "Kontrollera skyltarna." });
        await SuggestAndApprove(id, "name", new { name = "Nytt visningsnamn" });
        await SuggestAndApprove(id, "wrong_location", new { lat = 56.0012, lon = 14.6642 });
        await SuggestAndApprove(id, "tag", new { tagKey = "fenced", value = "yes" });
        await SuggestAndApprove(closed, "closed", new { });
        await SuggestAndApprove(duplicate, "duplicate", new { duplicateOf = id });

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var place = await db.Places.SingleAsync(p => p.Id == id, Ct);
        Assert.Equal("Nytt visningsnamn", place.Name);
        Assert.Equal("Importplats", place.ImportedName);
        Assert.Equal(56.0012, place.Location.Y);
        Assert.Equal(56.0, place.ImportedLocation!.Y);
        Assert.Equal("Importplats", (await db.PlaceSourceFacts.SingleAsync(p => p.PlaceId == id, Ct)).Value);
        Assert.Equal("yes", (await db.TagVotes.SingleAsync(v => v.PlaceId == id && v.UserId == owner && v.TagKey == "fenced", Ct)).Value);
        Assert.Equal(PlaceStatus.Closed, (await db.Places.SingleAsync(p => p.Id == closed, Ct)).Status);
        var merged = await db.Places.SingleAsync(p => p.Id == duplicate, Ct);
        Assert.Equal(PlaceStatus.Merged, merged.Status);
        Assert.Equal(id, merged.MergedIntoId);

        async Task SuggestAndApprove(Guid placeId, string kind, object payload)
        {
            var item = await PostCommunity(user, $"/api/places/{placeId}/suggestions", new { kind, payload });
            await DecideCommunity(moderator, "suggestion", item.GetProperty("id").GetGuid(), "approve");
        }
    }

    [DockerFact]
    public async Task Distinct_reports_hide_content_and_moderation_notifies_even_when_email_fails()
    {
        await using var app = await Start(builder => builder.UseSetting("RateLimits:AuthPerMinute", "100"));
        using var moderator = Client(app);
        using var owner = Client(app);
        using var anonymous = Client(app);
        var ownerEmail = Email();
        var ownerId = await RegisterAndLogin(owner, app, ownerEmail);
        await CommunityModerator(moderator, app);
        var place = await CommunityPlace(app, 56.3, 14.11);
        var reviewsPath = $"/api/places/{place}/reviews";
        var review = await PostCommunity(owner, reviewsPath, new { rating = 5, text = "En rapporterad recension." });
        var id = review.GetProperty("id").GetGuid();
        var body = new { targetType = "review", targetId = id, reason = "spam" };
        using (var noCsrf = await anonymous.PostAsJsonAsync("/api/reports", body, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        using (var missingDeclaration = await Mutate(anonymous, HttpMethod.Post, "/api/reports",
            new { targetType = "review", targetId = id, reason = "olagligt", text = "Anmälan" }))
            Assert.Equal(HttpStatusCode.BadRequest, missingDeclaration.StatusCode);
        using (var noText = await Mutate(anonymous, HttpMethod.Post, "/api/reports",
            new { targetType = "review", targetId = id, reason = "olagligt", declaration = true }))
            Assert.Equal(HttpStatusCode.BadRequest, noText.StatusCode);
        using (var validNotice = await Mutate(anonymous, HttpMethod.Post, "/api/reports",
            new
            {
                reason = "olagligt",
                text = "Kontrollera denna länk",
                declaration = true,
                email = "notice@example.test",
                contentUrl = "https://example.test/notice"
            }))
            Assert.Equal(HttpStatusCode.NoContent, validNotice.StatusCode);
        var mail = Mail(app);
        Assert.Contains(mail.ModerationMail, m => m.Email == "notice@example.test");

        for (var index = 0; index < 3; index++)
        {
            using var reporter = Client(app);
            await RegisterAndLogin(reporter, app, Email());
            using var response = await Mutate(reporter, HttpMethod.Post, "/api/reports", body);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            if (index == 0)
            {
                using var repeat = await Mutate(reporter, HttpMethod.Post, "/api/reports", body);
                Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
            }
            Assert.Equal(index == 2 ? 0 : 1, (await Get(anonymous, reviewsPath)).GetProperty("items").GetArrayLength());
        }

        Assert.Contains(mail.ModerationMail, m => m.Email == ownerEmail && m.Body.Contains("Automatiskt beslut", StringComparison.Ordinal));
        var interim = await Get(owner, "/api/me/notifications");
        Assert.Equal(1, interim.GetProperty("unread").GetInt32());
        var noticeId = interim.GetProperty("items")[0].GetProperty("id").GetGuid();
        await Status(anonymous, "/api/me/notifications", HttpStatusCode.Unauthorized);
        using (var noCsrf = await owner.PostAsync($"/api/me/notifications/{noticeId}/read", null, Ct))
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        using (var read = await Mutate(owner, HttpMethod.Post, $"/api/me/notifications/{noticeId}/read"))
            Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);
        Assert.Equal(0, (await Get(owner, "/api/me/notifications")).GetProperty("unread").GetInt32());

        var mailBeforeDecision = mail.ModerationMail.Count;
        using (var noReason = await Mutate(moderator, HttpMethod.Post, $"/api/moderation/review/{id}/decision", new { decision = "hide" }))
            Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Equal(mailBeforeDecision, mail.ModerationMail.Count);
        var pendingReviews = await Get(moderator, "/api/moderation/queue?type=review&status=open");
        var pending = Assert.Single(pendingReviews.GetProperty("items").EnumerateArray(), row => row.GetProperty("id").GetGuid() == id);
        Assert.Equal(3, pending.GetProperty("reportCount").GetInt32());

        mail.FailModerationMail = true;
        await DecideCommunity(moderator, "review", id, "hide", statement: "Recensionen innehöll reklam.");
        Assert.Contains(mail.ModerationMail, m => m.Email == ownerEmail && m.Body.Contains("Recensionen innehöll reklam.", StringComparison.Ordinal));
        var final = await Get(owner, "/api/me/notifications");
        Assert.Equal(1, final.GetProperty("unread").GetInt32());
        Assert.Contains("Begär omprövning", final.GetProperty("items")[0].GetProperty("body").GetString());
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal("hidden", (await db.Reviews.SingleAsync(r => r.Id == id, Ct)).Status);
        Assert.Equal(0, (await db.PlaceAggregates.SingleAsync(a => a.PlaceId == place, Ct)).RatingCount);
        var reports = await db.Reports.Where(r => r.TargetId == id).ToListAsync(Ct);
        Assert.Equal(3, reports.Count);
        Assert.All(reports, r =>
        {
            Assert.Equal("actioned", r.Status);
            Assert.Equal(ownerId, r.TargetOwnerId);
            Assert.Contains("Recensionen innehöll reklam.", r.StatementOfReasons);
        });
        var actions = await db.ModerationActions.Where(a => a.TargetId == id).ToListAsync(Ct);
        Assert.Contains(actions, a => a.Action == "auto_hide" && a.ActorId == null);
        Assert.Contains(actions, a => a.Action == "hide" && a.Reason == DecisionReason && a.ActorId != null);
    }

    [DockerFact]
    public async Task Bans_block_contributions_and_account_deletion_removes_or_anonymizes_community_data()
    {
        await using var app = await Start();
        using var owner = Client(app);
        using var moderator = Client(app);
        var user = await RegisterAndLogin(owner, app, Email());
        await CommunityModerator(moderator, app);
        var place = await CommunityPlace(app, 56.4, 14.11);
        var newPlace = new { name = "En plats att radera", kind = "playground", lat = 56.42, lon = 14.11 };
        var created = (await PostCommunity(owner, "/api/places", newPlace)).GetProperty("id").GetGuid();
        var suggestion = (await PostCommunity(owner, $"/api/places/{place}/suggestions",
            new { kind = "closed" })).GetProperty("id").GetGuid();
        using (var reported = await Mutate(owner, HttpMethod.Post, "/api/reports",
            new { targetType = "place", targetId = place, reason = "felaktig_info", text = "Min personliga uppgift." }))
            Assert.Equal(HttpStatusCode.NoContent, reported.StatusCode);
        await DecideCommunity(moderator, "user", user, "ban", days: 7);
        using (var blocked = await Mutate(owner, HttpMethod.Post, "/api/places", newPlace))
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        using (var blocked = await Mutate(owner, HttpMethod.Post, $"/api/places/{place}/suggestions", new { kind = "name", payload = new { name = "Test" } }))
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        using (var blocked = await Mutate(owner, HttpMethod.Post, $"/api/places/{place}/reviews", new { rating = 5, text = "Test" }))
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        using (var blocked = await Mutate(owner, HttpMethod.Put, $"/api/places/{place}/tag-votes/fenced", new { value = "yes" }))
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        using (var blocked = await Mutate(owner, HttpMethod.Post, "/api/photos/upload-url",
            new { placeId = place, contentType = "image/png", size = 1024, acceptTerms = true }))
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);

        var export = await Get(owner, "/api/me/export");
        var submission = Assert.Single(export.GetProperty("submissions").EnumerateArray());
        Assert.Equal(created, submission.GetProperty("placeId").GetGuid());
        Assert.Equal(newPlace.name, submission.GetProperty("payload").GetProperty("name").GetString());
        Assert.Equal(suggestion, Assert.Single(export.GetProperty("suggestions").EnumerateArray()).GetProperty("id").GetGuid());
        var exportedReport = Assert.Single(export.GetProperty("reports").EnumerateArray());
        Assert.Equal(place, exportedReport.GetProperty("targetId").GetGuid());
        Assert.Equal("Min personliga uppgift.", exportedReport.GetProperty("text").GetString());
        var reportId = exportedReport.GetProperty("id").GetGuid();
        var notification = Assert.Single(export.GetProperty("notifications").EnumerateArray());
        Assert.Contains(DecisionReason, notification.GetProperty("body").GetString());
        using var delete = await Mutate(owner, HttpMethod.Delete, "/api/me", new { password = Password });
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Places.AnyAsync(p => p.Id == created, Ct));
        Assert.False(await db.PlaceSubmissions.AnyAsync(s => s.PlaceId == created, Ct));
        Assert.False(await db.EditSuggestions.AnyAsync(s => s.Id == suggestion, Ct));
        Assert.False(await db.Notifications.AnyAsync(n => n.UserId == user, Ct));
        var report = await db.Reports.SingleAsync(r => r.Id == reportId, Ct);
        Assert.Null(report.ReporterId);
        Assert.Null(report.Text);
    }

    private static async Task<Guid> CommunityModerator(HttpClient client, WebApplicationFactory<Program> app)
    {
        var email = Email();
        await Register(client, email);
        await Confirm(client, app, email);
        await using var scope = app.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var person = (await manager.FindByEmailAsync(email))!;
        Assert.True((await manager.AddToRoleAsync(person, "moderator")).Succeeded);
        using var login = await Login(client, email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return person.Id;
    }

    private static async Task<Guid> CommunityPlace(WebApplicationFactory<Program> app, double lat, double lon)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = Guid.NewGuid();
        var sourceRef = $"osm:way/{id:N}";
        db.Places.Add(new Place
        {
            Id = id,
            Slug = "import-" + id.ToString("N"),
            Name = "Importplats",
            Location = new Point(lon, lat) { SRID = 4326 },
            MunicipalityCode = "1488",
            Source = PlaceSource.Osm,
            SourceRef = sourceRef,
            SourceLicense = "ODbL",
            SourceAttribution = "OpenStreetMap"
        });
        db.PlaceSourceFacts.Add(new PlaceSourceFact
        {
            Id = Guid.NewGuid(),
            PlaceId = id,
            Key = "name",
            Value = "Importplats",
            Source = "osm",
            SourceRef = sourceRef,
            License = "ODbL",
            Attribution = "OpenStreetMap",
            ImportedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(Ct);
        return id;
    }

    private static async Task TrustForModeration(WebApplicationFactory<Program> app, Guid id, Guid place)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(set => set.SetProperty(u => u.CreatedAt, now.AddDays(-8)), Ct);
        db.Photos.AddRange(Enumerable.Range(0, 3).Select(_ => new Photo
        {
            Id = Guid.NewGuid(),
            PlaceId = place,
            UserId = id,
            StorageKey = Guid.NewGuid(),
            UploadKey = Guid.NewGuid(),
            Status = "approved",
            ProcessedAt = now,
            CreatedAt = now,
            ModeratedAt = now
        }));
        await db.SaveChangesAsync(Ct);
    }

    private static async Task<JsonElement> PostCommunity(HttpClient client, string path, object payload)
    {
        using var response = await Mutate(client, HttpMethod.Post, path, payload);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await Json(response);
    }

    private static async Task DecideCommunity(HttpClient client, string type, Guid id, string decision,
        string? statement = null, int? days = null)
    {
        using var response = await Mutate(client, HttpMethod.Post, $"/api/moderation/{type}/{id}/decision",
            new { decision, reason = DecisionReason, statementOfReasons = statement, durationDays = days });
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }
}
