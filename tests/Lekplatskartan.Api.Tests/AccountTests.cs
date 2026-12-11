using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetTopologySuite.Geometries;

namespace Lekplatskartan.Api.Tests;

public sealed partial class AccountTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    private const string Password = "Lekplats!2026";
    private const string CsrfHeader = "X-XSRF-TOKEN";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [DockerFact]
    public async Task Register_confirm_login_and_logout_with_identity_v3_hash()
    {
        await using var app = await Start();
        using var client = Client(app);
        var email = Email();
        using var wrong = await Mutate(client, HttpMethod.Post, "/api/auth/register",
            new { email, password = Password, displayName = "Test", acceptTerms = false, confirmAdult = false });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        var validation = (await Json(wrong)).GetProperty("errors");
        Assert.True(validation.TryGetProperty("acceptTerms", out _));
        Assert.True(validation.TryGetProperty("confirmAdult", out _));

        await Register(client, email);
        using var unconfirmed = await Login(client, email);
        Assert.Equal(HttpStatusCode.Forbidden, unconfirmed.StatusCode);
        using var invalid = await Login(client, email, "bad-password");
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        await Confirm(client, app, email);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = Assert.IsType<AppUser>(await users.FindByEmailAsync(email));
            Assert.NotEqual(Password, user.PasswordHash);
            Assert.Equal(0x01, Convert.FromBase64String(user.PasswordHash!)[0]);
            Assert.Equal(user.CreatedAt, user.AcceptedTermsAt);
            Assert.Equal(user.CreatedAt, user.ConfirmedAdultAt);
        }

        using var login = await Login(client, email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"), value => value.StartsWith("__Host-lekplatskartan="));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);

        using var me = await client.GetAsync("/api/me", Ct);
        var profile = await Json(me);
        Assert.Equal(email, profile.GetProperty("email").GetString());
        Assert.True(profile.GetProperty("emailConfirmed").GetBoolean());
        Assert.True(profile.GetProperty("hasPassword").GetBoolean());
        Assert.Equal("user", profile.GetProperty("roles")[0].GetString());
        Assert.Equal("no-store", me.Headers.CacheControl?.ToString());

        using var update = await Mutate(client, HttpMethod.Put, "/api/me", new { displayName = "  Nytt namn  " });
        Assert.Equal("Nytt namn", (await Json(update)).GetProperty("displayName").GetString());
        using var logout = await Mutate(client, HttpMethod.Post, "/api/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        await Status(client, "/api/me", HttpStatusCode.Unauthorized);
    }

    [DockerFact]
    public async Task Password_lockout_and_reset()
    {
        await using var app = await Start(builder => builder.UseSetting("RateLimits:AuthPerMinute", "20"));
        using var client = Client(app);
        var email = Email();
        await Register(client, email);
        await Confirm(client, app, email);
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var invalid = await Login(client, email, "invalid-password");
            Assert.Equal(attempt == 5 ? (HttpStatusCode)423 : HttpStatusCode.Unauthorized, invalid.StatusCode);
        }
        using var locked = await Login(client, email);
        Assert.Equal((HttpStatusCode)423, locked.StatusCode);

        using var forgot = await Mutate(client, HttpMethod.Post, "/api/auth/forgot-password", new { email });
        Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        var reset = new Uri(Mail(app).Links[email]);
        var parameters = QueryHelpers.ParseQuery(reset.Query);
        using var result = await Mutate(client, HttpMethod.Post, "/api/auth/reset-password",
            new { userId = parameters["userId"].ToString(), code = parameters["code"].ToString(), password = "Nytt!Lekplats2026" });
        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        using var oldPassword = await Login(client, email);
        Assert.Equal(HttpStatusCode.Unauthorized, oldPassword.StatusCode);
        using var newPassword = await Login(client, email, "Nytt!Lekplats2026");
        Assert.Equal(HttpStatusCode.OK, newPassword.StatusCode);
    }

    [DockerFact]
    public async Task Role_changes_revoke_old_sessions_and_authorize_moderators_and_admins()
    {
        var adminEmail = Email();
        await using var app = await Start(builder => builder.UseSetting("Auth:AdminEmails:0", adminEmail.ToUpperInvariant()));
        using var client = Client(app);
        using var admin = Client(app);
        await Status(client, "/api/me", HttpStatusCode.Unauthorized);
        await Status(client, "/api/me/favorites", HttpStatusCode.Unauthorized);
        await Status(client, "/api/moderation/ping", HttpStatusCode.Unauthorized);
        var email = Email();
        var userId = await RegisterAndLogin(client, app, email);
        await Status(client, "/api/moderation/ping", HttpStatusCode.Forbidden);
        await Status(client, "/api/admin/users", HttpStatusCode.Forbidden);
        using var forbidden = await Mutate(client, HttpMethod.Put, $"/api/admin/users/{userId}/roles", new { roles = new[] { "admin" } });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        await RegisterAndLogin(admin, app, adminEmail);
        await Status(admin, "/api/moderation/ping", HttpStatusCode.OK);
        using var listing = await admin.GetAsync("/api/admin/users?page=1&pageSize=100", Ct);
        Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
        Assert.Contains((await Json(listing)).GetProperty("users").EnumerateArray(),
            user => user.GetProperty("email").GetString() == adminEmail &&
                user.GetProperty("roles").EnumerateArray().Any(role => role.GetString() == "admin"));

        using var assign = await Mutate(admin, HttpMethod.Put, $"/api/admin/users/{userId}/roles", new { roles = new[] { "user", "moderator" } });
        Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);
        await Status(client, "/api/me", HttpStatusCode.Unauthorized);
        using var login = await Login(client, email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await Status(client, "/api/moderation/ping", HttpStatusCode.OK);
        await Status(client, "/api/admin/users", HttpStatusCode.Forbidden);
    }

    [DockerFact]
    public async Task Antiforgery_rejects_missing_invalid_and_anonymous_tokens()
    {
        await using var app = await Start();
        using var client = Client(app);
        using var noToken = await client.PostAsJsonAsync("/api/auth/login", new { email = Email(), password = Password }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        var anonymousToken = await Token(client);
        await RegisterAndLogin(client, app, Email());
        using var badToken = await Mutate(client, HttpMethod.Put, "/api/me", new { displayName = "Test" }, "bogus");
        Assert.Equal(HttpStatusCode.BadRequest, badToken.StatusCode);
        using var staleToken = await Mutate(client, HttpMethod.Put, "/api/me", new { displayName = "Test" }, anonymousToken);
        Assert.Equal(HttpStatusCode.BadRequest, staleToken.StatusCode);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Users.AnyAsync(user => user.DisplayName == "Test", Ct));
    }

    [DockerFact]
    public async Task Favorites_and_contributions_are_exported_and_deleted_with_all_identity_rows()
    {
        await using var app = await Start();
        using var client = Client(app);
        using var secondSession = Client(app);
        var email = Email();
        var id = await RegisterAndLogin(client, app, email);
        using var secondLogin = await Login(secondSession, email);
        Assert.Equal(HttpStatusCode.OK, secondLogin.StatusCode);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = Assert.IsType<AppUser>(await users.FindByIdAsync(id.ToString()));
        Assert.True((await users.AddLoginAsync(user, new UserLoginInfo("Google", id.ToString(), "Google"))).Succeeded);
        Assert.True((await users.AddClaimAsync(user, new Claim("test", "personal"))).Succeeded);
        Assert.True((await users.SetAuthenticationTokenAsync(user, "Google", "test-token", "personal-token")).Succeeded);
        var active = NewPlace(PlaceStatus.Active);
        var hidden = NewPlace(PlaceStatus.Hidden);
        db.Places.AddRange(active, hidden);
        await db.SaveChangesAsync(Ct);

        var route = $"/api/me/favorites/{active.Id}";
        using var unknown = await Mutate(client, HttpMethod.Put, $"/api/me/favorites/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using var unavailable = await Mutate(client, HttpMethod.Put, $"/api/me/favorites/{hidden.Id}");
        Assert.Equal(HttpStatusCode.NotFound, unavailable.StatusCode);
        var token = await Token(client);
        using var add = await Mutate(client, HttpMethod.Put, route, token: token);
        using var retry = await Mutate(client, HttpMethod.Put, route, token: token);
        Assert.Equal(HttpStatusCode.NoContent, add.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        using var list = await client.GetAsync("/api/me/favorites", Ct);
        var favorite = Assert.Single((await Json(list)).EnumerateArray());
        Assert.Equal(active.Id, favorite.GetProperty("id").GetGuid());
        Assert.Equal(12.22, favorite.GetProperty("lon").GetDouble());
        using var remove = await Mutate(client, HttpMethod.Delete, route, token: token);
        using var removeAgain = await Mutate(client, HttpMethod.Delete, route, token: token);
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, removeAgain.StatusCode);
        using var empty = await client.GetAsync("/api/me/favorites", Ct);
        Assert.Empty((await Json(empty)).EnumerateArray());
        using var addBack = await Mutate(client, HttpMethod.Put, route, token: token);
        Assert.Equal(HttpStatusCode.NoContent, addBack.StatusCode);

        using var vote = await Mutate(client, HttpMethod.Put, $"/api/places/{active.Id}/tag-votes/fenced", new { value = "yes" });
        Assert.Equal(HttpStatusCode.OK, vote.StatusCode);
        using var review = await Mutate(client, HttpMethod.Post, $"/api/places/{active.Id}/reviews",
            new { rating = 5, text = "En personlig recension", visitedOn = "2024-06-08", childAgeGroup = "2_4" });
        Assert.Equal(HttpStatusCode.Created, review.StatusCode);

        using var export = await client.GetAsync("/api/me/export", Ct);
        Assert.Contains("attachment", export.Content.Headers.ContentDisposition?.ToString());
        var data = await Json(export);
        Assert.Equal(email, data.GetProperty("profile").GetProperty("email").GetString());
        Assert.Equal("Google", data.GetProperty("profile").GetProperty("externalLogins")[0].GetProperty("provider").GetString());
        Assert.Equal(active.Id, data.GetProperty("favorites")[0].GetProperty("placeId").GetGuid());
        var exportedVote = Assert.Single(data.GetProperty("tagVotes").EnumerateArray());
        Assert.Equal(active.Id, exportedVote.GetProperty("placeId").GetGuid());
        Assert.Equal("fenced", exportedVote.GetProperty("tagKey").GetString());
        Assert.Equal("yes", exportedVote.GetProperty("value").GetString());
        var exportedReview = Assert.Single(data.GetProperty("reviews").EnumerateArray());
        Assert.Equal(active.Id, exportedReview.GetProperty("placeId").GetGuid());
        Assert.Equal(5, exportedReview.GetProperty("rating").GetInt32());
        Assert.Equal("En personlig recension", exportedReview.GetProperty("text").GetString());
        Assert.Equal("2024-06-08", exportedReview.GetProperty("visitedOn").GetString());
        Assert.Equal("2_4", exportedReview.GetProperty("childAgeGroup").GetString());
        Assert.DoesNotContain("personal-token", data.GetRawText());
        Assert.DoesNotContain("passwordHash", data.GetRawText());

        using var badPassword = await Mutate(client, HttpMethod.Delete, "/api/me", new { password = "incorrect" });
        Assert.Equal(HttpStatusCode.BadRequest, badPassword.StatusCode);
        using var deleted = await Mutate(client, HttpMethod.Delete, "/api/me", new { password = Password });
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await Status(client, "/api/me", HttpStatusCode.Unauthorized);
        await Status(secondSession, "/api/me", HttpStatusCode.Unauthorized);

        Assert.False(await db.Users.AnyAsync(u => u.Id == id, Ct));
        Assert.False(await db.Favorites.AnyAsync(f => f.UserId == id, Ct));
        Assert.False(await db.UserLogins.AnyAsync(l => l.UserId == id, Ct));
        Assert.False(await db.UserTokens.AnyAsync(t => t.UserId == id, Ct));
        Assert.False(await db.UserClaims.AnyAsync(c => c.UserId == id, Ct));
        Assert.False(await db.UserRoles.AnyAsync(r => r.UserId == id, Ct));
        Assert.False(await db.TagVotes.AnyAsync(v => v.UserId == id, Ct));
        Assert.False(await db.Reviews.AnyAsync(r => r.UserId == id, Ct));
        Assert.True(await db.Places.AnyAsync(p => p.Id == active.Id, Ct));
        var aggregate = await db.PlaceAggregates.SingleAsync(a => a.PlaceId == active.Id, Ct);
        Assert.Equal(0, aggregate.RatingCount);
        Assert.Null(aggregate.RatingAvg);
        Assert.Empty(Aggregation.Read(aggregate.TagConsensus));
    }

    [Fact]
    public async Task Auth_rate_limit_returns_429_and_retry_after()
    {
        await using var app = Create(builder => builder.UseSetting("RateLimits:AuthPerMinute", "2"));
        using var client = Client(app);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var response = await Mutate(client, HttpMethod.Post, "/api/auth/login", new { email = "", password = "" });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        using var limited = await Mutate(client, HttpMethod.Post, "/api/auth/login", new { email = "", password = "" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        await Status(client, "/api/info", HttpStatusCode.OK);
    }

    [Fact]
    public async Task Google_is_absent_without_complete_credentials()
    {
        await using var app = Create(builder => builder.UseSetting("Authentication:Google:ClientId", "test-client"));
        using var client = Client(app);
        using var response = await client.GetAsync("/api/auth/providers", Ct);
        Assert.False((await Json(response)).GetProperty("google").GetBoolean());
        Assert.Null(await app.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetSchemeAsync("Google"));
        await Status(client, "/api/auth/external/google", HttpStatusCode.ServiceUnavailable);
    }

    [Theory]
    [InlineData("https://elsewhere.example/")]
    [InlineData("//elsewhere.example/")]
    [InlineData("/\\elsewhere.example/")]
    [InlineData("/%2felsewhere.example/")]
    public async Task Configured_google_handler_rejects_non_local_return_urls(string target)
    {
        await using var app = Create(ConfigureGoogle);
        using var client = Client(app);
        using var response = await client.GetAsync("/api/auth/providers", Ct);
        Assert.True((await Json(response)).GetProperty("google").GetBoolean());
        var scheme = await app.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetSchemeAsync("Google");
        Assert.Equal(typeof(GoogleHandler), scheme?.HandlerType);
        var options = app.Services.GetRequiredService<IOptionsMonitor<GoogleOptions>>().Get("Google");
        Assert.Equal("/signin-google", options.CallbackPath.Value);
        Assert.Contains("openid", options.Scope);
        Assert.Contains("email", options.Scope);
        Assert.Contains("profile", options.Scope);
        await Status(client, QueryHelpers.AddQueryString("/api/auth/external/google", "returnUrl", target), HttpStatusCode.BadRequest);
    }

    [DockerFact]
    public async Task Google_challenge_callback_registration_signin_and_deletion_use_identity()
    {
        var email = Email();
        await using var app = await Start(builder =>
        {
            ConfigureGoogle(builder);
            builder.ConfigureTestServices(services => services.Configure<GoogleOptions>("Google", options =>
                options.Backchannel = new HttpClient(new GoogleBackchannel(email))));
        });
        using var client = Client(app);
        Assert.Equal("/registrera?google=1", await GoogleCallback(client, "/favoriter"));
        await Status(client, "/api/me", HttpStatusCode.Unauthorized);
        using var missingChecks = await Mutate(client, HttpMethod.Post, "/api/auth/external/google/complete",
            new { displayName = "Google", acceptTerms = true, confirmAdult = false });
        Assert.Equal(HttpStatusCode.BadRequest, missingChecks.StatusCode);

        using var complete = await Mutate(client, HttpMethod.Post, "/api/auth/external/google/complete",
            new { displayName = "Google", acceptTerms = true, confirmAdult = true });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var result = await Json(complete);
        var user = result.GetProperty("user");
        Assert.Equal("/favoriter", result.GetProperty("returnUrl").GetString());
        Assert.Equal(email, user.GetProperty("email").GetString());
        Assert.True(user.GetProperty("emailConfirmed").GetBoolean());
        Assert.False(user.GetProperty("hasPassword").GetBoolean());

        using var logout = await Mutate(client, HttpMethod.Post, "/api/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal("/profil", await GoogleCallback(client, "/profil"));
        await Status(client, "/api/me", HttpStatusCode.OK);
        using var badDelete = await Mutate(client, HttpMethod.Delete, "/api/me", new { confirmation = "radera" });
        Assert.Equal(HttpStatusCode.BadRequest, badDelete.StatusCode);
        using var delete = await Mutate(client, HttpMethod.Delete, "/api/me", new { confirmation = "RADERA" });
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        await Status(client, "/api/me", HttpStatusCode.Unauthorized);
    }

    [DockerFact]
    public async Task Google_links_existing_email_only_from_authenticated_profile()
    {
        var email = Email();
        await using var app = await Start(builder =>
        {
            ConfigureGoogle(builder);
            builder.ConfigureTestServices(services => services.Configure<GoogleOptions>("Google", options =>
                options.Backchannel = new HttpClient(new GoogleBackchannel(email))));
        });
        using var client = Client(app);
        await Register(client, email);
        await Confirm(client, app, email);
        Assert.Equal("/logga-in?google=existing", await GoogleCallback(client, "/profil"));
        await Status(client, "/api/me", HttpStatusCode.Unauthorized);
        using var login = await Login(client, email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("/profil?google=link", await GoogleCallback(client, "/profil", link: true));
        using var linked = await Mutate(client, HttpMethod.Post, "/api/auth/external/google/link");
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
        Assert.Equal("Google", (await Json(linked)).GetProperty("externalLogins")[0].GetProperty("provider").GetString());
    }

    private static async Task<string?> GoogleCallback(HttpClient client, string target, bool link = false)
    {
        var path = link ? "/api/auth/external/google?link=true" : "/api/auth/external/google";
        using var challenge = await client.GetAsync(QueryHelpers.AddQueryString(path, "returnUrl", target), Ct);
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        var authorization = challenge.Headers.Location!;
        Assert.Equal("accounts.google.com", authorization.Host);
        var query = QueryHelpers.ParseQuery(authorization.Query);
        Assert.Equal("https://localhost/signin-google", query["redirect_uri"].ToString());
        Assert.NotEmpty(query["code_challenge"].ToString());
        using var callback = await client.GetAsync(QueryHelpers.AddQueryString("/signin-google",
            new Dictionary<string, string?> { ["state"] = query["state"].ToString(), ["code"] = "test-code" }), Ct);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        using var finish = await client.GetAsync(callback.Headers.Location, Ct);
        Assert.Equal(HttpStatusCode.Redirect, finish.StatusCode);
        return finish.Headers.Location?.OriginalString;
    }

    private static void ConfigureGoogle(IWebHostBuilder builder) => builder
        .UseSetting("Authentication:Google:ClientId", "test-client").UseSetting("Authentication:Google:ClientSecret", "test-secret");

    private async Task<WebApplicationFactory<Program>> Start(Action<IWebHostBuilder>? configure = null)
    {
        var connection = await postgis.StartAsync(Ct);
        return Create(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", connection).UseSetting("Database:MigrateOnStartup", "true");
            configure?.Invoke(builder);
        });
    }

    private static WebApplicationFactory<Program> Create(Action<IWebHostBuilder> configure)
    {
        var factory = new WebApplicationFactory<Program>();
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Database:MigrateOnStartup", "false")
                .UseSetting("Auth:RequireConfirmedEmail", "true").UseSetting("Auth:AllowHttp", "false");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<CapturedEmail>();
                services.AddSingleton<IEmailSender<AppUser>>(sp => sp.GetRequiredService<CapturedEmail>());
            });
            configure(builder);
        });
    }

    private static HttpClient Client(WebApplicationFactory<Program> app) => app.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private static string Email() => $"test-{Guid.NewGuid():N}@example.test";

    private static async Task Register(HttpClient client, string email)
    {
        using var response = await Mutate(client, HttpMethod.Post, "/api/auth/register",
            new { email, password = Password, displayName = "Testkonto", acceptTerms = true, confirmAdult = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task Confirm(HttpClient client, WebApplicationFactory<Program> app, string email)
    {
        using var response = await client.GetAsync(Mail(app).Links[email], Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/bekrafta-epost?status=confirmed", response.Headers.Location?.OriginalString);
    }

    private static CapturedEmail Mail(WebApplicationFactory<Program> app) => app.Services.GetRequiredService<CapturedEmail>();

    private static async Task<Guid> RegisterAndLogin(HttpClient client, WebApplicationFactory<Program> app, string email)
    {
        await Register(client, email);
        await Confirm(client, app, email);
        using var response = await Login(client, email);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> Login(HttpClient client, string email, string password = Password) =>
        Mutate(client, HttpMethod.Post, "/api/auth/login", new { email, password, rememberMe = true });

    private static async Task<HttpResponseMessage> Mutate(HttpClient client, HttpMethod method, string path,
        object? body = null, string? token = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add(CsrfHeader, token ?? await Token(client));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        return await client.SendAsync(request, Ct);
    }

    private static async Task<string> Token(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/csrf", Ct);
        return (await Json(response)).GetProperty("token").GetString()!;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return doc.RootElement.Clone();
    }

    private static async Task Status(HttpClient client, string path, HttpStatusCode status)
    {
        using var response = await client.GetAsync(path, Ct);
        Assert.Equal(status, response.StatusCode);
    }

    private static Place NewPlace(PlaceStatus status) => new()
    {
        Slug = Guid.NewGuid().ToString(),
        Name = "Testparken",
        Status = status,
        Location = new Point(12.22, 58.31) { SRID = 4326 },
        MunicipalityCode = "1488",
        Source = PlaceSource.User,
        SourceLicense = "user-contrib",
        SourceAttribution = "Test"
    };

    private sealed class CapturedEmail : IModerationEmailSender
    {
        public List<(string Email, string Subject, string Body)> ModerationMail { get; } = [];
        public bool FailModerationMail { get; set; }
        public Task SendModerationAsync(string email, string subject, string body)
        {
            ModerationMail.Add((email, subject, body));
            return FailModerationMail ? Task.FromException(new InvalidOperationException("Test mail failure")) : Task.CompletedTask;
        }

        public Dictionary<string, string> Links { get; } = [];

        public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink)
        {
            Links[email] = confirmationLink;
            return Task.CompletedTask;
        }

        public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink)
        {
            Links[email] = resetLink;
            return Task.CompletedTask;
        }

        public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode) => throw new NotSupportedException();
    }

    private sealed class GoogleBackchannel(string email) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            object body = request.RequestUri?.AbsoluteUri switch
            {
                "https://oauth2.googleapis.com/token" => new { access_token = "test-token", token_type = "Bearer" },
                "https://www.googleapis.com/oauth2/v3/userinfo" => new { sub = email, email, email_verified = true },
                _ => throw new InvalidOperationException("Unexpected Google backchannel request.")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }
}
