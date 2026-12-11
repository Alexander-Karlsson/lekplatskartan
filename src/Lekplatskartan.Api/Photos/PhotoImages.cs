using SkiaSharp;

namespace Lekplatskartan.Api.Photos;

public sealed class InvalidPhotoException(string message) : Exception(message);

public sealed class PhotoImages(PhotoOptions options)
{
    public static IReadOnlyList<int> Variants { get; } = [320, 800, 1600];
    internal static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    public static bool Supported(string? mime) => mime is "image/jpeg" or "image/png" or "image/webp";

    public static bool MatchesSignature(ReadOnlySpan<byte> bytes, string mime) => mime switch
    {
        "image/jpeg" => bytes.StartsWith(new byte[] { 0xff, 0xd8, 0xff }),
        "image/png" => bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }),
        "image/webp" => bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8),
        _ => false
    };

    public static async Task<MemoryStream> ReadBounded(Stream source, long size, CancellationToken ct)
    {
        var result = new MemoryStream((int)size);
        try
        {
            result.SetLength(size);
            if (await source.ReadAtLeastAsync(result.GetBuffer().AsMemory(0, (int)size), (int)size, false, ct) != size ||
                await source.ReadAsync(new byte[1], ct) != 0)
            {
                throw new InvalidPhotoException("Filens storlek stämmer inte med uppladdningen.");
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    public SKBitmap Decode(Stream source, string mime, long size)
    {
        if (size <= 0 || size > options.MaxBytes)
        {
            throw new InvalidPhotoException("Filen är för stor eller tom.");
        }
        Span<byte> signature = stackalloc byte[12];
        var read = source.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false);
        source.Position = 0;
        if (!MatchesSignature(signature[..read], mime))
        {
            throw new InvalidPhotoException("Filtypen stämmer inte med bilden.");
        }
        using var codec = SKCodec.Create(source);
        if (codec is null || codec.FrameCount > 1)
        {
            throw new InvalidPhotoException("Bilden kunde inte läsas eller är animerad.");
        }
        var width = codec.Info.Width;
        var height = codec.Info.Height;
        if (width <= 0 || height <= 0 || (long)width * height > options.MaxPixels)
        {
            throw new InvalidPhotoException("Bilden innehåller för många pixlar.");
        }
        using var colorSpace = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul, colorSpace);
        using var decoded = new SKBitmap(info);
        if (codec.GetPixels(info, decoded.GetPixels()) != SKCodecResult.Success)
        {
            throw new InvalidPhotoException("Bilden kunde inte läsas.");
        }

        // EXIF orientation is applied to pixels, and all variants are encoded from fresh rasters.
        var origin = codec.EncodedOrigin;
        var swapped = (int)origin >= (int)SKEncodedOrigin.LeftTop;
        var (w, h) = Fit(swapped ? height : width, swapped ? width : height, Variants[^1]);
        var output = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(output);
        canvas.Clear(SKColors.White);
        canvas.Scale(w / (float)(swapped ? height : width), h / (float)(swapped ? width : height));
        canvas.Concat(Orientation(origin, width, height));
        using var image = SKImage.FromBitmap(decoded);
        canvas.DrawImage(image, 0, 0, Sampling);
        return output;
    }

    private static SKMatrix Orientation(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity
    };

    public static SKBitmap Resize(SKBitmap source, int max)
    {
        var (width, height) = Fit(source.Width, source.Height, max);
        return source.Resize(new SKImageInfo(width, height, source.ColorType, source.AlphaType), Sampling)
            ?? throw new InvalidOperationException("Could not resize photo.");
    }

    private static (int Width, int Height) Fit(int width, int height, int cap)
    {
        var scale = Math.Min(1, cap / (double)Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    internal static async Task<MemoryStream> ReadVariant(IBlobStorage storage, Photo photo, int size, CancellationToken ct)
    {
        await using var stream = await storage.Read(false, PhotoMedia.ReviewKey(photo, size), ct)
            ?? throw new IOException("Processed photo variant is missing.");
        var copy = new MemoryStream();
        try
        {
            await stream.CopyToAsync(copy, ct);
            copy.Position = 0;
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }

    public static async Task WriteVariants(IBlobStorage storage, Photo photo, SKBitmap bitmap, CancellationToken ct)
    {
        foreach (var size in Variants)
        {
            using var scaled = Resize(bitmap, size);
            using var webp = scaled.Encode(SKEncodedImageFormat.Webp, 82)
                ?? throw new InvalidOperationException("Could not encode photo as WebP.");
            using var bytes = webp.AsStream();
            await storage.Write(false, PhotoMedia.ReviewKey(photo, size), bytes, "image/webp", ct);
        }

        photo.Width = bitmap.Width;
        photo.Height = bitmap.Height;
        photo.Blurhash = PhotoBlurhash.Encode(bitmap);
    }

    public static void Blur(SKBitmap bitmap, IReadOnlyList<SKRect> faces)
    {
        using var canvas = new SKCanvas(bitmap);
        using var snapshot = SKImage.FromBitmap(bitmap);
        foreach (var face in faces)
        {
            var padded = face;
            padded.Inflate(face.Width * .3f, face.Height * .3f);
            var sigma = Math.Max(8, Math.Max(face.Width, face.Height) / 4);
            using var filter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { ImageFilter = filter };
            canvas.Save();
            canvas.ClipRect(padded);
            canvas.DrawImage(snapshot, 0, 0, paint);
            canvas.Restore();
        }
    }
}
