using System.Net;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Deployment;
using Lekplatskartan.Api.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Lekplatskartan.Api.Tests;

public sealed class ProductionTests
{
    private const string Host = "lekplatskartan.fly.dev";
    private const string Origin = "https://" + Host;
    private static readonly Lazy<string> Certificate = new(() =>
        DataProtectionCertificateTests.CreatePfx(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1)));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Production_reports_all_missing_settings_without_values()
    {
        var result = Validate(new ConfigurationManager());
        Assert.True(result.Failed);
        foreach (var key in new[]
        {
            "DATABASE_URL", "Storage:Provider", "Storage:S3:ServiceUrl", "Storage:S3:AccessKey",
            "Storage:S3:SecretKey", "Storage:QuarantineBucket", "Storage:PublicBucket", "Site:BaseUrl",
            "Authentication:Google:ClientId", "Authentication:Google:ClientSecret", "Email:Smtp:Host",
            "Email:Smtp:From", "Email:Smtp:User", "Email:Smtp:Password", "DataProtection:CertificatePfxBase64"
        })
        {
            Assert.Contains(result.Failures, message => message.StartsWith(key, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Production_reports_invalid_settings_without_echoing_them()
    {
        var config = FlyConfig();
        config["ConnectionStrings:Default"] = "invalid=example-private-value";
        config["Storage:S3:UploadUrl"] = "http://example.test";
        config["Storage:S3:ForcePathStyle"] = "example-private-value";
        config["Media:BaseUrl"] = "https://cdn.example.test";
        config["Site:BaseUrl"] = "https://example.test/path";
        config["Email:Smtp:Port"] = "65536";
        var result = Validate(config);
        Assert.True(result.Failed);
        Assert.Equal(6, result.Failures.Count());
        Assert.DoesNotContain("example-private-value", result.FailureMessage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Production_accepts_tigris_and_explicit_s3_settings(bool tigris)
    {
        var config = FlyConfig();
        if (!tigris)
        {
            config["AWS_ENDPOINT_URL_S3"] = null;
            config["AWS_ACCESS_KEY_ID"] = null;
            config["AWS_SECRET_ACCESS_KEY"] = null;
            config["BUCKET_NAME"] = null;
            config["Storage:S3:ServiceUrl"] = "https://r2.example.test";
            config["Storage:S3:AccessKey"] = "example-access-key";
            config["Storage:S3:SecretKey"] = "example-secret-key";
            config["Storage:QuarantineBucket"] = "private-uploads";
            config["Storage:PublicBucket"] = "published-photos";
            config["Media:BaseUrl"] = "https://cdn.example.test/photos";
        }
        Assert.True(Validate(config).Succeeded);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    [InlineData("E2E")]
    public void Production_validation_skips_other_environments(string environment)
    {
        Assert.True(Validate(new ConfigurationManager(), environment).Skipped);
    }

    [Theory]
    [InlineData(true, "example-photos", "https://t3.storage.dev")]
    [InlineData(false, "example-photos", "https://example-photos.t3.storage.dev")]
    [InlineData(false, "example.photos", "https://t3.storage.dev")]
    public async Task Tigris_defaults_are_used_for_the_real_browser_upload_signature_and_csp(
        bool pathStyle, string bucket, string origin)
    {
        var config = FlyConfig();
        if (!pathStyle)
        {
            config["Storage:S3:ForcePathStyle"] = "false";
        }
        config["BUCKET_NAME"] = bucket;
        Assert.Equal(origin, PhotoServices.UploadOrigin(config));
        using var storage = new S3BlobStorage(config);
        var key = Guid.NewGuid();
        var signed = new Uri(await storage.UploadUrl(new PhotoUpload
        {
            Key = key,
            ContentType = "image/png",
            Size = 512,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2)
        }));
        Assert.Equal(origin, signed.GetLeftPart(UriPartial.Authority));
        var keyPath = PhotoMedia.OriginalKey(key);
        Assert.Equal(origin == "https://t3.storage.dev" ? $"/{bucket}/{keyPath}" : $"/{keyPath}", signed.AbsolutePath);
        Assert.StartsWith("example-access-key/", QueryHelpers.ParseQuery(signed.Query)["X-Amz-Credential"].ToString());

        config["Storage:S3:UploadUrl"] = "https://upload.example.test";
        config["Storage:S3:AccessKey"] = "example-explicit-key";
        Assert.Equal(origin.Replace("t3.storage.dev", "upload.example.test", StringComparison.Ordinal), PhotoServices.UploadOrigin(config));
        Assert.Equal("example-explicit-key", new S3StorageOptions(config).AccessKey);
    }

    [Theory]
    [InlineData("Fly-Forwarded-Proto")]
    [InlineData("X-Forwarded-Proto")]
    public async Task Fly_headers_produce_the_https_google_callback_and_partition_by_client_ip(string protoHeader)
    {
        await using var factory = new WebApplicationFactory<Program>();
        await using var app = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Proxy:UseFlyHeaders", "true")
            .UseSetting("RateLimits:AuthPerMinute", "1")
            .UseSetting("Database:MigrateOnStartup", "false")
            .UseSetting("Authentication:Google:ClientId", "example-client")
            .UseSetting("Authentication:Google:ClientSecret", "example-secret")
            .ConfigureTestServices(services => services.AddSingleton<IStartupFilter, FlyProxyPeer>()));
        using var client = Client(app);

        async Task<HttpResponseMessage> Challenge(string ip)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/external/google");
            request.Headers.Add(protoHeader, "https");
            if (protoHeader == "X-Forwarded-Proto")
            {
                request.Headers.Add("Fly-Forwarded-Proto", "http");
            }
            request.Headers.Add("Fly-Client-IP", ip);
            request.Headers.Add("X-Forwarded-Host", "other.example.test");
            return await client.SendAsync(request, Ct);
        }

        using var first = await Challenge("192.0.2.1");
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        var query = QueryHelpers.ParseQuery(first.Headers.Location!.Query);
        Assert.Equal(Origin + "/signin-google", query["redirect_uri"].ToString());
        using var second = await Challenge("192.0.2.2");
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        using var limited = await Challenge("192.0.2.1");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task Production_app_fails_before_using_invalid_storage_configuration()
    {
        await using var factory = new WebApplicationFactory<Program>();
        await using var app = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production")
            .UseSetting("Storage:Provider", "S3").UseSetting("Storage:S3:UploadUrl", "http://invalid.example.test"));
        var error = Assert.Throws<OptionsValidationException>(() => app.CreateClient());
        Assert.Contains(error.Failures, failure => failure.StartsWith("Storage:S3:UploadUrl", StringComparison.Ordinal));
        Assert.Contains(error.Failures, failure => failure.StartsWith("DATABASE_URL", StringComparison.Ordinal));
        Assert.Contains(error.Failures, failure => failure.StartsWith("DataProtection:CertificatePfxBase64", StringComparison.Ordinal));
    }

    [DockerFact]
    public async Task Release_migrates_and_production_shares_data_protection_keys_between_hosts()
    {
        await using var postgres = new PostgisFixture();
        var connection = await postgres.StartAsync(Ct);
        var config = FlyConfig();
        var dbSettings = new NpgsqlConnectionStringBuilder(connection);
        var user = Uri.EscapeDataString(dbSettings.Username!);
        var password = Uri.EscapeDataString(dbSettings.Password!);
        var database = Uri.EscapeDataString(dbSettings.Database!);
        var localUrl = $"postgresql://{user}:{password}@{dbSettings.Host}:{dbSettings.Port}/{database}?sslmode=disable";
        config["ConnectionStrings:Default"] = null;
        config["DATABASE_URL"] = localUrl;
        config["DATABASE_URL_DIRECT"] = localUrl;
        config["Database:MigrateOnStartup"] = "true";
        config["Photos:RunJobs"] = "false";
        config["Aggregation:IntervalMinutes"] = "0";
        config["Proxy:UseFlyHeaders"] = "true";

        await using var firstFactory = new WebApplicationFactory<Program>();
        await using var first = firstFactory.WithWebHostBuilder(builder => ConfigureProduction(builder, config));
        using var client = Client(first);
        using var liveness = await client.GetAsync("/health", Ct);
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
        using var readinessBeforeRelease = await client.GetAsync("/health/ready", Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readinessBeforeRelease.StatusCode);

        Assert.Equal(0, await DatabaseMigration.RunReleaseAsync(first.Services));
        Assert.Equal(0, await DatabaseMigration.RunReleaseAsync(first.Services));
        using (var scope = first.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/ready");
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("Fly-Client-IP", "192.0.2.1");
        using var readiness = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, readiness.StatusCode);
        Assert.True(readiness.Headers.Contains("Strict-Transport-Security"));

        await using var secondFactory = new WebApplicationFactory<Program>();
        await using var second = secondFactory.WithWebHostBuilder(builder => ConfigureProduction(builder, config));
        var secondProtector = second.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("production-test");
        var encrypted = secondProtector.Protect("example-token");
        using (var scope = second.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var key = Assert.Single(await db.DataProtectionKeys.ToListAsync(Ct));
            Assert.Contains("EncryptedData", key.Xml);
        }
        await using var restartedFactory = new WebApplicationFactory<Program>();
        await using var restarted = restartedFactory.WithWebHostBuilder(builder => ConfigureProduction(builder, config));
        var restartedProtector = restarted.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("production-test");
        Assert.Equal("example-token", restartedProtector.Unprotect(encrypted));
    }

    private static HttpClient Client(WebApplicationFactory<Program> app) => app.CreateClient(new()
    {
        BaseAddress = new Uri("http://" + Host),
        AllowAutoRedirect = false
    });

    private static void ConfigureProduction(IWebHostBuilder builder, ConfigurationManager config)
    {
        builder.UseEnvironment("Production");
        foreach (var (key, value) in config.AsEnumerable())
        {
            if (value is not null)
            {
                builder.UseSetting(key, value);
            }
        }
    }

    private static ValidateOptionsResult Validate(ConfigurationManager config, string environment = "Production")
    {
        using var host = new HostBuilder().UseEnvironment(environment).Build();
        var options = new ProductionOptions();
        options.Read(config);
        using var certificates = new DataProtectionCertificates(config, required: environment == "Production");
        return new ProductionOptionsValidator(host.Services.GetRequiredService<IHostEnvironment>(), certificates).Validate(null, options);
    }

    private static ConfigurationManager FlyConfig() => new()
    {
        ["ConnectionStrings:Default"] = "Host=db.example.test;Database=app;Username=example-user",
        ["DataProtection:CertificatePfxBase64"] = Certificate.Value,
        ["DataProtection:CertificatePassword"] = DataProtectionCertificateTests.TestPassword,
        ["Storage:Provider"] = "S3",
        ["AWS_ENDPOINT_URL_S3"] = "https://t3.storage.dev",
        ["AWS_ACCESS_KEY_ID"] = "example-access-key",
        ["AWS_SECRET_ACCESS_KEY"] = "example-secret-key",
        ["BUCKET_NAME"] = "example-photos",
        ["Site:BaseUrl"] = Origin,
        ["Authentication:Google:ClientId"] = "example-client",
        ["Authentication:Google:ClientSecret"] = "example-secret",
        ["Email:Smtp:Host"] = "smtp.example.test",
        ["Email:Smtp:From"] = "mail@example.test",
        ["Email:Smtp:User"] = "example-mail-user",
        ["Email:Smtp:Password"] = "example-mail-password"
    };

    private sealed class FlyProxyPeer : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, proceed) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.254");
                await proceed(context);
            });
            next(app);
        };
    }
}
