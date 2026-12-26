using System.Net.Mime;
using System.Reflection;
using System.Text.Json;
using Jellyfin.Plugin.WatchBreakdown.Configuration;
using Jellyfin.Plugin.WatchBreakdown.Models;
using Jellyfin.Plugin.WatchBreakdown.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.WatchBreakdown.Api;

/// <summary>
/// Admin-only API endpoints and client script delivery for Watch Breakdown.
/// </summary>
[ApiController]
[Route("WatchBreakdown")]
public sealed class WatchBreakdownController : ControllerBase
{
    private const string ClientScriptResourceName = "Jellyfin.Plugin.WatchBreakdown.Web.client.js";

    /// <summary>
    /// Explicit camelCase JSON options so responses never inherit Jellyfin's global PascalCase JsonDefaults.
    /// </summary>
    internal static readonly JsonSerializerOptions CamelCaseJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IWatchBreakdownService _service;

    public WatchBreakdownController(IWatchBreakdownService service)
    {
        _service = service;
    }

    /// <summary>
    /// Serves the injected Jellyfin Web client script.
    /// The script itself verifies admin privileges via ApiClient before rendering any UI.
    /// </summary>
    [HttpGet("client.js")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public IActionResult GetClientScript()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(ClientScriptResourceName);
        if (stream is null)
        {
            return NotFound("Watch Breakdown client script resource was not found.");
        }

        using var reader = new StreamReader(stream);
        var scriptBody = reader.ReadToEnd();

        var cfg = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var clientConfigJson = JsonSerializer.Serialize(new
        {
            enabled = cfg.EnableContextMenuInjection,
            menuLabel = string.IsNullOrWhiteSpace(cfg.ContextMenuLabel) ? "Watch Breakdown" : cfg.ContextMenuLabel.Trim(),
            pageName = Plugin.PageName
        });

        Response.Headers.CacheControl = "no-cache, must-revalidate";
        var payload = $"window.__jfWatchBreakdownConfig = {clientConfigJson};\n{scriptBody}";
        return Content(payload, "application/javascript; charset=utf-8");
    }

    private static ContentResult CamelCaseJson(object? value, int statusCode = StatusCodes.Status200OK) => new()
    {
        Content = JsonSerializer.Serialize(value, CamelCaseJsonOptions),
        ContentType = "application/json; charset=utf-8",
        StatusCode = statusCode
    };

    /// <summary>
    /// Returns the All Media watch status overview across all users.
    /// </summary>
    [HttpGet("api/overview")]
    [Authorize(Policy = "RequiresElevation")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(OverviewResponseDto), StatusCodes.Status200OK)]
    public IActionResult GetOverview(
        [FromQuery] string? mediaType = null,
        [FromQuery] string? search = null,
        [FromQuery] Guid? libraryId = null,
        [FromQuery] bool? includeSpecials = null,
        [FromQuery] bool? onlyUsersWithAccess = null,
        [FromQuery] bool? includeDisabledUsers = null)
    {
        var result = _service.GetOverview(
            mediaType,
            search,
            libraryId,
            includeSpecials,
            onlyUsersWithAccess,
            includeDisabledUsers);
        return CamelCaseJson(result);
    }

    /// <summary>
    /// Returns the detailed cross-user breakdown for a movie, series, season, or episode.
    /// </summary>
    [HttpGet("api/item/{itemId:guid}")]
    [Authorize(Policy = "RequiresElevation")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(ItemBreakdownDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult GetItemBreakdown(
        [FromRoute] Guid itemId,
        [FromQuery] bool? includeSpecials = null,
        [FromQuery] bool? onlyUsersWithAccess = null,
        [FromQuery] bool? includeDisabledUsers = null)
    {
        var result = _service.GetItemBreakdown(
            itemId,
            includeSpecials,
            onlyUsersWithAccess,
            includeDisabledUsers);

        if (result.NotFound)
        {
            return CamelCaseJson(
                new { message = "The requested media item was not found in Jellyfin." },
                StatusCodes.Status404NotFound);
        }

        if (!string.IsNullOrEmpty(result.UnsupportedMessage))
        {
            return CamelCaseJson(
                new { message = result.UnsupportedMessage },
                StatusCodes.Status400BadRequest);
        }

        return CamelCaseJson(result.Breakdown);
    }

    /// <summary>
    /// Returns a user-centric summary of completed and in-progress shows and movies.
    /// </summary>
    [HttpGet("api/user/{userId:guid}")]
    [Authorize(Policy = "RequiresElevation")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(UserDetailResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult GetUserDetail(
        [FromRoute] Guid userId,
        [FromQuery] bool? includeSpecials = null,
        [FromQuery] bool? onlyUsersWithAccess = null)
    {
        var detail = _service.GetUserDetail(userId, includeSpecials, onlyUsersWithAccess);
        if (detail is null)
        {
            return CamelCaseJson(
                new { message = "The requested Jellyfin user was not found." },
                StatusCodes.Status404NotFound);
        }

        return CamelCaseJson(detail);
    }

    /// <summary>
    /// Returns current plugin configuration settings.
    /// </summary>
    [HttpGet("api/config")]
    [Authorize(Policy = "RequiresElevation")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(PluginSettingsDto), StatusCodes.Status200OK)]
    public IActionResult GetSettings()
    {
        var cfg = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        return CamelCaseJson(new PluginSettingsDto
        {
            IncludeSpecialsByDefault = cfg.IncludeSpecialsByDefault,
            OnlyUsersWithLibraryAccess = cfg.OnlyUsersWithLibraryAccess,
            IncludeDisabledUsers = cfg.IncludeDisabledUsers,
            EnableContextMenuInjection = cfg.EnableContextMenuInjection,
            ContextMenuLabel = cfg.ContextMenuLabel
        });
    }

    /// <summary>
    /// Updates and persists plugin configuration settings.
    /// </summary>
    [HttpPost("api/config")]
    [Authorize(Policy = "RequiresElevation")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(PluginSettingsDto), StatusCodes.Status200OK)]
    public IActionResult UpdateSettings([FromBody] PluginSettingsDto updated)
    {
        if (Plugin.Instance is not null)
        {
            var cfg = Plugin.Instance.Configuration;
            cfg.IncludeSpecialsByDefault = updated.IncludeSpecialsByDefault;
            cfg.OnlyUsersWithLibraryAccess = updated.OnlyUsersWithLibraryAccess;
            cfg.IncludeDisabledUsers = updated.IncludeDisabledUsers;
            cfg.EnableContextMenuInjection = updated.EnableContextMenuInjection;
            cfg.ContextMenuLabel = string.IsNullOrWhiteSpace(updated.ContextMenuLabel)
                ? "Watch Breakdown"
                : updated.ContextMenuLabel.Trim();
            Plugin.Instance.SaveConfiguration();
        }

        return GetSettings();
    }
}
