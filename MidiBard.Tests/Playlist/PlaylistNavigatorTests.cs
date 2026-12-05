using MidiBard.Playlist;
using PlaylistModel = MidiBard.Playlist.Playlist;

namespace MidiBard.Tests.Playlist;

public class PlaylistNavigatorTests
{
    private static PlaylistModel CreatePlaylist(int count) => new()
    {
        Name = "Test",
        Songs = Enumerable.Range(1, count)
            .Select(id => new PlaylistSong { Song = new Song { Id = id, Name = $"Song {id}" } })
            .ToList(),
    };

    [Fact]
    public void Empty_HasNoCurrentSong()
    {
        var navigator = new PlaylistNavigator();

        navigator.CurrentPlaylist.ShouldBeNull();
        navigator.SongCount.ShouldBe(0);
        navigator.HasSongs.ShouldBeFalse();
        navigator.CurrentSongIndex.ShouldBe(-1);
        navigator.IsValidSongIndex(0).ShouldBeFalse();
    }

    [Fact]
    public void SelectSong_MakesItCurrent()
    {
        var navigator = new PlaylistNavigator();
        var playlist = CreatePlaylist(3);
        navigator.SetPlaylist(playlist);

        navigator.SelectSong(1);

        navigator.CurrentSongIndex.ShouldBe(1);
        navigator.CurrentPlayingSong.ShouldBeSameAs(playlist.Songs[1]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void SelectSong_OutOfRange_ClearsTheCurrentSong(int index)
    {
        var navigator = new PlaylistNavigator();
        navigator.SetPlaylist(CreatePlaylist(3));
        navigator.SelectSong(0);

        navigator.SelectSong(index);

        navigator.CurrentPlayingSong.ShouldBeNull();
        navigator.CurrentSongIndex.ShouldBe(-1);
    }

    [Fact]
    public void CurrentSong_FollowsTheSongWhenThePlaylistIsReordered()
    {
        var navigator = new PlaylistNavigator();
        var playlist = CreatePlaylist(3);
        navigator.SetPlaylist(playlist);
        navigator.SelectSong(0);
        var current = playlist.Songs[0];

        playlist.Songs.RemoveAt(0);
        playlist.Songs.Add(current);

        navigator.CurrentSongIndex.ShouldBe(2);
    }

    [Fact]
    public void PlayedMark_IsClaimedOnceUntilReset()
    {
        var navigator = new PlaylistNavigator();

        navigator.TryMarkCurrentSongPlayed().ShouldBeTrue();
        navigator.TryMarkCurrentSongPlayed().ShouldBeFalse();

        navigator.ResetPlayedMark();
        navigator.TryMarkCurrentSongPlayed().ShouldBeTrue();
    }

    [Fact]
    public void StepIndex_FollowsTheOrderedPlayModes()
    {
        var navigator = new PlaylistNavigator();
        navigator.SetPlaylist(CreatePlaylist(3));

        navigator.StepIndex(2, PlayMode.ListRepeat, next: true).ShouldBe(0);
        navigator.StepIndex(0, PlayMode.ListRepeat, next: false).ShouldBe(2);
        navigator.StepIndex(0, PlayMode.ListOrdered, next: true).ShouldBe(1);
    }

    [Fact]
    public void StepIndex_Random_PlaysEverySongOnceAndStepsBack()
    {
        var navigator = new PlaylistNavigator();
        navigator.SetPlaylist(CreatePlaylist(4));

        var first = navigator.StepIndex(-1, PlayMode.Random, next: true);
        var played = new List<int> { first };
        for (var i = 0; i < 3; i++)
            played.Add(navigator.StepIndex(played[^1], PlayMode.Random, next: true));

        played.ShouldBe([0, 1, 2, 3], ignoreOrder: true);
        navigator.StepIndex(played[^1], PlayMode.Random, next: false).ShouldBe(played[^2]);
    }
}
