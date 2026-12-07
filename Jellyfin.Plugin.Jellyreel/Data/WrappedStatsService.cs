using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Jellyreel.Configuration;
using Jellyfin.Plugin.Jellyreel.Stats;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Activity;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Jellyreel.Data;

public sealed class WrappedPayload
{
    [JsonPropertyName("meta")]
    public WrappedMeta Meta { get; set; } = new();

    [JsonPropertyName("server")]
    public ServerDeck Server { get; set; } = new();

    [JsonPropertyName("users")]
    public List<UserDeck> Users { get; set; } = [];

    /// <summary>Title to the library item id whose primary image is the poster.</summary>
    [JsonPropertyName("posters")]
    public Dictionary<string, string> Posters { get; set; } = new();

    /// <summary>Person name to the person item id whose primary image is the face.</summary>
    [JsonPropertyName("faces")]
    public Dictionary<string, string> Faces { get; set; } = new();
}

/// <summary>Builds the Jellyreel deck for one signed-in user from Playback Reporting, the activity log and the library.</summary>
public sealed class WrappedStatsService
{
    private readonly ILibraryManager _library;
    private readonly IActivityManager _activity;
    private readonly IUserManager _users;
    private readonly IApplicationPaths _paths;
    private readonly ILogger<WrappedStatsService> _logger;
    private readonly RemotePosterFallback _remotePosters;

    public WrappedStatsService(
        ILibraryManager library,
        IActivityManager activity,
        IUserManager users,
        IApplicationPaths paths,
        IProviderManager providers,
        ILogger<WrappedStatsService> logger)
    {
        _library = library;
        _activity = activity;
        _users = users;
        _paths = paths;
        _logger = logger;
        _remotePosters = new RemotePosterFallback(providers, paths, logger);
    }

