using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.DataProtection;

namespace Lekplatskartan.Api.Photos;

public sealed record BlobInfo(long Size, string? ContentType);
public sealed record BlobEntry(string Key, DateTimeOffset ModifiedAt);

public interface IBlobStorage
{
    Task<string> UploadUrl(PhotoUpload upload);
    Task<BlobInfo?> Stat(bool isPublic, string key, CancellationToken ct);
    Task<Stream?> Read(bool isPublic, string key, CancellationToken ct);
    Task Write(bool isPublic, string key, Stream body, string contentType, CancellationToken ct);
    Task Delete(bool isPublic, string key, CancellationToken ct);
    IAsyncEnumerable<BlobEntry> Originals(CancellationToken ct);
}

public sealed class FileBlobStorage(IConfiguration config, IHostEnvironment environment, IDataProtectionProvider protection)
    : IBlobStorage
{
    private readonly string _root = Path.GetFullPath(config["Storage:FileSystem:Root"] ?? "App_Data/uploads",
        environment.ContentRootPath);
    private readonly IDataProtector _tokens = protection.CreateProtector("Lekplatskartan.PhotoUpload.v1");

    public Task<string> UploadUrl(PhotoUpload upload) => Task.FromResult(
        $"/api/photos/uploads/{upload.Key:D}?token={Uri.EscapeDataString(_tokens.Protect(TokenData(upload)))}");

    public bool ValidToken(PhotoUpload upload, string? token, DateTimeOffset now)
    {
        if (token is not { Length: > 0 and <= 1024 } || now >= upload.ExpiresAt)
        {
            return false;
        }
        try
        {
            return _tokens.Unprotect(token) == TokenData(upload);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static string TokenData(PhotoUpload upload) =>
        FormattableString.Invariant($"{upload.Key:N}/{upload.UserId:N}/{upload.PlaceId:N}/{upload.ContentType}/{upload.Size}/{upload.ExpiresAt.ToUnixTimeSeconds()}");

    private string FullPath(bool isPublic, string key) => Path.Combine(_root, isPublic ? "public" : "quarantine", key);

    public Task<BlobInfo?> Stat(bool isPublic, string key, CancellationToken ct)
    {
        var file = new FileInfo(FullPath(isPublic, key));
        return Task.FromResult(file.Exists ? new BlobInfo(file.Length, null) : null);
    }

    public Task<Stream?> Read(bool isPublic, string key, CancellationToken ct)
    {
        try
        {
            return Task.FromResult<Stream?>(new FileStream(FullPath(isPublic, key), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous));
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public async Task Write(bool isPublic, string key, Stream body, string contentType, CancellationToken ct)
    {
        var path = FullPath(isPublic, key);
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous))
            {
                await body.CopyToAsync(file, ct);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public Task Delete(bool isPublic, string key, CancellationToken ct)
    {
        var path = FullPath(isPublic, key);
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
            // Deletion is idempotent.
        }
        return Task.CompletedTask;
    }

    public IAsyncEnumerable<BlobEntry> Originals(CancellationToken ct)
    {
        var directory = FullPath(false, "originals");
        return Directory.Exists(directory)
            ? new DirectoryInfo(directory).EnumerateFiles().Select(file =>
                new BlobEntry($"originals/{file.Name}", file.LastWriteTimeUtc)).ToAsyncEnumerable()
            : AsyncEnumerable.Empty<BlobEntry>();
    }
}

public sealed class S3BlobStorage : IBlobStorage, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly AmazonS3Client _signer;
    private readonly Protocol _uploadProtocol;
    private readonly string _quarantine;
    private readonly string _public;
    private readonly string _publishedPrefix;

    public S3BlobStorage(IConfiguration config)
    {
        var s3 = new S3StorageOptions(config);
        var endpoint = s3.ServiceUrl ?? throw new InvalidOperationException("Storage:S3:ServiceUrl is required.");
        var uploadEndpoint = s3.UploadUrl ?? endpoint;
        _uploadProtocol = new Uri(uploadEndpoint).Scheme == Uri.UriSchemeHttp ? Protocol.HTTP : Protocol.HTTPS;
        var credentials = new BasicAWSCredentials(
            s3.AccessKey ?? throw new InvalidOperationException("Storage:S3:AccessKey is required."),
            s3.SecretKey ?? throw new InvalidOperationException("Storage:S3:SecretKey is required."));
        _quarantine = s3.QuarantineBucket ?? "photo-quarantine";
        _public = s3.PublicBucket ?? "photo-public";
        _publishedPrefix = s3.SharedBucket ? "published/" : "";
        if (s3.SharedBucket && !(config["Media:BaseUrl"] ?? "/media").TrimEnd('/').Equals("/media", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("A shared photo bucket requires Media:BaseUrl=/media.");
        }
        if (!s3.SharedBucket && _quarantine == _public)
        {
            throw new InvalidOperationException("Photo quarantine and public buckets must be distinct.");
        }
        _client = new AmazonS3Client(credentials, Configuration(endpoint, s3));
        _signer = new AmazonS3Client(credentials, Configuration(uploadEndpoint, s3));
    }

    private static AmazonS3Config Configuration(string endpoint, S3StorageOptions s3) => new()
    {
        ServiceURL = endpoint,
        AuthenticationRegion = s3.Region,
        ForcePathStyle = s3.ForcePathStyle,
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
    };

    private string Bucket(bool isPublic) => isPublic ? _public : _quarantine;
    private string ObjectKey(bool isPublic, string key) => isPublic ? _publishedPrefix + key : key;

    public Task<string> UploadUrl(PhotoUpload upload)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _quarantine,
            Key = PhotoMedia.OriginalKey(upload.Key),
            Verb = HttpVerb.PUT,
            Protocol = _uploadProtocol,
            Expires = upload.ExpiresAt.UtcDateTime,
            ContentType = upload.ContentType
        };
        request.Headers.ContentLength = upload.Size;
        request.Headers["If-None-Match"] = "*";
        return _signer.GetPreSignedURLAsync(request);
    }

    public async Task<BlobInfo?> Stat(bool isPublic, string key, CancellationToken ct)
    {
        try
        {
            var response = await _client.GetObjectMetadataAsync(Bucket(isPublic), ObjectKey(isPublic, key), ct);
            return new BlobInfo(response.ContentLength, response.Headers.ContentType);
        }
        catch (AmazonS3Exception error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<Stream?> Read(bool isPublic, string key, CancellationToken ct)
    {
        try
        {
            var response = await _client.GetObjectAsync(Bucket(isPublic), ObjectKey(isPublic, key), ct);
            // The caller disposes the response stream.
            return response.ResponseStream;
        }
        catch (AmazonS3Exception error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task Write(bool isPublic, string key, Stream body, string contentType, CancellationToken ct)
    {
        await _client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = Bucket(isPublic),
            Key = ObjectKey(isPublic, key),
            InputStream = body,
            ContentType = contentType,
            AutoCloseStream = false,
            UseChunkEncoding = false,
            Headers = { CacheControl = "no-store" }
        }, ct);
    }

    public Task Delete(bool isPublic, string key, CancellationToken ct) =>
        _client.DeleteObjectAsync(Bucket(isPublic), ObjectKey(isPublic, key), ct);

    public async IAsyncEnumerable<BlobEntry> Originals([EnumeratorCancellation] CancellationToken ct)
    {
        var request = new ListObjectsV2Request { BucketName = _quarantine, Prefix = "originals/" };
        do
        {
            var response = await _client.ListObjectsV2Async(request, ct);
            foreach (var item in response.S3Objects ?? [])
            {
                if (item.LastModified is { } modified)
                {
                    yield return new BlobEntry(item.Key, modified);
                }
            }
            request.ContinuationToken = response.NextContinuationToken;
        }
        while (request.ContinuationToken is not null);
    }

    public void Dispose()
    {
        _client.Dispose();
        _signer.Dispose();
    }
}
