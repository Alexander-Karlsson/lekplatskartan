using System.Text.Json;
using Lekplatskartan.Api.Data;
using Lekplatskartan.Api.Community;
using Microsoft.EntityFrameworkCore;

namespace Lekplatskartan.Importer;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            var command = args.FirstOrDefault() ?? "--help";
            if (command is "--help" or "-h")
            {
                Console.WriteLine("""
                    osm --file <path.osm.pbf|path.osm> [--municipalities 1487,1488] [--dry-run]
                    municipal --file <path.csv> --source-key <key> --license <CC0|CC-BY-4.0> --attribution <text> [--municipality-code 1280]
                    export-odbl --output <path.geojson>
                    stats
                    aggregate
                    seed-demo [--users 8]
                    seed-demo-photos
                    seed-demo-community
                    Alla kommandon accepterar --connection <anslutningssträng>.
                    """);
                return 0;
            }

            var options = new Dictionary<string, string?>(StringComparer.Ordinal);
            var valid = command switch
            {
                "osm" => new[] { "--file", "--municipalities", "--dry-run" },
                "municipal" => ["--file", "--source-key", "--license", "--attribution", "--municipality-code"],
                "export-odbl" => ["--output"],
                "stats" or "aggregate" or "seed-demo-photos" or "seed-demo-community" => [],
                "seed-demo" => ["--users"],
                _ => throw new ArgumentException("Okänt kommando. Ange --help för hjälp.")
            };
            for (var i = 1; i < args.Length; i++)
            {
                var option = args[i];
                if (option != "--connection" && !valid.Contains(option) || options.ContainsKey(option))
                {
                    throw new ArgumentException($"Ogiltigt eller upprepat argument: {option}");
                }
                options.Add(option, option == "--dry-run" ? null :
                    ++i < args.Length && !args[i].StartsWith("--", StringComparison.Ordinal) ? args[i] :
                    throw new ArgumentException($"Värde saknas för {option}."));
            }

            string Required(string option) => options.GetValueOrDefault(option) ??
                throw new ArgumentException($"Argumentet {option} krävs.");

            var connection = options.GetValueOrDefault("--connection")
                ?? Environment.GetEnvironmentVariable("ConnectionStrings__Default")
                ?? "Host=localhost;Database=lekplatskartan;Username=lekplatskartan;Password=lekplatskartan-dev";
            await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(connection, postgres => postgres.UseNetTopologySuite()).Options);
            var importer = new ImportService(db);
            switch (command)
            {
                case "osm":
                    var codes = options.GetValueOrDefault("--municipalities")?.Split(',', StringSplitOptions.TrimEntries) ?? [];
                    if (!codes.All(ImportService.IsMunicipalityCode))
                    {
                        throw new ArgumentException("Ange fyrsiffriga kommunkoder separerade med kommatecken.");
                    }
                    Print(await importer.ImportOsm(Required("--file"), codes.ToHashSet(), options.ContainsKey("--dry-run")));
                    break;
                case "municipal":
                    Print(await importer.ImportMunicipal(Required("--file"), Required("--source-key"), Required("--license"),
                        Required("--attribution"), options.GetValueOrDefault("--municipality-code") ?? "", Console.Error.WriteLine));
                    break;
                case "export-odbl":
                    await using (var output = File.Create(Required("--output")))
                    {
                        await importer.ExportOdbl(output);
                    }
                    break;
                case "aggregate":
                    await db.Database.MigrateAsync();
                    Print(new { refreshed = await new Aggregation(db).RefreshAll() });
                    break;
                case "seed-demo":
                    if (!int.TryParse(options.GetValueOrDefault("--users") ?? "8", out var users) || users is < 2 or > 100)
                    {
                        throw new ArgumentException("Ange 2–100 demokonton med --users.");
                    }
                    await DemoSeed.Seed(db, users);
                    break;
                case "seed-demo-community":
                    await DemoCommunitySeed.Seed(db);
                    break;
                case "seed-demo-photos":
                    await DemoPhotoSeed.Seed(connection);
                    break;
                case "stats":
                    var counts = await db.Places.AsNoTracking().Where(p => p.Status == Lekplatskartan.Domain.PlaceStatus.Active)
                        .GroupBy(p => new { p.MunicipalityCode, p.Source })
                        .Select(group => new
                        {
                            group.Key.MunicipalityCode,
                            group.Key.Source,
                            count = group.Count()
                        }).OrderBy(row => row.MunicipalityCode).ThenBy(row => row.Source).ToListAsync();
                    Print(counts.Select(row => new
                    {
                        row.MunicipalityCode,
                        source = JsonNamingPolicy.SnakeCaseLower.ConvertName(row.Source.ToString()),
                        row.count
                    }));
                    break;
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static void Print<T>(T value) => Console.WriteLine(JsonSerializer.Serialize(value, JsonSerializerOptions.Web));
}
