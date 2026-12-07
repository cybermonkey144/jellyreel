using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellyreel.Stats;

/// <summary>One raw play, in the shape <c>history.json</c> uses.</summary>
public sealed class HistoryRow
{
    public string? ActivityDateInserted { get; set; }

    public string? UserName { get; set; }

    public string? NowPlayingItemId { get; set; }

    public string? EpisodeId { get; set; }

    public string? NowPlayingItemName { get; set; }

    public string? SeriesName { get; set; }

    public int? SeasonNumber { get; set; }

    public int? EpisodeNumber { get; set; }

    public double? PlaybackDuration { get; set; }

    public string? Client { get; set; }

    public string? DeviceName { get; set; }

    public string? PlayMethod { get; set; }
}

/// <summary>Cast and crew for one item.</summary>
public sealed class CreditItem
{
    public bool Skip { get; set; }

    /// <summary>Each entry is name, role, hour-weight.</summary>
    public List<CreditCast> Cast { get; set; } = [];

    public List<string> Directors { get; set; } = [];
}

public sealed class CreditCast
{
    public string Name { get; set; } = "";

    public string Role { get; set; } = "";

    public double Weight { get; set; } = 1;
}

/// <summary>Genres and release year for one item.</summary>
public sealed class ItemDetail
{
    public List<string> Genres { get; set; } = [];

    public int? Year { get; set; }
}

public sealed class WrappedOptions
{
    /// <summary>First local day, inclusive. Null with <see cref="End"/> null means the whole history.</summary>
    public DateOnly? Start { get; init; } = new(2026, 1, 1);

    public DateOnly? End { get; init; } = new(2026, 11, 30);

    public int MinSeconds { get; init; } = 60;

    public int MaxSeconds { get; init; } = 4 * 3600;

    /// <summary><c>cap</c> counts a play over <see cref="MaxSeconds"/> as that long. <c>drop</c> ignores it.</summary>
    public string LongPlays { get; init; } = "cap";

    public string Source { get; init; } = "Jellyfin";

    public string TimeZoneId { get; init; } = TimeZoneInfo.Local.Id;

    public IReadOnlyDictionary<string, CreditItem>? Credits { get; init; }

    public IReadOnlyDictionary<string, ItemDetail>? Details { get; init; }
}

public sealed class WrappedResult
{
    [JsonPropertyName("meta")]
    public WrappedMeta Meta { get; set; } = new();

    [JsonPropertyName("server")]
    public ServerDeck Server { get; set; } = new();

    [JsonPropertyName("users")]
    public List<UserDeck> Users { get; set; } = [];
}

public sealed class WrappedMeta
{
    [JsonPropertyName("range")]
    public List<string> Range { get; set; } = [];

    [JsonPropertyName("start_iso")]
    public string StartIso { get; set; } = "";

    [JsonPropertyName("end_iso")]
    public string EndIso { get; set; } = "";

    [JsonPropertyName("tz")]
    public string Tz { get; set; } = "";

    [JsonPropertyName("min_seconds")]
    public int MinSeconds { get; set; }

    [JsonPropertyName("max_hours")]
    public int MaxHours { get; set; }

    [JsonPropertyName("long_plays")]
    public string LongPlays { get; set; } = "";

    [JsonPropertyName("source")]
    public string Source { get; set; } = "";

    [JsonPropertyName("cleaning")]
    public CleaningStats Cleaning { get; set; } = new();

