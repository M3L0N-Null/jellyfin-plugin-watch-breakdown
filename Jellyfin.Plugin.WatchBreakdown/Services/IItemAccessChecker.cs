using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.WatchBreakdown.Services;

/// <summary>
/// Evaluates whether a given Jellyfin user has library visibility/access to a media item.
/// </summary>
public interface IItemAccessChecker
{
    bool HasAccess(BaseItem item, User user);
}

/// <summary>
/// Default implementation backed by Jellyfin's <see cref="BaseItem.IsVisibleStandalone(User)"/>.
/// </summary>
public sealed class JellyfinItemAccessChecker : IItemAccessChecker
{
    public bool HasAccess(BaseItem item, User user)
    {
        try
        {
            return item.IsVisibleStandalone(user);
        }
        catch
        {
            // Fallback to visible if item metadata is partially uninitialized.
            return true;
        }
    }
}
