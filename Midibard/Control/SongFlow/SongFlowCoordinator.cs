using System;
using System.Threading.Tasks;

using Dalamud.Plugin.Services;

namespace MidiBard.Control.SongFlow;

/// <summary>How <see cref="SongFlowCoordinator.StartLoadedPlayback"/> started the loaded song.</summary>
internal enum PlaybackStartMode
{
    None,
    Solo,
    Ensemble,
}

/// <summary>Where the automatic song change stands. Anything but <see cref="Idle"/> is "between songs".</summary>
internal enum SongFlowState
{
    /// <summary>No song change in progress: a song plays, is paused or loaded, or nothing is loaded.</summary>
    Idle,

    /// <summary>Solo: a song finished; waiting <c>SecondsBetweenTracks</c> before the next one.</summary>
    SongGap,

    /// <summary>Loading the next song (solo or ensemble).</summary>
    LoadingNext,

    /// <summary>Ensemble leader: the MIDI finished; waiting for its audio to end before stopping the ensemble.</summary>
    EnsembleTail,

    /// <summary>Ensemble: the song finished; waiting for the ensemble to end.</summary>
    EnsembleSongFinished,

    /// <summary>Ensemble leader: the ensemble ended; waiting before loading the next song and the ready check.</summary>
    EnsembleGap,
}

/// <summary>
/// Owns the song changes: the user's commands (play/pause, stop, next, previous, load, start) and the automatic
/// change when a song finishes on its own, solo or in an ensemble, and when the game ends the ensemble. The
/// state is explicit (<see cref="State"/>), and each transition belongs to one flow: a newer flow takes over
/// and the older one's late steps are ignored.
/// </summary>
/// <remarks>
/// Refactor phase 3g: absorbed the old FilePlayback's end-of-song handling (solo and ensemble, early finish,
/// ensemble auto-advance), PlaybackUserActions, and the old MidiPlayerControl's choice of the next and previous song.
/// <para>Flows:</para>
/// <code>
/// solo:     Finished → SongGap → LoadingNext → Idle
/// ensemble: Finished → EnsembleSongFinished [leader: → EnsembleTail → stop the ensemble → EnsembleSongFinished]
///           EnsembleEnded [leader, song finished] → EnsembleGap → LoadingNext → ready check → Idle
///           EnsembleEnded [otherwise] → Idle
/// </code>
/// </remarks>
internal sealed class SongFlowCoordinator
{
    // Minimum gap before the next ensemble song loads: every client detects the ensemble
    // end on its own frame (network lag), and its unequip must land before the leader's
    // load equips the next instrument, or that client ends the gap without an instrument.
    internal static readonly TimeSpan MinEnsembleGap = TimeSpan.FromSeconds(1.5);

    private readonly Configuration _config;
    private readonly TransitionWaits _waits;
    private readonly PlaylistNavigator _navigator;
    private readonly ISongFlowHost _host;
    private readonly IPluginLog _log;

    private readonly object _gate = new();
    private SongFlowState _state = SongFlowState.Idle;
    // Identifies the flow that owns _state; a flow may only move the state while it is the current one.
    private long _flow;

    public SongFlowCoordinator(
        Configuration config,
        TransitionWaits waits,
        PlaylistNavigator navigator,
        ISongFlowHost host,
        IPluginLog log)
    {
        _config = config;
        _waits = waits;
        _navigator = navigator;
        _host = host;
        _log = log;
    }

    /// <summary>Raised after each state change, on the thread that made it.</summary>
    public event Action<SongFlowState>? StateChanged;

    public SongFlowState State
    {
        get
        {
            lock (_gate)
                return _state;
        }
    }

    /// <summary>
    /// True while finishing a song or moving to the next one: waiting the gap, waiting for the
    /// ensemble's audio tail or end, or loading the next song.
    /// </summary>
    public bool IsBetweenSongs => State != SongFlowState.Idle;

    // Set when the game ended the ensemble while this client's song was still playing (a longer track):
    // its Finished must not start the solo auto-advance, the leader's ensemble advance moves everyone on.
    // Cleared by that Finished and by the user commands that change or stop the song.
    private volatile bool _songOutlivedEnsemble;

    // ==================== User commands ====================

    /// <summary>During the gap between solo songs, starts the next song now; otherwise pauses or plays.</summary>
    public void PlayPause()
    {
        _songOutlivedEnsemble = false;
        if (_waits.SongGap.IsWaiting)
            _waits.SongGap.Skip();
        else
            _host.TogglePlayPause();
    }

    /// <summary>During the gap between solo songs, starts the next song now; otherwise plays the loaded (or current) song.</summary>
    public void Play()
    {
        if (_waits.SongGap.IsWaiting)
            _waits.SongGap.Skip();
        else
            _host.Play();
    }

