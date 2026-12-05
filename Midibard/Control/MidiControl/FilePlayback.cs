using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.MidiControl.PlaybackInstance;
using MidiBard.Control.SongFlow;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;
using MidiBard.RemoteControl;
using MidiBard.Structs;

namespace MidiBard.Control.MidiControl;

public class FilePlayback
{
    private Plugin Plugin { get; }

    // Ensemble auto-advance state
    private volatile bool _ensembleSongFinished = false;

    // Minimum gap before the next ensemble song loads: every client detects the ensemble
    // end on its own frame (network lag), and its unequip must land before the leader's
    // load equips the next instrument, or that client ends the gap without an instrument.
    private static readonly TimeSpan MinEnsembleGap = TimeSpan.FromSeconds(1.5);

    // Set while an automatic song change (solo or ensemble) is between songs, so an
    // auto-started song request does not load on top of it.
    private int _autoAdvanceCount;

    /// <summary>
    /// True while finishing a song or moving to the next one: waiting the gap, waiting
    /// for the ensemble's audio tail, or loading the next song.
    /// </summary>
    internal bool IsBetweenSongs =>
        _waits.IsAnyWaiting || _ensembleSongFinished || Volatile.Read(ref _autoAdvanceCount) > 0;

    /// <summary>
    /// The leader advances an ensemble after each song when the play mode continues, or
    /// when song requests are on (requests play before every play mode, even Single).
    /// </summary>
    internal bool EnsembleAutoAdvanceEnabled =>
        Plugin.Config.EnableEnsemblePlayMode || Plugin.SongRequests.IsEnabled;

    private readonly DatabaseAccessor _database;
    private readonly TransitionWaits _waits;
    private readonly PlaybackSession _session;
    private readonly EnsembleTiming _timing;

    private readonly EnsembleController _ensemble;
    private readonly PlaylistNavigator _navigator;

    internal FilePlayback(
        Plugin plugin,
        DatabaseAccessor database,
        TransitionWaits waits,
        PlaybackSession session,
        EnsembleTiming timing,
        EnsembleController ensemble,
        PlaylistNavigator navigator)
    {
        _navigator = navigator;
        _timing = timing;
        _ensemble = ensemble;
        _database = database;
        _waits = waits;
        _session = session;
        Plugin = plugin;
    }

    private void OnPlaybackCreated(BardPlayback playback)
    {
        if (Plugin.Config.showNowPlayingInfo)
        {
            Chat.Print($"Now Playing: {playback.DisplayName}");
        }

        WriteFileInfoToFile();
    }

    private void WriteFileInfoToFile()
    {
        if (!Plugin.Config.EnableNowPlayingFileOutput) return;

        var songName = Plugin.PlaylistManager.GetPostSongName(_navigator.CurrentSongIndex);
        // var totalDuration = playback.GetDuration<MetricTimeSpan>();
        // var totalDurationFormated = $"{totalDuration.Hours}:{totalDuration.Minutes:00}:{totalDuration.Seconds:00}";
        if (!DalamudApi.PartyList.IsInParty() || DalamudApi.PartyList.IsPartyLeader())
            _ = NowPlayingFileService.WriteAsync(Plugin.Config.NowPlayingFilePath, songName);
    }