    [JsonPropertyName("server_user_visibility")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ServerUserVisibility { get; set; }

    [JsonPropertyName("viewer_opted_out")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ViewerOptedOut { get; set; }
}

public sealed class CleaningStats
{
    [JsonPropertyName("raw_plays")]
    public int RawPlays { get; set; }

    [JsonPropertyName("dropped_short")]
    public int DroppedShort { get; set; }

    [JsonPropertyName("capped_long")]
    public int CappedLong { get; set; }

    [JsonPropertyName("dropped_long")]
    public int DroppedLong { get; set; }

    [JsonPropertyName("kept_plays")]
    public int KeptPlays { get; set; }

    [JsonPropertyName("total_accounts")]
    public int TotalAccounts { get; set; }

    [JsonPropertyName("active_users")]
    public int ActiveUsers { get; set; }

    [JsonPropertyName("raw_active_days")]
    public int RawActiveDays { get; set; }

    [JsonPropertyName("span_days")]
    public int SpanDays { get; set; }
}

public sealed class ServerDeck
{
    [JsonPropertyName("hours")]
    public int Hours { get; set; }

    [JsonPropertyName("days_nonstop")]
    public int DaysNonstop { get; set; }

    [JsonPropertyName("plays")]
    public int Plays { get; set; }

    [JsonPropertyName("episodes")]
    public int Episodes { get; set; }

    [JsonPropertyName("titles")]
    public int Titles { get; set; }

    [JsonPropertyName("shows")]
    public int Shows { get; set; }

    [JsonPropertyName("movies")]
    public int Movies { get; set; }

    [JsonPropertyName("users")]
    public int Users { get; set; }

    [JsonPropertyName("show_share")]
    public int ShowShare { get; set; }

    [JsonPropertyName("top_shows")]
    public List<ServerShow> TopShows { get; set; } = [];

    [JsonPropertyName("top_movies")]
    public List<ServerMovie> TopMovies { get; set; } = [];

    [JsonPropertyName("crowd_favorite")]
    public CrowdFavorite CrowdFavorite { get; set; } = new();

    [JsonPropertyName("binge")]
    public ServerBinge? Binge { get; set; }

    [JsonPropertyName("devotion")]
    public ServerDevotion? Devotion { get; set; }

    [JsonPropertyName("hour_hist")]
    public List<double> HourHist { get; set; } = [];

    [JsonPropertyName("peak_hour")]
    public int PeakHour { get; set; }

    [JsonPropertyName("night_owl")]
    public NightOwl NightOwl { get; set; } = new();

    [JsonPropertyName("weekday")]
    public WeekdayStats Weekday { get; set; } = new();

    [JsonPropertyName("months")]
    public List<MonthBar> Months { get; set; } = [];

    [JsonPropertyName("daily_heatmap")]
    public DailyHeatmap DailyHeatmap { get; set; } = new();

    [JsonPropertyName("busiest")]
    public ServerBusiest Busiest { get; set; } = new();

    [JsonPropertyName("devices")]
    public List<DeviceShare> Devices { get; set; } = [];

    [JsonPropertyName("transcode_pct")]
    public int TranscodePct { get; set; }

    [JsonPropertyName("personalities")]
    public List<Personality> Personalities { get; set; } = [];

    [JsonPropertyName("watch_twins")]
    public WatchTwins WatchTwins { get; set; } = new();

    [JsonPropertyName("top_actors")]
    public List<PersonRank> TopActors { get; set; } = [];

    [JsonPropertyName("top_directors")]
    public List<PersonRank> TopDirectors { get; set; } = [];

    [JsonPropertyName("bookends")]
    public Bookends Bookends { get; set; } = new();

    [JsonPropertyName("journeys")]
    public JourneySummary Journeys { get; set; } = new();

    [JsonPropertyName("genre_mix")]
    public GenreMix? GenreMix { get; set; }

    [JsonPropertyName("release")]
    public ReleaseProfile? Release { get; set; }

    [JsonPropertyName("cast_coverage_pct")]
    public int? CastCoveragePct { get; set; }

    [JsonPropertyName("top_users")]
    public List<TopUser> TopUsers { get; set; } = [];
}

public sealed class ServerShow
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("hours")]
    public int Hours { get; set; }

    [JsonPropertyName("episodes")]
    public int Episodes { get; set; }

    [JsonPropertyName("viewers")]
    public int Viewers { get; set; }
}

public sealed class ServerMovie
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("plays")]
    public int Plays { get; set; }

    [JsonPropertyName("viewers")]
    public int Viewers { get; set; }
}

public sealed class CrowdFavorite
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("viewers")]
    public int Viewers { get; set; }
}

public sealed class ServerBinge
{
    [JsonPropertyName("user")]
    public string User { get; set; } = "";

    [JsonPropertyName("show")]
    public string Show { get; set; } = "";

    [JsonPropertyName("eps")]
    public int Eps { get; set; }

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("day")]
    public string Day { get; set; } = "";

    [JsonPropertyName("iso_day")]
    public string IsoDay { get; set; } = "";
}

public sealed class ServerDevotion
{
    [JsonPropertyName("user")]
    public string User { get; set; } = "";

    [JsonPropertyName("show")]
    public string Show { get; set; } = "";