    /// <summary>Pauses the loaded song.</summary>
    public void Pause() => _host.Pause();

    /// <summary>
    /// During the gap between solo songs, cancels the next song (the finished one stays); otherwise stops and
    /// unloads the song, cancels a pending ensemble advance and, with <paramref name="unequipInstrument"/>,
    /// unequips this client's instrument. Every synced client unequips.
    /// </summary>
    public void Stop(bool unequipInstrument = false)
    {
        _songOutlivedEnsemble = false;
        if (_waits.SongGap.IsWaiting)
        {
            _waits.SongGap.Cancel();
        }
        else
        {
            _waits.EnsembleGap.Cancel();
            _host.StopPlayback();
            if (unequipInstrument)
                _host.UnequipInstrument();
        }

        _host.BroadcastUnequipInstruments();
    }

    /// <summary>
    /// Ends everything on this client: cancels the waits between songs, stops and unloads the song and unequips
    /// the instrument. Applies a party's close (other clients get their own); broadcasts nothing.
    /// </summary>
    public void Close()
    {
        _waits.SongGap.Cancel();
        _waits.EnsembleGap.Cancel();
        _host.StopPlayback();
        _host.UnequipInstrument();
    }

    /// <summary>
    /// Loads the next song and keeps playing when a song was playing. Pending song requests play before the
    /// play-mode order; once they are done the playlist resumes from where it was before the first request.
    /// </summary>
    public Task<bool> Next()
    {
        _songOutlivedEnsemble = false;
        var songIndex = _host.TakeNextSongRequest()
            ?? _host.NextIndex(_host.NavigationBaseIndex(_navigator.CurrentSongIndex));
        return _host.ChangeSongAsync(songIndex, _host.IsPlaybackRunning);
    }

    /// <summary>Loads the previous song and keeps playing when a song was playing.</summary>
    public Task<bool> Prev()
    {
        _songOutlivedEnsemble = false;
        var songIndex = _host.PreviousIndex(_navigator.CurrentSongIndex);
        return _host.ChangeSongAsync(songIndex, _host.IsPlaybackRunning);
    }

    /// <summary>
    /// Loads the playlist song at <paramref name="songIndex"/> without playing it, on every synced client
    /// (through party chat when playing on multiple devices). Refused while an ensemble runs.
    /// </summary>
    public Task<bool> LoadPlaylistSong(int songIndex)
    {
        if (_host.IsEnsembleRunning || !_navigator.IsValidSongIndex(songIndex))
            return Task.FromResult(false);

        _songOutlivedEnsemble = false;

        return _host.UsesChatPlaylistSync
            ? _host.LoadSongThroughPartyChatAsync(songIndex)
            : _host.LoadSongAsync(songIndex);
    }

    /// <summary>
    /// Starts the loaded song the way this client can: an ensemble ready check when it leads a synchronized
    /// party ensemble, otherwise solo playback. <paramref name="beforeEnsemble"/> runs right before the ready check.
    /// </summary>
    public PlaybackStartMode StartLoadedPlayback(Action? beforeEnsemble = null)
    {
        var (canStartEnsemble, canPlay) = _host.GetStartAvailability();

        if (canStartEnsemble)
        {
            beforeEnsemble?.Invoke();
            // A song was just loaded, so every client needs its instrument for it.
            _host.EquipInstrumentsAndBeginReadyCheck();
            return PlaybackStartMode.Ensemble;
        }

        if (canPlay)
        {
            _host.Play();
            return PlaybackStartMode.Solo;
        }

        return PlaybackStartMode.None;
    }

    /// <summary>Begins the ensemble ready check, equipping every client first when configured.</summary>
    public void BeginEnsembleReadyCheck()
    {
        if (_config.UpdateInstrumentBeforeReadyCheck)
        {
            _host.BroadcastEquipInstruments();
            _host.BeginReadyCheck(_config.PreReadyCheckDelayMs);
            return;
        }

        _host.BeginReadyCheck(0);
    }

    // ==================== Song finished ====================

