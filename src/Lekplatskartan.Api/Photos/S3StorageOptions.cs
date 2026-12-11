namespace Lekplatskartan.Api.Photos;

internal sealed class S3StorageOptions(IConfiguration config)
{
    private readonly IConfigurationSection _s3 = config.GetSection("Storage:S3");
    private readonly string? _flyBucket = NonEmpty(config["BUCKET_NAME"]);

    public string? ServiceUrl => _s3["ServiceUrl"] ?? NonEmpty(config["AWS_ENDPOINT_URL_S3"]);
    public string? UploadUrl => _s3["UploadUrl"] ?? ServiceUrl;
    public string? AccessKey => _s3["AccessKey"] ?? NonEmpty(config["AWS_ACCESS_KEY_ID"]);
    public string? SecretKey => _s3["SecretKey"] ?? NonEmpty(config["AWS_SECRET_ACCESS_KEY"]);
    public string Region => _s3["Region"] ?? "auto";
    public string? PathStyle => _s3["ForcePathStyle"];
    public bool ForcePathStyle => PathStyle is null || bool.Parse(PathStyle);

    // Fly provisions one private bucket. Generic S3 deployments can configure two.
    public bool SharedBucket => _flyBucket is not null &&
        config["Storage:QuarantineBucket"] is null && config["Storage:PublicBucket"] is null;
    public string? QuarantineBucket => config["Storage:QuarantineBucket"] ?? _flyBucket;
    public string? PublicBucket => SharedBucket ? _flyBucket : config["Storage:PublicBucket"];

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
