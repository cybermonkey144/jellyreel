using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Queries;
using Jellyfin.Plugin.Jellyreel.Stats;
using MediaBrowser.Model.Activity;
using MediaBrowser.Model.Querying;

namespace Jellyfin.Plugin.Jellyreel.Data;

/// <summary>
/// Plays from before Playback Reporting's first row, paired out of the activity log the way
/// described here. Length is stop minus start, so pauses count.
/// </summary>
internal static class ActivityLogBackfill
{
    private static readonly Regex Entry = new(
        @"^(?<user>.+?) (?:is playing|has finished playing) (?<item>.+) on (?<device>.+)$",
        RegexOptions.Compiled);

    private static readonly Regex EpisodeTitle = new(
        @"^(?<series>.+?) - s(?<season>\d+)e(?<episode>\d+) - (?<name>.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex MoviePart = new(
        @"^(part|chapter|vol(ume)?)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static async Task<(List<PlayRow> Rows, Dictionary<string, string> UserNames)> ReadAsync(
        IActivityManager activity,
        IReadOnlyList<PlayRow> pluginRows,
        CancellationToken cancellationToken)
    {
        var lines = await ReadLinesAsync(activity, cancellationToken).ConfigureAwait(false);
        lines.Sort(static (a, b) => a.Date.CompareTo(b.Date));

        DateTime? before = null;
        foreach (var row in pluginRows)
        {
            if (TryParsePluginDate(row.DateCreated, out var when) && (before is null || when < before))
            {
                before = when;
            }
        }

        var clients = new Dictionary<string, OrderedCounter<string>>(StringComparer.Ordinal);
        foreach (var row in pluginRows)
        {
            if (string.IsNullOrEmpty(row.DeviceName) || string.IsNullOrEmpty(row.ClientName))
            {
                continue;
            }

            if (!clients.TryGetValue(row.DeviceName, out var counter))
            {
                counter = new OrderedCounter<string>();
                clients[row.DeviceName] = counter;
            }

            counter.Add(row.ClientName, 1);
        }

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var started = new Dictionary<(string User, string Item), (LogLine Line, Match Match)>();
        var rows = new List<PlayRow>();
        foreach (var line in lines)
        {
            var match = Entry.Match(line.Name);
            if (!match.Success)
            {
                continue;
            }

            names.TryAdd(line.UserId, match.Groups["user"].Value);
            var key = (line.UserId, line.ItemId);
            if (line.Type == "VideoPlayback")
            {
                started[key] = (line, match);
                continue;
            }

            if (!started.Remove(key, out var open))
            {
                continue;
            }

            if (before is not null && open.Line.Date >= before)
            {
                continue;
            }

            var device = open.Match.Groups["device"].Value;
            var client = "";
            if (clients.TryGetValue(device, out var counter) && counter.Count > 0)
            {
                client = counter.MostCommon(1).First().Key;
            }

            rows.Add(new PlayRow
            {
                DateCreated = open.Line.Date.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture),
                UserId = line.UserId,
                ItemId = line.ItemId,
                ItemName = open.Match.Groups["item"].Value,
                PlaybackMethod = "",
                ClientName = client,
                DeviceName = device,
                PlayDuration = (long)(line.Date - open.Line.Date).TotalSeconds,
            });
        }

        return (rows, names);
    }

    /// <summary>Movie vs episode for rows the library no longer has, matching <c>playback_reporting._backfill</c>.</summary>
    public static void TypeRows(
        IReadOnlyList<PlayRow> extra,
        IReadOnlyDictionary<string, LibraryHit> items,
        IEnumerable<string> knownSeries)
    {
        var logged = new OrderedCounter<string>();
        foreach (var row in extra)
        {
            if (items.ContainsKey(row.ItemId))
            {
                continue;
            }

            var show = row.ItemName.Split(" - ", 2, StringSplitOptions.None)[0];
            if (show.Length > 0)
            {
                logged.Add(show, 1);
            }
        }

        var canonical = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in logged.MostCommon().Reverse())
        {
            canonical[pair.Key.ToLowerInvariant()] = pair.Key;
        }

        foreach (var name in knownSeries)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                canonical[name.ToLowerInvariant()] = name;
            }
        }

        foreach (var row in extra)
        {
            if (items.TryGetValue(row.ItemId, out var item))
            {
                row.ItemType = item.Type;
                continue;
            }

            var parts = row.ItemName.Split(" - ", 2, StringSplitOptions.None);
            var rest = parts.Length == 2 ? parts[1] : "";
            if (rest.Length > 0 && !MoviePart.IsMatch(rest))
            {
                var show = parts[0];
                row.ItemType = "Episode";
                row.ItemName = (canonical.TryGetValue(show.ToLowerInvariant(), out var canon) ? canon : show) + " - " + rest;
            }
            else
            {
                row.ItemType = "Movie";
            }
        }
    }

    public static IEnumerable<string> SeriesNames(IEnumerable<PlayRow> pluginRows)
    {
        foreach (var row in pluginRows)
        {
            var match = EpisodeTitle.Match(row.ItemName);
            if (match.Success)
            {
                yield return match.Groups["series"].Value;
            }
        }
    }

    private static async Task<List<LogLine>> ReadLinesAsync(IActivityManager activity, CancellationToken cancellationToken)
    {
        var lines = new List<LogLine>();
        var start = 0;
        const int pageSize = 1000;
        string? firstPageId = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            var page = await activity.GetPagedResultAsync(new ActivityLogQuery
            {
                Skip = start,
                Limit = pageSize,
            }).ConfigureAwait(false);

            if (page.Items is null || page.Items.Count == 0)
            {
                break;
            }

            var pageKey = Convert.ToString(page.Items[0].Id, CultureInfo.InvariantCulture);
            if (start == 0)
            {
                firstPageId = pageKey;
            }
            else if (pageKey == firstPageId)
            {
                break;
            }

            foreach (var entry in page.Items)
            {
                if (entry.Type is not ("VideoPlayback" or "VideoPlaybackStopped"))
                {
                    continue;
                }

                var itemId = Ids.Normalize(Convert.ToString(entry.ItemId, CultureInfo.InvariantCulture));
                var userId = Ids.Normalize(Convert.ToString(entry.UserId, CultureInfo.InvariantCulture));
                if (itemId.Length == 0)
                {
                    continue;
                }

                var when = entry.Date.Kind == DateTimeKind.Local
                    ? entry.Date.ToUniversalTime()
                    : DateTime.SpecifyKind(entry.Date, DateTimeKind.Utc);
                lines.Add(new LogLine(when, entry.Type ?? "", entry.Name ?? "", userId, itemId));
            }

            start += page.Items.Count;
            if (page.Items.Count < pageSize || (page.TotalRecordCount > 0 && start >= page.TotalRecordCount))
            {
                break;
            }
        }

        return lines;
    }

    private static bool TryParsePluginDate(string value, out DateTime when)
    {
        return DateTime.TryParse(
            value.Trim().Replace(' ', 'T'),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out when);
    }

    private readonly record struct LogLine(DateTime Date, string Type, string Name, string UserId, string ItemId);
}
