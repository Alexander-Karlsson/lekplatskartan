using Microsoft.Extensions.Options;

namespace Lekplatskartan.Api.Photos;

public static class PhotoServices
{
    public static void AddPhotos(this IServiceCollection services, IConfiguration config, bool runJobs = true)
    {
        services.AddOptions<PhotoOptions>().Bind(config.GetSection("Photos"))
            .Validate(p => p.MaxBytes is > 0 and <= 100 * 1024 * 1024 && p.MaxPixels is > 0 and <= 100_000_000 &&
                p.TrustedApprovals >= 1 && p.FacePolicy is "Review" or "Blur" &&
                p.UploadMinutes is >= 1 and <= 30 && p.RetentionHours is >= .01 and <= 24 &&
                p.PollSeconds is >= .1 and <= 60, "Invalid photo limits or face policy.")
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<PhotoOptions>>().Value);
        services.AddDataProtection();
        services.AddSingleton<PhotoMedia>();
        services.AddSingleton<IBlobStorage>(sp => (config["Storage:Provider"] ?? "FileSystem") switch
        {
            "FileSystem" => ActivatorUtilities.CreateInstance<FileBlobStorage>(sp),
            "S3" => new S3BlobStorage(config),
            _ => throw new InvalidOperationException("Storage:Provider must be FileSystem or S3.")
        });
        services.AddSingleton<PhotoImages>();
        services.AddSingleton<IFaceDetector, YuNetFaceDetector>();
        services.AddScoped<PhotoCleanup>();
        services.AddScoped<IPhotoProcessor, PhotoProcessor>();
        services.AddScoped<PhotoModeration>();
        if (runJobs && config.GetValue("Photos:RunJobs", true))
        {
            services.AddHostedService<PhotoProcessingJob>();
            services.AddHostedService<PhotoCleanupJob>();
        }
    }

    internal static string? UploadOrigin(IConfiguration config) =>
        config["Storage:Provider"] == "S3" && (config["Storage:S3:UploadUrl"] ?? config["Storage:S3:ServiceUrl"]) is { } url
            ? PhotoMedia.HttpOrigin(url) : null;
}
