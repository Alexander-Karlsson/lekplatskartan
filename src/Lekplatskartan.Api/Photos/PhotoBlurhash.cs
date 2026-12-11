using System.Numerics;
using System.Text;
using SkiaSharp;

namespace Lekplatskartan.Api.Photos;

internal static class PhotoBlurhash
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz#$%*+,-.:;=?@[]^_{|}~";
    private const int Columns = 4;
    private const int Rows = 3;

    public static string Encode(SKBitmap source)
    {
        using var bitmap = PhotoImages.Resize(source, 32);
        var factors = new Vector3[Columns * Rows];
        for (var y = 0; y < Rows; y++)
        {
            for (var x = 0; x < Columns; x++)
            {
                factors[y * Columns + x] = Factor(bitmap, x, y);
            }
        }

        var max = factors.Skip(1).Max(value => Math.Max(Math.Abs(value.X), Math.Max(Math.Abs(value.Y), Math.Abs(value.Z))));
        var magnitude = Math.Clamp((int)(max * 166 - .5f), 0, 82);
        var scale = (magnitude + 1) / 166f;
        var hash = new StringBuilder(4 + factors.Length * 2);
        hash.Append(Alphabet[(Columns - 1) + (Rows - 1) * 9]).Append(Alphabet[magnitude]);
        var dc = factors[0];
        Write(hash, (Srgb(dc.X) << 16) | (Srgb(dc.Y) << 8) | Srgb(dc.Z), 4);
        foreach (var ac in factors.AsSpan(1))
        {
            Write(hash, Quantize(ac.X / scale) * 361 + Quantize(ac.Y / scale) * 19 + Quantize(ac.Z / scale), 2);
        }
        return hash.ToString();
    }

    private static Vector3 Factor(SKBitmap bitmap, int x, int y)
    {
        var sum = Vector3.Zero;
        for (var py = 0; py < bitmap.Height; py++)
        {
            for (var px = 0; px < bitmap.Width; px++)
            {
                var weight = MathF.Cos(MathF.PI * x * px / bitmap.Width) * MathF.Cos(MathF.PI * y * py / bitmap.Height);
                var color = bitmap.GetPixel(px, py);
                sum += weight * new Vector3(Linear(color.Red), Linear(color.Green), Linear(color.Blue));
            }
        }
        return sum * ((x == 0 && y == 0 ? 1f : 2f) / (bitmap.Width * bitmap.Height));
    }

    private static float Linear(byte component)
    {
        var value = component / 255f;
        return value <= .04045f ? value / 12.92f : MathF.Pow((value + .055f) / 1.055f, 2.4f);
    }

    private static int Srgb(float value)
    {
        value = Math.Clamp(value, 0, 1);
        return (int)(255 * (value <= .0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1 / 2.4f) - .055f) + .5f);
    }

    private static int Quantize(float value) =>
        Math.Clamp((int)(MathF.CopySign(MathF.Sqrt(Math.Abs(value)), value) * 9 + 9.5f), 0, 18);

    private static void Write(StringBuilder hash, int value, int length)
    {
        Span<char> digits = stackalloc char[length];
        for (var i = length - 1; i >= 0; i--)
        {
            digits[i] = Alphabet[value % 83];
            value /= 83;
        }
        hash.Append(digits);
    }
}