    private void Playback_Finished(Guid playbackId)
    {
        if (!Plugin.RemotePlaybackLifecycle.OnPlaybackCompleted(playbackId))
            return;

        Task.Run(async () =>
        {
            try
            {
                if (AgentPerformanceMetronome.IsEnsembleModeRunning)
                {
                    // Set song as played for ensemble
                    Plugin.SongRequests.OnCurrentSongFinished();
                    Plugin.PlaylistManager.SetCurrentSongAsPlayed();
                    _ensembleSongFinished = true;
                    // Proactively end the ensemble so MonitorEnsembleState triggers
                    // TryEnsembleAutoAdvance without waiting for the game timer to expire.
                    if (EnsembleAutoAdvanceEnabled && DalamudApi.PartyList.IsPartyLeader())
                    {
                        // EnsembleIndicatorDelay is positive: the MIDI playback started that many
                        // seconds before the game's music zero-point, so when Playback_Finished
                        // fires the actual audio still has EnsembleIndicatorDelay seconds left.
                        var fromSecondsDelay = TimeSpan.FromSeconds(Plugin.Config.EnsembleIndicatorDelay + Plugin.Config.EnsembleStopDelay);
                        DalamudApi.PluginLog.Information(
                            $"[EnsembleEnd] MIDI finished {_timing.Elapsed.TotalSeconds:F2}s after ensemble start; " +
                            $"stopping ensemble in {fromSecondsDelay.TotalSeconds:F1}s " +
                            $"(indicator delay {Plugin.Config.EnsembleIndicatorDelay:F1}s + stop delay {Plugin.Config.EnsembleStopDelay:F1}s).");
                        if (await _waits.EnsembleTail.WaitAsync(fromSecondsDelay) == TransitionWaitResult.Canceled) return;
                        if (!AgentPerformanceMetronome.IsEnsembleModeRunning)
                        {
                            DalamudApi.PluginLog.Warning(
                                "[EnsembleEnd] The ensemble had already ended before MidiBard stopped it " +
                                "(stopped by the game or another player).");
                            return;
                        }
                        DalamudApi.PluginLog.Information("[EnsembleEnd] Stopping ensemble.");
                        _ensemble.Stop();
                    }
                    return;
                }

                // Guard: if ensemble play mode is on and we're in a party, a client whose
                // track ends AFTER the ensemble mode drops (longer track) would otherwise
                // fall into the solo auto-advance path and trigger unwanted instrument
                // equip/unequip cycles. TryEnsembleAutoAdvance (leader-only) handles the
                // transition for all clients.
                if (Plugin.Config.EnableEnsemblePlayMode && DalamudApi.PartyList.IsInParty())
                    return;

                if (!_navigator.CurrentPlaylist?.Songs?.Any() ?? false)
                    return;

                Interlocked.Increment(ref _autoAdvanceCount);
                try
                {
                    // Set song as played for solo
                    Plugin.SongRequests.OnCurrentSongFinished();
                    Plugin.PlaylistManager.SetCurrentSongAsPlayed();

                    var fromSeconds = TimeSpan.FromSeconds(Plugin.Config.SecondsBetweenTracks);
                    if (await _waits.SongGap.WaitAsync(fromSeconds) == TransitionWaitResult.Canceled) return;

                    var next = ResolveNextSong();
                    switch (next.Action)
                    {
                        case NextSongAction.PlayRequest:
                            await Plugin.MidiPlayerControl.PlayRequestAsync(next.Index, true);
                            break;
                        case NextSongAction.Replay:
                            _session.Current.MoveToTime(new MidiTimeSpan(0));
                            Plugin.MidiPlayerControl.DoPlay();
                            break;
                        case NextSongAction.Advance:
                            await Plugin.MidiPlayerControl.NextAsync(true);
                            break;
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref _autoAdvanceCount);
                }
            }
            catch (Exception exception)
            {
                DalamudApi.PluginLog.Error(exception, "Unexpected exception when Playback finished.");
            }
            finally
            {
                // After the gap / ensemble-tail wait and _autoAdvanceCount are released.
                Plugin.SongRequests.OnSongTransitionStepEnded();
            }
        });
    }

    /// <summary>
    /// Decides what plays after the current song (solo and ensemble share the rules, see
    /// <see cref="NextSongResolver"/>). Takes the next song request off the queue when there is one.
    /// </summary>
    private NextSongDecision ResolveNextSong()
    {
        var requestIndex = Plugin.SongRequests.TryTakeNextRequestIndex();
        var navigationIndex = requestIndex is null
            ? Plugin.SongRequests.NavigationBaseIndex(_navigator.CurrentSongIndex)
            : -1;

        return NextSongResolver.Resolve(
            (PlayMode)Plugin.Config.PlayMode,
            navigationIndex,
            _navigator.CurrentPlaylist?.Songs?.Count ?? 0,
            requestIndex,
            Plugin.SongRequests.IsRequestsOnly);
    }

