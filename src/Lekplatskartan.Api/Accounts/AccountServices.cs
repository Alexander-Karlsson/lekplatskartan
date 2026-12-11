using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Photos;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

namespace Lekplatskartan.Api.Accounts;

internal static class AccountServices
{
    public const string CsrfHeader = "X-XSRF-TOKEN";
    public const string AuthLimit = "auth";
    public const string ContributionLimit = "contributions";
    public const string VerifiedEmail = "google:verified_email";
    public static bool GoogleConfigured(IConfiguration config) =>
        !string.IsNullOrWhiteSpace(config["Authentication:Google:ClientId"]) &&
        !string.IsNullOrWhiteSpace(config["Authentication:Google:ClientSecret"]);

    public static void AddAccounts(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        var local = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("E2E");
        var allowHttp = local && config.GetValue<bool>("Auth:AllowHttp");
        var securePolicy = allowHttp ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        var requireConfirmation = !local || config.GetValue("Auth:RequireConfirmedEmail", true);

        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddIdentity<AppUser, IdentityRole<Guid>>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.User.AllowedUserNameCharacters = string.Empty;
            options.Password.RequiredLength = 10;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.SignIn.RequireConfirmedEmail = requireConfirmation;
        }).AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders();
        builder.Services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = allowHttp ? "lekplatskartan" : "__Host-lekplatskartan";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = securePolicy;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromDays(14);
            options.SlidingExpiration = true;
            options.Events.OnRedirectToLogin = ctx =>
            {
                if (ctx.Request.Path.StartsWithSegments("/api"))
                {
                    return Results.Problem(statusCode: StatusCodes.Status401Unauthorized).ExecuteAsync(ctx.HttpContext);
                }
                ctx.Response.Redirect(ctx.RedirectUri);
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = ctx =>
            {
                if (ctx.Request.Path.StartsWithSegments("/api"))
                {
                    return Results.Problem(statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(ctx.HttpContext);
                }
                ctx.Response.Redirect(ctx.RedirectUri);
                return Task.CompletedTask;
            };
            // Check revocation on every request. Identity also refreshes the principal periodically.
            options.Events.OnValidatePrincipal = async ctx =>
            {
                var signIn = ctx.HttpContext.RequestServices.GetRequiredService<SignInManager<AppUser>>();
                if (await signIn.ValidateSecurityStampAsync(ctx.Principal) is null)
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                    return;
                }
                await SecurityStampValidator.ValidatePrincipalAsync(ctx);
            };
        });
        builder.Services.ConfigureExternalCookie(options =>
        {
            options.Cookie.SecurePolicy = securePolicy;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
        });

        if (GoogleConfigured(config))
        {
            builder.Services.AddAuthentication().AddGoogle(options =>
            {
                options.ClientId = config["Authentication:Google:ClientId"]!;
                options.ClientSecret = config["Authentication:Google:ClientSecret"]!;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("email");
                options.Scope.Add("profile");
                options.ClaimActions.MapJsonKey(VerifiedEmail, "email_verified");
                options.CorrelationCookie.SecurePolicy = securePolicy;
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.Events.OnRemoteFailure = ctx =>
                {
                    ctx.HandleResponse();
                    ctx.Response.Redirect("/logga-in?google=failed");
                    return Task.CompletedTask;
                };
            });
        }

        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(AccountRoles.RequireModerator, policy => policy.RequireRole(AccountRoles.Moderator, AccountRoles.Admin))
            .AddPolicy(AccountRoles.RequireAdmin, policy => policy.RequireRole(AccountRoles.Admin));

        builder.Services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfHeader;
            options.Cookie.Name = allowHttp ? "lekplatskartan-csrf" : "__Host-lekplatskartan-csrf";
            options.Cookie.Path = "/";
            options.Cookie.SecurePolicy = securePolicy;
        });

        var apiPermits = Math.Max(1, config.GetValue("RateLimits:ApiPerMinute", 600));
        var authPermits = Math.Max(1, config.GetValue("RateLimits:AuthPerMinute", 10));
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                ctx.Request.Path.StartsWithSegments("/api")
                    ? FixedWindow(ctx, apiPermits)
                    : RateLimitPartition.GetNoLimiter("non-api"));
            options.AddPolicy(AuthLimit, ctx => FixedWindow(ctx, authPermits));
            var writePermits = Math.Max(1, config.GetValue("RateLimits:ContributionsPerMinute", 45));
            options.AddPolicy(ContributionLimit, ctx => FixedWindow(ctx, writePermits,
                ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value));
            var photoPermits = Math.Max(1, config.GetValue("RateLimits:PhotoUploadsPerMinute", 30));
            options.AddPolicy("photo-uploads", ctx => FixedWindow(ctx, photoPermits,
                ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value));
            options.OnRejected = async (rejection, _) =>
            {
                if (rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                {
                    rejection.HttpContext.Response.Headers.RetryAfter =
                        Math.Max(1, Math.Ceiling(retry.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }
                await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(rejection.HttpContext);
            };
        });

        if (local)
        {
            builder.Services.AddScoped<IEmailSender<AppUser>, PickupAccountEmail>();
        }
        else
        {
            builder.Services.AddScoped<IEmailSender<AppUser>, SmtpAccountEmail>();
        }

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            var proxies = config.GetSection("Proxy:KnownProxies").Get<string[]>() ?? [];
            var networks = config.GetSection("Proxy:KnownNetworks").Get<string[]>() ?? [];
            if (config.GetValue<bool>("Proxy:UseFlyHeaders"))
            {
                options.ForwardedForHeaderName = "Fly-Client-IP";
                if (proxies.Length == 0 && networks.Length == 0)
                {
                    // This mode requires the listener to be reachable only through Fly Proxy.
                    options.KnownProxies.Clear();
                    options.KnownIPNetworks.Clear();
                }
            }
            foreach (var address in proxies)
            {
                options.KnownProxies.Add(IPAddress.Parse(address));
            }
            foreach (var network in networks)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });
    }

    private static RateLimitPartition<string> FixedWindow(HttpContext ctx, int permits, string? key = null) =>
        RateLimitPartition.GetFixedWindowLimiter(key ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1) });

    public static WebApplication UseAccountSecurity(this WebApplication app)
    {
        var tileOrigins = new[] { "https://*.openfreemap.org", "https://protomaps.github.io" }
            .Concat((app.Configuration.GetSection("Map:CspOrigins").Get<string[]>() ?? []).Select(origin =>
            {
                if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                    origin != uri.GetLeftPart(UriPartial.Authority))
                {
                    throw new InvalidOperationException("Map:CspOrigins entries must be HTTPS origins.");
                }
                return origin;
            }));
        var tileSources = string.Join(' ', tileOrigins);
        var mediaOrigin = app.Services.GetRequiredService<PhotoMedia>().Origin;
        var uploadOrigin = PhotoServices.UploadOrigin(app.Configuration);
        var csp = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
            $"connect-src 'self' {tileSources} {uploadOrigin}; img-src 'self' data: blob: {tileSources} {mediaOrigin}; " +
            "worker-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";

        if (app.Configuration.GetValue<bool>("Proxy:UseFlyHeaders"))
        {
            app.Use(async (ctx, next) =>
            {
                // Fly documents X-Forwarded-Proto. Accept the Fly-specific alias when it is absent.
                var headers = ctx.Request.Headers;
                if (!headers.ContainsKey("X-Forwarded-Proto") && headers.TryGetValue("Fly-Forwarded-Proto", out var proto))
                {
                    headers["X-Forwarded-Proto"] = proto;
                }
                await next(ctx);
            });
        }
        app.UseForwardedHeaders();
        if (app.Environment.IsProduction())
        {
            app.UseHsts();
        }
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers.ContentSecurityPolicy = csp;
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            if (ctx.Request.Path.StartsWithSegments("/api/auth") || ctx.Request.Path.StartsWithSegments("/api/me") ||
                ctx.Request.Path.StartsWithSegments("/api/admin") || ctx.Request.Path.StartsWithSegments("/signin-google") ||
                ctx.Request.Path.StartsWithSegments("/aterstall-losenord"))
            {
                ctx.Response.Headers.CacheControl = "no-store";
                ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            }
            await next(ctx);
        });
        return app;
    }

    public static void UseApiAntiforgery(this WebApplication app) =>
        app.Use(async (ctx, next) =>
        {
            var method = ctx.Request.Method;
            if (ctx.Request.Path.StartsWithSegments("/api") &&
                !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) &&
                !HttpMethods.IsOptions(method) && !HttpMethods.IsTrace(method))
            {
                var antiforgery = ctx.RequestServices.GetRequiredService<IAntiforgery>();
                if (!ctx.Request.Headers.ContainsKey(CsrfHeader) || !await antiforgery.IsRequestValidAsync(ctx))
                {
                    await Results.Problem(statusCode: 400, title: "Invalid antiforgery token").ExecuteAsync(ctx);
                    return;
                }
            }
            await next(ctx);
        });
}
