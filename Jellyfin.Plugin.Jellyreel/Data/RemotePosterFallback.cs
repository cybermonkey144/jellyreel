using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Jellyreel.Stats;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Jellyreel.Data;

/// <summary>
/// Resolves poster URLs for deleted or unmatched titles using Jellyfin's configured metadata providers
/// (such as the built-in TMDb plugin), caching results in memory and on disk.
/// </summary>
internal sealed class RemotePosterFallback
{
    private const int MaxLookupsPerRequest = 15;
    private const string CacheFileName = "wrapped_remote_posters.json";
    private const string TmdbOriginalPrefix = "https://image.tmdb.org/t/p/original/";
    private const string TmdbW500Prefix = "https://image.tmdb.org/t/p/w500/";

    private static readonly TimeSpan HitTtl = TimeSpan.FromDays(30);
    private static readonly TimeSpan MissTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(5);

    private static readonly Regex TitleYearSuffix = new(
        @"^(?<name>.+?)\s*\((?<year>\d{4})\)\s*$",
        RegexOptions.Compiled);

    private static readonly Regex MultiSpace = new(@"\s+", RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, CacheEntry> Cache = new(StringComparer.Ordinal);
    private static readonly object CacheIoLock = new();
    private static bool _cacheLoaded;

    private readonly IProviderManager _providers;
    private readonly IApplicationPaths _paths;
    private readonly ILogger _logger;

    public RemotePosterFallback(IProviderManager providers, IApplicationPaths paths, ILogger logger)
    {
        _providers = providers;
        _paths = paths;
        _logger = logger;
    }

    public async Task FillMissingAsync(
        WrappedResult result,
        IReadOnlyDictionary<string, bool> titleKinds,
        Dictionary<string, string> posters,
        CancellationToken cancellationToken)
    {
        EnsureCacheLoaded();

        var targets = CollectMissingTargets(result, titleKinds, posters);
        if (targets.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var lookups = 0;
        var dirty = false;

        foreach (var (title, isShow) in targets)
        {
            if (posters.ContainsKey(title))
            {
                continue;
            }

            var cacheKey = BuildCacheKey(title, isShow);
            if (Cache.TryGetValue(cacheKey, out var cached) && IsFresh(cached, now))
            {
                if (!string.IsNullOrEmpty(cached.Url))
                {
                    posters.TryAdd(title, cached.Url);
                }

                continue;
            }

            if (lookups >= MaxLookupsPerRequest || cancellationToken.IsCancellationRequested)
            {
                break;
            }

            lookups++;
            var (succeeded, url) = await LookupRemoteUrlAsync(title, isShow, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            if (succeeded)
            {
                Cache[cacheKey] = new CacheEntry { Url = url, CheckedAtUtc = DateTime.UtcNow };
                dirty = true;
                if (!string.IsNullOrEmpty(url))
                {
                    posters.TryAdd(title, url);
                }
            }
        }

        if (dirty)
        {
            SaveCache();
        }
    }

    private static List<(string Title, bool IsShow)> CollectMissingTargets(
        WrappedResult result,
        IReadOnlyDictionary<string, bool> titleKinds,
        IReadOnlyDictionary<string, string> posters)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<(string Title, bool IsShow)>();

        void Add(string? title, bool isShow)
        {
            if (string.IsNullOrWhiteSpace(title) || posters.ContainsKey(title) || !seen.Add(title))
            {
                return;
            }

            list.Add((title, isShow));
        }

        void AddInferred(string? title)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return;
            }

            var isShow = titleKinds.TryGetValue(title, out var kind) && kind;
            Add(title, isShow);
        }

        var s = result.Server;
        foreach (var item in s.TopShows)
        {
            Add(item.Title, true);
        }

        foreach (var item in s.TopMovies)
        {
            Add(item.Title, false);
        }

        AddInferred(s.CrowdFavorite.Title);
        Add(s.Binge?.Show, true);
        Add(s.Devotion?.Show, true);
        Add(s.Bookends.First.Title, s.Bookends.First.IsShow);
        Add(s.Bookends.Last.Title, s.Bookends.Last.IsShow);
        foreach (var j in s.Journeys.Top)
        {
            Add(j.Title, true);
        }

        Add(s.Journeys.Fastest?.Title, true);
        foreach (var pair in s.WatchTwins.TopPairs)
        {
            foreach (var t in pair.SharedTitles)
            {
                AddInferred(t);
            }
        }

        if (s.WatchTwins.MostShared is { } mostShared)
        {
            foreach (var t in mostShared.SharedTitles)
            {
                AddInferred(t);
            }
        }

        foreach (var u in result.Users)
        {
            foreach (var item in u.TopShows)
            {
                Add(item.Title, true);
            }

            foreach (var item in u.TopMovies)
            {
                Add(item.Title, false);
            }

            Add(u.Binge?.Show, true);
            Add(u.Devotion?.Show, true);
            Add(u.Bookends.First.Title, u.Bookends.First.IsShow);
            Add(u.Bookends.Last.Title, u.Bookends.Last.IsShow);
            foreach (var j in u.Journeys.Top)
            {
                Add(j.Title, true);
            }

            Add(u.Journeys.Fastest?.Title, true);
            foreach (var twin in u.WatchTwins)
            {
                foreach (var t in twin.SharedTitles)
                {
                    AddInferred(t);
                }
            }
        }

        return list;
    }

