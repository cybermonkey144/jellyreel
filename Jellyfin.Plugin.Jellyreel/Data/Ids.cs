using System;

namespace Jellyfin.Plugin.Jellyreel.Data;

internal static class Ids
{
    /// <summary>Guid text to 32 lowercase hex, so plugin rows and the library use one key. Other text is kept.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        value = value.Trim();
        return Guid.TryParse(value, out var id) ? id.ToString("N") : value;
    }
}
