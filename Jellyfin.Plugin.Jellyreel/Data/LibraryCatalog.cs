using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Jellyreel.Stats;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.Jellyreel.Data;

internal sealed class LibraryHit
{
    public string Type { get; set; } = "";

    public string Name { get; set; } = "";

    public string? SeriesName { get; set; }

    public string? SeriesId { get; set; }

    public int? ParentIndexNumber { get; set; }

    public int? IndexNumber { get; set; }
}

/// <summary>
/// Posters, genres, years and cast/crew from <see cref="ILibraryManager"/>.
/// Supplies posters, people and details.
/// </summary>
internal sealed class LibraryCatalog
{
    private const int MovieCastLimit = 8;
    private const int EpisodeCastLimit = 10;
    private const int SeriesCastLimit = 15;

    private static readonly HashSet<string> SkipGenres = new(StringComparer.OrdinalIgnoreCase)
    {
        "reality", "talk", "talk show", "news", "documentary", "game show",
    };

    private static readonly Dictionary<string, string[]> GenreAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["action & adventure"] = ["Action", "Adventure"],
        ["sci-fi & fantasy"] = ["Science Fiction", "Fantasy"],
        ["war & politics"] = ["War", "Politics"],
        ["sci-fi"] = ["Science Fiction"],
        ["science-fiction"] = ["Science Fiction"],
        ["kids"] = ["Family"],
        ["children"] = ["Family"],
        ["talk show"] = ["Talk"],
        ["reality-tv"] = ["Reality"],
        ["game-show"] = ["Game Show"],
        ["suspense"] = ["Thriller"],
        ["anime"] = ["Animation"],
        ["martial arts"] = ["Action"],
        ["musical"] = ["Music"],
        ["tv movie"] = [],
        ["mini-series"] = [],
        ["miniseries"] = [],
    };

    private static readonly Regex SelfRole = new(
        @"\b(self|himself|herself|themselves|narrator|host|presenter|judge)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TitleYear = new(@"\s*\((\d{4})\)\s*$", RegexOptions.Compiled);
    private static readonly Regex MultiSpace = new(@"\s+", RegexOptions.Compiled);

    private readonly ILibraryManager _library;
    private readonly Dictionary<string, BaseItem?> _items = new(StringComparer.Ordinal);
    private Dictionary<string, List<BaseItem>>? _moviesByTitle;
    private Dictionary<string, List<BaseItem>>? _seriesByTitle;

    public Dictionary<string, CreditItem> Credits { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, ItemDetail> Details { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> Posters { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> Faces { get; } = new(StringComparer.Ordinal);

    public LibraryCatalog(ILibraryManager library)
    {
        _library = library;
    }

    public LibraryHit? Describe(string? itemId)
    {
        var item = Find(itemId);
        if (item is null)
        {
            return null;
        }

        var hit = new LibraryHit
        {
            Name = item.Name ?? "",
            Type = item switch
            {
                Episode => "Episode",
                Movie => "Movie",
                Series => "Series",
                _ => item.GetType().Name,
            },
            ParentIndexNumber = item.ParentIndexNumber,
            IndexNumber = item.IndexNumber,
        };

        if (item is Episode episode)
        {
            var series = episode.Series;
            hit.SeriesName = series?.Name;
            if (string.IsNullOrEmpty(hit.SeriesName))
            {
                hit.SeriesName = episode.SeriesName;
            }

            if (series is not null)
            {
                hit.SeriesId = series.Id.ToString("N");
            }
        }

        return hit;
    }

    public void Collect(IEnumerable<HistoryRow> rows)
    {
        foreach (var row in rows)
        {
            var isSeries = !string.IsNullOrEmpty(row.SeriesName);
            var lookupTitle = isSeries ? row.SeriesName : row.NowPlayingItemName;
            var main = Find(row.NowPlayingItemId) ?? FindByTitle(lookupTitle, isSeries);
            if (main is null)
            {
                var year = YearFrom(row.SeriesName) ?? YearFrom(row.NowPlayingItemName);
                if (year is not null && !string.IsNullOrEmpty(row.NowPlayingItemId))
                {
                    Details.TryAdd(row.NowPlayingItemId, new ItemDetail { Year = year });
                }

                continue;
            }

            var detailItem = main is Episode episode && episode.Series is { } series ? series : main;
            if (!string.IsNullOrEmpty(row.NowPlayingItemId))
            {
                Details.TryAdd(row.NowPlayingItemId, DetailOf(detailItem, row.SeriesName ?? row.NowPlayingItemName));
                AddCredits(row.NowPlayingItemId, detailItem);
            }

            var posterItem = ImageOf(detailItem);
            if (!posterItem.HasImage(ImageType.Primary, 0))
            {
                var fallback = FindByTitle(lookupTitle, isSeries);
                if (fallback is not null && fallback.HasImage(ImageType.Primary, 0))
                {
                    posterItem = fallback;
                }
            }

            AddPoster(lookupTitle, posterItem);
            AddPoster(row.NowPlayingItemName, posterItem);
            AddPoster(detailItem.Name, posterItem);

            if (string.IsNullOrEmpty(row.EpisodeId))
            {
                continue;
            }

            var episodeItem = Find(row.EpisodeId);
            if (episodeItem is null)
            {
                continue;
            }

            AddCredits(row.EpisodeId, episodeItem);
            var image = episodeItem.HasImage(ImageType.Primary, 0) ? episodeItem : posterItem;
            AddPoster(episodeItem.Name, image);
        }
    }

    /// <summary>Resolves Primary image IDs for displayed cast and director names.</summary>
    public void CollectFaces(IEnumerable<string> names)
    {
        foreach (var raw in names)
        {
            var name = raw?.Trim();
            if (string.IsNullOrEmpty(name) || Faces.ContainsKey(name))
            {
                continue;
            }

            var person = _library.GetPerson(name);
            if (person is not null && person.HasImage(ImageType.Primary, 0))
            {
                Faces[name] = person.Id.ToString("N");
            }
        }
    }

    private BaseItem? Find(string? itemId)
    {
        var key = Ids.Normalize(itemId);
        if (key.Length == 0 || !Guid.TryParse(key, out var id) || id == Guid.Empty)
        {
            return null;
        }

        if (_items.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var item = _library.GetItemById(id);
        _items[key] = item;
        return item;
    }

    private BaseItem? FindByTitle(string? title, bool isSeries)
    {
        var normalized = NormalizeTitle(title);
        if (normalized.Length == 0)
        {
            return null;
        }

        EnsureTitleIndex();
        var map = isSeries ? _seriesByTitle! : _moviesByTitle!;
        var stripped = StripYear(normalized);
        if (!map.TryGetValue(normalized, out var candidates)
            && (string.Equals(stripped, normalized, StringComparison.OrdinalIgnoreCase)
                || !map.TryGetValue(stripped, out candidates)))
        {
            return null;
        }

        return candidates.Count == 1 ? candidates[0] : PickBest(candidates, normalized, YearFrom(title));
    }

    private void EnsureTitleIndex()
    {
        if (_moviesByTitle is not null && _seriesByTitle is not null)
        {
            return;
        }

        _moviesByTitle = new Dictionary<string, List<BaseItem>>(StringComparer.OrdinalIgnoreCase);
        _seriesByTitle = new Dictionary<string, List<BaseItem>>(StringComparer.OrdinalIgnoreCase);

        var items = _library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            IsVirtualItem = false,
        });

        foreach (var item in items)
        {
            var target = item is Series ? _seriesByTitle : _moviesByTitle;
            var normalized = NormalizeTitle(item.Name);
            if (normalized.Length == 0)
            {
                continue;
            }

            AddIndexKey(target, normalized, item);
            var stripped = StripYear(normalized);
            if (stripped.Length == 0)
            {
                continue;
            }

            AddIndexKey(target, stripped, item);
            if (item.ProductionYear is int year && year > 0)
            {
                AddIndexKey(target, $"{stripped} ({year.ToString(CultureInfo.InvariantCulture)})", item);
            }
        }
    }

    private static void AddIndexKey(Dictionary<string, List<BaseItem>> map, string key, BaseItem item)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = [];
            map[key] = list;
        }

        if (!list.Contains(item))
        {
            list.Add(item);
        }
    }

    private static BaseItem PickBest(List<BaseItem> candidates, string normalizedQuery, int? targetYear)
    {
        var best = candidates[0];
        var bestScore = CandidateScore(best, normalizedQuery, targetYear);
        for (var i = 1; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var score = CandidateScore(candidate, normalizedQuery, targetYear);
            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }

        return best;
    }

    private static int CandidateScore(BaseItem item, string normalizedQuery, int? targetYear)
    {
        var score = 0;
        if (item.HasImage(ImageType.Primary, 0))
        {
            score += 4;
        }

        if (targetYear is int year && item.ProductionYear == year)
        {
            score += 2;
        }

        if (string.Equals(NormalizeTitle(item.Name), normalizedQuery, StringComparison.OrdinalIgnoreCase))
        {
            score += 1;
        }

        return score;
    }

    private static string NormalizeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "";
        }

        var replaced = title.Trim()
            .Replace('\u2019', '\'')
            .Replace('\u2018', '\'')
            .Replace('\u201C', '"')
            .Replace('\u201D', '"');
        return MultiSpace.Replace(replaced, " ");
    }

    private static string StripYear(string normalizedTitle) => TitleYear.Replace(normalizedTitle, "").Trim();

    private void AddCredits(string key, BaseItem item)
    {
        if (Credits.ContainsKey(key))
        {
            return;
        }

        var limit = item switch
        {
            Episode => EpisodeCastLimit,
            Series => SeriesCastLimit,
            _ => MovieCastLimit,
        };

        var credit = new CreditItem();
        foreach (var genre in RawGenres(item))
        {
            if (SkipGenres.Contains(genre))
            {
                credit.Skip = true;
                break;
            }
        }

        foreach (var person in _library.GetPeople(item) ?? [])
        {
            var personName = person.Name?.Trim();
            if (string.IsNullOrEmpty(personName))
            {
                continue;
            }

            var kind = person.Type.ToString();
            if (kind is "Actor" or "GuestStar")
            {
                if (credit.Cast.Count >= limit || SelfRole.IsMatch(person.Role ?? ""))
                {
                    continue;
                }

                credit.Cast.Add(new CreditCast { Name = personName, Role = person.Role ?? "", Weight = 1 });
            }
            else if (kind == "Director")
            {
                credit.Directors.Add(personName);
            }
            else
            {
                continue;
            }
        }

        Credits[key] = credit;
    }

    private void AddPoster(string? title, BaseItem? item)
    {
        if (string.IsNullOrWhiteSpace(title) || item is null || !item.HasImage(ImageType.Primary, 0))
        {
            return;
        }

        Posters.TryAdd(title, item.Id.ToString("N"));
    }

    private static BaseItem ImageOf(BaseItem item)
    {
        if (item is Episode episode && episode.Series is { } series && series.HasImage(ImageType.Primary, 0))
        {
            return series;
        }

        return item;
    }

    private static ItemDetail DetailOf(BaseItem item, string? title)
    {
        int? year = item.ProductionYear;
        if (year is not > 0)
        {
            year = YearFrom(item.Name) ?? YearFrom(title);
        }

        return new ItemDetail { Genres = NormalizeGenres(RawGenres(item)), Year = year };
    }

    private static List<string> RawGenres(BaseItem item)
    {
        var list = new List<string>();
        if (item.Genres is null)
        {
            return list;
        }

        foreach (var genre in item.Genres)
        {
            if (!string.IsNullOrWhiteSpace(genre))
            {
                list.Add(genre.Trim());
            }
        }

        return list;
    }

    private static List<string> NormalizeGenres(IEnumerable<string> genres)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var genre in genres)
        {
            var names = GenreAliases.TryGetValue(genre, out var alias) ? alias : [genre];
            foreach (var name in names)
            {
                if (name.Length > 0 && seen.Add(name))
                {
                    result.Add(name);
                }
            }
        }

        return result;
    }

    private static int? YearFrom(string? title)
    {
        if (string.IsNullOrEmpty(title))
        {
            return null;
        }

        var match = TitleYear.Match(title);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year)
            ? year
            : null;
    }
}
