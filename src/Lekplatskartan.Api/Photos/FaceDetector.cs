using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace Lekplatskartan.Api.Photos;

public interface IFaceDetector
{
    // Null represents an unavailable or inconclusive check.
    IReadOnlyList<SKRect>? Detect(SKBitmap bitmap);
}

public sealed class YuNetFaceDetector : IFaceDetector, IDisposable
{
    private readonly Lazy<InferenceSession?> _session;
    private readonly ILogger<YuNetFaceDetector> _logger;

    public YuNetFaceDetector(PhotoOptions options, ILogger<YuNetFaceDetector> logger)
    {
        _logger = logger;
        _session = new Lazy<InferenceSession?>(() =>
        {
            var path = options.ModelPath ?? Path.Combine(AppContext.BaseDirectory, "models", "face_detection_yunet_2023mar.onnx");
            if (!File.Exists(path))
            {
                logger.LogWarning("YuNet is unavailable. Photos will require manual review.");
                return null;
            }
            using var sessionOptions = new Microsoft.ML.OnnxRuntime.SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
            return new InferenceSession(path, sessionOptions);
        });
    }

    public IReadOnlyList<SKRect>? Detect(SKBitmap bitmap)
    {
        try
        {
            return _session.Value is { } session ? Detect(session, bitmap) : null;
        }
        catch (Exception error)
        {
            _logger.LogError(error, "YuNet could not check a photo.");
            return null;
        }
    }

    private static List<SKRect> Detect(InferenceSession session, SKBitmap bitmap)
    {
        var input = session.InputMetadata.Single();
        var height = input.Value.Dimensions[2];
        var width = input.Value.Dimensions[3];
        var scale = Math.Min(width / (float)bitmap.Width, height / (float)bitmap.Height);
        var fitted = SKRect.Create(bitmap.Width * scale, bitmap.Height * scale);
        using var sample = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(sample);
        using var image = SKImage.FromBitmap(bitmap);
        canvas.Clear(SKColors.Black);
        canvas.DrawImage(image, fitted, PhotoImages.Sampling);

        var tensor = new DenseTensor<float>([1, 3, height, width]);
        var plane = width * height;
        var pixels = tensor.Buffer.Span;
        using var pixelMap = sample.PeekPixels();
        var bgr = pixelMap.GetPixelSpan<SKColor>();
        for (var index = 0; index < plane; index++)
        {
            pixels[index] = bgr[index].Blue;
            pixels[index + plane] = bgr[index].Green;
            pixels[index + 2 * plane] = bgr[index].Red;
        }

        using var results = session.Run([NamedOnnxValue.CreateFromTensor(input.Key, tensor)]);
        var outputs = results.ToDictionary(result => result.Name, result => result.AsEnumerable<float>().ToArray());
        var faces = new List<SKRect>();
        foreach (var stride in new[] { 8, 16, 32 })
        {
            var columns = width / stride;
            var scores = outputs[$"cls_{stride}"];
            var objects = outputs[$"obj_{stride}"];
            var boxes = outputs[$"bbox_{stride}"];
            for (var i = 0; i < columns * (height / stride); i++)
            {
                var score = MathF.Sqrt(Math.Clamp(scores[i], 0, 1) * Math.Clamp(objects[i], 0, 1));
                if (!float.IsFinite(score) || score < .6f)
                {
                    continue;
                }
                var cx = (i % columns + boxes[i * 4]) * stride / scale;
                var cy = (i / columns + boxes[i * 4 + 1]) * stride / scale;
                var halfWidth = MathF.Exp(boxes[i * 4 + 2]) * stride / scale / 2;
                var halfHeight = MathF.Exp(boxes[i * 4 + 3]) * stride / scale / 2;
                var box = new SKRect(cx - halfWidth, cy - halfHeight, cx + halfWidth, cy + halfHeight);
                box.Intersect(SKRect.Create(bitmap.Width, bitmap.Height));
                if (box.Width > 0 && box.Height > 0)
                {
                    faces.Add(box);
                }
            }
        }
        return faces;
    }

    public void Dispose()
    {
        if (_session.IsValueCreated)
        {
            _session.Value?.Dispose();
        }
    }
}
