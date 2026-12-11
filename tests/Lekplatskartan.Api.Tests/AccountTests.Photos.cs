using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Photos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Lekplatskartan.Api.Tests;

public sealed partial class AccountTests
{
    [DockerFact]
    public async Task Photo_visibility_moderation_reporting_and_account_erasure()
    {
        using var root = new PhotoRoot();
        await using var app = await StartPhotos(root, new FaceStub([]));
        using var owner = Client(app);
        using var moderator = Client(app);
        using var anonymous = Client(app);
        var ownerId = await RegisterAndLogin(owner, app, Email());
        var place = await PhotoPlace(app);
        var email = Email();
        await RegisterAndLogin(moderator, app, email);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            Assert.True((await users.AddToRoleAsync((await users.FindByEmailAsync(email))!, "moderator")).Succeeded);
        }
        using (var login = await Login(moderator, email))
        {
            login.EnsureSuccessStatusCode();
        }

        var bytes = PhotoImageTests.Picture();
        var (key, id) = await SubmitPhoto(owner, place, bytes);
        await ProcessPhoto(app, id);
        var path = $"/api/places/{place}/photos";
        var own = Assert.Single((await Get(owner, path)).EnumerateArray());
        Assert.Equal("pending", own.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, own.GetProperty("imageUrl").ValueKind);
        Assert.Empty((await Get(anonymous, path)).EnumerateArray());
        var premature = $"/media/{key:N}/{Guid.NewGuid():N}/320.webp";
        await Status(anonymous, premature, HttpStatusCode.NotFound);
        Assert.False(File.Exists(root.File(false, PhotoMedia.OriginalKey(key))));

