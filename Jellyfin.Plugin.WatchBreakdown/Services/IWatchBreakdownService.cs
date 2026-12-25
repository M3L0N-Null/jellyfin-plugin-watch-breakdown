using Jellyfin.Plugin.WatchBreakdown.Models;

namespace Jellyfin.Plugin.WatchBreakdown.Services;

/// <summary>
/// Computes cross-user watch status and completion breakdowns for Jellyfin media items.
/// </summary>
public interface IWatchBreakdownService
{
    /// <summary>
    /// Returns the overview breakdown of all movies and TV shows across all users.
    /// </summary>
    OverviewResponseDto GetOverview(
        string? mediaType = null,
        string? search = null,
        Guid? libraryId = null,
        bool? includeSpecials = null,
        bool? onlyUsersWithAccess = null,
        bool? includeDisabledUsers = null);

    /// <summary>
    /// Returns the detailed per-user (and for TV shows, per-season and per-episode) breakdown for a specific item.
    /// Seasons and episodes automatically resolve to their parent TV series while preserving focus metadata.
    /// </summary>
    ItemBreakdownResult GetItemBreakdown(
        Guid itemId,
        bool? includeSpecials = null,
        bool? onlyUsersWithAccess = null,
        bool? includeDisabledUsers = null);

    /// <summary>
    /// Returns a user-centric breakdown of completed and in-progress shows and movies.
    /// </summary>
    UserDetailResponseDto? GetUserDetail(
        Guid userId,
        bool? includeSpecials = null,
        bool? onlyUsersWithAccess = null);
}

/// <summary>
/// Result wrapper distinguishing missing items from unsupported item types.
/// </summary>
public sealed class ItemBreakdownResult
{
    public ItemBreakdownDto? Breakdown { get; init; }

    public bool NotFound { get; init; }

    public string? UnsupportedMessage { get; init; }

    public static ItemBreakdownResult Ok(ItemBreakdownDto dto) => new() { Breakdown = dto };

    public static ItemBreakdownResult Missing() => new() { NotFound = true };

    public static ItemBreakdownResult Unsupported(string message) => new() { UnsupportedMessage = message };
}
