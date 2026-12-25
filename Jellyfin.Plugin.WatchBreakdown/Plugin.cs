using Jellyfin.Plugin.WatchBreakdown.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.WatchBreakdown;

/// <summary>
/// Jellyfin Watch Breakdown plugin entry point.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// Stable plugin identifier.
    /// </summary>
    public static readonly Guid PluginId = Guid.Parse("e7b49b5a-3c14-4d8e-9a21-6f8c04d2b910");

    /// <summary>
    /// Registered plugin page name used in dashboard routing.
    /// </summary>
    public const string PageName = "WatchBreakdown";

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>
    /// Gets the active plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "Watch Breakdown";

    /// <inheritdoc />
    public override string Description =>
        "Admin dashboard and More (⋮) context menu shortcut showing who has watched each movie and TV show, including per-season and per-episode completion.";

    /// <inheritdoc />
    public override Guid Id => PluginId;

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = PageName,
            DisplayName = "Watch Breakdown",
            EmbeddedResourcePath = $"{GetType().Namespace}.Web.watchBreakdown.html",
            EnableInMainMenu = true,
            MenuSection = "server",
            MenuIcon = "visibility"
        };
    }
}
