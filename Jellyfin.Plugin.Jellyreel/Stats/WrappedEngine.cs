using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Jellyreel.Stats;

/// <summary>
/// Computes the server and per-user decks.
/// Multi-server <c>MERGE_PERSONAL</c> is not applied: a plugin sees one server.
/// </summary>
public static class WrappedEngine
{
    public const int PeopleMinTitles = 2;
    public const double PeopleMinHours = 1.0;
    public const int TopActors = 5;
    public const int TopDirectors = 3;
    public const int JourneyMinEpisodes = 3;
    public const int PaceMinEpisodes = 10;
    public const int GenreTop = 6;
    public const double SignatureMinShare = 0.08;
    public const double SignatureMinRatio = 1.3;
    public const int ReleaseMinTitles = 3;
    public const int FreshYears = 2;

    public static readonly string[] TraitOrder =
    [
        "Night Owl", "Early Bird", "Movie Buff", "Weekend Warrior", "Binger", "Loyalist",
    ];

    private static readonly string[] Weekdays = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    private static readonly Regex YearSuffix = new(@"\s*\(\d{4}\)\s*$", RegexOptions.Compiled);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static WrappedResult Compute(IReadOnlyList<HistoryRow> rows, WrappedOptions? options = null)
    {
        options ??= new WrappedOptions();
        if (options.LongPlays is not ("cap" or "drop"))
        {
            throw new ArgumentException("LongPlays must be cap or drop.");
        }

        var tz = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZoneId);
        var (plays, cleaning) = LoadPlays(rows, options, tz);
        if (plays.Count == 0)
        {
            throw new InvalidOperationException("No cleaned plays found in the selected date range");
        }

        var totalHours = plays.Sum(x => x.Hours);
        var byUser = new Dictionary<string, List<Play>>();
        var userHours = new OrderedCounter<string>();
        var userPlays = new OrderedCounter<string>();
        var showHours = new OrderedCounter<string>();
        var showEps = new OrderedCounter<string>();
        var showViewers = new Dictionary<string, HashSet<string>>();
        var moviePlays = new OrderedCounter<string>();
        var movieHours = new OrderedCounter<string>();
        var movieViewers = new Dictionary<string, HashSet<string>>();
        var titleViewers = new Dictionary<string, HashSet<string>>();

        foreach (var x in plays)
        {
            if (!byUser.TryGetValue(x.User, out var list))
            {
                list = [];
                byUser[x.User] = list;
            }

            list.Add(x);
            userHours.Add(x.User, x.Hours);
            userPlays.Add(x.User, 1);
            AddViewer(titleViewers, x.Title, x.User);
            if (x.IsShow)
            {
                showHours.Add(x.Title, x.Hours);
                showEps.Add(x.Title, 1);
                AddViewer(showViewers, x.Title, x.User);
            }
            else
            {
                moviePlays.Add(x.Title, 1);
                movieHours.Add(x.Title, x.Hours);
                AddViewer(movieViewers, x.Title, x.User);
            }
        }

        var bingeCounter = new OrderedCounter<BingeKey>();
        var bingeHours = new OrderedCounter<BingeKey>();
        foreach (var x in plays)
        {
            if (!x.IsShow)
            {
                continue;
            }

            var key = new BingeKey(x.User, x.Title, x.Day);
            bingeCounter.Add(key, 1);
            bingeHours.Add(key, x.Hours);
        }

        ServerBinge? serverBinge = null;
        if (bingeCounter.Count > 0)
        {
            var topBinge = bingeCounter.MostCommon(1).First();
            var when = DateTime.ParseExact(topBinge.Key.Day, "yyyy-MM-dd", Inv);
            serverBinge = new ServerBinge
            {
                User = topBinge.Key.User,
                Show = topBinge.Key.Show,
                Eps = (int)topBinge.Value,
                Hours = Round1(bingeHours[topBinge.Key]),
                Day = LongDate(when),
                IsoDay = topBinge.Key.Day,
            };
        }

        var devotionCounter = new OrderedCounter<UserShowKey>();
        var devotionEps = new Dictionary<UserShowKey, HashSet<string>>();
        foreach (var x in plays)
        {
            if (!x.IsShow)
            {
                continue;
            }

            var key = new UserShowKey(x.User, x.Title);
            devotionCounter.Add(key, x.Hours);
            if (!string.IsNullOrEmpty(x.Episode))
            {
                if (!devotionEps.TryGetValue(key, out var eps))
                {
                    eps = [];
                    devotionEps[key] = eps;
                }

                eps.Add(x.Episode);
            }
        }

        ServerDevotion? serverDevotion = null;
        if (devotionCounter.Count > 0)
        {
            var topDev = devotionCounter.MostCommon(1).First();
            devotionEps.TryGetValue(topDev.Key, out var eps);
            serverDevotion = new ServerDevotion
            {
                User = topDev.Key.User,
                Show = topDev.Key.Show,
                Hours = RoundInt(topDev.Value),
                Eps = eps?.Count ?? 0,
            };
        }

        var (hourHist, peakHour, weekday) = HourAndWeek(plays);
        var nightByUser = new OrderedCounter<string>();
        foreach (var x in plays)
        {
            if (x.T.Hour < 5)
            {
                nightByUser.Add(x.User, x.Hours);
            }
        }

        var night = new NightOwl { Total = RoundInt(nightByUser.Keys.Sum(k => nightByUser[k])) };
        if (nightByUser.Count > 0)
        {
            var topNight = nightByUser.MostCommon(1).First();
            night.User = topNight.Key;
            night.Hours = RoundInt(topNight.Value);
        }

        var weekdayRounded = weekday.Select(RoundInt).ToList();
        var satHours = weekdayRounded[5];
        var otherAvg = RoundInt(weekday.Where((_, i) => i != 5).Sum() / 6);

        var dayHours = new OrderedCounter<string>();
        var dayPlays = new OrderedCounter<string>();
        var dayViewers = new Dictionary<string, HashSet<string>>();
        var dayTitles = new Dictionary<string, OrderedCounter<string>>();
        foreach (var x in plays)
        {
            dayHours.Add(x.Day, x.Hours);
            dayPlays.Add(x.Day, 1);
            AddViewer(dayViewers, x.Day, x.User);
            if (!dayTitles.TryGetValue(x.Day, out var titles))
            {
                titles = new OrderedCounter<string>();
                dayTitles[x.Day] = titles;
            }

            titles.Add(x.Title, x.Hours);
        }

