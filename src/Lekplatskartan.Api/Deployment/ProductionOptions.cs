using System.Globalization;
using System.Net.Mail;
using Lekplatskartan.Api.Photos;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Lekplatskartan.Api.Deployment;

internal sealed class ProductionOptions
{
    public string? ConnectionString { get; set; }
    public string? StorageProvider { get; set; }
    public S3StorageOptions S3 { get; set; } = null!;
    public string? MediaBaseUrl { get; set; }
    public string? SiteBaseUrl { get; set; }
    public string? AuthPublicOrigin { get; set; }
    public string? GoogleClientId { get; set; }
    public string? GoogleClientSecret { get; set; }
    public string? SmtpHost { get; set; }
    public string? SmtpPort { get; set; }
    public string? SmtpFrom { get; set; }
    public string? SmtpUser { get; set; }
    public string? SmtpPassword { get; set; }

    public void Read(IConfiguration config)
    {
        ConnectionString = config.GetConnectionString("Default");
        StorageProvider = config["Storage:Provider"];
        S3 = new(config);
        MediaBaseUrl = config["Media:BaseUrl"] ?? "/media";
        SiteBaseUrl = config["Site:BaseUrl"];
        AuthPublicOrigin = config["Auth:PublicOrigin"];
        GoogleClientId = config["Authentication:Google:ClientId"];
        GoogleClientSecret = config["Authentication:Google:ClientSecret"];
        var smtp = config.GetSection("Email:Smtp");
        SmtpHost = smtp["Host"];
        SmtpPort = smtp["Port"] ?? "587";
        SmtpFrom = smtp["From"];
        SmtpUser = smtp["User"];
        SmtpPassword = smtp["Password"];
    }

    public static bool ValidDatabase(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(value);
            return Present(connection.Host) && Present(connection.Database) && Present(connection.Username) &&
                connection.Port is > 0 and <= 65535;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
        {
            return false;
        }
    }

    internal static bool Present(string? value) => !string.IsNullOrWhiteSpace(value);
}

internal sealed class ProductionOptionsValidator(IHostEnvironment environment) : IValidateOptions<ProductionOptions>
{
    public ValidateOptionsResult Validate(string? name, ProductionOptions options)
    {
        if (!environment.IsProduction())
        {
            return ValidateOptionsResult.Skip;
        }

        var errors = new List<string>();
        void Check(bool valid, string message)
        {
            if (!valid)
            {
                errors.Add(message);
            }
        }

        Check(ProductionOptions.ValidDatabase(options.ConnectionString),
            "ConnectionStrings:Default must be an Npgsql connection string with Host, Database and Username (also used for data-protection keys).");
        Check(options.StorageProvider == "S3", "Storage:Provider must be S3.");
        var s3 = options.S3;
        Check(HttpsUrl(s3.ServiceUrl, originOnly: true), "Storage:S3:ServiceUrl (or AWS_ENDPOINT_URL_S3) must be an HTTPS origin.");
        if (s3.UploadUrl != s3.ServiceUrl)
        {
            Check(HttpsUrl(s3.UploadUrl, originOnly: true), "Storage:S3:UploadUrl must be an HTTPS origin.");
        }
        Check(ProductionOptions.Present(s3.AccessKey), "Storage:S3:AccessKey (or AWS_ACCESS_KEY_ID) is required.");
        Check(ProductionOptions.Present(s3.SecretKey), "Storage:S3:SecretKey (or AWS_SECRET_ACCESS_KEY) is required.");
        Check(ProductionOptions.Present(s3.Region), "Storage:S3:Region must be nonempty when set.");
        Check(s3.PathStyle is null || bool.TryParse(s3.PathStyle, out _), "Storage:S3:ForcePathStyle must be true or false.");
        Check(ValidBucket(s3.QuarantineBucket), "Storage:QuarantineBucket (or BUCKET_NAME) must be a valid S3 bucket name.");
        Check(ValidBucket(s3.PublicBucket), "Storage:PublicBucket (or BUCKET_NAME in shared-bucket mode) must be a valid S3 bucket name.");
        Check(s3.SharedBucket || s3.QuarantineBucket is null || s3.QuarantineBucket != s3.PublicBucket,
            "Storage:QuarantineBucket and Storage:PublicBucket must be distinct when configured explicitly.");
        var localMedia = options.MediaBaseUrl?.TrimEnd('/') == "/media";
        Check(localMedia || (!s3.SharedBucket && HttpsUrl(options.MediaBaseUrl)),
            "Media:BaseUrl must be /media for a shared bucket, or /media or an HTTPS URL for separate buckets.");
        Check(HttpsUrl(options.SiteBaseUrl, originOnly: true), "Site:BaseUrl must be an HTTPS origin.");
        Check(options.AuthPublicOrigin is null || HttpsUrl(options.AuthPublicOrigin, originOnly: true),
            "Auth:PublicOrigin must be an HTTPS origin when set.");
        Check(ProductionOptions.Present(options.GoogleClientId), "Authentication:Google:ClientId is required.");
        Check(ProductionOptions.Present(options.GoogleClientSecret), "Authentication:Google:ClientSecret is required.");
        Check(options.SmtpHost is { } smtpHost && Uri.CheckHostName(smtpHost) != UriHostNameType.Unknown,
            "Email:Smtp:Host must be a hostname or IP address.");
        Check(int.TryParse(options.SmtpPort, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535,
            "Email:Smtp:Port must be between 1 and 65535.");
        Check(MailAddress.TryCreate(options.SmtpFrom, out _), "Email:Smtp:From must be a valid email address.");
        Check(ProductionOptions.Present(options.SmtpUser), "Email:Smtp:User is required.");
        Check(ProductionOptions.Present(options.SmtpPassword), "Email:Smtp:Password is required.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static bool HttpsUrl(string? value, bool originOnly = false) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host.Length > 0 && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        (!originOnly || uri.AbsolutePath == "/");

    private static bool ValidBucket(string? value) =>
        value is { Length: >= 3 and <= 63 } && IsBucketLetterOrDigit(value[0]) && IsBucketLetterOrDigit(value[^1]) &&
        value.All(c => IsBucketLetterOrDigit(c) || c is '.' or '-') &&
        !value.Contains("..", StringComparison.Ordinal) && !System.Net.IPAddress.TryParse(value, out _);

    private static bool IsBucketLetterOrDigit(char c) => c is >= 'a' and <= 'z' or >= '0' and <= '9';
}
