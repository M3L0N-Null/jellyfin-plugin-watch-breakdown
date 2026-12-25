using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.WatchBreakdown.Configuration;

/// <summary>
/// Configuration for the Watch Breakdown plugin.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether Season 0 (Specials) are counted toward show completion by default.
    /// </summary>
    public bool IncludeSpecialsByDefault { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether only users with library access to an item are counted by default.
    /// </summary>
    public bool OnlyUsersWithLibraryAccess { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether disabled Jellyfin user accounts are included in breakdowns.
    /// </summary>
    public bool IncludeDisabledUsers { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to inject the "Watch Breakdown" button into the More (⋮) context menu.
    /// </summary>
    public bool EnableContextMenuInjection { get; set; } = true;

    /// <summary>
    /// Gets or sets the label displayed in the More (⋮) context menu.
    /// </summary>
    public string ContextMenuLabel { get; set; } = "Watch Breakdown";
}