    internal async Task<bool> LoadPlayback(string filePath)
    {
        var midiFileService = _database.MidiFileService;
        return await LoadPlayback(
            () => midiFileService.LoadMidiFile(filePath),
            filePath,
            Path.GetFileNameWithoutExtension(filePath),
            loadLyrics: true);
    }

    internal async Task<bool> LoadPlayback(string filename, Stream stream)
    {
        var midiFileService = _database.MidiFileService;
        return await LoadPlayback(
            () => midiFileService.LoadMidiFile(stream),
            filePath: null,
            filename,
            loadLyrics: false);
    }

    /// <param name="readMidiFile">Reads the file; runs off the calling thread. Null when it cannot be read.</param>
    /// <param name="filePath">The file on disk, or null for a stream.</param>
    /// <param name="songName">Name used to pick the instrument and shown to remote control.</param>
    /// <param name="loadLyrics">Loads the lyrics next to <paramref name="filePath"/>.</param>
    private async Task<bool> LoadPlayback(Func<MidiFile> readMidiFile, string? filePath, string songName, bool loadLyrics)
    {
        if (!PlaybackControlAvailability.GetPlayerSnapshot().CanPerform)
        {
            DalamudApi.PluginLog.Warning("[LoadPlayback] Bard job is required for performance playback.");
            return false;
        }

        var midiFile = await Task.Run(readMidiFile);
        if (midiFile == null)
            return false;

        DalamudApi.PluginLog.Debug($"[LoadPlayback] -> {filePath} START");
        var stopwatch = Stopwatch.StartNew();
        var playback = await _session.LoadAsync(midiFile, filePath);
        DalamudApi.PluginLog.Debug($"[LoadPlayback] -> {filePath} OK! in {stopwatch.Elapsed.TotalMilliseconds} ms");
        OnPlaybackCreated(playback);

        Plugin.BardPlayDevice.ResetChannelStates();
        // TODO: refactor sync track config flow should be executed here instead of inside WaitSwitchInstrumentForSong

        try
        {
            await Plugin.InstrumentSwitcher.WaitSwitchInstrumentForSong(songName);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e.ToString());
        }
        finally
        {
            if (loadLyrics)
                Plugin.LyricsPlayer.LoadLyrics(filePath);
        }

        var duration = playback.GetDuration<MetricTimeSpan>();
        var snapshot = Plugin.RemotePlaybackLifecycle.OnPlaybackLoaded(
            songName,
            duration == null ? 0 : duration.TotalMicroseconds / 1000);
        var playbackId = snapshot.PlaybackId
            ?? throw new InvalidOperationException("Loaded playback did not receive an automation handle.");
        playback.Finished += (_, _) => Playback_Finished(playbackId);