        var busiest = dayHours.MostCommon(1).First();
        var busiestTop = dayTitles[busiest.Key].MostCommon(1).First().Key;

        var firstT = plays.MinBy(x => x.T)!.T;
        var lastT = plays.MaxBy(x => x.T)!.T;
        var boundStart = options.Start ?? DateOnly.FromDateTime(firstT.DateTime);
        var boundEnd = options.End ?? DateOnly.FromDateTime(lastT.DateTime);

        var heatmapDays = new List<HeatDay>();
        for (var cur = boundStart; cur <= boundEnd; cur = cur.AddDays(1))
        {
            var iso = cur.ToString("yyyy-MM-dd", Inv);
            var pVal = (int)dayPlays[iso];
            heatmapDays.Add(new HeatDay
            {
                Date = iso,
                Hours = Round1(dayHours[iso]),
                Plays = pVal,
                Top = pVal > 0 ? dayTitles[iso].MostCommon(1).First().Key : null,
            });
        }

        var heatmapDates = heatmapDays.Select(d => d.Date).ToList();
        var activeDays = heatmapDays.Count(d => d.Plays > 0);
        var dailyHeatmap = new DailyHeatmap
        {
            Start = boundStart.ToString("yyyy-MM-dd", Inv),
            End = boundEnd.ToString("yyyy-MM-dd", Inv),
            SpanDays = heatmapDays.Count,
            ActiveDays = activeDays,
            QuietDays = heatmapDays.Count - activeDays,
            MaxHours = Round1(heatmapDays.Count == 0 ? 0 : heatmapDays.Max(d => d.Hours)),
            LongestStreak = LongestStreak(heatmapDays.Where(d => d.Plays > 0).Select(d => d.Date)),
            Days = heatmapDays,
        };

        var monthHours = new OrderedCounter<string>();
        foreach (var x in plays)
        {
            monthHours.Add(x.Month, x.Hours);
        }

        var monthKeys = BuildMonthKeys(boundStart, boundEnd);
        var lastMonthIdx = monthKeys.Count - 1;
        var firstPartial = boundStart.Day > 1;
        var lastPartial = boundEnd.AddDays(1).Day != 1;
        var months = new List<MonthBar>();
        for (var i = 0; i < monthKeys.Count; i++)
        {
            var mk = monthKeys[i];
            var parts = mk.Split('-');
            var stamp = new DateTime(int.Parse(parts[0], Inv), int.Parse(parts[1], Inv), 1);
            months.Add(new MonthBar
            {
                Key = mk,
                Label = $"{stamp.ToString("MMM", Inv)} '{stamp.ToString("yy", Inv)}",
                Short = stamp.ToString("MMM", Inv),
                Hours = RoundInt(monthHours[mk]),
                Partial = (i == 0 && firstPartial) || (i == lastMonthIdx && lastPartial),
            });
        }

        var devHours = new OrderedCounter<string>();
        foreach (var x in plays)
        {
            devHours.Add(x.Device, x.Hours);
        }

        var devices = devHours.MostCommon().Select(kv => new DeviceShare
        {
            Kind = kv.Key,
            Hours = RoundInt(kv.Value),
            Pct = RoundInt(kv.Value / totalHours * 100),
        }).ToList();

        var top8 = userHours.MostCommon(8).Select(kv => kv.Key).ToList();
        var top8Traits = top8.ToDictionary(u => u, u => MeasureTraits(byUser[u], bingeCounter, u));
        var means = new Dictionary<string, double>();
        foreach (var trait in TraitOrder)
        {
            var mean = top8.Count == 0 ? 1 : top8.Average(u => top8Traits[u].Value(trait));
            means[trait] = mean == 0 ? 1 : mean;
        }

        var top8Personalities = top8.Select(u => Classify(u, top8Traits[u], means)).ToList();
        var personalityByUser = top8Personalities.ToDictionary(p => p.User);

        var rankedUsers = userHours.MostCommon().Select(kv => kv.Key).ToList();
        var (serverTwins, userTwins) = WatchTwins(plays, rankedUsers);

        var (serverGenre, serverShares) = GenreMixOf(plays, options.Details, null);
        var users = new List<UserDeck>();
        var rank = 1;
        foreach (var user in rankedUsers)
        {
            var pers = personalityByUser.GetValueOrDefault(user)
                ?? Classify(user, MeasureTraits(byUser[user], bingeCounter, user), means);
            users.Add(BuildUser(
                user,
                rank,
                byUser[user],
                totalHours,
                monthKeys,
                heatmapDates,
                bingeCounter,
                bingeHours,
                pers,
                userTwins.GetValueOrDefault(user) ?? [],
                options.Credits,
                options.Details,
                serverShares,
                boundEnd.Year));
            rank++;
        }

        var serverPeople = PeopleBoards(plays, options.Credits);
        var crowd = titleViewers.OrderByDescending(kv => kv.Value.Count).First();
        List<string> rangeLabels;
        if (options.Start is not null || options.End is not null)
        {
            rangeLabels = [DayMonthYear(boundStart), DayMonthYear(boundEnd)];
        }
        else
        {
            rangeLabels = [DayMonthYear(DateOnly.FromDateTime(firstT.DateTime)), DayMonthYear(DateOnly.FromDateTime(lastT.DateTime))];
        }

