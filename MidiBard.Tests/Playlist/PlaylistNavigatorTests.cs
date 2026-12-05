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
}
