using System.Text.Json;
using Jellyfin.Plugin.Jellyreel.Stats;

var start = new DateOnly(2026, 1, 1);
var end = new DateOnly(2026, 11, 30);
DateOnly? startOpt = start;
DateOnly? endOpt = end;
string? input = null;
string? output = null;
string? creditsPath = null;
string? detailsPath = null;
var source = "history file";
var longPlays = "cap";
var minSeconds = 60;
var maxHours = 4;

for (var i = 0; i < args.Length; i++)
{
    string Next() => args[++i];
    switch (args[i])
    {
        case "--input":
            input = Next();
            break;
        case "--output":
            output = Next();
            break;
        case "--start":
            startOpt = DateOnly.Parse(Next());
            break;
        case "--end":
            endOpt = DateOnly.Parse(Next());
            break;
        case "--all-dates":
            startOpt = null;
            endOpt = null;
            break;
        case "--source":
            source = Next();
            break;
        case "--long-plays":
            longPlays = Next();
            break;
        case "--min-seconds":
            minSeconds = int.Parse(Next());
            break;
        case "--max-hours":
            maxHours = int.Parse(Next());
            break;
        case "--credits":
            creditsPath = Next();
            break;
        case "--details":
            detailsPath = Next();
            break;
        default:
            if (args[i].StartsWith('-'))
            {
                Console.Error.WriteLine($"Unknown argument {args[i]}");
                return 2;
            }

            input ??= args[i];
            break;
    }
}

if (string.IsNullOrEmpty(input))
{
    Console.Error.WriteLine("Usage: wrapped-stats --input history.json [--output stats.json] [--start YYYY-MM-DD] [--end YYYY-MM-DD] [--all-dates] [--credits file] [--details file]");
    return 2;
}

var jsonOpts = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
};
var rows = JsonSerializer.Deserialize<List<HistoryRow>>(File.ReadAllText(input), jsonOpts) ?? [];
var options = new WrappedOptions
{
    Start = startOpt,
    End = endOpt,
    MinSeconds = minSeconds,
    MaxSeconds = maxHours * 3600,
    LongPlays = longPlays,
    Source = source,
    Credits = creditsPath is null ? null : ReadCredits(creditsPath, jsonOpts),
    Details = detailsPath is null ? null : ReadDetails(detailsPath, jsonOpts),
};

var stats = WrappedEngine.Compute(rows, options);
var json = JsonSerializer.Serialize(stats, WrappedEngine.JsonOptions);
if (string.IsNullOrEmpty(output))
{
    Console.WriteLine(json);
}
else
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)) ?? ".");
    File.WriteAllText(output, json);
    Console.Error.WriteLine($"wrote {output}");
}

return 0;

static Dictionary<string, CreditItem> ReadCredits(string path, JsonSerializerOptions opts)
{
    using var doc = JsonDocument.Parse(File.ReadAllText(path));
    var root = doc.RootElement;
    if (root.TryGetProperty("items", out var items))
    {
        root = items;
    }

    var map = new Dictionary<string, CreditItem>();
    foreach (var prop in root.EnumerateObject())
    {
        var item = new CreditItem();
        if (prop.Value.TryGetProperty("skip", out var skip))
        {
            item.Skip = skip.ValueKind == JsonValueKind.True;
        }

        if (prop.Value.TryGetProperty("cast", out var cast))
        {
            foreach (var entry in cast.EnumerateArray())
            {
                item.Cast.Add(new CreditCast
                {
                    Name = entry[0].GetString() ?? "",
                    Role = entry.GetArrayLength() > 1 ? entry[1].GetString() ?? "" : "",
                    Weight = entry.GetArrayLength() > 2 ? entry[2].GetDouble() : 1,
                });
            }
        }

        if (prop.Value.TryGetProperty("directors", out var directors))
        {
            foreach (var name in directors.EnumerateArray())
            {
                item.Directors.Add(name.GetString() ?? "");
            }
        }

        map[prop.Name] = item;
    }

    return map;
}

static Dictionary<string, ItemDetail> ReadDetails(string path, JsonSerializerOptions opts)
{
    using var doc = JsonDocument.Parse(File.ReadAllText(path));
    var map = new Dictionary<string, ItemDetail>();
    foreach (var prop in doc.RootElement.EnumerateObject())
    {
        var detail = new ItemDetail();
        if (prop.Value.TryGetProperty("genres", out var genres))
        {
            foreach (var genre in genres.EnumerateArray())
            {
                var name = genre.GetString();
                if (!string.IsNullOrEmpty(name))
                {
                    detail.Genres.Add(name);
                }
            }
        }

        if (prop.Value.TryGetProperty("year", out var year) && year.ValueKind == JsonValueKind.Number)
        {
            detail.Year = year.GetInt32();
        }

        map[prop.Name] = detail;
    }

    return map;
}