        var showHoursSum = plays.Where(x => x.IsShow).Sum(x => x.Hours);
        return new WrappedResult
        {
            Meta = new WrappedMeta
            {
                Range = rangeLabels,
                StartIso = boundStart.ToString("yyyy-MM-dd", Inv),
                EndIso = boundEnd.ToString("yyyy-MM-dd", Inv),
                Tz = options.TimeZoneId,
                MinSeconds = options.MinSeconds,
                MaxHours = options.MaxSeconds / 3600,
                LongPlays = options.LongPlays,
                Source = options.Source,
                Cleaning = cleaning,
            },
            Server = new ServerDeck
            {
                Hours = RoundInt(totalHours),
                DaysNonstop = RoundInt(totalHours / 24),
                Plays = plays.Count,
                Episodes = plays.Count(x => x.IsShow),
                Titles = titleViewers.Count,
                Shows = showHours.Count,
                Movies = moviePlays.Count,
                Users = byUser.Count,
                ShowShare = RoundInt(showHoursSum / totalHours * 100),
                TopShows = showHours.MostCommon(5).Select(kv => new ServerShow
                {
                    Title = kv.Key,
                    Hours = RoundInt(kv.Value),
                    Episodes = (int)showEps[kv.Key],
                    Viewers = showViewers[kv.Key].Count,
                }).ToList(),
                TopMovies = movieHours.MostCommon(5).Select(kv => new ServerMovie
                {
                    Title = kv.Key,
                    Hours = Round1(kv.Value),
                    Plays = (int)moviePlays[kv.Key],
                    Viewers = movieViewers[kv.Key].Count,
                }).ToList(),
                CrowdFavorite = new CrowdFavorite { Title = crowd.Key, Viewers = crowd.Value.Count },
                Binge = serverBinge,
                Devotion = serverDevotion,
                HourHist = hourHist,
                PeakHour = peakHour,
                NightOwl = night,
                Weekday = new WeekdayStats
                {
                    Names = [.. Weekdays],
                    Hours = weekdayRounded,
                    SatHours = satHours,
                    OtherAvg = otherAvg,
                },
                Months = months,
                DailyHeatmap = dailyHeatmap,
                Busiest = new ServerBusiest
                {
                    Day = LongDate(DateTime.ParseExact(busiest.Key, "yyyy-MM-dd", Inv)),
                    IsoDay = busiest.Key,
                    Hours = RoundInt(busiest.Value),
                    Plays = (int)dayPlays[busiest.Key],
                    Viewers = dayViewers[busiest.Key].Count,
                    Top = busiestTop,
                },
                Devices = devices,
                TranscodePct = RoundInt(plays.Count(x => x.Transcode) * 100.0 / plays.Count),
                Personalities = top8Personalities,
                WatchTwins = serverTwins,
                TopActors = serverPeople.Actors,
                TopDirectors = serverPeople.Directors,
                Bookends = BookendsOf(plays, withUser: true),
                Journeys = JourneySummaryOf(JourneysOf(plays), withUser: true),
                GenreMix = serverGenre,
                Release = ReleaseOf(plays, options.Details, boundEnd.Year),
                CastCoveragePct = options.Credits is null ? null : RoundInt(serverPeople.CreditedHours / totalHours * 100),
                TopUsers = userHours.MostCommon(5).Select(kv => new TopUser
                {
                    User = kv.Key,
                    Hours = RoundInt(kv.Value),
                    Plays = (int)userPlays[kv.Key],
                }).ToList(),
            },
            Users = users,
        };
    }

    private static (List<Play> Plays, CleaningStats Cleaning) LoadPlays(
        IReadOnlyList<HistoryRow> rows, WrappedOptions options, TimeZoneInfo tz)
    {
        var plays = new List<Play>();
        var rawInWindow = 0;
        var accounts = new HashSet<string>();
        var rawDays = new HashSet<DateOnly>();
        var droppedShort = 0;
        var cappedLong = 0;
        var droppedLong = 0;

        foreach (var row in rows)
        {
            if (string.IsNullOrEmpty(row.ActivityDateInserted) || string.IsNullOrEmpty(row.UserName))
            {
                continue;
            }

            var instant = DateTimeOffset.Parse(row.ActivityDateInserted, Inv, DateTimeStyles.RoundtripKind);
            var local = TimeZoneInfo.ConvertTime(instant, tz);
            var localDate = DateOnly.FromDateTime(local.DateTime);
            if (options.Start is DateOnly start && localDate < start)
            {
                continue;
            }

            if (options.End is DateOnly end && localDate > end)
            {
                continue;
            }

            rawInWindow++;
            accounts.Add(row.UserName);
            rawDays.Add(localDate);

            var secs = row.PlaybackDuration ?? 0;
            if (secs < options.MinSeconds)
            {
                droppedShort++;
                continue;
            }

            if (secs > options.MaxSeconds)
            {
                if (options.LongPlays == "drop")
                {
                    droppedLong++;
                    continue;
                }

                cappedLong++;
            }

            var series = row.SeriesName;
            var isShow = !string.IsNullOrEmpty(series);
            plays.Add(new Play
            {
                User = row.UserName,
                ItemId = row.NowPlayingItemId,
                EpisodeId = row.EpisodeId,
                Title = (isShow ? series : row.NowPlayingItemName) ?? "",
                Episode = isShow ? row.NowPlayingItemName : null,
                Season = isShow ? row.SeasonNumber : null,
                EpNum = isShow ? row.EpisodeNumber : null,
                IsShow = isShow,
                Hours = Math.Min(secs, options.MaxSeconds) / 3600.0,
                T = local,
                Day = localDate.ToString("yyyy-MM-dd", Inv),
                Month = local.ToString("yyyy-MM", Inv),
                Device = DeviceKind(row.Client ?? "", row.DeviceName ?? ""),
                Transcode = (row.PlayMethod ?? "").StartsWith("Transcode", StringComparison.Ordinal),
            });
        }

        int span;
        if (options.Start is DateOnly s && options.End is DateOnly e)
        {
            span = e.DayNumber - s.DayNumber + 1;
        }
        else if (rawDays.Count > 0)
        {
            span = rawDays.Max().DayNumber - rawDays.Min().DayNumber + 1;
        }
        else
        {
            span = 0;
        }

        var cleaning = new CleaningStats
        {
            RawPlays = rawInWindow,
            DroppedShort = droppedShort,
            CappedLong = cappedLong,
            DroppedLong = droppedLong,
            KeptPlays = plays.Count,
            TotalAccounts = accounts.Count,
            ActiveUsers = plays.Select(x => x.User).Distinct().Count(),
            RawActiveDays = rawDays.Count,
            SpanDays = span,
        };
        return (plays, cleaning);
    }

    private static UserDeck BuildUser(
        string user,
        int rank,
        List<Play> mine,
        double totalServerHours,
        List<string> monthKeys,
        List<string> heatmapDates,
        OrderedCounter<BingeKey> bingeCounter,
        OrderedCounter<BingeKey> bingeHours,
        Personality personality,
        List<UserTwin> twins,
        IReadOnlyDictionary<string, CreditItem>? credits,
        IReadOnlyDictionary<string, ItemDetail>? details,
        Dictionary<string, double> serverShares,
        int refYear)
    {
        var hours = mine.Sum(x => x.Hours);
        var shows = mine.Where(x => x.IsShow).ToList();
        var movies = mine.Where(x => !x.IsShow).ToList();
        var showHours = new OrderedCounter<string>();
        var showEps = new OrderedCounter<string>();
        var showDistinct = new Dictionary<string, HashSet<string>>();
        foreach (var x in shows)
        {
            showHours.Add(x.Title, x.Hours);
            showEps.Add(x.Title, 1);
            if (!string.IsNullOrEmpty(x.Episode))
            {
                if (!showDistinct.TryGetValue(x.Title, out var set))
                {
                    set = [];
                    showDistinct[x.Title] = set;
                }

                set.Add(x.Episode);
            }
        }

        var moviePlayCount = new OrderedCounter<string>();
        var movieHours = new OrderedCounter<string>();
        foreach (var x in movies)
        {
            moviePlayCount.Add(x.Title, 1);
            movieHours.Add(x.Title, x.Hours);
        }

        UserBinge? binge = null;
        var userBinges = bingeCounter.MostCommon().Where(kv => kv.Key.User == user).ToList();
        if (userBinges.Count > 0)
        {
            var best = userBinges
                .OrderByDescending(kv => kv.Value)
                .ThenByDescending(kv => kv.Key.Day)
                .First();
            var when = DateTime.ParseExact(best.Key.Day, "yyyy-MM-dd", Inv);
            binge = new UserBinge
            {
                Show = best.Key.Show,
                Eps = (int)best.Value,
                Hours = Round1(bingeHours[best.Key]),
                Day = LongDate(when),
            };
        }

        UserDevotion? devotion = null;
        if (showHours.Count > 0)
        {
            var top = showHours.MostCommon(1).First();
            showDistinct.TryGetValue(top.Key, out var eps);
            devotion = new UserDevotion
            {
                Show = top.Key,
                Hours = Round1(top.Value),
                Eps = eps?.Count ?? 0,
            };
        }

        var (hourHist, peakHour, weekday) = HourAndWeek(mine);
        var monthCounter = new OrderedCounter<string>();
        var dayHours = new OrderedCounter<string>();
        var dayPlayCount = new OrderedCounter<string>();
        foreach (var x in mine)
        {
            monthCounter.Add(x.Month, x.Hours);
            dayHours.Add(x.Day, x.Hours);
            dayPlayCount.Add(x.Day, 1);
        }

        var busiest = dayHours.MostCommon(1).First();
        var busiestTitle = new OrderedCounter<string>();
        foreach (var x in mine)
        {
            if (x.Day == busiest.Key)
            {
                busiestTitle.Add(x.Title, x.Hours);
            }
        }

        var dev = new OrderedCounter<string>();
        foreach (var x in mine)
        {
            dev.Add(x.Device, x.Hours);
        }

        var active = mine.Select(x => x.Day).ToHashSet();
        var people = PeopleBoards(mine, credits);
        var (genre, _) = GenreMixOf(mine, details, serverShares);
        var subHour = hours < 1;
        return new UserDeck
        {
            User = user,
            Rank = rank,
            SharePct = Round1(hours / totalServerHours * 100),
            HoursExact = Round2(hours),
            HoursDisplay = subHour ? Math.Max(1, RoundInt(hours * 60)) : RoundInt(hours),
            HoursUnit = subHour ? "minutes" : "hours",
            DaysNonstop = Round1(hours / 24),
            Plays = mine.Count,
            Episodes = shows.Count,
            Titles = mine.Select(x => x.Title).Distinct().Count(),
            ShowShare = RoundInt(shows.Sum(x => x.Hours) / hours * 100),
            ActiveDays = active.Count,
            LongestStreak = LongestStreak(active),
            DailyHours = heatmapDates.Select(d => Round1(dayHours[d])).ToList(),
            TopShows = showHours.MostCommon(5).Select(kv => new UserShow
            {
                Title = kv.Key,
                Hours = Round1(kv.Value),
                Episodes = (int)showEps[kv.Key],
            }).ToList(),
            TopMovies = movieHours.MostCommon(5).Select(kv => new UserMovie
            {
                Title = kv.Key,
                Hours = Round1(kv.Value),
                Plays = (int)moviePlayCount[kv.Key],
            }).ToList(),
            Binge = binge,
            Devotion = devotion,
            HourHist = hourHist,
            PeakHour = peakHour,
            NightHours = Round1(mine.Where(x => x.T.Hour < 5).Sum(x => x.Hours)),
            Weekday = weekday.Select(Round1).ToList(),
            Months = monthKeys.Select(mk => Round1(monthCounter[mk])).ToList(),
            Busiest = new UserBusiest
            {
                Day = LongDate(DateTime.ParseExact(busiest.Key, "yyyy-MM-dd", Inv)),
                Hours = Round1(busiest.Value),
                Plays = (int)dayPlayCount[busiest.Key],
                Top = busiestTitle.MostCommon(1).First().Key,
            },
            Devices = dev.MostCommon().Select(kv => new DeviceShare
            {
                Kind = kv.Key,
                Hours = Round1(kv.Value),
                Pct = RoundInt(kv.Value / hours * 100),
            }).ToList(),
            TranscodePct = RoundInt(mine.Count(x => x.Transcode) * 100.0 / mine.Count),
            Personality = personality,
            WatchTwins = twins,
            TopActors = people.Actors,
            TopDirectors = people.Directors,
            Bookends = BookendsOf(mine, withUser: false),
            Journeys = JourneySummaryOf(JourneysOf(mine), withUser: false),
            GenreMix = genre,
            Release = ReleaseOf(mine, details, refYear),
        };
    }

    private static TraitMeasure MeasureTraits(List<Play> mine, OrderedCounter<BingeKey> binge, string user)
    {
        var hours = mine.Sum(x => x.Hours);
        var titleHours = new OrderedCounter<string>();
        foreach (var x in mine)
        {
            titleHours.Add(x.Title, x.Hours);
        }

        var fav = titleHours.MostCommon(1).First();
        var binger = binge.MostCommon().Where(kv => kv.Key.User == user).Select(kv => kv.Value).DefaultIfEmpty(0).Max();
        return new TraitMeasure
        {
            Hours = hours,
            Fav = fav.Key,
            NightOwl = mine.Where(x => x.T.Hour < 5).Sum(x => x.Hours) / hours,
            EarlyBird = mine.Where(x => x.T.Hour is >= 6 and < 12).Sum(x => x.Hours) / hours,
            MovieBuff = mine.Where(x => !x.IsShow).Sum(x => x.Hours) / hours,
            WeekendWarrior = mine.Where(x => WeekdayIndex(x.T) is 4 or 5).Sum(x => x.Hours) / hours,
            Binger = binger,
            Loyalist = fav.Value / hours,
        };
    }

    private static Personality Classify(string user, TraitMeasure traits, Dictionary<string, double> means)
    {
        var archetype = TraitOrder[0];
        var best = double.NegativeInfinity;
        var ratios = new Dictionary<string, double>();
        foreach (var trait in TraitOrder)
        {
            var score = traits.Value(trait) / means[trait];
            ratios[trait] = Round2(score);
            if (score > best)
            {
                best = score;
                archetype = trait;
            }
        }

        return new Personality
        {
            User = user,
            Hours = RoundInt(traits.Hours),
            Archetype = archetype,
            Blurb = Blurb(archetype, traits),
            Fav = traits.Fav,
            Ratios = ratios,
        };
    }

    private static string Blurb(string archetype, TraitMeasure t) => archetype switch
    {
        "Night Owl" => $"{Pct0(t.NightOwl)} of their hours after midnight",
        "Early Bird" => $"{Pct0(t.EarlyBird)} of hours before noon",
        "Movie Buff" => $"{Pct0(t.MovieBuff)} of their time on movies",
        "Weekend Warrior" => $"{Pct0(t.WeekendWarrior)} of hours on Fri & Sat",
        "Binger" => $"{(int)t.Binger} episodes in a single day",
        "Loyalist" => $"{Pct0(t.Loyalist)} of their hours on {t.Fav}",
        _ => "",
    };

    private static (List<double> Hist, int Peak, List<double> Weekday) HourAndWeek(List<Play> plays)
    {
        var hours = new double[24];
        var weekday = new double[7];
        foreach (var x in plays)
        {
            hours[x.T.Hour] += x.Hours;
            weekday[WeekdayIndex(x.T)] += x.Hours;
        }

        var peak = 0;
        for (var h = 1; h < 24; h++)
        {
            if (hours[h] > hours[peak])
            {
                peak = h;
            }
        }

        return (hours.Select(Round1).ToList(), peak, weekday.ToList());
    }

    private static Streak LongestStreak(IEnumerable<string> isoDays)
    {
        var dates = isoDays.Select(d => DateOnly.Parse(d, Inv)).Distinct().OrderBy(d => d).ToList();
        if (dates.Count == 0)
        {
            return new Streak();
        }

        var bestLen = 1;
        var bestStart = dates[0];
        var bestEnd = dates[0];
        var curLen = 1;
        var curStart = dates[0];
        for (var i = 1; i < dates.Count; i++)
        {
            if (dates[i] == dates[i - 1].AddDays(1))
            {
                curLen++;
                if (curLen > bestLen)
                {
                    bestLen = curLen;
                    bestStart = curStart;
                    bestEnd = dates[i];
                }
            }
            else
            {
                curLen = 1;
                curStart = dates[i];
            }
        }

        return new Streak { Days = bestLen, Start = DayMonth(bestStart), End = DayMonth(bestEnd) };
    }

    private static (WatchTwins Server, Dictionary<string, List<UserTwin>> PerUser) WatchTwins(
        List<Play> plays, List<string> ranked)
    {
        var vecs = new Dictionary<string, OrderedCounter<string>>();
        var spellings = new Dictionary<string, OrderedCounter<string>>();
        foreach (var x in plays)
        {
            var norm = x.Title.Trim().ToLowerInvariant();
            Counter(vecs, x.User).Add(norm, x.Hours);
            Counter(spellings, norm).Add(x.Title, x.Hours);
        }

        var canonical = spellings.ToDictionary(kv => kv.Key, kv => kv.Value.MostCommon(1).First().Key);

        TwinPair? Pair(string u1, string u2)
        {
            var a = vecs[u1];
            var b = vecs[u2];
            var shared = a.Keys.Where(k => b.Contains(k)).ToList();
            if (shared.Count == 0)
            {
                return null;
            }

            var ordered = shared.OrderByDescending(k => a[k] + b[k]).Take(5).Select(k => canonical[k]).ToList();
            return new TwinPair
            {
                UserA = u1,
                UserB = u2,
                MatchPct = RoundInt(Cosine(a, b) * 100),
                SharedCount = shared.Count,
                SharedTitles = ordered,
            };
        }

        var all = new List<TwinPair>();
        for (var i = 0; i < ranked.Count; i++)
        {
            for (var j = i + 1; j < ranked.Count; j++)
            {
                var summary = Pair(ranked[i], ranked[j]);
                if (summary is not null)
                {
                    all.Add(summary);
                }
            }
        }

        var top = all.Where(p => p.SharedCount >= 3)
            .OrderByDescending(p => p.MatchPct)
            .ThenByDescending(p => p.SharedCount)
            .Take(4)
            .ToList();
        TwinPair? most = all.Count == 0
            ? null
            : all.OrderByDescending(p => p.SharedCount).ThenByDescending(p => p.MatchPct).First();

        var perUser = new Dictionary<string, List<UserTwin>>();
        foreach (var user in ranked)
        {
            var matches = new List<UserTwin>();
            foreach (var other in ranked)
            {
                if (other == user)
                {
                    continue;
                }

                var summary = Pair(user, other);
                if (summary is null)
                {
                    continue;
                }

                matches.Add(new UserTwin
                {
                    User = other,
                    MatchPct = summary.MatchPct,
                    SharedCount = summary.SharedCount,
                    SharedTitles = summary.SharedTitles,
                });
            }

            var multi = matches.Where(m => m.SharedCount >= 2).ToList();
            var pool = multi.Count > 0 ? multi : matches;
            perUser[user] = pool
                .OrderByDescending(m => m.MatchPct)
                .ThenByDescending(m => m.SharedCount)
                .Take(3)
                .ToList();
        }

        return (new WatchTwins { TopPairs = top, MostShared = most }, perUser);
    }

    private static double Cosine(OrderedCounter<string> a, OrderedCounter<string> b)
    {
        double dot = 0;
        var any = false;
        foreach (var key in a.Keys)
        {
            if (!b.Contains(key))
            {
                continue;
            }

            any = true;
            dot += Log1p(a[key]) * Log1p(b[key]);
        }

        if (!any)
        {
            return 0;
        }

        double n1 = 0, n2 = 0;
        foreach (var key in a.Keys)
        {
            var l = Log1p(a[key]);
            n1 += l * l;
        }

        foreach (var key in b.Keys)
        {
            var l = Log1p(b[key]);
            n2 += l * l;
        }

        n1 = Math.Sqrt(n1);
        n2 = Math.Sqrt(n2);
        return n1 > 0 && n2 > 0 ? dot / (n1 * n2) : 0;
    }

    private static (List<PersonRank> Actors, List<PersonRank> Directors, double CreditedHours) PeopleBoards(
        List<Play> plays, IReadOnlyDictionary<string, CreditItem>? credits)
    {
        if (credits is null)
        {
            return ([], [], 0);
        }

        var actors = new Dictionary<string, PersonAcc>();
        var directors = new Dictionary<string, PersonAcc>();
        var credited = 0.0;
        var shown = new Dictionary<string, string>();
        foreach (var x in plays)
        {
            var credit = PlayCredits(x, credits);
            if (credit is null)
            {
                continue;
            }

            credited += x.Hours;
            var key = TitleKey(x.Title);
            if (!shown.ContainsKey(key))
            {
                shown[key] = x.Title;
            }

            var title = shown[key];
            foreach (var member in credit.Cast)
            {
                var hours = x.Hours * member.Weight;
                var acc = Acc(actors, member.Name);
                acc.Hours += hours;
                acc.Titles.Add(title, hours);
                if (!string.IsNullOrEmpty(member.Role))
                {
                    AccRoles(acc, title).Add(member.Role, hours);
                }
            }

            if (!x.IsShow)
            {
                foreach (var name in credit.Directors)
                {
                    var acc = Acc(directors, name);
                    acc.Hours += x.Hours;
                    acc.Titles.Add(title, x.Hours);
                }
            }
        }

        return (RankPeople(actors, TopActors), RankPeople(directors, TopDirectors), credited);
    }

    private static List<PersonRank> RankPeople(Dictionary<string, PersonAcc> board, int take)
    {
        var rows = board
            .Where(kv => kv.Value.Titles.Count >= PeopleMinTitles && kv.Value.Hours >= PeopleMinHours)
            .OrderByDescending(kv => kv.Value.Hours)
            .ThenByDescending(kv => kv.Value.Titles.Count)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(take);
        var result = new List<PersonRank>();
        foreach (var (name, acc) in rows)
        {
            var ranked = acc.Titles.MostCommon().ToList();
            string? RoleIn(string title)
            {
                if (!acc.Roles.TryGetValue(title, out var roles) || roles.Count == 0)
                {
                    return null;
                }

                return roles.MostCommon(1).First().Key;
            }

            result.Add(new PersonRank
            {
                Name = name,
                Hours = Round1(acc.Hours),
                Titles = ranked.Count,
                TopTitles = ranked.Take(3).Select(kv => kv.Key).ToList(),
                Role = ranked.Count == 0 ? null : RoleIn(ranked[0].Key),
                Watched = ranked.Select(kv => new object?[] { kv.Key, Round1(kv.Value), RoleIn(kv.Key) }).ToList(),
            });
        }

        return result;
    }

    private static CreditItem? PlayCredits(Play x, IReadOnlyDictionary<string, CreditItem> credits)
    {
        if (x.IsShow)
        {
            CreditItem? series = null;
            if (!string.IsNullOrEmpty(x.ItemId))
            {
                credits.TryGetValue(x.ItemId, out series);
            }

            if (series?.Skip == true)
            {
                return null;
            }

            CreditItem? episode = null;
            if (!string.IsNullOrEmpty(x.EpisodeId))
            {
                credits.TryGetValue(x.EpisodeId, out episode);
            }

            if (episode is { Cast.Count: > 0 })
            {
                return episode;
            }

            return series is { Cast.Count: > 0 } ? series : null;
        }

        if (string.IsNullOrEmpty(x.ItemId) || !credits.TryGetValue(x.ItemId, out var movie))
        {
            return null;
        }

        if (movie.Skip || (movie.Cast.Count == 0 && movie.Directors.Count == 0))
        {
            return null;
        }

        return movie;
    }

    private static Bookends BookendsOf(List<Play> plays, bool withUser)
    {
        var first = plays.OrderBy(x => x.T).First();
        var last = plays.OrderByDescending(x => x.T).First();
        return new Bookends { First = Ref(first, withUser), Last = Ref(last, withUser) };
    }

    private static PlayRef Ref(Play x, bool withUser)
    {
        var hasNum = x.Season is not null && x.EpNum is not null;
        return new PlayRef
        {
            Title = x.Title,
            IsShow = x.IsShow,
            Episode = x.Episode,
            EpLabel = hasNum ? $"S{x.Season}E{x.EpNum}" : null,
            When = When(x.T),
            Iso = x.T.ToString("yyyy-MM-ddTHH:mm:sszzz", Inv),
            User = withUser ? x.User : null,
        };
    }

    private static List<Journey> JourneysOf(List<Play> plays)
    {
        var groups = new Dictionary<(string User, string Title), JourneyAcc>();
        foreach (var x in plays)
        {
            if (!x.IsShow || x.Season is null || x.EpNum is null)
            {
                continue;
            }

            var key = (x.User, TitleKey(x.Title));
            if (!groups.TryGetValue(key, out var g))
            {
                g = new JourneyAcc { Title = x.Title, First = x.T, Last = x.T };
                groups[key] = g;
            }

            g.Eps.Add((x.Season.Value, x.EpNum.Value));
            g.Seasons.Add(x.Season.Value);
            g.Days.Add(x.Day);
            if (x.T < g.First)
            {
                g.First = x.T;
            }

            if (x.T > g.Last)
            {
                g.Last = x.T;
            }

            g.Hours += x.Hours;
        }

        var journeys = new List<Journey>();
        foreach (var ((user, _), g) in groups)
        {
            if (g.Eps.Count < JourneyMinEpisodes)
            {
                continue;
            }

            var span = DateOnly.FromDateTime(g.Last.Date).DayNumber - DateOnly.FromDateTime(g.First.Date).DayNumber + 1;
            var lo = g.Eps.Min();
            var hi = g.Eps.Max();
            journeys.Add(new Journey
            {
                User = user,
                Title = g.Title,
                Episodes = g.Eps.Count,
                Seasons = g.Seasons.Count,
                From = $"S{lo.Season}E{lo.Ep}",
                To = $"S{hi.Season}E{hi.Ep}",
                FromPilot = lo == (1, 1),
                Days = span,
                ActiveDays = g.Days.Count,
                PerDay = Round1(g.Eps.Count / (double)span),
                Start = DayMonth(DateOnly.FromDateTime(g.First.Date)),
                End = DayMonth(DateOnly.FromDateTime(g.Last.Date)),
                Hours = Round1(g.Hours),
            });
        }

        return journeys
            .OrderByDescending(j => j.Episodes)
            .ThenBy(j => j.Days)
            .ThenBy(j => j.Title, StringComparer.Ordinal)
            .ToList();
    }

    private static JourneySummary JourneySummaryOf(List<Journey> journeys, bool withUser)
    {
        Journey? Copy(Journey? j)
        {
            if (j is null)
            {
                return null;
            }

            return new Journey
            {
                User = withUser ? j.User : null,
                Title = j.Title,
                Episodes = j.Episodes,
                Seasons = j.Seasons,
                From = j.From,
                To = j.To,
                FromPilot = j.FromPilot,
                Days = j.Days,
                ActiveDays = j.ActiveDays,
                PerDay = j.PerDay,
                Start = j.Start,
                End = j.End,
                Hours = j.Hours,
            };
        }

        var paced = journeys.Where(j => j.Episodes >= PaceMinEpisodes).ToList();
        Journey? fastest = paced.Count == 0
            ? null
            : paced.OrderByDescending(j => j.PerDay).ThenByDescending(j => j.Episodes).First();
        return new JourneySummary
        {
            Top = journeys.Take(3).Select(j => Copy(j)!).ToList(),
            Fastest = Copy(fastest),
        };
    }

    private static (GenreMix? Mix, Dictionary<string, double> Shares) GenreMixOf(
        List<Play> plays,
        IReadOnlyDictionary<string, ItemDetail>? details,
        Dictionary<string, double>? serverShares)
    {
        if (details is null)
        {
            return (null, new Dictionary<string, double>());
        }

        var hours = new OrderedCounter<string>();
        var counted = 0.0;
        foreach (var x in plays)
        {
            if (string.IsNullOrEmpty(x.ItemId) || !details.TryGetValue(x.ItemId, out var detail) || detail.Genres.Count == 0)
            {
                continue;
            }

            counted += x.Hours;
            foreach (var genre in detail.Genres)
            {
                hours.Add(genre, x.Hours / detail.Genres.Count);
            }
        }

        if (counted <= 0)
        {
            return (null, new Dictionary<string, double>());
        }

        var shares = hours.Keys.ToDictionary(g => g, g => hours[g] / counted);
        var top = shares.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(GenreTop).ToList();
        GenreSignature? signature = null;
        if (serverShares is not null)
        {
            var picks = shares
                .Where(kv => kv.Value >= SignatureMinShare && serverShares.TryGetValue(kv.Key, out var server) && server > 0 && kv.Value / server >= SignatureMinRatio)
                .Select(kv => (kv.Key, Ratio: kv.Value / serverShares[kv.Key]))
                .ToList();
            if (picks.Count > 0)
            {
                var best = picks.OrderByDescending(p => p.Ratio).ThenByDescending(p => p.Key, StringComparer.Ordinal).First();
                signature = new GenreSignature
                {
                    Name = best.Key,
                    Ratio = Round1(best.Ratio),
                    Pct = RoundInt(shares[best.Key] * 100),
                    ServerPct = RoundInt(serverShares[best.Key] * 100),
                };
            }
        }

        return (new GenreMix
        {
            Genres = top.Select(kv => new GenreShare
            {
                Name = kv.Key,
                Pct = Round1(kv.Value * 100),
                Hours = Round1(hours[kv.Key]),
            }).ToList(),
            OtherPct = Round1(Math.Max(0, 1 - top.Sum(kv => kv.Value)) * 100),
            Signature = signature,
            HoursCounted = Round1(counted),
        }, shares);
    }

    private static ReleaseProfile? ReleaseOf(List<Play> plays, IReadOnlyDictionary<string, ItemDetail>? details, int refYear)
    {
        if (details is null)
        {
            return null;
        }

        ReleaseSide? Side(bool isShow)
        {
            var titles = new Dictionary<(string Key, int Year), (string Title, int Year)>();
            foreach (var x in plays)
            {
                if (x.IsShow != isShow || string.IsNullOrEmpty(x.ItemId) || !details.TryGetValue(x.ItemId, out var detail))
                {
                    continue;
                }

                if (detail.Year is not int year || year == 0)
                {
                    continue;
                }

                var key = (TitleKey(x.Title), year);
                if (!titles.ContainsKey(key))
                {
                    titles[key] = (x.Title, year);
                }
            }

            if (titles.Count < ReleaseMinTitles)
            {
                return null;
            }

            var years = titles.Values.Select(v => v.Year).OrderBy(y => y).ToList();
            var mean = years.Sum() / (double)years.Count;
            var decades = new OrderedCounter<int>();
            foreach (var year in years)
            {
                decades.Add(year / 10 * 10, 1);
            }

            var oldest = titles.Values.OrderBy(v => v.Year).ThenBy(v => v.Title, StringComparer.Ordinal).First();
            var newest = titles.Values.OrderByDescending(v => v.Year).ThenByDescending(v => v.Title, StringComparer.Ordinal).First();
            var fresh = years.Count(y => y > refYear - FreshYears);
            return new ReleaseSide
            {
                Titles = years.Count,
                AvgYear = RoundInt(mean),
                AvgAge = Round1(refYear - mean),
                MedianYear = years[years.Count / 2],
                Decades = decades.Keys.OrderBy(d => d).Select(d => new DecadeCount { Decade = d, Titles = (int)decades[d] }).ToList(),
                Oldest = new TitledYear { Title = oldest.Title, Year = oldest.Year },
                Newest = new TitledYear { Title = newest.Title, Year = newest.Year },
                FreshPct = RoundInt(fresh / (double)years.Count * 100),
                FreshFrom = refYear - FreshYears + 1,
            };
        }

        var movies = Side(false);
        var shows = Side(true);
        return movies is null && shows is null ? null : new ReleaseProfile { Movies = movies, Shows = shows };
    }

    private static string DeviceKind(string client, string device)
    {
        var s = $"{client} {device}".ToLowerInvariant();
        if (Has(s, "tv", "webos", "tizen", "roku", "fire", "kodi", "shield", "chromecast"))
        {
            return "TV";
        }

        if (Has(s, "ipad", "tablet"))
        {
            return "Tablet";
        }

        if (Has(s, "android", "ios", "iphone", "findroid", "swiftfin"))
        {
            return "Phone";
        }

        return "Browser";
    }

    private static bool Has(string hay, params string[] needles) => needles.Any(hay.Contains);

    private static string TitleKey(string title) => YearSuffix.Replace(title, "").Trim().ToLowerInvariant();

    private static int WeekdayIndex(DateTimeOffset t) => ((int)t.DayOfWeek + 6) % 7;

    /// <summary>Natural log of 1+x, matching Python <c>math.log1p</c> for the values hours take.</summary>
    private static double Log1p(double x)
    {
        var u = 1 + x;
        return u == 1 ? x : Math.Log(u) * x / (u - 1);
    }

    private static int RoundInt(double v) => (int)Math.Round(v, MidpointRounding.ToEven);

    // Python's round(x, ndigits) quantizes the exact decimal of the float. Casting to
    // decimal first turns 1.94999… (what 1.95 actually is) into 1.95 and then rounds the
    // other way. Build the exact decimal from the IEEE bits, then round half to even.
    private static double RoundDigits(double v, int digits) =>
        (double)decimal.Round(ExactDecimal(v), digits, MidpointRounding.ToEven);

    private static decimal ExactDecimal(double value)
    {
        if (value == 0)
        {
            return 0m;
        }

        var bits = BitConverter.DoubleToInt64Bits(value);
        var negative = bits < 0;
        var exponent = (int)((bits >> 52) & 0x7FFL);
        var fraction = (ulong)bits & 0xFFFFFFFFFFFFFUL;
        decimal mantissa;
        int power;
        if (exponent == 0)
        {
            mantissa = fraction;
            power = -1074;
        }
        else
        {
            mantissa = fraction | (1UL << 52);
            power = exponent - 1075;
        }

        var result = mantissa;
        while (power >= 10)
        {
            result *= 1024m;
            power -= 10;
        }

        while (power > 0)
        {
            result *= 2m;
            power--;
        }

        while (power <= -10)
        {
            result /= 1024m;
            power += 10;
        }

        while (power < 0)
        {
            result /= 2m;
            power++;
        }

        return negative ? -result : result;
    }

    private static double Round1(double v) => RoundDigits(v, 1);

    private static double Round2(double v) => RoundDigits(v, 2);

    private static string Pct0(double v) => $"{RoundInt(v * 100)}%";

    private static string DayMonth(DateOnly d) => $"{d.Day} {d.ToString("MMM", Inv)}";

    private static string DayMonthYear(DateOnly d) => $"{d.Day} {d.ToString("MMM", Inv)} {d.Year}";

    private static string When(DateTimeOffset t) =>
        $"{t.ToString("ddd", Inv)} {t.Day} {t.ToString("MMM", Inv)} · {t.ToString("HH:mm", Inv)}";

    private static string LongDate(DateTime t) =>
        $"{t.ToString("dddd", Inv)} {t.Day} {t.ToString("MMMM", Inv)}";

    private static List<string> BuildMonthKeys(DateOnly start, DateOnly end)
    {
        var keys = new List<string>();
        var y = start.Year;
        var m = start.Month;
        while (y < end.Year || (y == end.Year && m <= end.Month))
        {
            keys.Add($"{y:0000}-{m:00}");
            m++;
            if (m > 12)
            {
                m = 1;
                y++;
            }
        }

        return keys;
    }

    private static void AddViewer(Dictionary<string, HashSet<string>> map, string key, string user)
    {
        if (!map.TryGetValue(key, out var set))
        {
            set = [];
            map[key] = set;
        }

        set.Add(user);
    }

    private static OrderedCounter<string> Counter(Dictionary<string, OrderedCounter<string>> map, string key)
    {
        if (!map.TryGetValue(key, out var counter))
        {
            counter = new OrderedCounter<string>();
            map[key] = counter;
        }

        return counter;
    }

    private static PersonAcc Acc(Dictionary<string, PersonAcc> map, string name)
    {
        if (!map.TryGetValue(name, out var acc))
        {
            acc = new PersonAcc();
            map[name] = acc;
        }

        return acc;
    }

    private static OrderedCounter<string> AccRoles(PersonAcc acc, string title)
    {
        if (!acc.Roles.TryGetValue(title, out var roles))
        {
            roles = new OrderedCounter<string>();
            acc.Roles[title] = roles;
        }

        return roles;
    }

    private readonly record struct BingeKey(string User, string Show, string Day);

    private readonly record struct UserShowKey(string User, string Show);

    private sealed class Play
    {
        public string User { get; init; } = "";

        public string? ItemId { get; init; }

        public string? EpisodeId { get; init; }

        public string Title { get; init; } = "";

        public string? Episode { get; init; }

        public int? Season { get; init; }

        public int? EpNum { get; init; }

        public bool IsShow { get; init; }

        public double Hours { get; init; }

        public DateTimeOffset T { get; init; }

        public string Day { get; init; } = "";

        public string Month { get; init; } = "";

        public string Device { get; init; } = "";

        public bool Transcode { get; init; }
    }

    private sealed class TraitMeasure
    {
        public double Hours { get; init; }

        public string Fav { get; init; } = "";

        public double NightOwl { get; init; }

        public double EarlyBird { get; init; }

        public double MovieBuff { get; init; }

        public double WeekendWarrior { get; init; }

        public double Binger { get; init; }

        public double Loyalist { get; init; }

        public double Value(string trait) => trait switch
        {
            "Night Owl" => NightOwl,
            "Early Bird" => EarlyBird,
            "Movie Buff" => MovieBuff,
            "Weekend Warrior" => WeekendWarrior,
            "Binger" => Binger,
            "Loyalist" => Loyalist,
            _ => 0,
        };
    }

    private sealed class PersonAcc
    {
        public double Hours { get; set; }

        public OrderedCounter<string> Titles { get; } = new();

        public Dictionary<string, OrderedCounter<string>> Roles { get; } = new();
    }

    private sealed class JourneyAcc
    {
        public string Title { get; init; } = "";

        public HashSet<(int Season, int Ep)> Eps { get; } = [];

        public HashSet<int> Seasons { get; } = [];

        public HashSet<string> Days { get; } = [];

        public DateTimeOffset First { get; set; }

        public DateTimeOffset Last { get; set; }

        public double Hours { get; set; }
    }
}
