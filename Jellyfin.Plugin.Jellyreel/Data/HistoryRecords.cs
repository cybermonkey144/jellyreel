using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.Jellyreel.Stats;

namespace Jellyfin.Plugin.Jellyreel.Data;

/// <summary>Turns plugin-shaped rows into the history records the stats engine reads. Port of <c>to_record</c>.</summary>
internal static class HistoryRecords
{
    private static readonly Regex EpisodeTitle = new(
        @"^(?<series>.+?) - s(?<season>\d+)e(?<episode>\d+) - (?<name>.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static HistoryRow ToRecord(PlayRow row, LibraryHit? item, IReadOnlyDictionary<string, string> users)
    {
        var uid = Ids.Normalize(row.UserId);
        var user = users.TryGetValue(uid, out var name) && name.Length > 0
            ? name
            : "user-" + uid[..Math.Min(6, uid.Length)];

        var rec = new HistoryRow
        {
            UserName = user,
            Client = row.ClientName,
            DeviceName = row.DeviceName,
            PlayMethod = row.PlaybackMethod,
            PlaybackDuration = row.PlayDuration,
            ActivityDateInserted = Timestamp(row.DateCreated),
            NowPlayingItemId = Ids.Normalize(row.ItemId),
            NowPlayingItemName = row.ItemName,
        };

        if (row.ItemType != "Episode")
        {
            if (!string.IsNullOrEmpty(item?.Name))
            {
                rec.NowPlayingItemName = item.Name;
            }

            return rec;
        }

        var title = row.ItemName ?? "";
        var match = EpisodeTitle.Match(title);
        string? series = null;
        string? episodeName = null;
        int? season = null;
        int? episode = null;
        if (match.Success)
        {
            series = match.Groups["series"].Value;
            episodeName = match.Groups["name"].Value;
            season = Positive(int.Parse(match.Groups["season"].Value, CultureInfo.InvariantCulture));
            episode = Positive(int.Parse(match.Groups["episode"].Value, CultureInfo.InvariantCulture));
        }
        else if (title.Contains(" - ", StringComparison.Ordinal))
        {
            var parts = title.Split(" - ", 2, StringSplitOptions.None);
            series = parts[0];
            episodeName = parts[1];
        }

        series = item?.SeriesName ?? series ?? row.ItemName;
        rec.NowPlayingItemId = item?.SeriesId ?? "series:" + series;
        rec.NowPlayingItemName = item?.Name ?? episodeName ?? row.ItemName;
        rec.SeriesName = series;
        rec.EpisodeId = Ids.Normalize(row.ItemId);
        rec.SeasonNumber = Positive(item?.ParentIndexNumber) ?? season;
        rec.EpisodeNumber = Positive(item?.IndexNumber) ?? episode;
        return rec;
    }

    /// <summary><c>2026-12-05 20:58:24.1785301</c> (UTC) to <c>2026-12-05T20:58:24.178+00:00</c>.</summary>
    public static string Timestamp(string value)
    {
        var main = value ?? "";
        var frac = "";
        var dot = main.IndexOf('.');
        if (dot >= 0)
        {
            frac = main[(dot + 1)..];
            main = main[..dot];
        }

        frac = frac.TrimEnd('Z');
        var plus = frac.IndexOf('+');
        if (plus >= 0)
        {
            frac = frac[..plus];
        }

        main = main.Replace('T', ' ').TrimEnd('Z').Trim();
        var padded = (frac + "000")[..3];
        if (!DateTime.TryParseExact(
                main,
                "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var when))
        {
            return value ?? "";
        }

        return when.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "." + padded + "+00:00";
    }

    private static int? Positive(int? value) => value is > 0 ? value : null;
}
