using System;
using System.IO;
using System.Reflection;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Jellyreel;

/// <summary>
/// Injects the Jellyreel home-menu script into index.html responses and removes any legacy on-disk patch.
/// </summary>
internal static class HomeMenuPatch
{
    private const string StartMarker = "<!-- jellyfin-wrapped-home -->";
    private const string EndMarker = "<!-- /jellyfin-wrapped-home -->";
    private const string ScriptResourceName = "Jellyfin.Plugin.Jellyreel.Web.homeLink.js";

    private static readonly string? RawScript = LoadRawScript();

    /// <summary>Injects or updates the Jellyreel home-menu script block in an HTML document.</summary>
    public static string Inject(string html, int? year = null)
    {
        if (RawScript is null)
        {
            return html;
        }

        var attr = year is int y ? $" data-wrapped-year=\"{y}\"" : "";
        var block = $"{StartMarker}<script{attr}>{RawScript}</script>{EndMarker}";

        if (TryFindMarkerRange(html, out var start, out var length))
        {
            if (string.Equals(html.Substring(start, length), block, StringComparison.Ordinal))
            {
                return html;
            }

            return html.Remove(start, length).Insert(start, block);
        }

        var close = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return close < 0 ? html : html.Insert(close, block);
    }

    /// <summary>Removes any legacy on-disk script block written by earlier plugin versions.</summary>
    public static void CleanupDiskPatch(IApplicationPaths paths, ILogger logger)
    {
        try
        {
            var indexPath = Path.Combine(paths.WebPath, "index.html");
            if (!File.Exists(indexPath))
            {
                return;
            }

            var html = File.ReadAllText(indexPath);
            if (!TryFindMarkerRange(html, out var start, out var length))
            {
                return;
            }

            File.WriteAllText(indexPath, html.Remove(start, length));
            logger.LogInformation("Removed legacy Jellyreel home menu patch from {Path}", indexPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Could not clean up legacy Jellyreel patch in web folder; dynamic injection remains active.");
        }
    }

    private static string? LoadRawScript()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ScriptResourceName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static bool TryFindMarkerRange(string html, out int start, out int length)
    {
        start = html.IndexOf(StartMarker, StringComparison.Ordinal);
        length = 0;
        if (start < 0)
        {
            return false;
        }

        var scriptEnd = html.IndexOf("</script>", start, StringComparison.OrdinalIgnoreCase);
        if (scriptEnd < 0)
        {
            return false;
        }

        var end = scriptEnd + "</script>".Length;
        if (html.IndexOf(EndMarker, end, StringComparison.Ordinal) == end)
        {
            end += EndMarker.Length;
        }

        length = end - start;
        return true;
    }
}
