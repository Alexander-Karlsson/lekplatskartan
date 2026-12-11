using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Deployment;
using Lekplatskartan.Api.Endpoints;
using Lekplatskartan.Api.Seo;
using Lekplatskartan.Api.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var migrateOnly = args is ["--migrate"];
var builder = WebApplication.CreateBuilder(migrateOnly ? [] : args);
var production = builder.Environment.IsProduction();
if (production)
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(options =>
    {
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    });
}

if (migrateOnly)
{
    await using var release = builder.Build();
    return await DatabaseMigration.RunReleaseAsync(release.Services);
}

builder.Services.AddDbContext<AppDbContext>((services, options) =>
{
    var config = services.GetRequiredService<IConfiguration>();
    var connection = DatabaseConnection.Read(config) ??
        throw new InvalidOperationException(DatabaseConnection.ValidationMessage(DatabaseConnection.Setting(config, migrateOnly: false)));
    options.UseNpgsql(connection, postgres => postgres.UseNetTopologySuite());
});

if (!production && DatabaseConnection.Read(builder.Configuration) is null)
{
    throw new InvalidOperationException(DatabaseConnection.ValidationMessage(DatabaseConnection.Setting(builder.Configuration, migrateOnly: false)));
}
using var certificates = new DataProtectionCertificates(builder.Configuration, required: production);
builder.Services.AddSingleton(certificates);
if (production || certificates.Current is not null)
{
    var protection = builder.Services.AddDataProtection();
    if (production)
    {
        protection.SetApplicationName("Lekplatskartan").PersistKeysToDbContext<AppDbContext>();
    }
    certificates.Configure(protection);
}
var migrateOnStartup = production ? false : builder.Configuration.GetValue<bool?>("Database:MigrateOnStartup");
if (production)
{
    builder.Services.AddSingleton<IValidateOptions<ProductionOptions>, ProductionOptionsValidator>();
    builder.Services.AddOptions<ProductionOptions>()
        .Configure<IConfiguration>((options, config) => options.Read(config))
        .ValidateOnStart();
}
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("postgres", tags: ["ready"], timeout: TimeSpan.FromSeconds(15));
builder.Services.AddOpenApi();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["text/javascript"]);
});
builder.AddAccounts();
builder.Services.AddPhotos(builder.Configuration);

if (builder.Environment.IsDevelopment() && migrateOnStartup is null)
{
    builder.Services.AddHostedService<DevelopmentMigrations>();
}

builder.Services.AddScoped<Aggregation>();
builder.Services.AddScoped<CommunityTrust>();
builder.Services.AddScoped<CommunityContributions>();
builder.Services.AddScoped<ModerationService>();
builder.Services.AddScoped<ModerationMessages>();
builder.Services.AddSingleton<SiteUrls>();
builder.Services.AddSingleton<SpaTemplate>();
builder.Services.AddHostedService<AggregationJob>();

var app = builder.Build();

if (production)
{
    // Validate before middleware setup reads storage URLs for CSP.
    _ = app.Services.GetRequiredService<IOptions<ProductionOptions>>().Value;
    if (!ProductionOptions.Present(app.Configuration[DatabaseConnection.DirectUrl]))
    {
        app.Logger.LogWarning("DATABASE_URL_DIRECT is missing. Configure a direct PostgreSQL connection before running release migrations.");
    }
}
else if (certificates.Errors.Count > 0)
{
    throw new OptionsValidationException("DataProtection", typeof(DataProtectionCertificates), certificates.Errors);
}
foreach (var warning in certificates.Warnings)
{
    app.Logger.LogWarning("{CertificateWarning}", warning);
}

if (migrateOnStartup is true)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

app.UseAccountSecurity();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", () => TypedResults.Ok(new { status = "ok" }));
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});
app.MapGet("/api/info", () => TypedResults.Ok(new
{
    name = "Lekplatskartan",
    version = typeof(Program).Assembly.GetName().Version?.ToString(3),
    attribution = "© OpenStreetMap contributors"
}));

app.MapPlaceEndpoints();
app.MapCommunityEndpoints();
app.MapModerationEndpoints();
app.MapPhotoEndpoints();
app.MapAuthEndpoints();
app.MapExternalAuthEndpoints();
app.MapAccountEndpoints();
app.MapRoleEndpoints();
app.MapSitemap();

app.MapFallback("/api/{**path}", () => Results.Problem(statusCode: 404));
if (app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists)
{
    app.UseMiddleware<SpaSeoMiddleware>();
    app.UseWhen(context => context.Request.Path.StartsWithSegments("/assets"), assets => assets.UseResponseCompression());
    app.UseStaticFiles();
    string[] spaRoutes =
    [
        "/", "/lekplats/{municipality}/{slug}", "/lekplatser/{municipality}",
        "/logga-in", "/registrera", "/bekrafta-epost", "/glomt-losenord", "/aterstall-losenord",
        "/rapportera", "/notiser", "/mina-bidrag", "/moderering", "/moderering/logg", "/moderering/foton",
        "/profil", "/favoriter", "/integritet", "/villkor", "/runda"
    ];
    foreach (var route in spaRoutes)
    {
        app.MapFallbackToFile(route, "index.html");
    }

    app.MapFallback(async (HttpContext ctx, SpaTemplate template) =>
    {
        ctx.Response.Headers["X-Robots-Tag"] = "noindex";
        return Results.Content(await template.Read(), "text/html", statusCode: StatusCodes.Status404NotFound);
    }).WithMetadata(new HttpMethodMetadata([HttpMethods.Get, HttpMethods.Head]));
}

app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseApiAntiforgery();

await app.RunAsync();
return 0;

public partial class Program;
