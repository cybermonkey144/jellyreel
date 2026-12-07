namespace Jellyfin.Plugin.Jellyreel.Data;

/// <summary>One row in Playback Reporting's shape, before it becomes a history record.</summary>
internal sealed class PlayRow
{
    public string DateCreated { get; set; } = "";

    public string UserId { get; set; } = "";

    public string ItemId { get; set; } = "";

    public string? ItemType { get; set; }

    public string ItemName { get; set; } = "";

    public string PlaybackMethod { get; set; } = "";

    public string ClientName { get; set; } = "";

    public string DeviceName { get; set; } = "";

    public long PlayDuration { get; set; }
}
