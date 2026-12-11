using System.Security.Cryptography;
using System.Text;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Photos;
using Lekplatskartan.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Lekplatskartan.Importer;

internal static class DemoPhotoSeed
{
    internal static async Task Seed(string connection)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection, pg => pg.UseNetTopologySuite()));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddPhotos(builder.Configuration, runJobs: false);
        await using var app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage>();
        var processor = scope.ServiceProvider.GetRequiredService<IPhotoProcessor>();

        await db.Database.MigrateAsync();
        var places = await db.Places.Where(p => p.Status == PlaceStatus.Active &&
                (p.MunicipalityCode == "1487" || p.MunicipalityCode == "1488"))
            .OrderByDescending(p => p.Slug == "ravinen-trollhattans-kommun").ThenBy(p => p.Slug)
            .Take(6).ToListAsync();
        if (places.Count == 0)
        {
            throw new InvalidOperationException("Importera pilotplatserna innan du kör seed-demo-photos.");
        }
        var now = DateTimeOffset.UtcNow;
        var author = DemoSeed.CreateUser(1, now);
        var newcomer = DemoSeed.CreateUser(2, now);
        foreach (var user in new[] { author, newcomer })
        {
            if (!await db.Users.AnyAsync(u => u.Id == user.Id))
            {
                db.Users.Add(user);
            }
        }
        await db.SaveChangesAsync();

        for (var i = 0; i <= places.Count; i++)
        {
            var pending = i == places.Count;
            var place = places[pending ? 0 : i];
            var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"demo-photo/{place.Id}/{pending}")).AsSpan(0, 16));
            var photo = await db.Photos.FindAsync(id);
            if (photo is null)
            {
                using var illustration = Illustration(i);
                using var encoded = illustration.Encode(SKEncodedImageFormat.Png, 100);
                using var bytes = encoded.AsStream();
                photo = new Photo
                {
                    Id = id,
                    UserId = pending ? newcomer.Id : author.Id,
                    PlaceId = place.Id,
                    StorageKey = Guid.NewGuid(),
                    UploadKey = Guid.NewGuid(),
                    ContentType = "image/png",
                    Size = bytes.Length,
                    CreatedAt = now,
                    Flags = """{"demo":true,"license":"CC0-1.0"}"""
                };
                await storage.Write(false, PhotoMedia.OriginalKey(photo.UploadKey), bytes, photo.ContentType, default);
                db.Photos.Add(photo);
                await db.SaveChangesAsync();
            }
            if (photo.ProcessedAt is null)
            {
                await processor.ProcessPhoto(id, default);
                await db.Entry(photo).ReloadAsync();
            }
            if (photo.Status == "pending" && !pending && photo.ProcessedAt is not null)
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM photos WHERE id = {id} FOR UPDATE");
                await db.Entry(photo).ReloadAsync();
                if (photo.Status == "pending")
                {
                    // The generated scene is known to contain only playground equipment.
                    await PhotoProcessor.Publish(photo, storage, default);
                    photo.Status = "approved";
                    photo.ModeratedAt = now;
                    await db.SaveChangesAsync();
                }
                await tx.CommitAsync();
            }
            Console.WriteLine($"{place.Slug}  {photo.Status}");
        }
    }

    private static SKBitmap Illustration(int seed)
    {
        var bitmap = new SKBitmap(960, 600);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = true };
        var hues = new[] { "#92CFE1", "#B1BDDE", "#ABBCE5", "#9FC8E7", "#F8B880", "#99CDCA", "#D1B4D8" };
        using (var sky = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 520),
            [SKColor.Parse(hues[seed % hues.Length]), SKColor.Parse("#FFF1D6")], null, SKShaderTileMode.Clamp))
        {
            paint.Shader = sky;
            canvas.DrawRect(0, 0, 960, 600, paint);
            paint.Shader = null;
        }
        paint.Color = SKColor.Parse("#FFF3A6");
        canvas.DrawCircle(720 - 47 * seed, 121, 51, paint);
        paint.Color = SKColor.Parse("#9FC184");
        canvas.DrawOval(-140, 276, 830, 420, paint);
        paint.Color = SKColor.Parse("#72AD81");
        canvas.DrawOval(335, 302, 900, 400, paint);
        paint.Color = SKColor.Parse("#F2C583");
        canvas.DrawOval(110, 388, 760, 184, paint);

        paint.Color = SKColor.Parse("#3D5A69");
        paint.StrokeWidth = 12;
        paint.StrokeCap = SKStrokeCap.Round;
        canvas.DrawLine(165, 471, 227, 269, paint);
        canvas.DrawLine(409, 471, 349, 269, paint);
        canvas.DrawLine(227, 269, 349, 269, paint);
        paint.StrokeWidth = 5;
        canvas.DrawLine(271, 275, 268, 394, paint);
        canvas.DrawLine(310, 275, 314, 394, paint);
        paint.Color = SKColor.Parse("#D06752");
        canvas.DrawRoundRect(256, 391, 71, 15, 5, 5, paint);

        paint.Color = SKColor.Parse("#8B654C");
        canvas.DrawRect(524, 266, 21, 187, paint);
        canvas.DrawRect(649, 266, 21, 187, paint);
        paint.Color = SKColor.Parse("#D8765D");
        using var roof = new SKPath();
        roof.MoveTo(496, 270);
        roof.LineTo(596, 171);
        roof.LineTo(697, 270);
        roof.Close();
        canvas.DrawPath(roof, paint);
        paint.Color = SKColor.Parse("#F4AC4E");
        canvas.DrawRoundRect(517, 316, 161, 28, 8, 8, paint);
        paint.Color = SKColor.Parse("#4B9492");
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 19;
        using var slide = new SKPath();
        slide.MoveTo(672, 329);
        slide.CubicTo(744, 339, 728, 458, 825, 458);
        canvas.DrawPath(slide, paint);
        return bitmap;
    }
}