    [JsonPropertyName("hours")]
    public int Hours { get; set; }

    [JsonPropertyName("eps")]
    public int Eps { get; set; }
}

public sealed class NightOwl
{
    [JsonPropertyName("user")]
    public string? User { get; set; }

    [JsonPropertyName("hours")]
    public int Hours { get; set; }

    [JsonPropertyName("total")]
    public int Total { get; set; }
}

public sealed class WeekdayStats
{
    [JsonPropertyName("names")]
    public List<string> Names { get; set; } = [];

    [JsonPropertyName("hours")]
    public List<int> Hours { get; set; } = [];

    [JsonPropertyName("sat_hours")]
    public int SatHours { get; set; }

    [JsonPropertyName("other_avg")]
    public int OtherAvg { get; set; }
}

public sealed class MonthBar
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = "";

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    [JsonPropertyName("short")]
    public string Short { get; set; } = "";

    [JsonPropertyName("hours")]
    public int Hours { get; set; }

    [JsonPropertyName("partial")]
    public bool Partial { get; set; }
}

public sealed class DailyHeatmap
{
    [JsonPropertyName("start")]
    public string Start { get; set; } = "";

    [JsonPropertyName("end")]
    public string End { get; set; } = "";

    [JsonPropertyName("span_days")]
    public int SpanDays { get; set; }

    [JsonPropertyName("active_days")]
    public int ActiveDays { get; set; }

    [JsonPropertyName("quiet_days")]
    public int QuietDays { get; set; }

    [JsonPropertyName("max_hours")]
    public double MaxHours { get; set; }

    [JsonPropertyName("longest_streak")]
    public Streak LongestStreak { get; set; } = new();

    [JsonPropertyName("days")]
    public List<HeatDay> Days { get; set; } = [];
}

public sealed class HeatDay
{
    [JsonPropertyName("date")]
    public string Date { get; set; } = "";

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("plays")]
    public int Plays { get; set; }

    [JsonPropertyName("top")]
    public string? Top { get; set; }
}

public sealed class Streak
{
    [JsonPropertyName("days")]
    public int Days { get; set; }

    [JsonPropertyName("start")]
    public string? Start { get; set; }

    [JsonPropertyName("end")]
    public string? End { get; set; }
}

public sealed class ServerBusiest
{
    [JsonPropertyName("day")]
    public string Day { get; set; } = "";

    [JsonPropertyName("iso_day")]
    public string IsoDay { get; set; } = "";

    [JsonPropertyName("hours")]
    public int Hours { get; set; }

    [JsonPropertyName("plays")]
    public int Plays { get; set; }

    [JsonPropertyName("viewers")]
    public int Viewers { get; set; }

    [JsonPropertyName("top")]
    public string Top { get; set; } = "";
}

public sealed class DeviceShare
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "";

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("pct")]
    public int Pct { get; set; }
}

public sealed class Personality
{
    [JsonPropertyName("user")]
    public string User { get; set; } = "";

    [JsonPropertyName("hours")]
    public int Hours { get; set; }

    [JsonPropertyName("archetype")]
    public string Archetype { get; set; } = "";

    [JsonPropertyName("blurb")]
    public string Blurb { get; set; } = "";

    [JsonPropertyName("fav")]
    public string Fav { get; set; } = "";

    [JsonPropertyName("ratios")]
    public Dictionary<string, double> Ratios { get; set; } = new();
}

public sealed class WatchTwins
{
    [JsonPropertyName("top_pairs")]
    public List<TwinPair> TopPairs { get; set; } = [];

    [JsonPropertyName("most_shared")]
    public TwinPair? MostShared { get; set; }
}

public sealed class TwinPair
{
    [JsonPropertyName("user_a")]
    public string UserA { get; set; } = "";

    [JsonPropertyName("user_b")]
    public string UserB { get; set; } = "";

    [JsonPropertyName("match_pct")]
    public int MatchPct { get; set; }

    [JsonPropertyName("shared_count")]
    public int SharedCount { get; set; }

    [JsonPropertyName("shared_titles")]
    public List<string> SharedTitles { get; set; } = [];
}

public sealed class UserTwin
{
    [JsonPropertyName("user")]
    public string User { get; set; } = "";

    [JsonPropertyName("match_pct")]
    public int MatchPct { get; set; }

    [JsonPropertyName("shared_count")]
    public int SharedCount { get; set; }

