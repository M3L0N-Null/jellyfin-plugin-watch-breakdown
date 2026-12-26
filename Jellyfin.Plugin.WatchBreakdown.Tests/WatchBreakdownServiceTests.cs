using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.WatchBreakdown.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.WatchBreakdown.Tests;

public class WatchBreakdownServiceTests
{
    private static User CreateUser(string username, bool isAdmin = false, bool isDisabled = false)
    {
        var user = new User(username, "default", "default")
        {
            Id = Guid.NewGuid()
        };
        user.SetPermission(PermissionKind.IsAdministrator, isAdmin);
        user.SetPermission(PermissionKind.IsDisabled, isDisabled);
        return user;
    }

    private static UserItemData MakeData(
        bool played = false,
        long playbackPositionTicks = 0,
        int playCount = 0,
        DateTime? lastPlayedDate = null,
        bool isFavorite = false) => new()
    {
        Key = Guid.NewGuid().ToString("N"),
        Played = played,
        PlaybackPositionTicks = playbackPositionTicks,
        PlayCount = playCount,
        LastPlayedDate = lastPlayedDate,
        IsFavorite = isFavorite
    };

    [Fact]
    public void GetItemBreakdown_Series_ExcludesSpecialsByDefaultAndComputesCompletionAccurately()
    {
        var alice = CreateUser("Alice", isAdmin: true);
        var bob = CreateUser("Bob");
        var carol = CreateUser("Carol");
        var kid = CreateUser("Kid");
        var disabled = CreateUser("OldAccount", isDisabled: true);

        var seriesId = Guid.NewGuid();
        var series = new Series { Id = seriesId, Name = "Severance", ProductionYear = 2022 };
        var season1 = new Season { Id = Guid.NewGuid(), Name = "Season 1", IndexNumber = 1, SeriesId = seriesId };
        var specials = new Season { Id = Guid.NewGuid(), Name = "Specials", IndexNumber = 0, SeriesId = seriesId };

        var s1e1 = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Good News About Hell",
            SeriesId = seriesId,
            ParentIndexNumber = 1,
            IndexNumber = 1,
            RunTimeTicks = TimeSpan.FromMinutes(50).Ticks
        };
        var s1e2 = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Half Loop",
            SeriesId = seriesId,
            ParentIndexNumber = 1,
            IndexNumber = 2,
            RunTimeTicks = TimeSpan.FromMinutes(50).Ticks
        };
        var s0e1 = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Behind the Scenes",
            SeriesId = seriesId,
            ParentIndexNumber = 0,
            IndexNumber = 1,
            RunTimeTicks = TimeSpan.FromMinutes(20).Ticks
        };

        var libraryMock = new Mock<ILibraryManager>();
        libraryMock.Setup(l => l.GetItemById(seriesId)).Returns(series);
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Season))))
            .Returns([season1, specials]);
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Episode))))
            .Returns([s1e1, s1e2, s0e1]);

        var userMgrMock = new Mock<IUserManager>();
        userMgrMock.Setup(m => m.GetUsers()).Returns([alice, bob, carol, kid, disabled]);

        var userDataMock = new Mock<IUserDataManager>();
        // Alice watched both regular episodes (not the special)
        userDataMock.Setup(d => d.GetUserData(alice, s1e1)).Returns(MakeData(played: true, playCount: 1, lastPlayedDate: new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc)));
        userDataMock.Setup(d => d.GetUserData(alice, s1e2)).Returns(MakeData(played: true, playCount: 1, lastPlayedDate: new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc)));
        userDataMock.Setup(d => d.GetUserData(alice, s0e1)).Returns(MakeData(played: false));

        // Bob is halfway through S01E01 (0 completed episodes, but in progress!)
        userDataMock.Setup(d => d.GetUserData(bob, s1e1)).Returns(MakeData(
            played: false,
            playbackPositionTicks: TimeSpan.FromMinutes(25).Ticks,
            lastPlayedDate: new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc)));
        userDataMock.Setup(d => d.GetUserData(bob, s1e2)).Returns(MakeData(played: false));
        userDataMock.Setup(d => d.GetUserData(bob, s0e1)).Returns(MakeData(played: false));

        // Carol hasn't watched anything
        userDataMock.Setup(d => d.GetUserData(carol, It.IsAny<BaseItem>())).Returns(MakeData(played: false));
        userDataMock.Setup(d => d.GetUserData(kid, It.IsAny<BaseItem>())).Returns(MakeData(played: false));

        var accessMock = new Mock<IItemAccessChecker>();
        accessMock.Setup(a => a.HasAccess(It.IsAny<BaseItem>(), It.IsAny<User>()))
            .Returns((BaseItem _, User u) => u.Id != kid.Id);

        var service = new WatchBreakdownService(libraryMock.Object, userMgrMock.Object, userDataMock.Object, accessMock.Object);

        // Default: includeSpecials = false, onlyUsersWithAccess = true
        var result = service.GetItemBreakdown(seriesId, includeSpecials: false, onlyUsersWithAccess: true);
        Assert.NotNull(result.Breakdown);
        var dto = result.Breakdown!;

        Assert.Equal("Series", dto.Type);
        Assert.Equal(2, dto.TotalRegularEpisodes);
        Assert.Equal(1, dto.TotalSpecialEpisodes);
        Assert.Equal(2, dto.CountedEpisodes);

        // Disabled user excluded, Kid excluded from eligible counts because no library access
        Assert.Equal(3, dto.EligibleUserCount);
        Assert.Equal(1, dto.CompletedUserCount);
        Assert.Equal(1, dto.InProgressUserCount);
        Assert.Equal(1, dto.UnwatchedUserCount);
        Assert.False(dto.EveryoneFinished);

        var aliceDto = dto.Users.Single(u => u.UserName == "Alice");
        Assert.Equal("completed", aliceDto.Status);
        Assert.Equal(100.0, aliceDto.ProgressPercent);
        Assert.Equal(2, aliceDto.WatchedEpisodes);
        Assert.Equal("S01E02", aliceDto.LastWatchedEpisodeCode);
        Assert.Null(aliceDto.NextUnwatchedEpisodeCode);

        var bobDto = dto.Users.Single(u => u.UserName == "Bob");
        Assert.Equal("in_progress", bobDto.Status);
        Assert.Equal(0, bobDto.WatchedEpisodes);
        Assert.Equal(25.0, bobDto.ProgressPercent); // 50% of 1 of 2 episodes = 25%
        Assert.Equal("S01E01", bobDto.NextUnwatchedEpisodeCode);

        var carolDto = dto.Users.Single(u => u.UserName == "Carol");
        Assert.Equal("unwatched", carolDto.Status);
        Assert.Equal(0.0, carolDto.ProgressPercent);

        // Now with includeSpecials = true: Alice is no longer completed because S00E01 is unwatched!
        var withSpecials = service.GetItemBreakdown(seriesId, includeSpecials: true, onlyUsersWithAccess: true);
        var aliceWithSpecials = withSpecials.Breakdown!.Users.Single(u => u.UserName == "Alice");
        Assert.Equal(3, withSpecials.Breakdown.CountedEpisodes);
        Assert.Equal("in_progress", aliceWithSpecials.Status);
        Assert.Equal(2, aliceWithSpecials.WatchedEpisodes);
    }

    [Fact]
    public void GetItemBreakdown_EpisodeId_ResolvesParentSeriesWithFocusMetadata()
    {
        var alice = CreateUser("Alice");
        var seriesId = Guid.NewGuid();
        var epId = Guid.NewGuid();
        var series = new Series { Id = seriesId, Name = "Andor" };
        var ep = new Episode { Id = epId, Name = "One Way Out", SeriesId = seriesId, ParentIndexNumber = 1, IndexNumber = 10 };

        var libraryMock = new Mock<ILibraryManager>();
        libraryMock.Setup(l => l.GetItemById(epId)).Returns(ep);
        libraryMock.Setup(l => l.GetItemById(seriesId)).Returns(series);
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Season))))
            .Returns([]);
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Episode))))
            .Returns([ep]);

        var userMgrMock = new Mock<IUserManager>();
        userMgrMock.Setup(m => m.GetUsers()).Returns([alice]);

        var userDataMock = new Mock<IUserDataManager>();
        userDataMock.Setup(d => d.GetUserData(alice, ep)).Returns(MakeData(played: true));

        var accessMock = new Mock<IItemAccessChecker>();
        accessMock.Setup(a => a.HasAccess(It.IsAny<BaseItem>(), It.IsAny<User>())).Returns(true);

        var service = new WatchBreakdownService(libraryMock.Object, userMgrMock.Object, userDataMock.Object, accessMock.Object);
        var result = service.GetItemBreakdown(epId);

        Assert.NotNull(result.Breakdown);
        Assert.Equal(seriesId, result.Breakdown!.Id);
        Assert.Equal(epId, result.Breakdown.RequestedItemId);
        Assert.Equal("Episode", result.Breakdown.RequestedItemType);
        Assert.Equal(1, result.Breakdown.FocusedSeasonNumber);
        Assert.Equal(epId, result.Breakdown.FocusedEpisodeId);
        Assert.True(result.Breakdown.EveryoneFinished);
    }

    [Fact]
    public void GetItemBreakdown_Movie_TracksWatchedInProgressAndRemainingTime()
    {
        var alice = CreateUser("Alice");
        var bob = CreateUser("Bob");

        var movieId = Guid.NewGuid();
        var movie = new Movie
        {
            Id = movieId,
            Name = "Dune: Part Two",
            ProductionYear = 2024,
            RunTimeTicks = TimeSpan.FromMinutes(166).Ticks
        };

        var libraryMock = new Mock<ILibraryManager>();
        libraryMock.Setup(l => l.GetItemById(movieId)).Returns(movie);

        var userMgrMock = new Mock<IUserManager>();
        userMgrMock.Setup(m => m.GetUsers()).Returns([alice, bob]);

        var userDataMock = new Mock<IUserDataManager>();
        userDataMock.Setup(d => d.GetUserData(alice, movie)).Returns(MakeData(played: true, playCount: 2));
        userDataMock.Setup(d => d.GetUserData(bob, movie)).Returns(MakeData(
            played: false,
            playbackPositionTicks: TimeSpan.FromMinutes(83).Ticks));

        var accessMock = new Mock<IItemAccessChecker>();
        accessMock.Setup(a => a.HasAccess(It.IsAny<BaseItem>(), It.IsAny<User>())).Returns(true);

        var service = new WatchBreakdownService(libraryMock.Object, userMgrMock.Object, userDataMock.Object, accessMock.Object);
        var result = service.GetItemBreakdown(movieId);

        Assert.NotNull(result.Breakdown);
        Assert.Equal("Movie", result.Breakdown!.Type);
        Assert.Equal(1, result.Breakdown.CompletedUserCount);
        Assert.Equal(1, result.Breakdown.InProgressUserCount);
        Assert.False(result.Breakdown.EveryoneFinished);

        var aliceDto = result.Breakdown.Users.Single(u => u.UserName == "Alice");
        Assert.Equal("completed", aliceDto.Status);
        Assert.Equal(2, aliceDto.PlayCount);

        var bobDto = result.Breakdown.Users.Single(u => u.UserName == "Bob");
        Assert.Equal("in_progress", bobDto.Status);
        Assert.Equal(50.0, bobDto.ProgressPercent);
        Assert.Equal(TimeSpan.FromMinutes(83).Ticks, bobDto.RemainingTicks);
    }

    [Fact]
    public void GetItemBreakdown_UnsupportedOrMissing_ReturnsClearResult()
    {
        var folderId = Guid.NewGuid();
        var missingId = Guid.NewGuid();

        var libraryMock = new Mock<ILibraryManager>();
        libraryMock.Setup(l => l.GetItemById(folderId)).Returns(new Folder { Id = folderId, Name = "My Folder" });
        libraryMock.Setup(l => l.GetItemById(missingId)).Returns((BaseItem?)null);

        var userMgrMock = new Mock<IUserManager>();
        userMgrMock.Setup(m => m.GetUsers()).Returns([]);

        var service = new WatchBreakdownService(
            libraryMock.Object,
            userMgrMock.Object,
            Mock.Of<IUserDataManager>(),
            Mock.Of<IItemAccessChecker>());

        var missing = service.GetItemBreakdown(missingId);
        Assert.True(missing.NotFound);

        var unsupported = service.GetItemBreakdown(folderId);
        Assert.False(unsupported.NotFound);
        Assert.NotNull(unsupported.UnsupportedMessage);
        Assert.Contains("My Folder", unsupported.UnsupportedMessage);
    }

    [Fact]
    public void GetOverview_ComputesRollupsAcrossMoviesAndSeries()
    {
        var alice = CreateUser("Alice");
        var bob = CreateUser("Bob");

        var movie = new Movie { Id = Guid.NewGuid(), Name = "Arrival", ProductionYear = 2016 };
        var series = new Series { Id = Guid.NewGuid(), Name = "Chernobyl", ProductionYear = 2019 };
        var ep1 = new Episode { Id = Guid.NewGuid(), Name = "1:23:45", SeriesId = series.Id, ParentIndexNumber = 1, IndexNumber = 1 };

        var libraryMock = new Mock<ILibraryManager>();
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Movie))))
            .Returns([movie, series]);
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Episode))))
            .Returns([ep1]);
        libraryMock.Setup(l => l.GetVirtualFolders()).Returns([]);
        libraryMock.Setup(l => l.GetCollectionFolders(It.IsAny<BaseItem>())).Returns([]);

        var userMgrMock = new Mock<IUserManager>();
        userMgrMock.Setup(m => m.GetUsers()).Returns([alice, bob]);

        var userDataMock = new Mock<IUserDataManager>();
        userDataMock.Setup(d => d.GetUserData(alice, movie)).Returns(MakeData(played: true));
        userDataMock.Setup(d => d.GetUserData(bob, movie)).Returns(MakeData(played: true));
        userDataMock.Setup(d => d.GetUserData(alice, ep1)).Returns(MakeData(played: true));
        userDataMock.Setup(d => d.GetUserData(bob, ep1)).Returns(MakeData(played: false));

        var accessMock = new Mock<IItemAccessChecker>();
        accessMock.Setup(a => a.HasAccess(It.IsAny<BaseItem>(), It.IsAny<User>())).Returns(true);

        var service = new WatchBreakdownService(libraryMock.Object, userMgrMock.Object, userDataMock.Object, accessMock.Object);
        var overview = service.GetOverview();

        Assert.Equal(2, overview.Items.Count);
        var arrivalRow = overview.Items.Single(i => i.Name == "Arrival");
        Assert.True(arrivalRow.EveryoneFinished);
        Assert.Equal(2, arrivalRow.CompletedUserCount);

        var chernobylRow = overview.Items.Single(i => i.Name == "Chernobyl");
        Assert.False(chernobylRow.EveryoneFinished);
        Assert.Equal(1, chernobylRow.CompletedUserCount);

        var aliceSummary = overview.Users.Single(u => u.Name == "Alice");
        Assert.Equal(1, aliceSummary.ShowsCompleted);
        Assert.Equal(1, aliceSummary.MoviesWatched);
        Assert.Equal(1, aliceSummary.TotalEpisodesWatched);
    }

    [Fact]
    public void FormatEpisodeCode_HandlesSingleAndMultiPartEpisodes()
    {
        Assert.Equal("S01E05", WatchBreakdownService.FormatEpisodeCode(1, 5, null));
        Assert.Equal("S02E01-E02", WatchBreakdownService.FormatEpisodeCode(2, 1, 2));
        Assert.Equal("S00E03", WatchBreakdownService.FormatEpisodeCode(0, 3, null));
    }

    [Fact]
    public void GetItemBreakdown_SeasonId_ResolvesParentSeriesAndSetsFocusedSeason()
    {
        var alice = CreateUser("Alice");
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var series = new Series { Id = seriesId, Name = "Silo" };
        var season2 = new Season { Id = seasonId, Name = "Season 2", SeriesId = seriesId, IndexNumber = 2 };
        var ep = new Episode { Id = Guid.NewGuid(), Name = "The Engineer", SeriesId = seriesId, ParentIndexNumber = 2, IndexNumber = 1 };

        var libraryMock = new Mock<ILibraryManager>();
        libraryMock.Setup(l => l.GetItemById(seasonId)).Returns(season2);
        libraryMock.Setup(l => l.GetItemById(seriesId)).Returns(series);
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Season))))
            .Returns([season2]);
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Episode))))
            .Returns([ep]);

        var userMgrMock = new Mock<IUserManager>();
        userMgrMock.Setup(m => m.GetUsers()).Returns([alice]);

        var userDataMock = new Mock<IUserDataManager>();
        userDataMock.Setup(d => d.GetUserData(alice, ep)).Returns(MakeData(played: false));

        var accessMock = new Mock<IItemAccessChecker>();
        accessMock.Setup(a => a.HasAccess(It.IsAny<BaseItem>(), It.IsAny<User>())).Returns(true);

        var service = new WatchBreakdownService(libraryMock.Object, userMgrMock.Object, userDataMock.Object, accessMock.Object);
        var result = service.GetItemBreakdown(seasonId);

        Assert.NotNull(result.Breakdown);
        Assert.Equal(seriesId, result.Breakdown!.Id);
        Assert.Equal("Season", result.Breakdown.RequestedItemType);
        Assert.Equal(2, result.Breakdown.FocusedSeasonNumber);
        Assert.Null(result.Breakdown.FocusedEpisodeId);
    }

    [Fact]
    public void GetUserDetail_BucketsCompletedAndInProgressShowsAndMovies()
    {
        var alice = CreateUser("Alice");
        var doneShow = new Series { Id = Guid.NewGuid(), Name = "Finished Show" };
        var wipShow = new Series { Id = Guid.NewGuid(), Name = "Ongoing Show" };
        var doneEp = new Episode { Id = Guid.NewGuid(), Name = "Finale", SeriesId = doneShow.Id, ParentIndexNumber = 1, IndexNumber = 1 };
        var wipEp1 = new Episode { Id = Guid.NewGuid(), Name = "Pilot", SeriesId = wipShow.Id, ParentIndexNumber = 1, IndexNumber = 1 };
        var wipEp2 = new Episode { Id = Guid.NewGuid(), Name = "Episode 2", SeriesId = wipShow.Id, ParentIndexNumber = 1, IndexNumber = 2 };
        var watchedMovie = new Movie { Id = Guid.NewGuid(), Name = "Inception", RunTimeTicks = TimeSpan.FromMinutes(148).Ticks };
        var wipMovie = new Movie { Id = Guid.NewGuid(), Name = "Interstellar", RunTimeTicks = TimeSpan.FromMinutes(169).Ticks };

        var libraryMock = new Mock<ILibraryManager>();
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Series))))
            .Returns([doneShow, wipShow]);
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Movie))))
            .Returns([watchedMovie, wipMovie]);
        libraryMock.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(Jellyfin.Data.Enums.BaseItemKind.Episode))))
            .Returns([doneEp, wipEp1, wipEp2]);

        var userMgrMock = new Mock<IUserManager>();
        userMgrMock.Setup(m => m.GetUserById(alice.Id)).Returns(alice);

        var userDataMock = new Mock<IUserDataManager>();
        userDataMock.Setup(d => d.GetUserData(alice, doneEp)).Returns(MakeData(played: true));
        userDataMock.Setup(d => d.GetUserData(alice, wipEp1)).Returns(MakeData(played: true));
        userDataMock.Setup(d => d.GetUserData(alice, wipEp2)).Returns(MakeData(played: false));
        userDataMock.Setup(d => d.GetUserData(alice, watchedMovie)).Returns(MakeData(played: true, playCount: 1));
        userDataMock.Setup(d => d.GetUserData(alice, wipMovie)).Returns(MakeData(played: false, playbackPositionTicks: TimeSpan.FromMinutes(60).Ticks));

        var accessMock = new Mock<IItemAccessChecker>();
        accessMock.Setup(a => a.HasAccess(It.IsAny<BaseItem>(), It.IsAny<User>())).Returns(true);

        var service = new WatchBreakdownService(libraryMock.Object, userMgrMock.Object, userDataMock.Object, accessMock.Object);
        var detail = service.GetUserDetail(alice.Id);

        Assert.NotNull(detail);
        Assert.Single(detail!.ShowsCompleted);
        Assert.Equal("Finished Show", detail.ShowsCompleted[0].Name);
        Assert.Single(detail.ShowsInProgress);
        Assert.Equal("Ongoing Show", detail.ShowsInProgress[0].Name);
        Assert.Equal("S01E02", detail.ShowsInProgress[0].NextUnwatchedEpisodeCode);
        Assert.Single(detail.MoviesWatched);
        Assert.Single(detail.MoviesInProgress);
        Assert.Equal(2, detail.User.TotalEpisodesWatched);
    }
}
