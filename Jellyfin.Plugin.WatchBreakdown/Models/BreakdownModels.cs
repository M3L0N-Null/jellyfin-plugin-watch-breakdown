using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.WatchBreakdown.Models;

/// <summary>
/// Top-level response for the All Media overview page.
/// </summary>
public sealed class OverviewResponseDto
{
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;

    public bool IncludeSpecials { get; init; }

    public bool OnlyUsersWithLibraryAccess { get; init; }

    public IReadOnlyList<LibraryFilterDto> Libraries { get; init; } = [];

    public IReadOnlyList<UserSummaryDto> Users { get; init; } = [];

    public IReadOnlyList<MediaOverviewItemDto> Items { get; init; } = [];
}

/// <summary>
/// Library filter option (e.g., Movies, TV Shows, Anime).
/// </summary>
public sealed class LibraryFilterDto
{
    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string CollectionType { get; init; } = string.Empty;
}

/// <summary>
/// Per-user rollup counts for the overview and user selector.
/// </summary>
public sealed class UserSummaryDto
{
    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public bool IsAdmin { get; init; }

    public bool IsDisabled { get; init; }

    public bool HasPrimaryImage { get; init; }

    public int ShowsCompleted { get; init; }

    public int ShowsInProgress { get; init; }

    public int MoviesWatched { get; init; }

    public int MoviesInProgress { get; init; }

    public int TotalEpisodesWatched { get; init; }

    public DateTime? LastActivityDate { get; init; }
}

/// <summary>
/// Summary row for a single movie or series in the overview.
/// </summary>
public sealed class MediaOverviewItemDto
{
    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    public int? ProductionYear { get; init; }

    public Guid? LibraryId { get; init; }

    public string LibraryName { get; init; } = string.Empty;

    public int TotalSeasons { get; init; }

    public int RegularEpisodes { get; init; }

    public int SpecialEpisodes { get; init; }

    public int CountedEpisodes { get; init; }

    public long? RunTimeTicks { get; init; }

    public bool HasPrimaryImage { get; init; }

    public int EligibleUserCount { get; init; }

    public int CompletedUserCount { get; init; }

    public int InProgressUserCount { get; init; }

    public int UnwatchedUserCount { get; init; }

    public bool EveryoneFinished { get; init; }

    public DateTime? LastWatchedDate { get; init; }

    public IReadOnlyList<UserMediaChipDto> UserStatuses { get; init; } = [];
}

/// <summary>
/// Compact per-user watch status chip displayed on an overview item row.
/// </summary>
public sealed class UserMediaChipDto
{
    public Guid UserId { get; init; }

    public string UserName { get; init; } = string.Empty;

    public bool HasLibraryAccess { get; init; }

    /// <summary>
    /// One of: "completed", "in_progress", "unwatched".
    /// </summary>
    public string Status { get; init; } = "unwatched";

    public int WatchedEpisodes { get; init; }

    public int TotalEpisodes { get; init; }

    public double ProgressPercent { get; init; }

    public int PlayCount { get; init; }

    public DateTime? LastPlayedDate { get; init; }
}

/// <summary>
/// Detailed cross-user watch breakdown for a single movie or TV series.
/// </summary>
public sealed class ItemBreakdownDto
{
    public Guid Id { get; init; }

    public Guid RequestedItemId { get; init; }

    public string RequestedItemType { get; init; } = string.Empty;

    public int? FocusedSeasonNumber { get; init; }

    public Guid? FocusedEpisodeId { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Overview { get; init; }

    public string Type { get; init; } = string.Empty;

    public int? ProductionYear { get; init; }

    public long? RunTimeTicks { get; init; }

    public string? SeriesStatus { get; init; }

    public bool HasPrimaryImage { get; init; }

    public bool HasBackdropImage { get; init; }

    public int TotalSeasons { get; init; }

    public int TotalRegularEpisodes { get; init; }

    public int TotalSpecialEpisodes { get; init; }

    public int CountedEpisodes { get; init; }

    public int EligibleUserCount { get; init; }

    public int CompletedUserCount { get; init; }

    public int InProgressUserCount { get; init; }

    public int UnwatchedUserCount { get; init; }

    public bool EveryoneFinished { get; init; }

    public bool IncludeSpecials { get; init; }

    public bool OnlyUsersWithLibraryAccess { get; init; }

    public IReadOnlyList<SeasonMetaDto> Seasons { get; init; } = [];

    public IReadOnlyList<UserItemBreakdownDto> Users { get; init; } = [];
}

/// <summary>
/// Season metadata for the episode matrix header and ordering.
/// </summary>
public sealed class SeasonMetaDto
{
    public Guid? Id { get; init; }

    public int SeasonNumber { get; init; }

    public string Name { get; init; } = string.Empty;

    public bool IsSpecial { get; init; }

    public int EpisodeCount { get; init; }

    public IReadOnlyList<EpisodeMetaDto> Episodes { get; init; } = [];
}

/// <summary>
/// Episode metadata for matrix and tooltips.
/// </summary>
public sealed class EpisodeMetaDto
{
    public Guid Id { get; init; }

    public int SeasonNumber { get; init; }

    public int? EpisodeNumber { get; init; }