        var moderatorPath = $"/api/moderation/photos/{id}";
        await Status(owner, "/api/moderation/photos?status=pending", HttpStatusCode.Forbidden);
        await Status(anonymous, moderatorPath + "/preview", HttpStatusCode.Unauthorized);
        await Status(owner, moderatorPath + "/preview", HttpStatusCode.Forbidden);
        await Status(moderator, moderatorPath + "/preview", HttpStatusCode.OK);
        var queue = await Get(moderator, "/api/moderation/photos?status=pending");
        Assert.Contains(queue.EnumerateArray(), photo => photo.GetProperty("id").GetGuid() == id);
        using (var missingCsrf = await moderator.PostAsync(moderatorPath + "/approve", null, Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        }
        using (var approval = await Mutate(moderator, HttpMethod.Post, moderatorPath + "/approve", new { reason = "Bilden är granskad" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, approval.StatusCode);
        }
        var approved = Assert.Single((await Get(anonymous, path)).EnumerateArray());
        var publicUrl = approved.GetProperty("thumbnailUrl").GetString()!;
        Assert.StartsWith("/media/", publicUrl);
        Assert.DoesNotContain(key.ToString("N"), publicUrl);
        Assert.NotEmpty(approved.GetProperty("blurhash").GetString()!);
        using (var image = await anonymous.GetAsync(publicUrl, Ct))
        {
            image.EnsureSuccessStatusCode();
            Assert.Equal("image/webp", image.Content.Headers.ContentType?.MediaType);
            Assert.True(PhotoImages.MatchesSignature(await image.Content.ReadAsByteArrayAsync(Ct), "image/webp"));
        }
        Assert.Equal(ownerId, (await Get(owner, "/api/me")).GetProperty("id").GetGuid());
        var export = await Get(owner, "/api/me/export");
        Assert.Equal(id, Assert.Single(export.GetProperty("photos").EnumerateArray()).GetProperty("id").GetGuid());

        var (_, rejectedId) = await SubmitPhoto(owner, place, bytes);
        await ProcessPhoto(app, rejectedId);
        using (var reject = await Mutate(moderator, HttpMethod.Post, $"/api/moderation/photos/{rejectedId}/reject",
            new { reason = "Ett testbeslut" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, reject.StatusCode);
        }
        var myPhotos = await Get(owner, "/api/me/photos");
        var rejected = Assert.Single(myPhotos.EnumerateArray(), p => p.GetProperty("id").GetGuid() == rejectedId);
        Assert.Equal("rejected", rejected.GetProperty("status").GetString());
        Assert.Equal("Ett testbeslut", rejected.GetProperty("rejectionReason").GetString());
        Assert.Single((await Get(anonymous, path)).EnumerateArray());

        using (var report = await Mutate(anonymous, HttpMethod.Post, $"/api/photos/{id}/reports", new { reason = "visar_barn", text = "Kontrollera bilden", declaration = true }))
        {
            Assert.Equal(HttpStatusCode.NoContent, report.StatusCode);
        }
        Assert.Empty((await Get(anonymous, path)).EnumerateArray());
        await Status(anonymous, publicUrl, HttpStatusCode.NotFound);
        Assert.False(File.Exists(root.File(true, publicUrl["/media/".Length..])));
        var hidden = Assert.Single((await Get(moderator, "/api/moderation/photos?status=hidden")).EnumerateArray(),
            photo => photo.GetProperty("id").GetGuid() == id);
        Assert.Equal("visar_barn", hidden.GetProperty("reports")[0].GetProperty("reason").GetString());
        await Status(moderator, moderatorPath + "/preview", HttpStatusCode.OK);

        var upload = await RequestPhoto(owner, place, "image/png", bytes.Length);
        using (var put = await Put(owner, upload.Url, "image/png", bytes))
        {
            Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        }
        Assert.True(File.Exists(root.File(false, PhotoMedia.OriginalKey(upload.Key))));
        using (var delete = await Mutate(owner, HttpMethod.Delete, "/api/me", new { password = Password }))
        {
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }
        Assert.False(File.Exists(root.File(false, PhotoMedia.OriginalKey(upload.Key))));
        Assert.Empty(Directory.GetFiles(root.Path, "*", SearchOption.AllDirectories));
        await using var verify = app.Services.CreateAsyncScope();
        var db = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Photos.AnyAsync(p => p.UserId == ownerId, Ct));
        Assert.Null((await db.Reports.SingleAsync(p => p.TargetType == "photo" && p.TargetId == id, Ct)).TargetOwnerId);
        Assert.False(await db.PhotoUploads.AnyAsync(p => p.UserId == ownerId, Ct));
    }

    [DockerFact]
    public async Task Missing_photo_original_is_retried_and_processed_when_restored()
    {
        using var root = new PhotoRoot();
        var clock = new PhotoClock();
        await using var app = await StartPhotos(root, new FaceStub([]), builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(clock)));
        using var owner = Client(app);
        await RegisterAndLogin(owner, app, Email());
        var place = await PhotoPlace(app);
        var bytes = PhotoImageTests.Picture();
        var (key, id) = await SubmitPhoto(owner, place, bytes);
        var original = root.File(false, PhotoMedia.OriginalKey(key));
        File.Delete(original);

        await ProcessPhoto(app, id);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var photo = await db.Photos.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        Assert.Equal("pending", photo.Status);
        Assert.Equal("OriginalMissing", photo.LastError);
        Assert.Equal(1, photo.Attempts);
        Assert.NotNull(photo.RetryAt);
        Assert.Equal(clock.Now.AddSeconds(10), photo.RetryAt.Value, TimeSpan.FromMicroseconds(1));
        Assert.Null(photo.ProcessedAt);
        Assert.Null(photo.RejectionReason);

        await File.WriteAllBytesAsync(original, bytes, Ct);
        clock.Now = photo.RetryAt.Value.AddSeconds(1);
        await ProcessPhoto(app, id);

        photo = await db.Photos.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        Assert.Equal("pending", photo.Status);
        Assert.Equal(2, photo.Attempts);
        Assert.NotNull(photo.ProcessedAt);
        Assert.Null(photo.LastError);
        Assert.Null(photo.RejectionReason);
        Assert.True(File.Exists(root.File(false, PhotoMedia.ReviewKey(photo, 320))));
    }

