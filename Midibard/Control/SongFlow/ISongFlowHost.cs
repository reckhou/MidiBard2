using System;
using System.Threading.Tasks;

namespace MidiBard.Control.SongFlow;

/// <summary>
/// What <see cref="SongFlowCoordinator"/> reads from the game and does to the rest of the plugin.
/// The coordinator keeps the decisions and the state; this keeps the side effects, so tests can fake them.
/// </summary>
internal interface ISongFlowHost
{
    // Game and party

    /// <summary>The game's ensemble mode is running.</summary>
    bool IsEnsembleRunning { get; }

    bool IsInParty { get; }

    bool IsPartyLeader { get; }

    /// <summary>Time since this client's playback started for the ensemble (for logs).</summary>
    TimeSpan EnsembleElapsed { get; }

    // Song requests

    /// <summary>Song requests are on (they play before every play mode).</summary>
    bool SongRequestsEnabled { get; }

    bool SongRequestsOnly { get; }

    /// <summary>Takes the next song request off the queue: its playlist index, or null.</summary>
    int? TakeNextSongRequest();

    /// <summary>The index play-mode navigation continues from, given the current one (see SongRequestService).</summary>
    int NavigationBaseIndex(int currentIndex);

    /// <summary>A step of a song change ended (gap, ensemble tail, next song loaded): queued requests may start.</summary>
    void OnTransitionStepEnded();

    // Playback

    /// <summary>
    /// Marks the loaded playback as completed for remote control; false when it is not the loaded one
    /// or was already completed (a late or duplicate Finished).
    /// </summary>
    bool CompletePlayback(Guid playbackId);

    /// <summary>
    /// After the game ended the ensemble: when every note of the loaded song has been heard
    /// (<paramref name="audioLag"/> behind the MIDI), stops it and marks it completed. False when notes remain.
    /// </summary>
    bool TryCompletePlaybackEarly(TimeSpan audioLag);

    /// <summary>The current song finished: marks it played and tells song requests.</summary>
    void OnSongFinished();

    /// <summary>The loaded song is playing.</summary>
    bool IsPlaybackRunning { get; }

    /// <summary>Plays the loaded song again from the start.</summary>
    void Replay();

    /// <summary>
    /// Changes song: ends the current one (lyrics, post to chat, remote control) and loads the song at
    /// <paramref name="songIndex"/>, on every synced client; plays it when <paramref name="startPlaying"/>.
    /// </summary>
    Task<bool> ChangeSongAsync(int songIndex, bool startPlaying);

    /// <summary>The next index in play-mode order after <paramref name="songIndex"/> (shuffle included).</summary>
    int NextIndex(int songIndex);

    /// <summary>The previous index in play-mode order before <paramref name="songIndex"/> (shuffle included).</summary>
    int PreviousIndex(int songIndex);

    /// <summary>Playlist selection goes through party chat (play on multiple devices, in a party).</summary>
    bool UsesChatPlaylistSync { get; }

    /// <summary>Asks the party to switch to <paramref name="songIndex"/> and waits until this client has loaded it.</summary>
    Task<bool> LoadSongThroughPartyChatAsync(int songIndex);

    /// <summary>Loads the song at <paramref name="songIndex"/> on every synced client, without playing it.</summary>
    Task<bool> LoadSongAsync(int songIndex);

    /// <summary>What this client may start for the loaded song.</summary>
    (bool CanStartEnsemble, bool CanPlay) GetStartAvailability();

    /// <summary>Plays the loaded song (loading the current one first when none is).</summary>
    void Play();

    /// <summary>Pauses a playing song, plays a paused or loaded one.</summary>
    void TogglePlayPause();

    /// <summary>Stops and unloads the song.</summary>
    void StopPlayback();

    /// <summary>Ensemble: loads the song at <paramref name="songIndex"/> on every synced client, without playing it.</summary>
    Task<bool> LoadSongForEnsembleAsync(int songIndex);

    /// <summary>Pauses the loaded song.</summary>
    void Pause();

    // Ensemble

    /// <summary>Stops the running ensemble.</summary>
    void StopEnsemble();

    /// <summary>Stops the ensemble clock and tells remote control the ensemble stopped.</summary>
    void OnEnsembleStopped();

    /// <summary>Unequips this client's instrument.</summary>
    void UnequipInstrument();

    /// <summary>Equips every client's instrument for the loaded song, then begins the ready check.</summary>
    void EquipInstrumentsAndBeginReadyCheck();

    void BroadcastEquipInstruments();

    void BroadcastUnequipInstruments();

    /// <summary>Begins the ready check after <paramref name="delayMs"/>.</summary>
    void BeginReadyCheck(int delayMs);
}
