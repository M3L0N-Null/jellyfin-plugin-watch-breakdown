using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.WatchBreakdown.Configuration;
using Jellyfin.Plugin.WatchBreakdown.Models;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.WatchBreakdown.Services;

/// <summary>
/// Aggregates Jellyfin user watch states across movies, TV series, seasons, and episodes.
/// </summary>
public sealed class WatchBreakdownService : IWatchBreakdownService
{
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly IItemAccessChecker _accessChecker;

    public WatchBreakdownService(
        ILibraryManager libraryManager,
        IUserManager userManager,
        IUserDataManager userDataManager,
        IItemAccessChecker accessChecker)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userDataManager = userDataManager;
        _accessChecker = accessChecker;
    }

    private static PluginConfiguration Config =>
        Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <inheritdoc />
    public OverviewResponseDto GetOverview(
        string? mediaType = null,
        string? search = null,
        Guid? libraryId = null,
        bool? includeSpecials = null,
        bool? onlyUsersWithAccess = null,
        bool? includeDisabledUsers = null)
    {
        var cfg = Config;
        var useSpecials = includeSpecials ?? cfg.IncludeSpecialsByDefault;
        var useAccessFilter = onlyUsersWithAccess ?? cfg.OnlyUsersWithLibraryAccess;
        var useDisabled = includeDisabledUsers ?? cfg.IncludeDisabledUsers;

        var users = GetActiveUsers(useDisabled);
        var requestedKinds = ResolveOverviewItemKinds(mediaType);

        var itemsQuery = new InternalItemsQuery
        {
            IncludeItemTypes = requestedKinds,
            IsVirtualItem = false,
            Recursive = true,
            DtoOptions = new DtoOptions { EnableImages = true, EnableUserData = true }
        };

        if (libraryId.HasValue && libraryId.Value != Guid.Empty)
        {
            itemsQuery.AncestorIds = [libraryId.Value];
        }

        var mediaItems = _libraryManager.GetItemList(itemsQuery)
            .Where(i => i is Movie or Series)
            .ToList();

        // Bulk-load all non-virtual episodes in one query when Series items are included.
        var episodesBySeriesId = new Dictionary<Guid, List<Episode>>();
        if (requestedKinds.Contains(BaseItemKind.Series) && mediaItems.Any(i => i is Series))
        {
            var epQuery = new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Episode],
                IsVirtualItem = false,
                Recursive = true,
                DtoOptions = new DtoOptions { EnableImages = false, EnableUserData = true }
            };

            if (libraryId.HasValue && libraryId.Value != Guid.Empty)
            {
                epQuery.AncestorIds = [libraryId.Value];
            }

            foreach (var item in _libraryManager.GetItemList(epQuery))
            {
                if (item is not Episode ep || ep.SeriesId == Guid.Empty)
                {
                    continue;
                }

                if (!episodesBySeriesId.TryGetValue(ep.SeriesId, out var list))
                {
                    list = [];
                    episodesBySeriesId[ep.SeriesId] = list;
                }

                list.Add(ep);
            }
        }

        var libraries = BuildLibraryFilters();
        var userCounters = users.ToDictionary(u => u.Id, _ => new UserRollupCounter());
        var overviewItems = new List<MediaOverviewItemDto>(mediaItems.Count);

        var trimmedSearch = search?.Trim();

        foreach (var item in mediaItems)
        {
            if (!string.IsNullOrEmpty(trimmedSearch) &&
                !item.Name.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var (libId, libName) = ResolveLibraryFolder(item);

            if (item is Series series)
            {
                episodesBySeriesId.TryGetValue(series.Id, out var allEpisodes);
                allEpisodes ??= [];

                var regularEpisodes = allEpisodes.Where(e => GetSeasonNumber(e) != 0).ToList();
                var specialEpisodes = allEpisodes.Where(e => GetSeasonNumber(e) == 0).ToList();
                var countedEpisodes = SelectCountedEpisodes(allEpisodes, regularEpisodes, useSpecials);
                var totalSeasons = allEpisodes
                    .Select(GetSeasonNumber)
                    .Where(s => useSpecials || s != 0)
                    .Distinct()
                    .Count();

                var chips = new List<UserMediaChipDto>(users.Count);
                DateTime? latestWatched = null;

                foreach (var user in users)
                {
                    var hasAccess = _accessChecker.HasAccess(series, user);
                    var eval = EvaluateSeriesForUser(user, allEpisodes, countedEpisodes);

                    if (eval.LastPlayedDate.HasValue &&
                        (!latestWatched.HasValue || eval.LastPlayedDate.Value > latestWatched.Value))
                    {
                        latestWatched = eval.LastPlayedDate.Value;
                    }

                    if (hasAccess || !useAccessFilter)
                    {
                        var counter = userCounters[user.Id];
                        counter.TotalEpisodesWatched += eval.WatchedAllEpisodes;
                        if (eval.Status == "completed")
                        {
                            counter.ShowsCompleted++;
                        }
                        else if (eval.Status == "in_progress")
                        {
                            counter.ShowsInProgress++;
                        }
                    }

                    chips.Add(new UserMediaChipDto
                    {
                        UserId = user.Id,
                        UserName = user.Username,
                        HasLibraryAccess = hasAccess,
                        Status = eval.Status,
                        WatchedEpisodes = eval.WatchedCounted,
                        TotalEpisodes = countedEpisodes.Count,
                        ProgressPercent = eval.ProgressPercent,
                        PlayCount = eval.Status == "completed" ? 1 : 0,
                        LastPlayedDate = eval.LastPlayedDate
                    });
                }

                var eligible = useAccessFilter ? chips.Where(c => c.HasLibraryAccess).ToList() : chips;
                var completedCount = eligible.Count(c => c.Status == "completed");
                var inProgressCount = eligible.Count(c => c.Status == "in_progress");
                var unwatchedCount = eligible.Count(c => c.Status == "unwatched");

                overviewItems.Add(new MediaOverviewItemDto
                {
                    Id = series.Id,
                    Name = series.Name,
                    Type = "Series",
                    ProductionYear = series.ProductionYear,
                    LibraryId = libId,
                    LibraryName = libName,
                    TotalSeasons = totalSeasons,
                    RegularEpisodes = regularEpisodes.Count,
                    SpecialEpisodes = specialEpisodes.Count,
                    CountedEpisodes = countedEpisodes.Count,
                    HasPrimaryImage = SafeHasImage(series, ImageType.Primary),
                    EligibleUserCount = eligible.Count,
                    CompletedUserCount = completedCount,
                    InProgressUserCount = inProgressCount,
                    UnwatchedUserCount = unwatchedCount,
                    EveryoneFinished = eligible.Count > 0 && completedCount == eligible.Count,
                    LastWatchedDate = latestWatched,
                    UserStatuses = chips
                });
            }
            else if (item is Movie movie)
            {
                var chips = new List<UserMediaChipDto>(users.Count);
                DateTime? latestWatched = null;

                foreach (var user in users)
                {
                    var hasAccess = _accessChecker.HasAccess(movie, user);
                    var eval = EvaluateVideoForUser(user, movie);

                    if (eval.LastPlayedDate.HasValue &&
                        (!latestWatched.HasValue || eval.LastPlayedDate.Value > latestWatched.Value))
                    {
                        latestWatched = eval.LastPlayedDate.Value;
                    }

                    if (hasAccess || !useAccessFilter)
                    {
                        var counter = userCounters[user.Id];
                        if (eval.Status == "completed")
                        {
                            counter.MoviesWatched++;
                        }
                        else if (eval.Status == "in_progress")
                        {
                            counter.MoviesInProgress++;
                        }
                    }

                    chips.Add(new UserMediaChipDto
                    {
                        UserId = user.Id,
                        UserName = user.Username,
                        HasLibraryAccess = hasAccess,
                        Status = eval.Status,
                        WatchedEpisodes = eval.Status == "completed" ? 1 : 0,
                        TotalEpisodes = 1,
                        ProgressPercent = eval.ProgressPercent,
                        PlayCount = eval.PlayCount,
                        LastPlayedDate = eval.LastPlayedDate
                    });
                }

                var eligible = useAccessFilter ? chips.Where(c => c.HasLibraryAccess).ToList() : chips;
                var completedCount = eligible.Count(c => c.Status == "completed");
                var inProgressCount = eligible.Count(c => c.Status == "in_progress");
                var unwatchedCount = eligible.Count(c => c.Status == "unwatched");

                overviewItems.Add(new MediaOverviewItemDto
                {
                    Id = movie.Id,
                    Name = movie.Name,
                    Type = "Movie",
                    ProductionYear = movie.ProductionYear,
                    LibraryId = libId,
                    LibraryName = libName,
                    TotalSeasons = 0,
                    RegularEpisodes = 1,
                    SpecialEpisodes = 0,
                    CountedEpisodes = 1,
                    RunTimeTicks = movie.RunTimeTicks,
                    HasPrimaryImage = SafeHasImage(movie, ImageType.Primary),
                    EligibleUserCount = eligible.Count,
                    CompletedUserCount = completedCount,
                    InProgressUserCount = inProgressCount,
                    UnwatchedUserCount = unwatchedCount,
                    EveryoneFinished = eligible.Count > 0 && completedCount == eligible.Count,
                    LastWatchedDate = latestWatched,
                    UserStatuses = chips
                });
            }
        }

        var userSummaries = users.Select(u =>
        {
            var c = userCounters[u.Id];
            return new UserSummaryDto
            {
                Id = u.Id,
                Name = u.Username,
                IsAdmin = u.HasPermission(PermissionKind.IsAdministrator),
                IsDisabled = u.HasPermission(PermissionKind.IsDisabled),
                HasPrimaryImage = u.ProfileImage != null,
                ShowsCompleted = c.ShowsCompleted,
                ShowsInProgress = c.ShowsInProgress,
                MoviesWatched = c.MoviesWatched,
                MoviesInProgress = c.MoviesInProgress,
                TotalEpisodesWatched = c.TotalEpisodesWatched,
                LastActivityDate = u.LastActivityDate
            };
        }).ToList();

        overviewItems.Sort((a, b) =>
        {
            var dateCmp = Nullable.Compare(b.LastWatchedDate, a.LastWatchedDate);
            return dateCmp != 0 ? dateCmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        return new OverviewResponseDto
        {
            GeneratedAtUtc = DateTime.UtcNow,
            IncludeSpecials = useSpecials,
            OnlyUsersWithLibraryAccess = useAccessFilter,
            Libraries = libraries,
            Users = userSummaries,
            Items = overviewItems
        };
    }

    /// <inheritdoc />
    public ItemBreakdownResult GetItemBreakdown(
        Guid itemId,
        bool? includeSpecials = null,
        bool? onlyUsersWithAccess = null,
        bool? includeDisabledUsers = null)
    {
        var requested = _libraryManager.GetItemById(itemId);
        if (requested is null)
        {
            return ItemBreakdownResult.Missing();
        }

        var cfg = Config;
        var useSpecials = includeSpecials ?? cfg.IncludeSpecialsByDefault;
        var useAccessFilter = onlyUsersWithAccess ?? cfg.OnlyUsersWithLibraryAccess;
        var useDisabled = includeDisabledUsers ?? cfg.IncludeDisabledUsers;

        var users = GetActiveUsers(useDisabled);

        int? focusedSeasonNumber = null;
        Guid? focusedEpisodeId = null;
        string requestedType = requested.GetType().Name;
        BaseItem target = requested;

        if (requested is Episode episode)
        {
            focusedSeasonNumber = GetSeasonNumber(episode);
            focusedEpisodeId = episode.Id;
            var parentSeries = ResolveSeries(episode.SeriesId, () => episode.Series);
            if (parentSeries is not null)
            {
                target = parentSeries;
            }
        }
        else if (requested is Season season)
        {
            focusedSeasonNumber = season.IndexNumber;
            var parentSeries = ResolveSeries(season.SeriesId, () => season.Series);
            if (parentSeries is not null)
            {
                target = parentSeries;
            }
        }

        if (target is Series series)
        {
            return ItemBreakdownResult.Ok(BuildSeriesBreakdown(
                series,
                requested.Id,
                requestedType,
                focusedSeasonNumber,
                focusedEpisodeId,
                users,
                useSpecials,
                useAccessFilter));
        }

        if (target is Movie movie)
        {
            return ItemBreakdownResult.Ok(BuildVideoBreakdown(
                movie,
                "Movie",
                requested.Id,
                requestedType,
                users,
                useSpecials,
                useAccessFilter));
        }

        if (target is Video video)
        {
            return ItemBreakdownResult.Ok(BuildVideoBreakdown(
                video,
                video.GetType().Name,
                requested.Id,
                requestedType,
                users,
                useSpecials,
                useAccessFilter));
        }

        return ItemBreakdownResult.Unsupported(
            $"Watch Breakdown supports movies, TV shows, seasons, and episodes. \"{requested.Name}\" is a {requestedType}.");
    }

    /// <inheritdoc />
    public UserDetailResponseDto? GetUserDetail(
        Guid userId,
        bool? includeSpecials = null,
        bool? onlyUsersWithAccess = null)
    {
        var user = _userManager.GetUserById(userId);
        if (user is null)
        {
            return null;
        }

        var cfg = Config;
        var useSpecials = includeSpecials ?? cfg.IncludeSpecialsByDefault;
        var useAccessFilter = onlyUsersWithAccess ?? cfg.OnlyUsersWithLibraryAccess;

        var seriesItems = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Series],
            IsVirtualItem = false,
            Recursive = true,
            DtoOptions = new DtoOptions { EnableImages = true, EnableUserData = true }
        }).OfType<Series>().ToList();

        var movieItems = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie],
            IsVirtualItem = false,
            Recursive = true,
            DtoOptions = new DtoOptions { EnableImages = true, EnableUserData = true }
        }).OfType<Movie>().ToList();

        var episodesBySeries = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            DtoOptions = new DtoOptions { EnableImages = false, EnableUserData = true }
        })
        .OfType<Episode>()
        .Where(e => e.SeriesId != Guid.Empty)
        .GroupBy(e => e.SeriesId)
        .ToDictionary(g => g.Key, g => g.ToList());

        var showsCompleted = new List<UserShowProgressDto>();
        var showsInProgress = new List<UserShowProgressDto>();
        var moviesWatched = new List<UserMovieProgressDto>();
        var moviesInProgress = new List<UserMovieProgressDto>();
        var totalEpisodesWatched = 0;

        foreach (var series in seriesItems)
        {
            if (useAccessFilter && !_accessChecker.HasAccess(series, user))
            {
                continue;
            }

            episodesBySeries.TryGetValue(series.Id, out var allEpisodes);
            allEpisodes ??= [];
            var regularEpisodes = allEpisodes.Where(e => GetSeasonNumber(e) != 0).ToList();
            var countedEpisodes = SelectCountedEpisodes(allEpisodes, regularEpisodes, useSpecials);
            var orderedCounted = OrderEpisodes(countedEpisodes);

            var eval = EvaluateSeriesForUser(user, allEpisodes, orderedCounted);
            totalEpisodesWatched += eval.WatchedAllEpisodes;

            if (eval.Status == "unwatched")
            {
                continue;
            }

            var dto = new UserShowProgressDto
            {
                Id = series.Id,
                Name = series.Name,
                ProductionYear = series.ProductionYear,
                HasPrimaryImage = SafeHasImage(series, ImageType.Primary),
                WatchedEpisodes = eval.WatchedCounted,
                TotalEpisodes = orderedCounted.Count,
                ProgressPercent = eval.ProgressPercent,
                LastPlayedDate = eval.LastPlayedDate,
                LastWatchedEpisodeCode = eval.LastWatchedEpisodeCode,
                NextUnwatchedEpisodeCode = eval.NextUnwatchedEpisodeCode,
                NextUnwatchedEpisodeName = eval.NextUnwatchedEpisodeName
            };

            if (eval.Status == "completed")
            {
                showsCompleted.Add(dto);
            }
            else
            {
                showsInProgress.Add(dto);
            }
        }

        foreach (var movie in movieItems)
        {
            if (useAccessFilter && !_accessChecker.HasAccess(movie, user))
            {
                continue;
            }

            var eval = EvaluateVideoForUser(user, movie);
            if (eval.Status == "unwatched")
            {
                continue;
            }

            var dto = new UserMovieProgressDto
            {
                Id = movie.Id,
                Name = movie.Name,
                ProductionYear = movie.ProductionYear,
                HasPrimaryImage = SafeHasImage(movie, ImageType.Primary),
                RunTimeTicks = movie.RunTimeTicks,
                ProgressPercent = eval.ProgressPercent,
                RemainingTicks = eval.RemainingTicks,
                PlayCount = eval.PlayCount,
                LastPlayedDate = eval.LastPlayedDate
            };

            if (eval.Status == "completed")
            {
                moviesWatched.Add(dto);
            }
            else
            {
                moviesInProgress.Add(dto);
            }
        }

        showsInProgress.Sort((a, b) => Nullable.Compare(b.LastPlayedDate, a.LastPlayedDate));
        showsCompleted.Sort((a, b) => Nullable.Compare(b.LastPlayedDate, a.LastPlayedDate));
        moviesInProgress.Sort((a, b) => Nullable.Compare(b.LastPlayedDate, a.LastPlayedDate));
        moviesWatched.Sort((a, b) => Nullable.Compare(b.LastPlayedDate, a.LastPlayedDate));

        return new UserDetailResponseDto
        {
            User = new UserSummaryDto
            {
                Id = user.Id,
                Name = user.Username,
                IsAdmin = user.HasPermission(PermissionKind.IsAdministrator),
                IsDisabled = user.HasPermission(PermissionKind.IsDisabled),
                HasPrimaryImage = user.ProfileImage != null,
                ShowsCompleted = showsCompleted.Count,
                ShowsInProgress = showsInProgress.Count,
                MoviesWatched = moviesWatched.Count,
                MoviesInProgress = moviesInProgress.Count,
                TotalEpisodesWatched = totalEpisodesWatched,
                LastActivityDate = user.LastActivityDate
            },
            IncludeSpecials = useSpecials,
            ShowsInProgress = showsInProgress,
            ShowsCompleted = showsCompleted,
            MoviesInProgress = moviesInProgress,
            MoviesWatched = moviesWatched
        };
    }

    private ItemBreakdownDto BuildSeriesBreakdown(
        Series series,
        Guid requestedItemId,
        string requestedItemType,
        int? focusedSeasonNumber,
        Guid? focusedEpisodeId,
        List<User> users,
        bool includeSpecials,
        bool onlyUsersWithAccess)
    {
        var seasonItems = _libraryManager.GetItemList(new InternalItemsQuery
        {
            AncestorIds = [series.Id],
            IncludeItemTypes = [BaseItemKind.Season],
            IsVirtualItem = false,
            Recursive = true
        }).OfType<Season>().ToList();

        var seasonLookup = seasonItems
            .GroupBy(s => s.IndexNumber ?? 1)
            .ToDictionary(g => g.Key, g => g.First());

        var allEpisodes = _libraryManager.GetItemList(new InternalItemsQuery
        {
            AncestorIds = [series.Id],
            IncludeItemTypes = [BaseItemKind.Episode],
            IsVirtualItem = false,
            Recursive = true,
            DtoOptions = new DtoOptions { EnableImages = false, EnableUserData = true }
        }).OfType<Episode>().ToList();

        var groupedBySeason = allEpisodes
            .GroupBy(GetSeasonNumber)
            .OrderBy(g => g.Key == 0 ? int.MaxValue : g.Key)
            .ToList();

        var seasonMetas = new List<SeasonMetaDto>(groupedBySeason.Count);
        var orderedRegularEpisodes = new List<Episode>();
        var orderedSpecialEpisodes = new List<Episode>();

        foreach (var group in groupedBySeason)
        {
            var seasonNum = group.Key;
            var isSpecial = seasonNum == 0;
            var episodes = OrderEpisodes(group);

            if (isSpecial)
            {
                orderedSpecialEpisodes.AddRange(episodes);
            }
            else
            {
                orderedRegularEpisodes.AddRange(episodes);
            }

            seasonLookup.TryGetValue(seasonNum, out var seasonEntity);
            var seasonName = !string.IsNullOrWhiteSpace(seasonEntity?.Name)
                ? seasonEntity.Name
                : (isSpecial ? "Specials" : $"Season {seasonNum}");

            seasonMetas.Add(new SeasonMetaDto
            {
                Id = seasonEntity?.Id,
                SeasonNumber = seasonNum,
                Name = seasonName,
                IsSpecial = isSpecial,
                EpisodeCount = episodes.Count,
                Episodes = episodes.Select(ep => new EpisodeMetaDto
                {
                    Id = ep.Id,
                    SeasonNumber = seasonNum,
                    EpisodeNumber = ep.IndexNumber,
                    EpisodeNumberEnd = ep.IndexNumberEnd,
                    EpisodeCode = FormatEpisodeCode(seasonNum, ep.IndexNumber, ep.IndexNumberEnd),
                    Name = ep.Name,
                    RunTimeTicks = ep.RunTimeTicks,
                    PremiereDate = ep.PremiereDate
                }).ToList()
            });
        }

        var countedEpisodes = SelectCountedEpisodes(
            orderedRegularEpisodes.Concat(orderedSpecialEpisodes).ToList(),
            orderedRegularEpisodes,
            includeSpecials);
        var countedIds = countedEpisodes.Select(e => e.Id).ToHashSet();

        var userBreakdowns = new List<UserItemBreakdownDto>(users.Count);

        foreach (var user in users)
        {
            var hasAccess = _accessChecker.HasAccess(series, user);
            var seriesUd = _userDataManager.GetUserData(user, series);

            var userSeasons = new List<UserSeasonBreakdownDto>(seasonMetas.Count);
            var watchedCounted = 0;
            var watchedSpecials = 0;
            var hasInProgressCounted = false;
            double partialFractionSum = 0;
            DateTime? lastPlayed = seriesUd?.LastPlayedDate;

            Episode? lastWatchedEpByDate = null;
            DateTime? lastWatchedEpDate = null;
            Episode? lastWatchedEpByOrder = null;
            Episode? nextUnwatchedEp = null;

            foreach (var group in groupedBySeason)
            {
                var seasonNum = group.Key;
                var isSpecial = seasonNum == 0;
                var episodes = OrderEpisodes(group);
                seasonLookup.TryGetValue(seasonNum, out var seasonEntity);
                var seasonName = !string.IsNullOrWhiteSpace(seasonEntity?.Name)
                    ? seasonEntity.Name
                    : (isSpecial ? "Specials" : $"Season {seasonNum}");

                var epDtos = new List<UserEpisodeBreakdownDto>(episodes.Count);
                var seasonWatched = 0;
                double seasonPartialSum = 0;

                foreach (var ep in episodes)
                {
                    var ud = _userDataManager.GetUserData(user, ep);
                    var played = ud?.Played ?? false;
                    var posTicks = ud?.PlaybackPositionTicks ?? 0;
                    var runtimeTicks = ep.RunTimeTicks ?? 0;
                    var inProgress = !played && posTicks > 0;
                    var epProgress = ComputeSingleItemProgress(played, posTicks, runtimeTicks);
                    var epLastPlayed = ud?.LastPlayedDate;

                    if (epLastPlayed.HasValue && (!lastPlayed.HasValue || epLastPlayed.Value > lastPlayed.Value))
                    {
                        lastPlayed = epLastPlayed.Value;
                    }

                    if (played)
                    {
                        seasonWatched++;
                        if (isSpecial)
                        {
                            watchedSpecials++;
                        }
                    }
                    else if (inProgress)
                    {
                        seasonPartialSum += epProgress / 100.0;
                    }

                    if (countedIds.Contains(ep.Id))
                    {
                        if (played)
                        {
                            watchedCounted++;
                            lastWatchedEpByOrder = ep;
                        }
                        else
                        {
                            if (inProgress)
                            {
                                hasInProgressCounted = true;
                                partialFractionSum += epProgress / 100.0;
                            }

                            nextUnwatchedEp ??= ep;
                        }

                        if ((played || inProgress) && epLastPlayed.HasValue &&
                            (!lastWatchedEpDate.HasValue || epLastPlayed.Value > lastWatchedEpDate.Value))
                        {
                            lastWatchedEpDate = epLastPlayed.Value;
                            lastWatchedEpByDate = ep;
                        }
                    }

                    epDtos.Add(new UserEpisodeBreakdownDto
                    {
                        EpisodeId = ep.Id,
                        SeasonNumber = seasonNum,
                        EpisodeNumber = ep.IndexNumber,
                        EpisodeNumberEnd = ep.IndexNumberEnd,
                        EpisodeCode = FormatEpisodeCode(seasonNum, ep.IndexNumber, ep.IndexNumberEnd),
                        Name = ep.Name,
                        Played = played,
                        InProgress = inProgress,
                        ProgressPercent = epProgress,
                        PlaybackPositionTicks = posTicks,
                        RunTimeTicks = ep.RunTimeTicks,
                        PlayCount = ud?.PlayCount ?? (played ? 1 : 0),
                        LastPlayedDate = epLastPlayed
                    });
                }

                var seasonProgress = episodes.Count == 0
                    ? 0.0
                    : seasonWatched == episodes.Count
                        ? 100.0
                        : Math.Clamp(Math.Round(((seasonWatched + seasonPartialSum) / episodes.Count) * 100.0, 1), 0.0, 99.9);

                userSeasons.Add(new UserSeasonBreakdownDto
                {
                    SeasonId = seasonEntity?.Id,
                    SeasonNumber = seasonNum,
                    SeasonName = seasonName,
                    IsSpecial = isSpecial,
                    WatchedEpisodes = seasonWatched,
                    TotalEpisodes = episodes.Count,
                    ProgressPercent = seasonProgress,
                    IsCompleted = episodes.Count > 0 && seasonWatched == episodes.Count,
                    Episodes = epDtos
                });
            }

            var status = ComputeSeriesStatus(countedEpisodes.Count, watchedCounted, hasInProgressCounted);
            var totalProgress = ComputeSeriesProgress(countedEpisodes.Count, watchedCounted, partialFractionSum, status);
            var lastWatchedEp = lastWatchedEpByDate ?? lastWatchedEpByOrder;

            userBreakdowns.Add(new UserItemBreakdownDto
            {
                UserId = user.Id,
                UserName = user.Username,
                IsAdmin = user.HasPermission(PermissionKind.IsAdministrator),
                HasPrimaryImage = user.ProfileImage != null,
                HasLibraryAccess = hasAccess,
                Status = status,
                WatchedEpisodes = watchedCounted,
                TotalEpisodes = countedEpisodes.Count,
                WatchedSpecials = watchedSpecials,
                TotalSpecials = orderedSpecialEpisodes.Count,
                ProgressPercent = totalProgress,
                IsFavorite = seriesUd?.IsFavorite ?? false,
                LastPlayedDate = lastPlayed,
                LastWatchedEpisodeCode = lastWatchedEp is null
                    ? null
                    : FormatEpisodeCode(GetSeasonNumber(lastWatchedEp), lastWatchedEp.IndexNumber, lastWatchedEp.IndexNumberEnd),
                LastWatchedEpisodeName = lastWatchedEp?.Name,
                NextUnwatchedEpisodeCode = nextUnwatchedEp is null
                    ? null
                    : FormatEpisodeCode(GetSeasonNumber(nextUnwatchedEp), nextUnwatchedEp.IndexNumber, nextUnwatchedEp.IndexNumberEnd),
                NextUnwatchedEpisodeName = nextUnwatchedEp?.Name,
                Seasons = userSeasons
            });
        }

        SortUserBreakdowns(userBreakdowns);

        var eligible = onlyUsersWithAccess
            ? userBreakdowns.Where(u => u.HasLibraryAccess).ToList()
            : userBreakdowns;

        var completedCount = eligible.Count(u => u.Status == "completed");
        var inProgressCount = eligible.Count(u => u.Status == "in_progress");
        var unwatchedCount = eligible.Count(u => u.Status == "unwatched");

        return new ItemBreakdownDto
        {
            Id = series.Id,
            RequestedItemId = requestedItemId,
            RequestedItemType = requestedItemType,
            FocusedSeasonNumber = focusedSeasonNumber,
            FocusedEpisodeId = focusedEpisodeId,
            Name = series.Name,
            Overview = series.Overview,
            Type = "Series",
            ProductionYear = series.ProductionYear,
            SeriesStatus = series.Status?.ToString(),
            HasPrimaryImage = SafeHasImage(series, ImageType.Primary),
            HasBackdropImage = SafeHasImage(series, ImageType.Backdrop),
            TotalSeasons = seasonMetas.Count(s => includeSpecials || !s.IsSpecial),
            TotalRegularEpisodes = orderedRegularEpisodes.Count,
            TotalSpecialEpisodes = orderedSpecialEpisodes.Count,
            CountedEpisodes = countedEpisodes.Count,
            EligibleUserCount = eligible.Count,
            CompletedUserCount = completedCount,
            InProgressUserCount = inProgressCount,
            UnwatchedUserCount = unwatchedCount,
            EveryoneFinished = eligible.Count > 0 && completedCount == eligible.Count,
            IncludeSpecials = includeSpecials,
            OnlyUsersWithLibraryAccess = onlyUsersWithAccess,
            Seasons = seasonMetas,
            Users = userBreakdowns
        };
    }

    private ItemBreakdownDto BuildVideoBreakdown(
        Video video,
        string displayType,
        Guid requestedItemId,
        string requestedItemType,
        List<User> users,
        bool includeSpecials,
        bool onlyUsersWithAccess)
    {
        var userBreakdowns = new List<UserItemBreakdownDto>(users.Count);

        foreach (var user in users)
        {
            var hasAccess = _accessChecker.HasAccess(video, user);
            var eval = EvaluateVideoForUser(user, video);

            userBreakdowns.Add(new UserItemBreakdownDto
            {
                UserId = user.Id,
                UserName = user.Username,
                IsAdmin = user.HasPermission(PermissionKind.IsAdministrator),
                HasPrimaryImage = user.ProfileImage != null,
                HasLibraryAccess = hasAccess,
                Status = eval.Status,
                WatchedEpisodes = eval.Status == "completed" ? 1 : 0,
                TotalEpisodes = 1,
                ProgressPercent = eval.ProgressPercent,
                PlaybackPositionTicks = eval.PlaybackPositionTicks,
                RemainingTicks = eval.RemainingTicks,
                PlayCount = eval.PlayCount,
                IsFavorite = eval.IsFavorite,
                LastPlayedDate = eval.LastPlayedDate
            });
        }

        SortUserBreakdowns(userBreakdowns);

        var eligible = onlyUsersWithAccess
            ? userBreakdowns.Where(u => u.HasLibraryAccess).ToList()
            : userBreakdowns;

        var completedCount = eligible.Count(u => u.Status == "completed");
        var inProgressCount = eligible.Count(u => u.Status == "in_progress");
        var unwatchedCount = eligible.Count(u => u.Status == "unwatched");

        return new ItemBreakdownDto
        {
            Id = video.Id,
            RequestedItemId = requestedItemId,
            RequestedItemType = requestedItemType,
            Name = video.Name,
            Overview = video.Overview,
            Type = displayType,
            ProductionYear = video.ProductionYear,
            RunTimeTicks = video.RunTimeTicks,
            HasPrimaryImage = SafeHasImage(video, ImageType.Primary),
            HasBackdropImage = SafeHasImage(video, ImageType.Backdrop),
            TotalSeasons = 0,
            TotalRegularEpisodes = 1,
            TotalSpecialEpisodes = 0,
            CountedEpisodes = 1,
            EligibleUserCount = eligible.Count,
            CompletedUserCount = completedCount,
            InProgressUserCount = inProgressCount,
            UnwatchedUserCount = unwatchedCount,
            EveryoneFinished = eligible.Count > 0 && completedCount == eligible.Count,
            IncludeSpecials = includeSpecials,
            OnlyUsersWithLibraryAccess = onlyUsersWithAccess,
            Users = userBreakdowns
        };
    }

    private SeriesEvalResult EvaluateSeriesForUser(User user, List<Episode> allEpisodes, List<Episode> countedEpisodes)
    {
        var watchedAll = 0;
        var watchedCounted = 0;
        var hasInProgressCounted = false;
        double partialFractionSum = 0;
        DateTime? lastPlayed = null;

        Episode? lastWatchedByDate = null;
        DateTime? lastWatchedDate = null;
        Episode? lastWatchedByOrder = null;
        Episode? nextUnwatched = null;

        var countedIds = countedEpisodes.Select(e => e.Id).ToHashSet();

        foreach (var ep in OrderEpisodes(allEpisodes))
        {
            var ud = _userDataManager.GetUserData(user, ep);
            var played = ud?.Played ?? false;
            var posTicks = ud?.PlaybackPositionTicks ?? 0;
            var runtimeTicks = ep.RunTimeTicks ?? 0;
            var inProgress = !played && posTicks > 0;
            var epLastPlayed = ud?.LastPlayedDate;

            if (played)
            {
                watchedAll++;
            }

            if (epLastPlayed.HasValue && (!lastPlayed.HasValue || epLastPlayed.Value > lastPlayed.Value))
            {
                lastPlayed = epLastPlayed.Value;
            }

            if (!countedIds.Contains(ep.Id))
            {
                continue;
            }

            if (played)
            {
                watchedCounted++;
                lastWatchedByOrder = ep;
            }
            else
            {
                if (inProgress)
                {
                    hasInProgressCounted = true;
                    partialFractionSum += ComputeSingleItemProgress(false, posTicks, runtimeTicks) / 100.0;
                }

                nextUnwatched ??= ep;
            }

            if ((played || inProgress) && epLastPlayed.HasValue &&
                (!lastWatchedDate.HasValue || epLastPlayed.Value > lastWatchedDate.Value))
            {
                lastWatchedDate = epLastPlayed.Value;
                lastWatchedByDate = ep;
            }
        }

        var status = ComputeSeriesStatus(countedEpisodes.Count, watchedCounted, hasInProgressCounted);
        var progress = ComputeSeriesProgress(countedEpisodes.Count, watchedCounted, partialFractionSum, status);
        var lastEp = lastWatchedByDate ?? lastWatchedByOrder;

        return new SeriesEvalResult
        {
            Status = status,
            WatchedCounted = watchedCounted,
            WatchedAllEpisodes = watchedAll,
            ProgressPercent = progress,
            LastPlayedDate = lastPlayed,
            LastWatchedEpisodeCode = lastEp is null
                ? null
                : FormatEpisodeCode(GetSeasonNumber(lastEp), lastEp.IndexNumber, lastEp.IndexNumberEnd),
            NextUnwatchedEpisodeCode = nextUnwatched is null
                ? null
                : FormatEpisodeCode(GetSeasonNumber(nextUnwatched), nextUnwatched.IndexNumber, nextUnwatched.IndexNumberEnd),
            NextUnwatchedEpisodeName = nextUnwatched?.Name
        };
    }

    private VideoEvalResult EvaluateVideoForUser(User user, Video video)
    {
        var ud = _userDataManager.GetUserData(user, video);
        var played = ud?.Played ?? false;
        var posTicks = ud?.PlaybackPositionTicks ?? 0;
        var runtimeTicks = video.RunTimeTicks ?? 0;
        var inProgress = !played && posTicks > 0;

        var status = played ? "completed" : (inProgress ? "in_progress" : "unwatched");
        var progress = ComputeSingleItemProgress(played, posTicks, runtimeTicks);
        var remainingTicks = inProgress && runtimeTicks > posTicks ? runtimeTicks - posTicks : 0;

        return new VideoEvalResult
        {
            Status = status,
            ProgressPercent = progress,
            PlaybackPositionTicks = posTicks,
            RemainingTicks = remainingTicks,
            PlayCount = ud?.PlayCount ?? (played ? 1 : 0),
            IsFavorite = ud?.IsFavorite ?? false,
            LastPlayedDate = ud?.LastPlayedDate
        };
    }

    private List<User> GetActiveUsers(bool includeDisabled)
    {
        return _userManager.GetUsers()
            .Where(u => includeDisabled || !u.HasPermission(PermissionKind.IsDisabled))
            .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private Series? ResolveSeries(Guid seriesId, Func<Series?> fallbackSeries)
    {
        if (seriesId != Guid.Empty && _libraryManager.GetItemById(seriesId) is Series resolved)
        {
            return resolved;
        }

        try
        {
            return fallbackSeries();
        }
        catch
        {
            return null;
        }
    }

    private IReadOnlyList<LibraryFilterDto> BuildLibraryFilters()
    {
        try
        {
            var folders = _libraryManager.GetVirtualFolders();
            return folders
                .Where(f =>
                    !string.IsNullOrEmpty(f.ItemId) &&
                    Guid.TryParse(f.ItemId, out _) &&
                    (f.CollectionType is null ||
                     f.CollectionType == CollectionTypeOptions.movies ||
                     f.CollectionType == CollectionTypeOptions.tvshows ||
                     f.CollectionType == CollectionTypeOptions.homevideos))
                .Select(f => new LibraryFilterDto
                {
                    Id = Guid.Parse(f.ItemId),
                    Name = f.Name,
                    CollectionType = f.CollectionType?.ToString() ?? "mixed"
                })
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private (Guid? LibraryId, string LibraryName) ResolveLibraryFolder(BaseItem item)
    {
        try
        {
            var folders = _libraryManager.GetCollectionFolders(item);
            var folder = folders.FirstOrDefault();
            if (folder is not null)
            {
                return (folder.Id, folder.Name);
            }
        }
        catch
        {
            // Ignore in partial test contexts.
        }

        return (null, string.Empty);
    }

    private static BaseItemKind[] ResolveOverviewItemKinds(string? mediaType)
    {
        if (string.Equals(mediaType, "movie", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mediaType, "movies", StringComparison.OrdinalIgnoreCase))
        {
            return [BaseItemKind.Movie];
        }

        if (string.Equals(mediaType, "series", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mediaType, "show", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mediaType, "shows", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mediaType, "tv", StringComparison.OrdinalIgnoreCase))
        {
            return [BaseItemKind.Series];
        }

        return [BaseItemKind.Movie, BaseItemKind.Series];
    }

    private static List<Episode> SelectCountedEpisodes(
        List<Episode> allEpisodes,
        List<Episode> regularEpisodes,
        bool includeSpecials)
    {
        if (includeSpecials)
        {
            return allEpisodes;
        }

        return regularEpisodes.Count > 0 ? regularEpisodes : allEpisodes;
    }

    private static List<Episode> OrderEpisodes(IEnumerable<Episode> episodes)
    {
        return episodes
            .OrderBy(e =>
            {
                var season = GetSeasonNumber(e);
                return season == 0 ? int.MaxValue : season;
            })
            .ThenBy(e => e.IndexNumber ?? int.MaxValue)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int GetSeasonNumber(Episode episode) => episode.ParentIndexNumber ?? 1;

    private static string ComputeSeriesStatus(int totalCounted, int watchedCounted, bool hasInProgress)
    {
        if (totalCounted > 0 && watchedCounted >= totalCounted)
        {
            return "completed";
        }

        if (watchedCounted > 0 || hasInProgress)
        {
            return "in_progress";
        }

        return "unwatched";
    }

    private static double ComputeSeriesProgress(
        int totalCounted,
        int watchedCounted,
        double partialFractionSum,
        string status)
    {
        if (totalCounted <= 0)
        {
            return 0.0;
        }

        if (status == "completed")
        {
            return 100.0;
        }

        var raw = ((watchedCounted + partialFractionSum) / totalCounted) * 100.0;
        return Math.Clamp(Math.Round(raw, 1), 0.0, 99.9);
    }

    private static double ComputeSingleItemProgress(bool played, long playbackPositionTicks, long runtimeTicks)
    {
        if (played)
        {
            return 100.0;
        }

        if (playbackPositionTicks <= 0)
        {
            return 0.0;
        }

        if (runtimeTicks <= 0)
        {
            return 1.0;
        }

        return Math.Clamp(Math.Round((double)playbackPositionTicks / runtimeTicks * 100.0, 1), 1.0, 99.0);
    }

    private static void SortUserBreakdowns(List<UserItemBreakdownDto> list)
    {
        list.Sort((a, b) =>
        {
            var accessCmp = b.HasLibraryAccess.CompareTo(a.HasLibraryAccess);
            if (accessCmp != 0)
            {
                return accessCmp;
            }

            var statusCmp = StatusOrder(a.Status).CompareTo(StatusOrder(b.Status));
            if (statusCmp != 0)
            {
                return statusCmp;
            }

            var progressCmp = b.ProgressPercent.CompareTo(a.ProgressPercent);
            if (progressCmp != 0)
            {
                return progressCmp;
            }

            return string.Compare(a.UserName, b.UserName, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static int StatusOrder(string status) => status switch
    {
        "completed" => 0,
        "in_progress" => 1,
        _ => 2
    };

    private static bool SafeHasImage(BaseItem item, ImageType imageType)
    {
        try
        {
            return item.HasImage(imageType, 0);
        }
        catch
        {
            return false;
        }
    }

    internal static string FormatEpisodeCode(int seasonNumber, int? episodeNumber, int? episodeNumberEnd)
    {
        var seasonPart = $"S{seasonNumber:00}";
        if (!episodeNumber.HasValue)
        {
            return seasonPart;
        }

        if (episodeNumberEnd.HasValue && episodeNumberEnd.Value > episodeNumber.Value)
        {
            return $"{seasonPart}E{episodeNumber.Value:00}-E{episodeNumberEnd.Value:00}";
        }

        return $"{seasonPart}E{episodeNumber.Value:00}";
    }

    private sealed class UserRollupCounter
    {
        public int ShowsCompleted { get; set; }
        public int ShowsInProgress { get; set; }
        public int MoviesWatched { get; set; }
        public int MoviesInProgress { get; set; }
        public int TotalEpisodesWatched { get; set; }
    }

    private sealed class SeriesEvalResult
    {
        public string Status { get; init; } = "unwatched";
        public int WatchedCounted { get; init; }
        public int WatchedAllEpisodes { get; init; }
        public double ProgressPercent { get; init; }
        public DateTime? LastPlayedDate { get; init; }
        public string? LastWatchedEpisodeCode { get; init; }
        public string? NextUnwatchedEpisodeCode { get; init; }
        public string? NextUnwatchedEpisodeName { get; init; }
    }

    private sealed class VideoEvalResult
    {
        public string Status { get; init; } = "unwatched";
        public double ProgressPercent { get; init; }
        public long PlaybackPositionTicks { get; init; }
        public long RemainingTicks { get; init; }
        public int PlayCount { get; init; }
        public bool IsFavorite { get; init; }
        public DateTime? LastPlayedDate { get; init; }
    }
}
