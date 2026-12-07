using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Jellyreel.Stats;

/// <summary>Redacts or anonymizes other users across the server deck and Watch Twins.</summary>
public static class ServerPrivacy
{
    public static string NormalizeVisibility(string? value)
    {
        var trimmed = value?.Trim().ToLowerInvariant();
        return trimmed switch
        {
            "show" => "show",
            "anonymize" or "anonymise" => "anonymize",
            _ => "hide",
        };
    }

    public static void Apply(WrappedResult result, string? visibility, string? viewerName)
    {
        var mode = NormalizeVisibility(visibility);
        result.Meta.ServerUserVisibility = mode;

        if (mode == "show")
        {
            return;
        }

        if (mode == "hide")
        {
            HideOtherUsers(result);
            return;
        }

        AnonymizeOtherUsers(result, viewerName);
    }

    private static void HideOtherUsers(WrappedResult result)
    {
        var s = result.Server;
        s.TopUsers = [];
        s.Personalities = [];
        s.WatchTwins = new WatchTwins();
        if (s.Binge is not null)
        {
            s.Binge.User = "";
        }

        if (s.Devotion is not null)
        {
            s.Devotion.User = "";
        }

        s.NightOwl.User = null;
        s.NightOwl.Hours = 0;
        s.Bookends.First.User = null;
        s.Bookends.Last.User = null;
        foreach (var journey in s.Journeys.Top)
        {
            journey.User = null;
        }

        if (s.Journeys.Fastest is not null)
        {
            s.Journeys.Fastest.User = null;
        }

        foreach (var user in result.Users)
        {
            user.WatchTwins = [];
        }
    }

    private static void AnonymizeOtherUsers(WrappedResult result, string? viewerName)
    {
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string Alias(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "";
            }

            if (!string.IsNullOrEmpty(viewerName) && string.Equals(name, viewerName, StringComparison.OrdinalIgnoreCase))
            {
                return viewerName;
            }

            if (!aliases.TryGetValue(name, out var alias))
            {
                alias = $"Viewer {aliases.Count + 1}";
                aliases[name] = alias;
            }

            return alias;
        }

        var s = result.Server;
        foreach (var topUser in s.TopUsers)
        {
            topUser.User = Alias(topUser.User);
        }

        foreach (var personality in s.Personalities)
        {
            personality.User = Alias(personality.User);
        }

        foreach (var pair in s.WatchTwins.TopPairs)
        {
            pair.UserA = Alias(pair.UserA);
            pair.UserB = Alias(pair.UserB);
        }

        if (s.WatchTwins.MostShared is not null)
        {
            s.WatchTwins.MostShared.UserA = Alias(s.WatchTwins.MostShared.UserA);
            s.WatchTwins.MostShared.UserB = Alias(s.WatchTwins.MostShared.UserB);
        }

        if (s.Binge is not null)
        {
            s.Binge.User = Alias(s.Binge.User);
        }

        if (s.Devotion is not null)
        {
            s.Devotion.User = Alias(s.Devotion.User);
        }

        if (!string.IsNullOrEmpty(s.NightOwl.User))
        {
            s.NightOwl.User = Alias(s.NightOwl.User);
        }

        if (!string.IsNullOrEmpty(s.Bookends.First.User))
        {
            s.Bookends.First.User = Alias(s.Bookends.First.User);
        }

        if (!string.IsNullOrEmpty(s.Bookends.Last.User))
        {
            s.Bookends.Last.User = Alias(s.Bookends.Last.User);
        }

        foreach (var journey in s.Journeys.Top)
        {
            if (!string.IsNullOrEmpty(journey.User))
            {
                journey.User = Alias(journey.User);
            }
        }

        if (s.Journeys.Fastest is not null && !string.IsNullOrEmpty(s.Journeys.Fastest.User))
        {
            s.Journeys.Fastest.User = Alias(s.Journeys.Fastest.User);
        }

        foreach (var user in result.Users)
        {
            foreach (var twin in user.WatchTwins)
            {
                twin.User = Alias(twin.User);
            }
        }
    }
}