    public async Task<WrappedPayload> BuildAsync(Guid? viewerId, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var visibility = PluginConfiguration.NormalizeVisibility(config.ServerUserVisibility);
        var optedOutIds = (config.OptedOutUserIds ?? [])
            .Select(Ids.Normalize)
            .Where(id => id.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var viewerKey = viewerId is Guid vid && vid != Guid.Empty ? Ids.Normalize(vid.ToString("N")) : "";
        var viewerName = viewerId is Guid g && g != Guid.Empty ? _users.GetUserById(g)?.Username : null;
        var viewerOptedOut = viewerKey.Length > 0 && optedOutIds.Contains(viewerKey);

        var pluginRows = PlaybackReportingStore.Read(_paths, _logger);
        var rows = pluginRows;
        var usedBackfill = false;
        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        if (WantsBackfill(config))
        {
            var (extra, logNames) = await ActivityLogBackfill.ReadAsync(_activity, pluginRows, cancellationToken)
                .ConfigureAwait(false);
            foreach (var pair in logNames)
            {
                names[pair.Key] = pair.Value;
            }

            var catalog = new LibraryCatalog(_library);
            var hits = new Dictionary<string, LibraryHit>(StringComparer.Ordinal);
            foreach (var id in extra.Select(r => r.ItemId).Distinct())
            {
                var hit = catalog.Describe(id);
                if (hit is not null)
                {
                    hits[id] = hit;
                }
            }

            var series = ActivityLogBackfill.SeriesNames(pluginRows).ToList();
            series.AddRange(hits.Values.Select(h => h.SeriesName).Where(s => !string.IsNullOrEmpty(s))!);
            ActivityLogBackfill.TypeRows(extra, hits, series);
            var typed = extra.Where(r => r.ItemType is "Movie" or "Episode").ToList();
            if (typed.Count > 0)
            {
                usedBackfill = true;
            }

            rows = typed.Concat(pluginRows).ToList();
            _logger.LogInformation("Activity log backfill added {Count} plays", typed.Count);
        }

        foreach (var id in rows.Select(r => r.UserId).Distinct())
        {
            if (!Guid.TryParse(id, out var guid) || guid == Guid.Empty)
            {
                continue;
            }

            var user = _users.GetUserById(guid);
            var username = user?.Username;
            if (!string.IsNullOrEmpty(username))
            {
                names[Ids.Normalize(id)] = username;
            }
        }

        var sharedRows = optedOutIds.Count > 0
            ? rows.Where(r => !optedOutIds.Contains(Ids.Normalize(r.UserId))).ToList()
            : rows;
        var viewerRows = viewerOptedOut
            ? rows.Where(r => string.Equals(Ids.Normalize(r.UserId), viewerKey, StringComparison.OrdinalIgnoreCase)).ToList()
            : [];

        var itemIds = sharedRows.Concat(viewerRows).Select(r => r.ItemId).Distinct();
        var lookup = new LibraryCatalog(_library);
        var hitsById = new Dictionary<string, LibraryHit>(StringComparer.Ordinal);
        foreach (var id in itemIds)
        {
            var hit = lookup.Describe(id);
            if (hit is not null)
            {
                hitsById[id] = hit;
            }
        }

        var sharedHistory = ToHistory(sharedRows, hitsById, names);
        var viewerHistory = viewerOptedOut ? ToHistory(viewerRows, hitsById, names) : [];

        lookup.Collect(sharedHistory);
        if (viewerHistory.Count > 0)
        {
            lookup.Collect(viewerHistory);
        }

        var source = pluginRows.Count > 0
            ? usedBackfill ? "Playback Reporting + activity log" : "Playback Reporting"
            : "activity log";
        var options = Options(
            config,
            source,
            lookup.Credits.Count > 0 ? lookup.Credits : null,
            lookup.Details.Count > 0 ? lookup.Details : null);

        var sharedResult = TryCompute(sharedHistory, options);
        WrappedResult result;
        if (viewerOptedOut)
        {
            var viewerResult = TryCompute(viewerHistory, options);
            if (sharedResult is null && viewerResult is null)
            {
                throw new InvalidOperationException("No cleaned plays found in the selected date range");
            }

            result = sharedResult ?? EmptySharedResult(viewerResult!);
            result.Users = viewerResult is not null ? FilterToViewer(viewerResult.Users, viewerName) : [];
            foreach (var deck in result.Users)
            {
                deck.Rank = 0;
                deck.WatchTwins = [];
            }
        }
        else
        {
            if (sharedResult is null)
            {
                throw new InvalidOperationException("No cleaned plays found in the selected date range");
            }

            result = sharedResult;
            result.Users = FilterToViewer(result.Users, viewerName);
        }

        result.Meta.ViewerOptedOut = viewerOptedOut;
        ServerPrivacy.Apply(result, visibility, viewerName);

        lookup.CollectFaces(DisplayedPersonNames(result));
        await _remotePosters.FillMissingAsync(
            result,
            BuildTitleKinds(sharedHistory, viewerHistory),
            lookup.Posters,
            cancellationToken).ConfigureAwait(false);

        return new WrappedPayload
        {
            Meta = result.Meta,
            Server = result.Server,
            Users = result.Users,
            Posters = lookup.Posters,
            Faces = lookup.Faces,
        };
    }

    private static List<HistoryRow> ToHistory(
        IReadOnlyList<PlayRow> rows,
        IReadOnlyDictionary<string, LibraryHit> hitsById,
        IReadOnlyDictionary<string, string> names)
    {
        return rows
            .Select(row => HistoryRecords.ToRecord(row, hitsById.GetValueOrDefault(row.ItemId), names))
            .OrderBy(row => row.ActivityDateInserted, StringComparer.Ordinal)
            .ToList();
    }

    private static WrappedResult? TryCompute(IReadOnlyList<HistoryRow> history, WrappedOptions options)
    {
        if (history.Count == 0)
        {
            return null;
        }

        try
        {
            return WrappedEngine.Compute(history, options);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static WrappedResult EmptySharedResult(WrappedResult template)
    {
        return new WrappedResult
        {
            Meta = new WrappedMeta
            {
                Range = [.. template.Meta.Range],
                StartIso = template.Meta.StartIso,
                EndIso = template.Meta.EndIso,
                Tz = template.Meta.Tz,
                MinSeconds = template.Meta.MinSeconds,
                MaxHours = template.Meta.MaxHours,
                LongPlays = template.Meta.LongPlays,
                Source = template.Meta.Source,
                Cleaning = new CleaningStats { SpanDays = template.Meta.Cleaning.SpanDays },
            },
            Server = new ServerDeck
            {
                HourHist = Enumerable.Repeat(0.0, 24).ToList(),
                Weekday = new WeekdayStats
                {
                    Names = [.. template.Server.Weekday.Names],
                    Hours = Enumerable.Repeat(0, 7).ToList(),
                },
                Months = template.Server.Months
                    .Select(m => new MonthBar
                    {
                        Key = m.Key,
                        Label = m.Label,
                        Short = m.Short,
                        Hours = 0,
                        Partial = m.Partial,
                    })
                    .ToList(),
                DailyHeatmap = new DailyHeatmap
                {
                    Start = template.Server.DailyHeatmap.Start,
                    End = template.Server.DailyHeatmap.End,
                    SpanDays = template.Server.DailyHeatmap.SpanDays,
                    QuietDays = template.Server.DailyHeatmap.SpanDays,
                },
            },
        };
    }

    private static List<UserDeck> FilterToViewer(List<UserDeck> decks, string? viewerName)
    {
        if (string.IsNullOrEmpty(viewerName))
        {
            return [];
        }

        return decks.Where(d => string.Equals(d.User, viewerName, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static bool WantsBackfill(PluginConfiguration config)
    {
        var value = config.BackfillActivityLog?.Trim();
        return value is not ("no" or "false" or "0");
    }

    private static IEnumerable<string> DisplayedPersonNames(WrappedResult result)
    {
        foreach (var p in result.Server.TopActors)
        {
            yield return p.Name;
        }

        foreach (var p in result.Server.TopDirectors)
        {
            yield return p.Name;
        }

        foreach (var u in result.Users)
        {
            foreach (var p in u.TopActors)
            {
                yield return p.Name;
            }

            foreach (var p in u.TopDirectors)
            {
                yield return p.Name;
            }
        }
    }

    private static WrappedOptions Options(
        PluginConfiguration config,
        string source,
        IReadOnlyDictionary<string, CreditItem>? credits,
        IReadOnlyDictionary<string, ItemDetail>? details)
    {
        var zone = TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
        var (start, end) = ResolveWindow(config, today);
        return new WrappedOptions
        {
            Start = start,
            End = end,
            MinSeconds = config.MinSeconds > 0 ? config.MinSeconds : 60,
            MaxSeconds = (config.MaxHours > 0 ? config.MaxHours : 4) * 3600,
            LongPlays = string.Equals(config.LongPlays, "drop", StringComparison.OrdinalIgnoreCase) ? "drop" : "cap",
            Source = source,
            TimeZoneId = TimeZoneInfo.Local.Id,
            Credits = credits,
            Details = details,
        };
    }

    internal static (DateOnly? Start, DateOnly? End) ResolveWindow(PluginConfiguration config, DateOnly today)
    {
        var season = config.Season?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrEmpty(season))
        {
            var hasCustom = ParseDate(config.StartDate) is not null || ParseDate(config.EndDate) is not null;
            season = hasCustom ? "custom" : "current";
        }

        if (season == "all")
        {
            return (null, null);
        }

        if (season == "last")
        {
            var prev = today.Year - 1;
            return (new DateOnly(prev, 1, 1), new DateOnly(prev, 12, 31));
        }

        if (season == "custom")
        {
            return (
                ParseDate(config.StartDate) ?? new DateOnly(today.Year, 1, 1),
                ParseDate(config.EndDate) ?? today);
        }

        if (int.TryParse(season, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            && year is >= 1970 and <= 2100)
        {
            return (
                new DateOnly(year, 1, 1),
                year == today.Year ? today : new DateOnly(year, 12, 31));
        }

        return (new DateOnly(today.Year, 1, 1), today);
    }

    internal static int ResolveBannerYear(PluginConfiguration? config)
    {
        var zone = TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
        if (config is null)
        {
            return today.Year;
        }

        var (_, end) = ResolveWindow(config, today);
        return end?.Year ?? today.Year;
    }

    private static Dictionary<string, bool> BuildTitleKinds(
        IEnumerable<HistoryRow> sharedHistory,
        IEnumerable<HistoryRow> viewerHistory)
    {
        var kinds = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in sharedHistory.Concat(viewerHistory))
        {
            var isShow = !string.IsNullOrEmpty(row.SeriesName);
            var title = isShow ? row.SeriesName! : row.NowPlayingItemName;
            if (!string.IsNullOrWhiteSpace(title))
            {
                kinds.TryAdd(title, isShow);
            }
        }

        return kinds;
    }

    private static DateOnly? ParseDate(string? text)
    {
        return DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }
}