    [JsonPropertyName("shared_titles")]
    public List<string> SharedTitles { get; set; } = [];
}

public sealed class PersonRank
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("titles")]
    public int Titles { get; set; }

    [JsonPropertyName("top_titles")]
    public List<string> TopTitles { get; set; } = [];

    [JsonPropertyName("role")]
    public string? Role { get; set; }

    /// <summary>Each row is [title, hours, role or null].</summary>
    [JsonPropertyName("watched")]
    public List<object?[]> Watched { get; set; } = [];
}

public sealed class Bookends
{
    [JsonPropertyName("first")]
    public PlayRef First { get; set; } = new();

    [JsonPropertyName("last")]
    public PlayRef Last { get; set; } = new();
}

public sealed class PlayRef
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("is_show")]
    public bool IsShow { get; set; }

    [JsonPropertyName("episode")]
    public string? Episode { get; set; }

    [JsonPropertyName("ep_label")]
    public string? EpLabel { get; set; }

    [JsonPropertyName("when")]
    public string When { get; set; } = "";

    [JsonPropertyName("iso")]
    public string Iso { get; set; } = "";

    [JsonPropertyName("user")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? User { get; set; }
}

public sealed class JourneySummary
{
    [JsonPropertyName("top")]
    public List<Journey> Top { get; set; } = [];

    [JsonPropertyName("fastest")]
    public Journey? Fastest { get; set; }
}

public sealed class Journey
{
    [JsonPropertyName("user")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? User { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("episodes")]
    public int Episodes { get; set; }

    [JsonPropertyName("seasons")]
    public int Seasons { get; set; }

    [JsonPropertyName("from")]
    public string From { get; set; } = "";

    [JsonPropertyName("to")]
    public string To { get; set; } = "";

    [JsonPropertyName("from_pilot")]
    public bool FromPilot { get; set; }

    [JsonPropertyName("days")]
    public int Days { get; set; }

    [JsonPropertyName("active_days")]
    public int ActiveDays { get; set; }

    [JsonPropertyName("per_day")]
    public double PerDay { get; set; }

    [JsonPropertyName("start")]
    public string Start { get; set; } = "";

    [JsonPropertyName("end")]
    public string End { get; set; } = "";

    [JsonPropertyName("hours")]
    public double Hours { get; set; }
}

public sealed class GenreMix
{
    [JsonPropertyName("genres")]
    public List<GenreShare> Genres { get; set; } = [];

    [JsonPropertyName("other_pct")]
    public double OtherPct { get; set; }

    [JsonPropertyName("signature")]
    public GenreSignature? Signature { get; set; }

    [JsonPropertyName("hours_counted")]
    public double HoursCounted { get; set; }
}

public sealed class GenreShare
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("pct")]
    public double Pct { get; set; }

    [JsonPropertyName("hours")]
    public double Hours { get; set; }
}

public sealed class GenreSignature
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("ratio")]
    public double Ratio { get; set; }

    [JsonPropertyName("pct")]
    public int Pct { get; set; }

    [JsonPropertyName("server_pct")]
    public int ServerPct { get; set; }
}

public sealed class ReleaseProfile
{
    [JsonPropertyName("movies")]
    public ReleaseSide? Movies { get; set; }

    [JsonPropertyName("shows")]
    public ReleaseSide? Shows { get; set; }
}

public sealed class ReleaseSide
{
    [JsonPropertyName("titles")]
    public int Titles { get; set; }

    [JsonPropertyName("avg_year")]
    public int AvgYear { get; set; }

    [JsonPropertyName("avg_age")]
    public double AvgAge { get; set; }

    [JsonPropertyName("median_year")]
    public int MedianYear { get; set; }

    [JsonPropertyName("decades")]
    public List<DecadeCount> Decades { get; set; } = [];

    [JsonPropertyName("oldest")]
    public TitledYear Oldest { get; set; } = new();

    [JsonPropertyName("newest")]
    public TitledYear Newest { get; set; } = new();

    [JsonPropertyName("fresh_pct")]
    public int FreshPct { get; set; }

    [JsonPropertyName("fresh_from")]
    public int FreshFrom { get; set; }
}

public sealed class DecadeCount
{
    [JsonPropertyName("decade")]
    public int Decade { get; set; }

    [JsonPropertyName("titles")]
    public int Titles { get; set; }
}