    [DockerFact]
    public async Task Missing_photo_original_is_rejected_after_three_attempts()
    {
        using var root = new PhotoRoot();
        var clock = new PhotoClock();
        await using var app = await StartPhotos(root, new FaceStub([]), builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(clock)));
        using var owner = Client(app);
        await RegisterAndLogin(owner, app, Email());
        var place = await PhotoPlace(app);
        var (key, id) = await SubmitPhoto(owner, place, PhotoImageTests.Picture());
        File.Delete(root.File(false, PhotoMedia.OriginalKey(key)));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            await ProcessPhoto(app, id);
            var pending = await db.Photos.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
            Assert.Equal("pending", pending.Status);
            Assert.Equal(attempt, pending.Attempts);
            Assert.NotNull(pending.RetryAt);
            Assert.Equal(clock.Now.AddSeconds(attempt * 10), pending.RetryAt.Value, TimeSpan.FromMicroseconds(1));
            clock.Now = pending.RetryAt.Value.AddSeconds(1);
        }

        await ProcessPhoto(app, id);
        var photo = await db.Photos.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        Assert.Equal("rejected", photo.Status);
        Assert.Equal(3, photo.Attempts);
        Assert.Equal("OriginalMissing", photo.LastError);
        Assert.Equal("Originalfilen saknas eller har gått ut.", photo.RejectionReason);
        Assert.NotNull(photo.ProcessedAt);
    }

    [DockerFact]
    public async Task Missing_photo_original_past_retention_is_rejected_on_the_first_attempt()
    {
        using var root = new PhotoRoot();
        var clock = new PhotoClock();
        await using var app = await StartPhotos(root, new FaceStub([]), builder => builder
            .UseSetting("Photos:RetentionHours", "2")
            .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock)));
        using var owner = Client(app);
        await RegisterAndLogin(owner, app, Email());
        var place = await PhotoPlace(app);
        var (key, id) = await SubmitPhoto(owner, place, PhotoImageTests.Picture());
        File.Delete(root.File(false, PhotoMedia.OriginalKey(key)));
        clock.Now = clock.Now.AddHours(3);

        await ProcessPhoto(app, id);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var photo = await db.Photos.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        Assert.Equal("rejected", photo.Status);
        Assert.Equal(1, photo.Attempts);
        Assert.Equal("Originalfilen saknas eller har gått ut.", photo.RejectionReason);
        Assert.NotNull(photo.ProcessedAt);
        Assert.Null(photo.RetryAt);
    }

    [DockerFact]
    public async Task Upload_rejects_bad_terms_size_mime_bytes_users_and_tokens()
    {
        using var root = new PhotoRoot();
        var clock = new PhotoClock();
        await using var app = await StartPhotos(root, new FaceStub([]), builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(clock)));
        using var owner = Client(app);
        using var other = Client(app);
        using var anonymous = Client(app);
        await RegisterAndLogin(owner, app, Email());
        await RegisterAndLogin(other, app, Email());
        var placeId = await PhotoPlace(app);
        var bytes = PhotoImageTests.Picture();
        const string endpoint = "/api/photos/upload-url";
        foreach (var request in new[]
        {
            new { placeId, contentType = "image/png", size = 10L, acceptTerms = false },
            new { placeId, contentType = "image/svg+xml", size = 10L, acceptTerms = true },
            new { placeId, contentType = "image/webp", size = 10 * 1024 * 1024 + 1L, acceptTerms = true },
            new { placeId, contentType = "image/webp", size = 0L, acceptTerms = true }
        })
        {
            using var invalid = await Mutate(owner, HttpMethod.Post, endpoint, request);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        var valid = new { placeId, contentType = "image/png", size = bytes.Length, acceptTerms = true };
        using (var notSignedIn = await Mutate(anonymous, HttpMethod.Post, endpoint, valid))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, notSignedIn.StatusCode);
        }
        using (var missingCsrf = await owner.PostAsJsonAsync(endpoint, valid, Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        }

        var (key, url) = await RequestPhoto(owner, placeId, "image/png", bytes.Length);
        using (var forged = await Put(owner, url.Split('=')[0] + "=forged", "image/png", bytes))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        }
        using (var wrongUser = await Put(other, url, "image/png", bytes))
        {
            Assert.Equal(HttpStatusCode.Forbidden, wrongUser.StatusCode);
        }
        using (var wrongType = await Put(owner, url, "image/jpeg", bytes))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);
        }
        using (var tooLong = await Put(owner, url, "image/png", [.. bytes, 0]))
        {
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        }
        using (var fake = await Put(owner, url, "image/png", new byte[bytes.Length]))
        {
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, fake.StatusCode);
        }
        using (var noFile = await Mutate(owner, HttpMethod.Post, "/api/photos", new { placeId, key, acceptTerms = true }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noFile.StatusCode);
        }
        clock.Now = clock.Now.AddMinutes(11);
        using (var expired = await Put(owner, url, "image/png", bytes))
        {
            Assert.Equal(HttpStatusCode.Forbidden, expired.StatusCode);
        }
    }

    [DockerFact]
    public async Task Upload_rate_limit_is_partitioned_by_account()
    {
        using var root = new PhotoRoot();
        await using var app = await StartPhotos(root, new FaceStub([]), builder => builder.UseSetting("RateLimits:PhotoUploadsPerMinute", "1"));
        using var first = Client(app);
        using var second = Client(app);
        await RegisterAndLogin(first, app, Email());
        await RegisterAndLogin(second, app, Email());
        var placeId = await PhotoPlace(app);
        await RequestPhoto(first, placeId, "image/png", 100);
        using var limited = await Mutate(first, HttpMethod.Post, "/api/photos/upload-url",
            new { placeId, contentType = "image/png", size = 100, acceptTerms = true });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        await RequestPhoto(second, placeId, "image/png", 100);
    }

    [DockerFact]
    public async Task Moderator_blurs_private_variants_before_approving()
    {
        using var root = new PhotoRoot();
        var adminEmail = Email();
        await using var app = await StartPhotos(root, new FaceStub([new SKRect(36, 12, 92, 82)]), builder =>
            builder.UseSetting("Auth:AdminEmails:0", adminEmail));
        using var owner = Client(app);
        using var visitor = Client(app);
        using var admin = Client(app);
        await RegisterAndLogin(owner, app, Email());
        await RegisterAndLogin(admin, app, adminEmail);
        var place = await PhotoPlace(app);
        var (_, id) = await SubmitPhoto(owner, place, PhotoImageTests.Picture());
        await ProcessPhoto(app, id);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var before = await db.Photos.AsNoTracking().SingleAsync(p => p.Id == id, Ct);

        using var blur = await Mutate(admin, HttpMethod.Post, $"/api/moderation/photos/{id}/blur", new { reason = "Ansikten ska döljas" });
        Assert.Equal(HttpStatusCode.NoContent, blur.StatusCode);
        var current = await db.Photos.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        Assert.Equal(1, current.ReviewRevision);
        Assert.False(File.Exists(root.File(false, PhotoMedia.ReviewKey(before, 1600))));
        var listing = $"/api/places/{place}/photos";
        Assert.Empty((await Get(visitor, listing)).EnumerateArray());

        using var approve = await Mutate(admin, HttpMethod.Post, $"/api/moderation/photos/{id}/approve", new { reason = "Bilden är granskad" });
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
        Assert.Single((await Get(visitor, listing)).EnumerateArray());
        using var result = SKBitmap.Decode(root.File(true, PhotoMedia.PublicKey(current, 1600)));
        Assert.InRange(result.GetPixel(52, 48).Blue, 10, 160);
    }

    [DockerFact]
    public Task Trusted_face_is_held_under_review_policy() => VerifyPolicy("Review", true, "pending", false);

    [DockerFact]
    public Task Trusted_face_is_blurred_and_delivered_from_the_configured_media_domain() => VerifyPolicy("Blur", true, "approved", true);

    [DockerFact]
    public Task Trusted_photo_without_a_face_is_auto_approved() => VerifyPolicy("Blur", false, "approved", false);

    [DockerFact]
    public Task Unknown_face_check_requires_review_even_for_trusted_users() => VerifyPolicy("Review", null, "pending", false);

    private async Task VerifyPolicy(string policy, bool? face, string status, bool blurred)
    {
        using var root = new PhotoRoot();
        IReadOnlyList<SKRect>? faces = face is null ? null : face.Value ? [new SKRect(36, 12, 92, 82)] : [];
        await using var app = await StartPhotos(root, new FaceStub(faces), builder => builder
            .UseSetting("Community:TrustedAccountAgeDays", "0").UseSetting("Photos:FacePolicy", policy).UseSetting("Media:BaseUrl", "https://img.example.test/photos"));
        using var owner = Client(app);
        using var visitor = Client(app);
        var user = await RegisterAndLogin(owner, app, Email());
        var place = await PhotoPlace(app);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Photos.AddRange(Enumerable.Range(0, 3).Select(_ => new Photo
        {
            Id = Guid.NewGuid(),
            StorageKey = Guid.NewGuid(),
            UploadKey = Guid.NewGuid(),
            Status = "approved",
            UserId = user,
            PlaceId = place,
            CreatedAt = DateTimeOffset.UtcNow,
            ProcessedAt = DateTimeOffset.UtcNow,
            ModeratedAt = DateTimeOffset.UtcNow
        }));
        await db.SaveChangesAsync(Ct);

        var (_, id) = await SubmitPhoto(owner, place, PhotoImageTests.Picture());
        await ProcessPhoto(app, id);
        var photo = await db.Photos.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        Assert.Equal(status, photo.Status);
        Assert.Equal(face, photo.FaceDetected);
        using var flags = JsonDocument.Parse(photo.Flags);
        Assert.Equal(blurred, flags.RootElement.GetProperty("blurred").GetBoolean());
        Assert.Equal(face is null, flags.RootElement.GetProperty("faceCheckUnknown").GetBoolean());

        if (blurred)
        {
            using var review = SKBitmap.Decode(root.File(false, PhotoMedia.ReviewKey(photo, 1600)));
            Assert.InRange(review.GetPixel(52, 48).Blue, 10, 160);
            Assert.InRange(review.GetPixel(8, 48).Red, 245, 255);
        }

        using var response = await visitor.GetAsync($"/api/places/{place}/photos", Ct);
        Assert.Contains("https://img.example.test", response.Headers.GetValues("Content-Security-Policy").Single());
        var visible = (await Json(response)).EnumerateArray().Where(p => p.GetProperty("id").GetGuid() == id).ToArray();
        if (status == "approved")
        {
            var url = Assert.Single(visible).GetProperty("imageUrl").GetString();
            Assert.Equal($"https://img.example.test/photos/{PhotoMedia.PublicKey(photo, 1600)}", url);
            Assert.True(File.Exists(root.File(true, PhotoMedia.PublicKey(photo, 1600))));
        }
        else
        {
            Assert.Empty(visible);
            Assert.False(File.Exists(root.File(true, PhotoMedia.PublicKey(photo, 1600))));
        }
    }

    [DockerFact]
    public async Task Sweep_removes_old_unsubmitted_originals_and_keeps_recent_files()
    {
        using var root = new PhotoRoot();
        await using var app = await StartPhotos(root, new FaceStub([]), builder => builder.UseSetting("Photos:RetentionHours", "2"));
        await using var scope = app.Services.CreateAsyncScope();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        using var client = Client(app);
        var user = await RegisterAndLogin(client, app, Email());
        var place = await PhotoPlace(app);
        var key = Guid.NewGuid();
        db.Photos.Add(new Photo
        {
            Id = Guid.NewGuid(),
            StorageKey = Guid.NewGuid(),
            UploadKey = key,
            PlaceId = place,
            UserId = user,
            CreatedAt = DateTimeOffset.UtcNow,
            ContentType = "image/png",
            Size = 1
        });
        await db.SaveChangesAsync(Ct);
        var first = PhotoMedia.OriginalKey(key);
        var second = PhotoMedia.OriginalKey(Guid.NewGuid());
        var abandoned = PhotoMedia.OriginalKey(Guid.NewGuid());
        using var stream = new MemoryStream([1]);
        await storage.Write(false, first, stream, "image/png", Ct);
        stream.Position = 0;
        await storage.Write(false, second, stream, "image/png", Ct);
        stream.Position = 0;
        await storage.Write(false, abandoned, stream, "image/png", Ct);
        File.SetLastWriteTimeUtc(root.File(false, first), DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(root.File(false, abandoned), DateTime.UtcNow.AddMinutes(-2));
        await scope.ServiceProvider.GetRequiredService<PhotoCleanup>().Sweep(Ct);

        Assert.Null(await storage.Stat(false, first, Ct));
        Assert.Null(await storage.Stat(false, abandoned, Ct));
        Assert.NotNull(await storage.Stat(false, second, Ct));
    }

    [DockerFact]
    public async Task Registration_rolls_back_user_and_role_when_confirmation_email_fails()
    {
        var sender = new FailOnceEmail();
        await using var app = await Start(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IEmailSender<AppUser>>(sender)));
        using var client = Client(app);
        var email = Email();
        using var failure = await Mutate(client, HttpMethod.Post, "/api/auth/register",
            new { email, password = Password, displayName = "Testkonto", acceptTerms = true, confirmAdult = true });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.Equal("Kunde inte skicka bekräftelsemejl, försök igen", (await Json(failure)).GetProperty("title").GetString());
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Users.AnyAsync(u => u.Email == email, Ct));
        Assert.False(await db.UserRoles.AnyAsync(r => r.UserId == sender.FirstUser, Ct));
        await Register(client, email);
    }

    private Task<WebApplicationFactory<Program>> StartPhotos(PhotoRoot root, IFaceDetector detector, Action<IWebHostBuilder>? configure = null)
        => Start(builder =>
        {
            builder.UseSetting("Photos:RunJobs", "false").UseSetting("Storage:FileSystem:Root", root.Path);
            builder.ConfigureTestServices(services => services.AddSingleton(detector));
            configure?.Invoke(builder);
        });

    private static async Task<Guid> PhotoPlace(WebApplicationFactory<Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var place = NewPlace(Lekplatskartan.Domain.PlaceStatus.Active);
        db.Places.Add(place);
        await db.SaveChangesAsync(Ct);
        return place.Id;
    }

    private static async Task ProcessPhoto(WebApplicationFactory<Program> app, Guid id)
    {
        await using var scope = app.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<IPhotoProcessor>().ProcessPhoto(id, Ct));
    }

    private static async Task<(Guid Key, string Url)> RequestPhoto(HttpClient client, Guid placeId, string contentType, int size)
    {
        using var response = await Mutate(client, HttpMethod.Post, "/api/photos/upload-url", new { placeId, contentType, size, acceptTerms = true });
        response.EnsureSuccessStatusCode();
        var json = await Json(response);
        return (json.GetProperty("key").GetGuid(), json.GetProperty("uploadUrl").GetString()!);
    }

    private static async Task<HttpResponseMessage> Put(HttpClient client, string path, string contentType, byte[] bytes)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = new ByteArrayContent(bytes) };
        request.Headers.Add(CsrfHeader, await Token(client));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<(Guid Key, Guid Id)> SubmitPhoto(HttpClient client, Guid placeId, byte[] picture)
    {
        var (key, url) = await RequestPhoto(client, placeId, "image/png", picture.Length);
        using var put = await Put(client, url, "image/png", picture);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        using var submit = await Mutate(client, HttpMethod.Post, "/api/photos", new { placeId, key, acceptTerms = true });
        Assert.Equal(HttpStatusCode.Accepted, submit.StatusCode);
        return (key, (await Json(submit)).GetProperty("id").GetGuid());
    }

    private static async Task<JsonElement> Get(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        response.EnsureSuccessStatusCode();
        return await Json(response);
    }

    private sealed class PhotoRoot : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lekplatskartan-photos-");
        public string Path => _root.FullName;
        public string File(bool isPublic, string key) => System.IO.Path.Combine(Path, isPublic ? "public" : "quarantine", key);
        public void Dispose() => _root.Delete(recursive: true);
    }

    private sealed class PhotoClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FaceStub(IReadOnlyList<SKRect>? faces) : IFaceDetector
    {
        public IReadOnlyList<SKRect>? Detect(SKBitmap bitmap) => faces;
    }

    private sealed class FailOnceEmail : IEmailSender<AppUser>
    {
        public Guid FirstUser { get; private set; }

        public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink)
        {
            if (FirstUser == Guid.Empty)
            {
                FirstUser = user.Id;
                throw new IOException("Pickup directory unavailable.");
            }
            return Task.CompletedTask;
        }

        public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink) => throw new NotSupportedException();
        public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode) => throw new NotSupportedException();
    }
}