    public int? EpisodeNumberEnd { get; init; }

    public string EpisodeCode { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public long? RunTimeTicks { get; init; }

    public DateTime? PremiereDate { get; init; }
}

/// <summary>
/// Detailed watch status of one user for a movie or TV series.
/// </summary>
public sealed class UserItemBreakdownDto
{
    public Guid UserId { get; init; }

    public string UserName { get; init; } = string.Empty;

    public bool IsAdmin { get; init; }

    public bool HasPrimaryImage { get; init; }

    public bool HasLibraryAccess { get; init; }

    /// <summary>
    /// One of: "completed", "in_progress", "unwatched".
    /// </summary>
    public string Status { get; init; } = "unwatched";

    public int WatchedEpisodes { get; init; }

    public int TotalEpisodes { get; init; }

    public int WatchedSpecials { get; init; }

    public int TotalSpecials { get; init; }

    public double ProgressPercent { get; init; }

    public long PlaybackPositionTicks { get; init; }

    public long RemainingTicks { get; init; }

    public int PlayCount { get; init; }

    public bool IsFavorite { get; init; }

    public DateTime? LastPlayedDate { get; init; }

    public string? LastWatchedEpisodeCode { get; init; }

    public string? LastWatchedEpisodeName { get; init; }

    public string? NextUnwatchedEpisodeCode { get; init; }

    public string? NextUnwatchedEpisodeName { get; init; }

    public IReadOnlyList<UserSeasonBreakdownDto> Seasons { get; init; } = [];
}

/// <summary>
/// Per-season watch summary for a single user.
/// </summary>
public sealed class UserSeasonBreakdownDto
{
    public Guid? SeasonId { get; init; }

    public int SeasonNumber { get; init; }

    public string SeasonName { get; init; } = string.Empty;

    public bool IsSpecial { get; init; }

    public int WatchedEpisodes { get; init; }

    public int TotalEpisodes { get; init; }

    public double ProgressPercent { get; init; }

    public bool IsCompleted { get; init; }

    public IReadOnlyList<UserEpisodeBreakdownDto> Episodes { get; init; } = [];
}

/// <summary>
/// Per-episode watch state for a single user.
/// </summary>
public sealed class UserEpisodeBreakdownDto
{
    public Guid EpisodeId { get; init; }

    public int SeasonNumber { get; init; }

    public int? EpisodeNumber { get; init; }

    public int? EpisodeNumberEnd { get; init; }

    public string EpisodeCode { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public bool Played { get; init; }

    public bool InProgress { get; init; }

    public double ProgressPercent { get; init; }

    public long PlaybackPositionTicks { get; init; }

    public long? RunTimeTicks { get; init; }

    public int PlayCount { get; init; }

    public DateTime? LastPlayedDate { get; init; }
}

/// <summary>
/// Detailed view of a single user's watch history across shows and movies.
/// </summary>
public sealed class UserDetailResponseDto
{
    public UserSummaryDto User { get; init; } = new();

    public bool IncludeSpecials { get; init; }

    public IReadOnlyList<UserShowProgressDto> ShowsInProgress { get; init; } = [];

    public IReadOnlyList<UserShowProgressDto> ShowsCompleted { get; init; } = [];

    public IReadOnlyList<UserMovieProgressDto> MoviesInProgress { get; init; } = [];

    public IReadOnlyList<UserMovieProgressDto> MoviesWatched { get; init; } = [];
}

/// <summary>
/// Summary of a user's progress on a specific TV show.
/// </summary>
public sealed class UserShowProgressDto
{
    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public int? ProductionYear { get; init; }

    public bool HasPrimaryImage { get; init; }

    public int WatchedEpisodes { get; init; }

    public int TotalEpisodes { get; init; }

    public double ProgressPercent { get; init; }

    public DateTime? LastPlayedDate { get; init; }

    public string? LastWatchedEpisodeCode { get; init; }

    public string? NextUnwatchedEpisodeCode { get; init; }

    public string? NextUnwatchedEpisodeName { get; init; }
}

/// <summary>
/// Summary of a user's progress on a specific movie.
/// </summary>
public sealed class UserMovieProgressDto
{
    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public int? ProductionYear { get; init; }

    public bool HasPrimaryImage { get; init; }

    public long? RunTimeTicks { get; init; }

    public double ProgressPercent { get; init; }

    public long RemainingTicks { get; init; }

    public int PlayCount { get; init; }

    public DateTime? LastPlayedDate { get; init; }
}

/// <summary>
/// Editable settings DTO exposed to the admin UI.
/// </summary>
public sealed class PluginSettingsDto
{
    [JsonPropertyName("includeSpecialsByDefault")]
    public bool IncludeSpecialsByDefault { get; init; }

    [JsonPropertyName("onlyUsersWithLibraryAccess")]
    public bool OnlyUsersWithLibraryAccess { get; init; } = true;

    [JsonPropertyName("includeDisabledUsers")]
    public bool IncludeDisabledUsers { get; init; }

    [JsonPropertyName("enableContextMenuInjection")]
    public bool EnableContextMenuInjection { get; init; } = true;

    [JsonPropertyName("contextMenuLabel")]
    public string ContextMenuLabel { get; init; } = "Watch Breakdown";
}
