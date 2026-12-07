using System;
using System.Collections.Generic;
using Jellyfin.Plugin.Jellyreel.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Jellyreel;

/// <summary>Jellyreel: a year-in-review page built from the server's own playback history.</summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    private const string ResourcePrefix = "Jellyfin.Plugin.Jellyreel.Web.";

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer, ILogger<Plugin> logger)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        HomeMenuPatch.CleanupDiskPatch(applicationPaths, logger);
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Jellyreel";

    // Settings (including privacy opt-outs) stay in the file used before the rename.
    public override string ConfigurationFileName => "Jellyfin.Plugin.Wrapped.xml";

    public override Guid Id => Guid.Parse("c42d2e05-46d2-456f-bbc8-195effcba2e5");

    public override string Description => "Wrapped for your movies and shows. A year in review for your Jellyfin server.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            // The sidebar entry: needs no other plugin.
            new PluginPageInfo
            {
                Name = "wrapped",
                DisplayName = "Jellyreel",
                EmbeddedResourcePath = ResourcePrefix + "menuPage.html",
                EnableInMainMenu = true,
                MenuSection = "server",
                MenuIcon = "celebration",
            },
            new PluginPageInfo
            {
                Name = "wrappedconfig",
                DisplayName = "Jellyreel",
                EmbeddedResourcePath = ResourcePrefix + "configPage.html",
                EnableInMainMenu = false,
            },
        ];
    }
}