        return true;
    }

    /// <summary>
    /// Handles <see cref="EnsembleManager.EnsembleEnded"/> (framework thread), in this order: settles a song
    /// cut in its silent tail, stops the ensemble clock, pauses and unequips when configured, then lets the
    /// leader advance to the next song.
    /// </summary>
    internal void OnEnsembleEnded()
    {
        // The game ends an ensemble a few seconds after the last sound, so a MIDI file
        // with a long silent tail is cut before Playback.Finished fires. Without this,
        // the song stayed "paused" and auto-advance / song requests stalled.
        TryFinishEnsembleSongEarly();

        // Before pausing: the notes interrupted by Pause must play at once, not go through the compensation buffer.
        _timing.Reset();
        Plugin.RemotePlaybackLifecycle.OnEnsembleStopped();

        if (Plugin.Config.StopPlayingWhenEnsembleEnds)
            Plugin.MidiPlayerControl.Pause();

        // Fallback unequip: catches clients that missed the IPC unequip broadcast
        if (Plugin.Config.UnequipInstrumentsOnEnsembleEnd)
            Plugin.InstrumentSwitcher.SwitchToContinue(0);

        if (EnsembleAutoAdvanceEnabled && DalamudApi.PartyList.IsPartyLeader())
            TryEnsembleAutoAdvance();
    }

    /// <summary>
    /// Called (framework thread) when the game ended the ensemble before Playback.Finished fired.
    /// When every note has already been played, the rest of the file is silence the game
    /// gave up on: the song is treated as finished so auto-advance and song requests
    /// continue. Returns false when notes remain (stopped early on purpose: the performer decides).
    /// </summary>
    private bool TryFinishEnsembleSongEarly()
    {
        if (_ensembleSongFinished)
            return true;

        var playback = _session.Current;
        // The game ended the ensemble on its own; this only decides whether that was the
        // natural end (every note already heard) or an interruption.
        var audioLag = TimeSpan.FromSeconds(Math.Max(0, Plugin.Config.EnsembleIndicatorDelay));
        if (playback == null || !playback.HasPlayedLastNote(audioLag))
            return false;

        var snapshot = Plugin.RemotePlaybackLifecycle.GetSnapshot();
        if (snapshot.PlaybackId is not Guid playbackId ||
            snapshot.State is not (RemotePlaybackState.Playing or RemotePlaybackState.Paused))
        {
            return false;
        }

        // Stop() does not raise Finished, and OnPlaybackCompleted only succeeds once, so a
        // late Playback_Finished for this playback is ignored.
        playback.Stop();
        if (!Plugin.RemotePlaybackLifecycle.OnPlaybackCompleted(playbackId))
            return false;

        DalamudApi.PluginLog.Information(
            "[EnsembleEnd] The ensemble ended during the song's silent tail; treating the song as finished.");
        Plugin.SongRequests.OnCurrentSongFinished();
        Plugin.PlaylistManager.SetCurrentSongAsPlayed();
        _ensembleSongFinished = true;
        return true;
    }

    // Called from OnEnsembleEnded on the leader.
    // Waits SecondsBetweenTracks, then applies PlayMode logic: loads the next song (if applicable),
    // equips instruments and starts a new ensemble ready check.
    private void TryEnsembleAutoAdvance()
    {
        if (!_ensembleSongFinished) return;

        // Marked busy before clearing _ensembleSongFinished so IsBetweenSongs never blinks false.
        Interlocked.Increment(ref _autoAdvanceCount);
        _ensembleSongFinished = false;

        Task.Run(async () =>
        {
            try
            {
                if (!_navigator.CurrentPlaylist?.Songs?.Any() ?? false) return;

                // Flow: song finished -> ensemble stopped + instruments unequipped (MonitorEnsembleState)
                // -> wait SecondsBetweenTracks -> load next song (equips instruments) -> ready check.
                // The wait must come BEFORE loading: LoadPlayback equips the song's instruments
                // (locally and on every synced client), which would skip the unequipped gap.
                var wait = TimeSpan.FromSeconds(Plugin.Config.SecondsBetweenTracks);
                if (wait < MinEnsembleGap) wait = MinEnsembleGap;
                DalamudApi.PluginLog.Information($"[EnsembleEnd] Ensemble ended; next song in {wait.TotalSeconds:F1}s.");
                if (await _waits.EnsembleGap.WaitAsync(wait) == TransitionWaitResult.Canceled) return;

                // The leader picks the index and LoadPlayback(sync: true) broadcasts it so every
                // client lands on the same song. Awaited so the instruments are equipped before
                // the ready check starts.
                var next = ResolveNextSong();
                switch (next.Action)
                {
                    case NextSongAction.Stop:
                        return;

                    case NextSongAction.Replay:
                        // Same song again - no index change needed.
                        break;

                    case NextSongAction.PlayRequest:
                        if (!await Plugin.PlaylistManager.LoadPlayback(next.Index, false, true)) return;
                        break;

                    case NextSongAction.Advance:
                        var nextIndex = Plugin.MidiPlayerControl.GetSongIndex(next.Index, true);
                        if (!await Plugin.PlaylistManager.LoadPlayback(nextIndex, false, true)) return;
                        break;
                }

                _ensemble.EquipInstrumentsAndBeginReadyCheck();
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Error(e, "Unexpected exception in ensemble auto-advance.");
            }
            finally
            {
                Interlocked.Decrement(ref _autoAdvanceCount);
                Plugin.SongRequests.OnSongTransitionStepEnded();
            }
        });
    }
}
