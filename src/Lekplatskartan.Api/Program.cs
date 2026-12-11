using Lekplatskartan.Api.Accounts;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Community;
using Lekplatskartan.Api.Endpoints;
using Lekplatskartan.Api.Seo;
using Lekplatskartan.Api.Photos;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:Default is required.");
var migrateOnStartup = builder.Configuration.GetValue<bool?>("Database:MigrateOnStartup");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString, postgres => postgres.UseNetTopologySuite()));
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("postgres", tags: ["ready"]);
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

public partial class Program;
