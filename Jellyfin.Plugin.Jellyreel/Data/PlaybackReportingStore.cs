using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MediaBrowser.Common.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Jellyreel.Data;

/// <summary>
/// Reads Playback Reporting's <c>playback_reporting.db</c> (table <c>PlaybackActivity</c>).
/// The driver is the <c>Microsoft.Data.Sqlite</c> 10.0.14 that Jellyfin 12.4 already loads,
/// resolved from the host, so this plugin does not ship a second SQLite native library.
/// </summary>
internal static class PlaybackReportingStore
{
    internal const string Query =
        "SELECT DateCreated, UserId, ItemId, ItemType, ItemName, PlaybackMethod, ClientName, DeviceName, PlayDuration " +
        "FROM PlaybackActivity ORDER BY DateCreated";

    public static string? FindDatabase(IApplicationPaths paths)
    {
        var direct = Path.Combine(paths.DataPath, "playback_reporting.db");
        if (File.Exists(direct))
        {
            return direct;
        }

        foreach (var root in new[] { paths.DataPath, paths.PluginsPath })
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                continue;
            }

            foreach (var hit in Directory.EnumerateFiles(root, "playback_reporting.db", SearchOption.AllDirectories))
            {
                return hit;
            }
        }

        return null;
    }

    public static List<PlayRow> Read(IApplicationPaths paths, ILogger logger)
    {
        var db = FindDatabase(paths);
        if (db is null)
        {
            logger.LogInformation("Playback Reporting database was not found under {DataPath}", paths.DataPath);
            return [];
        }

        var rows = new List<PlayRow>();
        try
        {
            using var conn = Open(db);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = Query;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var type = Text(reader, 3);
                if (type is not ("Movie" or "Episode"))
                {
                    continue;
                }

                rows.Add(new PlayRow
                {
                    DateCreated = Text(reader, 0),
                    UserId = Ids.Normalize(Text(reader, 1)),
                    ItemId = Ids.Normalize(Text(reader, 2)),
                    ItemType = type,
                    ItemName = Text(reader, 4),
                    PlaybackMethod = Text(reader, 5),
                    ClientName = Text(reader, 6),
                    DeviceName = Text(reader, 7),
                    PlayDuration = Long(reader, 8),
                });
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or DllNotFoundException or TypeLoadException)
        {
            logger.LogWarning(ex, "Could not read {Database}", db);
            return [];
        }

        logger.LogInformation("Read {Count} movie and episode plays from {Database}", rows.Count, db);
        return rows;
    }

    private static SqliteConnection Open(string db)
    {
        var conn = new SqliteConnection($"Data Source={db};Mode=ReadOnly;Cache=Shared");
        try
        {
            conn.Open();
            return conn;
        }
        catch (InvalidOperationException)
        {
            // The host has the native library; a plugin load context sometimes has to init it.
            Type.GetType("SQLitePCL.Batteries_V2, SQLitePCLRaw.batteries_v2")
                ?.GetMethod("Init")
                ?.Invoke(null, null);
            conn.Open();
            return conn;
        }
    }

    private static string Text(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return "";
        }

        var value = reader.GetValue(ordinal);
        if (value is DateTime dt)
        {
            return dt.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
        }

        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    }

    private static long Long(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return 0;
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            long n => n,
            int n => n,
            double n => (long)n,
            string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
            _ => Convert.ToInt64(value, CultureInfo.InvariantCulture),
        };
    }
}
