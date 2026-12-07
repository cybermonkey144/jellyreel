using System.Collections.Generic;
using Jellyfin.Plugin.Jellyreel.Stats;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Jellyreel.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets whether Jellyreel is enabled across the server.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the year/season preset: <c>current</c> (this year), <c>last</c> (last full year),
    /// a 4-digit year (e.g. <c>2025</c>), <c>all</c> (entire history), or <c>custom</c> (uses StartDate/EndDate).
    /// Empty defaults to <c>custom</c> when StartDate/EndDate are set, otherwise <c>current</c>.
    /// </summary>
    public string Season { get; set; } = string.Empty;

    /// <summary>Gets or sets the first day of the window (yyyy-MM-dd). Empty = start of the current year.</summary>
    public string StartDate { get; set; } = string.Empty;

    /// <summary>Gets or sets the last day of the window (yyyy-MM-dd). Empty = today.</summary>
    public string EndDate { get; set; } = string.Empty;

    /// <summary>Gets or sets the shortest play that counts, in seconds. 0 uses the default of 60.</summary>
    public int MinSeconds { get; set; } = 60;

    /// <summary>Gets or sets the length a single play is capped at, in hours. 0 uses the default of 4.</summary>
    public int MaxHours { get; set; } = 4;

    /// <summary>Gets or sets what happens to a play longer than <see cref="MaxHours"/>: cap or drop.</summary>
    public string LongPlays { get; set; } = "cap";

    /// <summary>
    /// Gets or sets whether plays from before Playback Reporting's first row are read from the
    /// activity log. Empty or yes turns it on. no turns it off.
    /// </summary>
    public string BackfillActivityLog { get; set; } = "yes";

    /// <summary>
    /// Gets or sets how other users appear in the server deck and Watch Twins:
    /// <c>hide</c> (default, omits other users), <c>anonymize</c> (Viewer 1, Viewer 2, ...), or <c>show</c>.
    /// </summary>
    public string ServerUserVisibility { get; set; } = "hide";

    /// <summary>Gets or sets normalized Jellyfin user ids of users who opted out of shared server stats.</summary>
    public List<string> OptedOutUserIds { get; set; } = [];

    public static string NormalizeVisibility(string? value) => ServerPrivacy.NormalizeVisibility(value);
}