public sealed class TitledYear
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("year")]
    public int Year { get; set; }
}

public sealed class TopUser
{
    [JsonPropertyName("user")]
    public string User { get; set; } = "";

    [JsonPropertyName("hours")]
    public int Hours { get; set; }

    [JsonPropertyName("plays")]
    public int Plays { get; set; }
}

public sealed class UserDeck
{
    [JsonPropertyName("user")]
    public string User { get; set; } = "";

    [JsonPropertyName("rank")]
    public int Rank { get; set; }

    [JsonPropertyName("share_pct")]
    public double SharePct { get; set; }

    [JsonPropertyName("hours_exact")]
    public double HoursExact { get; set; }

    [JsonPropertyName("hours_display")]
    public int HoursDisplay { get; set; }

    [JsonPropertyName("hours_unit")]
    public string HoursUnit { get; set; } = "";

    [JsonPropertyName("days_nonstop")]
    public double DaysNonstop { get; set; }

    [JsonPropertyName("plays")]
    public int Plays { get; set; }

    [JsonPropertyName("episodes")]
    public int Episodes { get; set; }

    [JsonPropertyName("titles")]
    public int Titles { get; set; }

    [JsonPropertyName("show_share")]
    public int ShowShare { get; set; }

    [JsonPropertyName("active_days")]
    public int ActiveDays { get; set; }

    [JsonPropertyName("longest_streak")]
    public Streak LongestStreak { get; set; } = new();

    [JsonPropertyName("daily_hours")]
    public List<double> DailyHours { get; set; } = [];

    [JsonPropertyName("top_shows")]
    public List<UserShow> TopShows { get; set; } = [];

    [JsonPropertyName("top_movies")]
    public List<UserMovie> TopMovies { get; set; } = [];

    [JsonPropertyName("binge")]
    public UserBinge? Binge { get; set; }

    [JsonPropertyName("devotion")]
    public UserDevotion? Devotion { get; set; }

    [JsonPropertyName("hour_hist")]
    public List<double> HourHist { get; set; } = [];

    [JsonPropertyName("peak_hour")]
    public int PeakHour { get; set; }

    [JsonPropertyName("night_hours")]
    public double NightHours { get; set; }

    [JsonPropertyName("weekday")]
    public List<double> Weekday { get; set; } = [];

    [JsonPropertyName("months")]
    public List<double> Months { get; set; } = [];

    [JsonPropertyName("busiest")]
    public UserBusiest Busiest { get; set; } = new();

    [JsonPropertyName("devices")]
    public List<DeviceShare> Devices { get; set; } = [];

    [JsonPropertyName("transcode_pct")]
    public int TranscodePct { get; set; }

    [JsonPropertyName("personality")]
    public Personality Personality { get; set; } = new();

    [JsonPropertyName("watch_twins")]
    public List<UserTwin> WatchTwins { get; set; } = [];

    [JsonPropertyName("top_actors")]
    public List<PersonRank> TopActors { get; set; } = [];

    [JsonPropertyName("top_directors")]
    public List<PersonRank> TopDirectors { get; set; } = [];

    [JsonPropertyName("bookends")]
    public Bookends Bookends { get; set; } = new();

    [JsonPropertyName("journeys")]
    public JourneySummary Journeys { get; set; } = new();

    [JsonPropertyName("genre_mix")]
    public GenreMix? GenreMix { get; set; }

    [JsonPropertyName("release")]
    public ReleaseProfile? Release { get; set; }
}

public sealed class UserShow
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("episodes")]
    public int Episodes { get; set; }
}

public sealed class UserMovie
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("plays")]
    public int Plays { get; set; }
}

public sealed class UserBinge
{
    [JsonPropertyName("show")]
    public string Show { get; set; } = "";

    [JsonPropertyName("eps")]
    public int Eps { get; set; }

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("day")]
    public string Day { get; set; } = "";
}

public sealed class UserDevotion
{
    [JsonPropertyName("show")]
    public string Show { get; set; } = "";

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("eps")]
    public int Eps { get; set; }
}

public sealed class UserBusiest
{
    [JsonPropertyName("day")]
    public string Day { get; set; } = "";

    [JsonPropertyName("hours")]
    public double Hours { get; set; }

    [JsonPropertyName("plays")]
    public int Plays { get; set; }

    [JsonPropertyName("top")]
    public string Top { get; set; } = "";
}