    /// <summary>
    /// Called when the loaded playback reaches its end (DryWetMidi's thread). Completes when the
    /// whole reaction has run (gap, next song); callers need not wait for it.
    /// </summary>
    public Task OnPlaybackFinished(Guid playbackId)
    {
        if (!_host.CompletePlayback(playbackId))
            return Task.CompletedTask;

        return Task.Run(async () =>
        {
            try
            {
                if (_host.IsEnsembleRunning)
                {
                    await FinishEnsembleSongAsync();
                    return;
                }

                // A track that ends AFTER the ensemble mode dropped (longer track) would otherwise fall into
                // the solo auto-advance and trigger unwanted instrument equip/unequip cycles. The leader's
                // ensemble auto-advance handles the transition for all clients.
                if (_songOutlivedEnsemble)
                {
                    _songOutlivedEnsemble = false;
                    return;
                }

                // Clients synced to the party leader (play on multiple devices): the leader changes the song.
                if (_host.UsesChatPlaylistSync && !_host.IsPartyLeader)
                    return;

                if (_navigator.CurrentPlaylist?.Songs is { Count: 0 })
                    return;

                await AdvanceSoloAsync();
            }
            catch (Exception exception)
            {
                _log.Error(exception, "Unexpected exception when Playback finished.");
            }
            finally
            {
                // After the gap / ensemble-tail wait, once the state is released.
                _host.OnTransitionStepEnded();
            }
        });
    }

    private async Task AdvanceSoloAsync()
    {
        var flow = Begin(SongFlowState.SongGap);
        try
        {
            _host.OnSongFinished();

            var gap = TimeSpan.FromSeconds(_config.SecondsBetweenTracks);
            if (await _waits.SongGap.WaitAsync(gap) == TransitionWaitResult.Canceled)
                return;

            if (!Move(flow, SongFlowState.LoadingNext))
                return;

            var next = ResolveNextSong();
            switch (next.Action)
            {
                case NextSongAction.PlayRequest:
                    await _host.ChangeSongAsync(next.Index, startPlaying: true);
                    break;
                case NextSongAction.Replay:
                    _host.Replay();
                    break;
                case NextSongAction.Advance:
                    await _host.ChangeSongAsync(_host.NextIndex(next.Index), startPlaying: true);
                    break;
            }
        }
        finally
        {
            End(flow);
        }
    }

    private async Task FinishEnsembleSongAsync()
    {
        var flow = Begin(SongFlowState.EnsembleSongFinished);
        _host.OnSongFinished();

        // The leader ends the ensemble proactively, so the end is handled without waiting for the game timer
        // to expire; the play mode then decides whether the next song follows (Single stops).
        if (!_host.IsPartyLeader)
            return;

        // EnsembleIndicatorDelay is positive: the MIDI playback started that many seconds before the
        // game's music zero-point, so when Finished fires the actual audio still has that long left.
        var tail = TimeSpan.FromSeconds(_config.EnsembleIndicatorDelay + _config.EnsembleStopDelay);
        _log.Information(
            $"[EnsembleEnd] MIDI finished {_host.EnsembleElapsed.TotalSeconds:F2}s after ensemble start; " +
            $"stopping ensemble in {tail.TotalSeconds:F1}s " +
            $"(indicator delay {_config.EnsembleIndicatorDelay:F1}s + stop delay {_config.EnsembleStopDelay:F1}s).");

        if (!Move(flow, SongFlowState.EnsembleTail))
            return;
        var result = await _waits.EnsembleTail.WaitAsync(tail);
        // Ignored when the ensemble ended during the wait: that flow owns the state now.
        Move(flow, SongFlowState.EnsembleSongFinished);
        if (result == TransitionWaitResult.Canceled)
            return;

        if (!_host.IsEnsembleRunning)
        {
            _log.Warning(
                "[EnsembleEnd] The ensemble had already ended before MidiBard stopped it " +
                "(stopped by the game or another player).");
            return;
        }

        _log.Information("[EnsembleEnd] Stopping ensemble.");
        _host.StopEnsemble();
    }

    // ==================== Ensemble ended ====================

    /// <summary>
    /// Called on the framework thread when the game ended the ensemble, in this order: settles a song cut
    /// in its silent tail, stops the ensemble clock, pauses and unequips when configured, then lets the
    /// leader advance to the next song. Completes when that advance has run.
    /// </summary>
    public Task OnEnsembleEnded()
    {
        var songFinished = TryFinishSongEarly();
        _songOutlivedEnsemble = !songFinished && _host.IsPlaybackRunning;

        // Before pausing: the notes interrupted by Pause must play at once, not go through the compensation buffer.
        _host.OnEnsembleStopped();

        if (_config.StopPlayingWhenEnsembleEnds)
            _host.Pause();

        // Fallback unequip: catches clients that missed the IPC unequip broadcast
        if (_config.UnequipInstrumentsOnEnsembleEnd)
            _host.UnequipInstrument();

        var advance = songFinished && _host.IsPartyLeader;
        if (!TryTakeEnsembleSong(advance ? SongFlowState.EnsembleGap : SongFlowState.Idle, out var flow) || !advance)
            return Task.CompletedTask;

        return Task.Run(() => AdvanceEnsembleAsync(flow));
    }

