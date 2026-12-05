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

    /// <summary>Plays the loaded song again from the start.</summary>
    void Replay();

    /// <summary>Solo: loads and plays the song request at <paramref name="songIndex"/>.</summary>
    Task PlayRequestAsync(int songIndex);

    /// <summary>Solo: loads and plays the next song in play-mode order.</summary>
    Task PlayNextAsync();

    /// <summary>The next index in play-mode order after <paramref name="songIndex"/> (shuffle included).</summary>
    int NextIndex(int songIndex);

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
}