    private async Task<(bool Succeeded, string? Url)> LookupRemoteUrlAsync(
        string title,
        bool isShow,
        CancellationToken cancellationToken)
    {
        var (cleanName, year) = SplitTitleYear(title);
        if (cleanName.Length == 0)
        {
            return (true, null);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(LookupTimeout);

        try
        {
            IEnumerable<RemoteSearchResult>? results;
            if (isShow)
            {
                var query = new RemoteSearchQuery<SeriesInfo>
                {
                    SearchInfo = new SeriesInfo { Name = cleanName, Year = year },
                    IncludeDisabledProviders = true,
                };
                results = await _providers.GetRemoteSearchResults<Series, SeriesInfo>(query, timeoutCts.Token)
                    .ConfigureAwait(false);
            }
            else
            {
                var query = new RemoteSearchQuery<MovieInfo>
                {
                    SearchInfo = new MovieInfo { Name = cleanName, Year = year },
                    IncludeDisabledProviders = true,
                };
                results = await _providers.GetRemoteSearchResults<Movie, MovieInfo>(query, timeoutCts.Token)
                    .ConfigureAwait(false);
            }

            return (true, PickBestImageUrl(results, cleanName, year));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("Timed out looking up remote poster for {Title}", title);
            return (false, null);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "Remote poster lookup failed for {Title}", title);
            return (false, null);
        }
    }

    private static string? PickBestImageUrl(
        IEnumerable<RemoteSearchResult>? results,
        string cleanName,
        int? year)
    {
        if (results is null)
        {
            return null;
        }

        var normalizedQuery = NormalizeForMatch(cleanName);
        string? bestUrl = null;
        var bestScore = int.MinValue;

        foreach (var item in results)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.ImageUrl))
            {
                continue;
            }

            if (!Uri.TryCreate(item.ImageUrl.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                continue;
            }

            var score = 0;
            var normalizedResult = NormalizeForMatch(item.Name);
            if (normalizedResult.Length > 0)
            {
                if (string.Equals(normalizedResult, normalizedQuery, StringComparison.OrdinalIgnoreCase))
                {
                    score += 4;
                }
                else if (normalizedResult.StartsWith(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                         || normalizedQuery.StartsWith(normalizedResult, StringComparison.OrdinalIgnoreCase)
                         || normalizedResult.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
                {
                    score += 1;
                }
            }

            if (year is int targetYear && item.ProductionYear == targetYear)
            {
                score += 2;
            }

            var provider = item.SearchProviderName ?? "";
            if (provider.Contains("MovieDb", StringComparison.OrdinalIgnoreCase)
                || provider.Contains("TMDb", StringComparison.OrdinalIgnoreCase))
            {
                score += 1;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestUrl = RewriteTmdbSize(uri.AbsoluteUri);
            }
        }

        return bestUrl;
    }

    private static string RewriteTmdbSize(string url)
    {
        if (url.StartsWith(TmdbOriginalPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return TmdbW500Prefix + url[TmdbOriginalPrefix.Length..];
        }

        return url;
    }

    private static (string CleanName, int? Year) SplitTitleYear(string title)
    {
        var trimmed = NormalizeForMatch(title);
        var match = TitleYearSuffix.Match(trimmed);
        if (match.Success && int.TryParse(match.Groups["year"].Value, out var year))
        {
            return (match.Groups["name"].Value.Trim(), year);
        }

        return (trimmed, null);
    }

    private static string BuildCacheKey(string title, bool isShow)
    {
        return (isShow ? "series:" : "movie:") + NormalizeForMatch(title).ToLowerInvariant();
    }

    private static string NormalizeForMatch(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var replaced = value.Trim()
            .Replace('\u2019', '\'')
            .Replace('\u2018', '\'')
            .Replace('\u201C', '"')
            .Replace('\u201D', '"');
        return MultiSpace.Replace(replaced, " ");
    }

    private static bool IsFresh(CacheEntry entry, DateTime now)
    {
        var ttl = string.IsNullOrEmpty(entry.Url) ? MissTtl : HitTtl;
        return now - entry.CheckedAtUtc < ttl;
    }

    private void EnsureCacheLoaded()
    {
        if (_cacheLoaded)
        {
            return;
        }

        lock (CacheIoLock)
        {
            if (_cacheLoaded)
            {
                return;
            }

            _cacheLoaded = true;
            var path = Path.Combine(_paths.CachePath, CacheFileName);
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }

                var raw = File.ReadAllText(path);
                var data = JsonSerializer.Deserialize<Dictionary<string, CacheEntry>>(raw);
                if (data is null)
                {
                    return;
                }

                var now = DateTime.UtcNow;
                foreach (var pair in data)
                {
                    if (pair.Value is not null && IsFresh(pair.Value, now))
                    {
                        Cache.TryAdd(pair.Key, pair.Value);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _logger.LogDebug(ex, "Could not load remote poster cache from {Path}", path);
            }
        }
    }

    private void SaveCache()
    {
        var path = Path.Combine(_paths.CachePath, CacheFileName);
        var tempPath = path + ".tmp";
        lock (CacheIoLock)
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var snapshot = new Dictionary<string, CacheEntry>(Cache, StringComparer.Ordinal);
                File.WriteAllText(tempPath, JsonSerializer.Serialize(snapshot));
                File.Move(tempPath, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Could not write remote poster cache to {Path}", path);
            }
        }
    }

    private sealed class CacheEntry
    {
        public string? Url { get; set; }

        public DateTime CheckedAtUtc { get; set; }
    }
}