    /// <summary>
    /// The game ends an ensemble a few seconds after the last sound, so a MIDI file with a long silent tail
    /// is cut before Finished fires. When every note has been heard, the song is treated as finished so
    /// auto-advance and song requests continue. False when notes remain (stopped on purpose: the performer decides).
    /// </summary>
    private bool TryFinishSongEarly()
    {
        if (State is SongFlowState.EnsembleSongFinished or SongFlowState.EnsembleTail)
            return true;

        var audioLag = TimeSpan.FromSeconds(Math.Max(0, _config.EnsembleIndicatorDelay));
        if (!_host.TryCompletePlaybackEarly(audioLag))
            return false;

        _log.Information("[EnsembleEnd] The ensemble ended during the song's silent tail; treating the song as finished.");
        Begin(SongFlowState.EnsembleSongFinished);
        _host.OnSongFinished();
        return true;
    }

    // Moves a finished ensemble song on to `next` under a new flow; false when no ensemble song is finished.
    private bool TryTakeEnsembleSong(SongFlowState next, out long flow)
    {
        lock (_gate)
        {
            flow = _flow;
            if (_state is not (SongFlowState.EnsembleSongFinished or SongFlowState.EnsembleTail))
                return false;
        }

        // The ensemble is over: there is nothing left to stop.
        _waits.EnsembleTail.Cancel();
        flow = Begin(next);
        return true;
    }

    private async Task AdvanceEnsembleAsync(long flow)
    {
        try
        {
            if (_navigator.CurrentPlaylist?.Songs is { Count: 0 })
                return;

            // Flow: song finished -> ensemble stopped + instruments unequipped -> wait SecondsBetweenTracks
            // -> load next song (equips instruments) -> ready check. The wait must come BEFORE loading:
            // loading equips the song's instruments (locally and on every synced client), which would skip
            // the unequipped gap.
            var gap = TimeSpan.FromSeconds(_config.SecondsBetweenTracks);
            if (gap < MinEnsembleGap) gap = MinEnsembleGap;
            _log.Information($"[EnsembleEnd] Ensemble ended; next song in {gap.TotalSeconds:F1}s.");
            if (await _waits.EnsembleGap.WaitAsync(gap) == TransitionWaitResult.Canceled)
                return;

            if (!Move(flow, SongFlowState.LoadingNext))
                return;

            // The leader picks the index and the load broadcasts it so every client lands on the same
            // song. Awaited so the instruments are equipped before the ready check starts.
            var next = ResolveNextSong();
            switch (next.Action)
            {
                case NextSongAction.Stop:
                    return;

                case NextSongAction.Replay:
                    // Same song again - no index change needed.
                    break;

                case NextSongAction.PlayRequest:
                    if (!await _host.LoadSongForEnsembleAsync(next.Index)) return;
                    break;

                case NextSongAction.Advance:
                    if (!await _host.LoadSongForEnsembleAsync(_host.NextIndex(next.Index))) return;
                    break;
            }

            _host.EquipInstrumentsAndBeginReadyCheck();
        }
        catch (Exception e)
        {
            _log.Error(e, "Unexpected exception in ensemble auto-advance.");
        }
        finally
        {
            End(flow);
            _host.OnTransitionStepEnded();
        }
    }

    // ==================== Shared ====================

    /// <summary>
    /// Decides what plays after the current song (solo and ensemble share the rules, see
    /// <see cref="NextSongResolver"/>). Takes the next song request off the queue when there is one.
    /// </summary>
    private NextSongDecision ResolveNextSong()
    {
        var requestIndex = _host.TakeNextSongRequest();
        var navigationIndex = requestIndex is null
            ? _host.NavigationBaseIndex(_navigator.CurrentSongIndex)
            : -1;

        return NextSongResolver.Resolve(
            (PlayMode)_config.PlayMode,
            navigationIndex,
            _navigator.SongCount,
            requestIndex,
            _host.SongRequestsOnly);
    }

    // Starts a new flow in `state`; any older flow loses the state.
    private long Begin(SongFlowState state)
    {
        long flow;
        lock (_gate)
        {
            flow = ++_flow;
            _state = state;
        }

        StateChanged?.Invoke(state);
        return flow;
    }

    // Moves the state while `flow` still owns it.
    private bool Move(long flow, SongFlowState state)
    {
        lock (_gate)
        {
            if (_flow != flow)
                return false;
            if (_state == state)
                return true;
            _state = state;
        }

        StateChanged?.Invoke(state);
        return true;
    }

    private void End(long flow) => Move(flow, SongFlowState.Idle);
}
