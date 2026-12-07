using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Jellyfin.Plugin.Jellyreel.Configuration;
using Jellyfin.Plugin.Jellyreel.Data;
using Jellyfin.Plugin.Jellyreel.Stats;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Activity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Jellyreel.Api;

/// <summary>Serves the Jellyreel page and the signed-in user's deck.</summary>
[ApiController]
[Authorize]
[Route("Wrapped")]
public class WrappedController : ControllerBase
{
    private static readonly object PrivacyLock = new();
    private readonly WrappedStatsService _stats;

    public WrappedController(
        ILibraryManager library,
        IActivityManager activity,
        IUserManager users,
        IApplicationPaths paths,
        IProviderManager providerManager,
        ILogger<WrappedStatsService> logger)
    {
        _stats = new WrappedStatsService(library, activity, users, paths, providerManager, logger);
    }

    /// <summary>The Jellyreel page. The menu iframe fills it with this HTML.</summary>
    [HttpGet("Page")]
    [Produces("text/html")]
    public ActionResult GetPage()
    {
        using var stream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("Jellyfin.Plugin.Jellyreel.Web.wrapped.html");
        if (stream is null)
        {
            return NotFound();
        }

        using var reader = new StreamReader(stream);
        return Content(reader.ReadToEnd(), "text/html; charset=utf-8");
    }

    /// <summary>Server deck, plus the signed-in user's deck only. Posters and faces are library item ids.</summary>
    [HttpGet("Stats")]
    [Produces("application/json")]
    public async Task<ActionResult> GetStats()
    {
        if (Plugin.Instance?.Configuration is { Enabled: false })
        {
            var disabled = JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["message"] = "Jellyreel is currently disabled by the server administrator.",
            });
            return Content(disabled, "application/json");
        }

        try
        {
            var payload = await _stats.BuildAsync(CurrentUserId(), HttpContext.RequestAborted).ConfigureAwait(false);
            return Content(JsonSerializer.Serialize(payload, WrappedEngine.JsonOptions), "application/json");
        }
        catch (InvalidOperationException ex)
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["message"] = ex.Message });
            return Content(body, "application/json");
        }
    }

    /// <summary>Returns the signed-in user's server-sharing opt-out status.</summary>
    [HttpGet("Privacy")]
    [Produces("application/json")]
    public ActionResult GetPrivacy()
    {
        var userId = CurrentUserId();
        if (userId is not Guid id || id == Guid.Empty)
        {
            return Unauthorized();
        }

        var key = Ids.Normalize(id.ToString("N"));
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        bool optedOut;
        lock (PrivacyLock)
        {
            optedOut = (config.OptedOutUserIds ?? [])
                .Any(x => string.Equals(Ids.Normalize(x), key, StringComparison.OrdinalIgnoreCase));
        }

        return Ok(new PrivacyStatusResponse
        {
            OptedOut = optedOut,
            ServerUserVisibility = PluginConfiguration.NormalizeVisibility(config.ServerUserVisibility),
        });
    }

    /// <summary>Updates whether the signed-in user's watch history is excluded from shared server stats.</summary>
    [HttpPost("Privacy")]
    [Produces("application/json")]
    public ActionResult SetPrivacy([FromBody] PrivacyPreferenceRequest request)
    {
        var userId = CurrentUserId();
        if (userId is not Guid id || id == Guid.Empty)
        {
            return Unauthorized();
        }

        var plugin = Plugin.Instance;
        if (plugin is null)
        {
            return StatusCode(503);
        }

        var key = Ids.Normalize(id.ToString("N"));
        lock (PrivacyLock)
        {
            var next = (plugin.Configuration.OptedOutUserIds ?? [])
                .Select(Ids.Normalize)
                .Where(x => x.Length > 0 && !string.Equals(x, key, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (request.OptedOut)
            {
                next.Add(key);
            }

            plugin.Configuration.OptedOutUserIds = next;
            plugin.SaveConfiguration();
        }

        return Ok(new PrivacyStatusResponse
        {
            OptedOut = request.OptedOut,
            ServerUserVisibility = PluginConfiguration.NormalizeVisibility(plugin.Configuration.ServerUserVisibility),
        });
    }

    private Guid? CurrentUserId()
    {
        var raw = User.FindFirst("Jellyfin-UserId")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    public sealed class PrivacyPreferenceRequest
    {
        [JsonPropertyName("opted_out")]
        public bool OptedOut { get; set; }
    }

    public sealed class PrivacyStatusResponse
    {
        [JsonPropertyName("opted_out")]
        public bool OptedOut { get; set; }

        [JsonPropertyName("server_user_visibility")]
        public string ServerUserVisibility { get; set; } = "hide";
    }
}
