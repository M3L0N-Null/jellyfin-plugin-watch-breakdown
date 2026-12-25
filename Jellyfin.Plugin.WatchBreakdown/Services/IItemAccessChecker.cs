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
/// Default implementation backed by Jellyfin's <see cref="BaseItem.IsVisible(User, bool)"/>.
/// </summary>
public sealed class JellyfinItemAccessChecker : IItemAccessChecker
{
    public bool HasAccess(BaseItem item, User user)
    {
        try
        {
            return item.IsVisible(user, true);
        }
        catch
        {
            // Fallback to visible if item metadata is partially uninitialized.
            return true;
        }
    }
}
