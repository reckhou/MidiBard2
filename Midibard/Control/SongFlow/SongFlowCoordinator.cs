using System;
using System.Threading.Tasks;

using Dalamud.Plugin.Services;

namespace MidiBard.Control.SongFlow;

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
/// Owns the automatic song change: what happens when a song finishes on its own, solo or in an ensemble,
/// and when the game ends the ensemble. The state is explicit (<see cref="State"/>), and each transition
/// belongs to one flow: a newer flow takes over and the older one's late steps are ignored.
/// </summary>
/// <remarks>
/// Refactor phase 3g, part 1: absorbs FilePlayback's Playback_Finished, OnEnsembleEnded,
/// TryFinishEnsembleSongEarly and TryEnsembleAutoAdvance. User commands (play, stop, next) join it later.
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

    /// <summary>
    /// The leader advances an ensemble after each song when the play mode continues, or
    /// when song requests are on (requests play before every play mode, even Single).
    /// </summary>
    public bool EnsembleAutoAdvanceEnabled => _config.EnableEnsemblePlayMode || _host.SongRequestsEnabled;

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

                // Guard: if ensemble play mode is on and we're in a party, a client whose
                // track ends AFTER the ensemble mode drops (longer track) would otherwise
                // fall into the solo auto-advance path and trigger unwanted instrument
                // equip/unequip cycles. The leader's ensemble auto-advance handles the
                // transition for all clients.
                if (_config.EnableEnsemblePlayMode && _host.IsInParty)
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
                    await _host.PlayRequestAsync(next.Index);
                    break;
                case NextSongAction.Replay:
                    _host.Replay();
                    break;
                case NextSongAction.Advance:
                    await _host.PlayNextAsync();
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

        // Proactively end the ensemble so the end is handled without waiting for the game timer to expire.
        if (!EnsembleAutoAdvanceEnabled || !_host.IsPartyLeader)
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

        // Before pausing: the notes interrupted by Pause must play at once, not go through the compensation buffer.
        _host.OnEnsembleStopped();

        if (_config.StopPlayingWhenEnsembleEnds)
            _host.Pause();

        // Fallback unequip: catches clients that missed the IPC unequip broadcast
        if (_config.UnequipInstrumentsOnEnsembleEnd)
            _host.UnequipInstrument();

        var advance = songFinished && EnsembleAutoAdvanceEnabled && _host.IsPartyLeader;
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
