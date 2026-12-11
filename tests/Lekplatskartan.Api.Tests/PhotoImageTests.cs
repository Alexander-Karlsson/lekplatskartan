using System.Buffers.Binary;
using System.Text;
using Lekplatskartan.Api.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace Lekplatskartan.Api.Tests;

public sealed class PhotoImageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rotates_gps_geotagged_jpeg_and_strips_all_metadata_in_every_variant()
    {
        // Generated below with a real GPS IFD at 58°19′ N, 12°17′ E and EXIF orientation 6.
        var fixture = WithGps();
        using var codec = SKCodec.Create(new MemoryStream(fixture));
        Assert.Equal(SKEncodedOrigin.RightTop, codec.EncodedOrigin);
        Assert.True(fixture.AsSpan(6, 6).SequenceEqual("Exif\0\0"u8));
        var tiff = fixture.AsSpan(12).ToArray();
        Assert.Equal(0x8825, BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(22)));
        var gpsOffset = BinaryPrimitives.ReadInt32LittleEndian(tiff.AsSpan(30));
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(gpsOffset)));
        var latitude = BinaryPrimitives.ReadInt32LittleEndian(tiff.AsSpan(gpsOffset + 22));
        var longitude = BinaryPrimitives.ReadInt32LittleEndian(tiff.AsSpan(gpsOffset + 46));
        Assert.Equal(58, BinaryPrimitives.ReadInt32LittleEndian(tiff.AsSpan(latitude)));
        Assert.Equal(12, BinaryPrimitives.ReadInt32LittleEndian(tiff.AsSpan(longitude)));

        using var photo = new PhotoImages(new()).Decode(new MemoryStream(fixture), "image/jpeg", fixture.Length);
        Assert.Equal((30, 60), (photo.Width, photo.Height));
        Assert.True(photo.GetPixel(10, 5).Red > 200);
        Assert.True(photo.GetPixel(10, 55).Blue > 200);
        await VerifyVariants(photo, 30, 60);
    }

    [Fact]
    public async Task Produces_three_webp_variants_with_blurhash_and_bounded_dimensions()
    {
        var image = Picture(2300, 1150);
        using var photo = new PhotoImages(new()).Decode(new MemoryStream(image), "image/png", image.Length);
        Assert.Equal((1600, 800), (photo.Width, photo.Height));
        await VerifyVariants(photo, 1600, 800);
    }

    private static async Task VerifyVariants(SKBitmap bitmap, int expectedWidth, int expectedHeight)
    {
        var root = Directory.CreateTempSubdirectory("lekplatskartan-image-");
        try
        {
            var config = new ConfigurationManager { ["Storage:FileSystem:Root"] = root.FullName };
            var storage = new FileBlobStorage(config, Host.CreateApplicationBuilder().Environment, new EphemeralDataProtectionProvider());
            var photo = new Photo { StorageKey = Guid.NewGuid() };
            await PhotoImages.WriteVariants(storage, photo, bitmap, Ct);
            Assert.Equal(28, photo.Blurhash?.Length);
            Assert.Equal(expectedWidth, photo.Width);
            Assert.Equal(expectedHeight, photo.Height);
            foreach (var size in PhotoImages.Variants)
            {
                await using var stream = await storage.Read(false, PhotoMedia.ReviewKey(photo, size), Ct);
                Assert.NotNull(stream);
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, Ct);
                var webp = buffer.ToArray();
                Assert.True(PhotoImages.MatchesSignature(webp, "image/webp"));
                var chunks = new List<string>();
                for (var index = 12; index < webp.Length;)
                {
                    chunks.Add(Encoding.ASCII.GetString(webp, index, 4));
                    var length = BinaryPrimitives.ReadInt32LittleEndian(webp.AsSpan(index + 4));
                    index += 8 + length + (length & 1);
                }
                // A WebP container only carries these pixel-related chunks. EXIF (including GPS),
                // XMP, and ICC profiles have separate chunk identifiers and would fail this check.
                Assert.All(chunks, chunk => Assert.Contains(chunk, new[] { "VP8 ", "VP8L", "VP8X", "ALPH" }));
                Assert.DoesNotContain("Exif\0\0", Encoding.ASCII.GetString(webp));
                using var decoded = SKBitmap.Decode(webp);
                var factor = Math.Min(1, size / (double)Math.Max(expectedWidth, expectedHeight));
                Assert.Equal(((int)Math.Round(expectedWidth * factor), (int)Math.Round(expectedHeight * factor)),
                    (decoded.Width, decoded.Height));
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("image/jpeg", "<svg></svg>")]
    [InlineData("image/svg+xml", "<svg></svg>")]
    [InlineData("image/webp", "RIFF0000WAVE")]
    [InlineData("image/heic", "0000ftypheic")]
    public void Rejects_unsupported_or_mismatched_magic(string mime, string data)
    {
        var bytes = Encoding.ASCII.GetBytes(data);
        Assert.Throws<InvalidPhotoException>(() => new PhotoImages(new()).Decode(new MemoryStream(bytes), mime, bytes.Length));
    }

    [Fact]
    public void Rejects_truncated_jpeg_even_with_a_valid_signature()
    {
        byte[] bytes = [0xff, 0xd8, 0xff, 0xe0, 0x00, 0x10];
        Assert.Throws<InvalidPhotoException>(() => new PhotoImages(new()).Decode(new MemoryStream(bytes), "image/jpeg", bytes.Length));
    }

    [Fact]
    public void Rejects_oversize_and_decompression_bomb_before_decoding_pixels()
    {
        var picture = Picture(400, 400);
        Assert.Throws<InvalidPhotoException>(() =>
            new PhotoImages(new() { MaxBytes = 10 }).Decode(new MemoryStream(picture), "image/png", picture.Length));
        var header = picture.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(16), 7000);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(20), 7000);
        var crc = uint.MaxValue;
        foreach (var value in header.AsSpan(12, 17))
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0u);
            }
        }
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(29), ~crc);
        var error = Assert.Throws<InvalidPhotoException>(() => new PhotoImages(new()).Decode(new MemoryStream(header), "image/png", header.Length));
        Assert.Contains("för många pixlar", error.Message);
    }

    [Fact]
    public async Task S3_put_signature_uses_browser_endpoint_and_binds_upload_headers()
    {
        var config = new ConfigurationManager
        {
            ["Storage:S3:ServiceUrl"] = "http://storage:8333",
            ["Storage:S3:UploadUrl"] = "http://localhost:8333",
            ["Storage:S3:AccessKey"] = "example-test-key",
            ["Storage:S3:SecretKey"] = "example-test-secret",
            ["Storage:S3:Region"] = "us-east-1",
            ["Storage:QuarantineBucket"] = "private-uploads"
        };
        using var storage = new S3BlobStorage(config);
        var key = Guid.NewGuid();
        var url = new Uri(await storage.UploadUrl(new PhotoUpload
        {
            Key = key,
            ContentType = "image/png",
            Size = 512,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2)
        }));
        Assert.Equal($"http://localhost:8333/private-uploads/{PhotoMedia.OriginalKey(key)}", url.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("content-length;content-type;host;if-none-match", query["X-Amz-SignedHeaders"].ToString());
        Assert.False(string.IsNullOrEmpty(query["X-Amz-Signature"]));
    }

    [Fact]
    public void YuNet_detects_a_face_and_returns_no_faces_for_a_synthetic_scene()
    {
        using var detector = new YuNetFaceDetector(new(), NullLogger<YuNetFaceDetector>.Instance);
        using var face = SKBitmap.Decode(Path.Combine(AppContext.BaseDirectory, "fixtures", "face-eileen-collins.jpg"));
        var result = detector.Detect(face);
        Assert.NotEmpty(Assert.IsType<List<SKRect>>(result));
        Assert.Contains(result!, rect => rect.Left <= 56 && rect.Right >= 56 && rect.Top <= 61 && rect.Bottom >= 61);
        using var noFace = SKBitmap.Decode(Picture());
        Assert.Empty(detector.Detect(noFace)!);
        using var missing = new YuNetFaceDetector(new() { ModelPath = "missing.onnx" }, NullLogger<YuNetFaceDetector>.Instance);
        Assert.Null(missing.Detect(noFace));
    }

    internal static byte[] Picture(int width = 128, int height = 96, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var pixels = new SKBitmap(width, height);
        using var canvas = new SKCanvas(pixels);
        canvas.Clear(SKColors.Blue);
        using var paint = new SKPaint { Color = SKColors.Red };
        canvas.DrawRect(0, 0, width / 2f, height, paint);
        using var encoded = pixels.Encode(format, 95);
        return encoded.ToArray();
    }

    private static byte[] WithGps()
    {
        using var metadata = new MemoryStream();
        using var writer = new BinaryWriter(metadata, Encoding.ASCII, leaveOpen: true);
        writer.Write("II"u8);
        writer.Write((ushort)42);
        writer.Write(8);
        writer.Write((ushort)2);
        Entry(0x0112, 3, 1, 6);
        Entry(0x8825, 4, 1, 38);
        writer.Write(0);
        writer.Write((ushort)4);
        Entry(1, 2, 2, 'N');
        Entry(2, 5, 3, 92);
        Entry(3, 2, 2, 'E');
        Entry(4, 5, 3, 116);
        writer.Write(0);
        foreach (var coordinate in new[] { 58, 19, 0, 12, 17, 0 })
        {
            writer.Write(coordinate);
            writer.Write(1);
        }

        using var output = new MemoryStream();
        var jpeg = Picture(60, 30, SKEncodedImageFormat.Jpeg);
        output.Write(jpeg.AsSpan(0, 2));
        Segment(0xe1, [.. "Exif\0\0"u8, .. metadata.ToArray()]);
        Segment(0xe1, "http://ns.adobe.com/xap/1.0/\0<x:xmpmeta>private data</x:xmpmeta>"u8.ToArray());
        output.Write(jpeg.AsSpan(2));
        return output.ToArray();

        void Entry(ushort tag, ushort type, int count, int value)
        {
            writer.Write(tag);
            writer.Write(type);
            writer.Write(count);
            writer.Write(value);
        }

        void Segment(byte marker, byte[] payload)
        {
            output.WriteByte(0xff);
            output.WriteByte(marker);
            Span<byte> length = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)(payload.Length + 2));
            output.Write(length);
            output.Write(payload);
        }
    }
}
