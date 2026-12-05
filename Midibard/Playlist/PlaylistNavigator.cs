using System.Threading;

using MidiBard.Control.MidiControl;
using MidiBard.Control.SongFlow;
using MidiBard.Playlist;
using MidiBard.Playlist.Helpers;

namespace MidiBard;

/// <summary>
/// Where the player is in the playlist: the current playlist and the current song. Readers take it as a
/// dependency instead of going through <see cref="PlaylistManager"/>, which keeps loading the playlists
/// and changing them (CRUD) and sets the current playlist here.
/// </summary>
/// <remarks>
/// Refactor phase 3f. The current song is tracked by reference (<see cref="CurrentSongController"/>), so it
/// survives reordering and removals; its index is computed on each read.
/// </remarks>
internal sealed class PlaylistNavigator
{
    // Guard against double-increment when Playback_Finished and Stop() both mark the song played
    // concurrently (e.g. the user clicks Stop during the gap after a song finishes naturally).
    private int _currentSongPlayedMarked;

    private readonly PlaylistShuffleSession _shuffle = new();

    /// <summary>
    /// The current song by reference. Shared with the PlaylistManager helpers, which keep it in step with
    /// the playlist's changes.
    /// </summary>
    internal CurrentSongController SongController { get; } = new();

    /// <summary>The loaded playlist; set by <see cref="PlaylistManager"/>. Null only before the first load.</summary>
    public Playlist.Playlist? CurrentPlaylist { get; private set; }

    public PlaylistSong? CurrentPlayingSong => SongController.CurrentPlayingSong;

    /// <summary>Index of the current song in <see cref="CurrentPlaylist"/>, or -1.</summary>
    public int CurrentSongIndex => SongController.GetCurrentSongIndex(CurrentPlaylist);

    /// <summary>Number of songs in the current playlist (0 when none is loaded).</summary>
    public int SongCount => CurrentPlaylist?.Songs?.Count ?? 0;

    public bool HasSongs => SongCount > 0;

    public bool IsValidSongIndex(int songIndex) => CurrentPlaylist.IsValidSongIndex(songIndex);

    /// <summary>Replaces the current playlist. The current song is kept: callers clear it when it no longer applies.</summary>
    internal void SetPlaylist(Playlist.Playlist? playlist)
    {
        CurrentPlaylist = playlist;
    }

    /// <summary>Makes the song at <paramref name="songIndex"/> current; an index out of range clears it.</summary>
    public void SelectSong(int songIndex)
    {
        SongController.SetCurrentSongByIndex(songIndex, CurrentPlaylist);
    }

    public void ClearSong()
    {
        SongController.Clear();
    }

    /// <summary>
    /// The index after (<paramref name="next"/>) or before <paramref name="songIndex"/> in
    /// <paramref name="playMode"/> order. Random plays every song once per cycle and steps back through
    /// what it played.
    /// </summary>
    public int StepIndex(int songIndex, PlayMode playMode, bool next)
    {
        if (playMode == PlayMode.Random)
        {
            return next
                ? _shuffle.NextIndex(CurrentPlaylist, songIndex)
                : _shuffle.PreviousIndex(CurrentPlaylist, songIndex);
        }

        _shuffle.Reset();
        return NextSongResolver.StepIndex(playMode, songIndex, SongCount, next);
    }

    /// <summary>Starts a new shuffle when the play mode switches to or from Random.</summary>
    public void OnPlayModeChanged(PlayMode previous, PlayMode current) => _shuffle.OnPlayModeChanged(previous, current);

    /// <summary>
    /// Claims the right to mark the current song as played; false when it is already marked
    /// (until <see cref="ResetPlayedMark"/> for the next song).
    /// </summary>
    internal bool TryMarkCurrentSongPlayed() => Interlocked.Exchange(ref _currentSongPlayedMarked, 1) == 0;

    /// <summary>Called when a song loads, so it can be marked played when it finishes.</summary>
    internal void ResetPlayedMark() => Volatile.Write(ref _currentSongPlayedMarked, 0);
}
