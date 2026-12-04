using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.MidiControl.PlaybackInstance;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;
using MidiBard.RemoteControl;
using MidiBard.Structs;

namespace MidiBard.Control.MidiControl;

public class FilePlayback
{
    private Plugin Plugin { get; }
    internal float waitProgress = 0;
    internal Status waitStatus = Status.notWaiting;
    public bool IsWaiting => waitStatus == Status.waiting;
    public float GetWaitWaitProgress => waitProgress;
    internal void CancelWaiting() => waitStatus = Status.canceled;
    internal void SkipWaiting() => waitStatus = Status.skipped;

    // Ensemble auto-advance state
    private volatile bool _ensembleSongFinished = false;
    internal float ensembleWaitProgress = 0;
    internal Status ensembleWaitStatus = Status.notWaiting;
    public bool IsEnsembleWaiting => ensembleWaitStatus == Status.waiting || ensembleStopWaitStatus == Status.waiting;
    internal void CancelEnsembleWaiting()
    {
        ensembleWaitStatus = Status.canceled;
        ensembleStopWaitStatus = Status.canceled;
    }
    internal void SkipEnsembleWaiting() => ensembleWaitStatus = Status.skipped;

    // Audio-tail wait between Playback_Finished and StopEnsemble. Kept apart from
    // ensembleWaitStatus so the two waits can never end each other early.
    private float ensembleStopWaitProgress = 0;
    private Status ensembleStopWaitStatus = Status.notWaiting;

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
        IsWaiting || IsEnsembleWaiting || _ensembleSongFinished || Volatile.Read(ref _autoAdvanceCount) > 0;

    /// <summary>
    /// The leader advances an ensemble after each song when the play mode continues, or
    /// when song requests are on (requests play before every play mode, even Single).
    /// </summary>
    internal bool EnsembleAutoAdvanceEnabled =>
        Plugin.Config.EnableEnsemblePlayMode || Plugin.SongRequests.IsEnabled;

    public FilePlayback(Plugin plugin)
    {
        Plugin = plugin;
    }

    private BardPlayback GetPlaybackInstance(MidiFile midifile, string path)
    {
        DalamudApi.PluginLog.Debug($"[LoadPlayback] -> {path} START");
        var stopwatch = Stopwatch.StartNew();
        var playback = Plugin.CurrentBardPlayback.CreatePlayback(midifile, path);

        playback.Speed = Plugin.Config.PlaySpeed;

        DalamudApi.PluginLog.Debug($"[LoadPlayback] -> {path} OK! in {stopwatch.Elapsed.TotalMilliseconds} ms");

        if (Plugin.Config.showNowPlayingInfo)
        {
            DalamudApi.ChatGui.Print($"[MidiBard] Now Playing: {playback.DisplayName}");
        }

        WriteFileInfoToFile();

        return playback;
    }

    private void WriteFileInfoToFile()
    {
        if (!Plugin.Config.EnableNowPlayingFileOutput) return;

        var songName = Plugin.PlaylistManager.GetPostSongName(Plugin.PlaylistManager.CurrentSongIndex);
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
                            $"[EnsembleEnd] MIDI finished {Plugin.EnsembleManager.EnsembleTimer.Elapsed.TotalSeconds:F2}s after ensemble start; " +
                            $"stopping ensemble in {fromSecondsDelay.TotalSeconds:F1}s " +
                            $"(indicator delay {Plugin.Config.EnsembleIndicatorDelay:F1}s + stop delay {Plugin.Config.EnsembleStopDelay:F1}s).");
                        PerformWaiting(fromSecondsDelay, ref ensembleStopWaitProgress, ref ensembleStopWaitStatus);
                        if (ensembleStopWaitStatus == Status.canceled) return;
                        if (!AgentPerformanceMetronome.IsEnsembleModeRunning)
                        {
                            DalamudApi.PluginLog.Warning(
                                "[EnsembleEnd] The ensemble had already ended before MidiBard stopped it " +
                                "(stopped by the game or another player).");
                            return;
                        }
                        DalamudApi.PluginLog.Information("[EnsembleEnd] Stopping ensemble.");
                        Plugin.EnsembleManager.StopEnsemble();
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

                if (!Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Any() ?? false)
                    return;

                Interlocked.Increment(ref _autoAdvanceCount);
                try
                {
                    // Set song as played for solo
                    Plugin.SongRequests.OnCurrentSongFinished();
                    Plugin.PlaylistManager.SetCurrentSongAsPlayed();

                    var fromSeconds = TimeSpan.FromSeconds(Plugin.Config.SecondsBetweenTracks);
                    PerformWaiting(fromSeconds, ref waitProgress, ref waitStatus);
                    if (waitStatus == Status.canceled) return;

                    // Pending song requests win over every play mode (even Single).
                    if (await Plugin.MidiPlayerControl.TryPlayNextRequestAsync(true))
                        return;

                    // Requests-only: an empty queue ends playback instead of continuing the list.
                    if (Plugin.SongRequests.IsRequestsOnly)
                        return;

                    var navigationIndex = Plugin.SongRequests.NavigationBaseIndex(
                        Plugin.PlaylistManager.CurrentSongIndex);

                    switch ((PlayMode)Plugin.Config.PlayMode)
                    {
                        case PlayMode.Single:
                            break;
                        case PlayMode.SingleRepeat:
                            Plugin.CurrentBardPlayback?.MoveToTime(new MidiTimeSpan(0));
                            Plugin.MidiPlayerControl.DoPlay();
                            break;
                        case PlayMode.ListOrdered when navigationIndex >= (Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Count ?? 0) - 1:
                            break;
                        case PlayMode.ListOrdered:
                        case PlayMode.ListRepeat:
                        case PlayMode.Random:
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

    internal async Task<bool> LoadPlayback(string filePath)
    {
        if (!PlaybackControlAvailability.GetPlayerSnapshot().CanPerform)
        {
            DalamudApi.PluginLog.Warning("[LoadPlayback] Bard job is required for performance playback.");
            return false;
        }

        var midiFileService = ServiceContainer.MidiFileService;
        MidiFile midiFile = await Task.Run(() => midiFileService.LoadMidiFile(filePath));

        if (midiFile == null)
        {
            // delete file if can't be loaded(likely to be deleted locally)
            //DalamudApi.PluginLog.Debug($"[LoadPlayback] removing {index}");
            //DalamudApi.PluginLog.Debug($"[LoadPlayback] removing {PlaylistManager.FilePathList[index].path}");
            //PlaylistManager.RemoveSync(index);
            return false;
        }

        var playback = await Task.Run(() => GetPlaybackInstance(midiFile, filePath));
        Plugin.CurrentBardPlayback?.Dispose();
        Plugin.CurrentBardPlayback = playback;

        Plugin.BardPlayDevice.ResetChannelStates();
        // TODO: refactor sync track config flow should be executed here instead of inside WaitSwitchInstrumentForSong

        try
        {
            await Plugin.InstrumentSwitcher.WaitSwitchInstrumentForSong(Path.GetFileNameWithoutExtension(filePath));
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e.ToString());
        }
        finally
        {
            Plugin.LyricsPlayer.LoadLyrics(filePath);
        }

        var duration = playback.GetDuration<MetricTimeSpan>();
        var snapshot = Plugin.RemotePlaybackLifecycle.OnPlaybackLoaded(
            filePath,
            duration == null ? 0 : duration.TotalMicroseconds / 1000);
        var playbackId = snapshot.PlaybackId
            ?? throw new InvalidOperationException("Loaded playback did not receive an automation handle.");
        playback.Finished += (_, _) => Playback_Finished(playbackId);

        return true;
    }

    internal async Task<bool> LoadPlayback(string filename, Stream filePath)
    {
        if (!PlaybackControlAvailability.GetPlayerSnapshot().CanPerform)
        {
            DalamudApi.PluginLog.Warning("[LoadPlayback] Bard job is required for performance playback.");
            return false;
        }

        var midiFileService = ServiceContainer.MidiFileService;
        MidiFile midiFile = await Task.Run(() => midiFileService.LoadMidiFile(filePath));

        if (midiFile == null)
        {
            // delete file if can't be loaded(likely to be deleted locally)
            //DalamudApi.PluginLog.Debug($"[LoadPlayback] removing {index}");
            //DalamudApi.PluginLog.Debug($"[LoadPlayback] removing {PlaylistManager.FilePathList[index].path}");
            //PlaylistManager.RemoveSync(index);
            return false;
        }

        var playback = await Task.Run(() => GetPlaybackInstance(midiFile, null));
        Plugin.CurrentBardPlayback?.Dispose();
        Plugin.CurrentBardPlayback = playback;

        Plugin.BardPlayDevice.ResetChannelStates();

        try
        {
            await Plugin.InstrumentSwitcher.WaitSwitchInstrumentForSong(filename);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e.ToString());
        }

        var duration = playback.GetDuration<MetricTimeSpan>();
        var snapshot = Plugin.RemotePlaybackLifecycle.OnPlaybackLoaded(
            filename,
            duration == null ? 0 : duration.TotalMicroseconds / 1000);
        var playbackId = snapshot.PlaybackId
            ?? throw new InvalidOperationException("Loaded playback did not receive an automation handle.");
        playback.Finished += (_, _) => Playback_Finished(playbackId);

        return true;

    }

    internal enum Status
    {
        notWaiting,
        waiting,
        skipped,
        canceled,
    }

    internal void PerformWaiting(TimeSpan waitTime, ref float progress, ref Status status)
    {
        status = Status.waiting;
        progress = 0;
        var end = DateTime.UtcNow + waitTime;
        try
        {
            while (status == Status.waiting && progress < 1)
            {
                var remain = end - DateTime.UtcNow;
                progress = (float)(1 - remain / waitTime);
                Thread.Sleep(25);
                if (status != Status.waiting) return;
            }
        }
        finally
        {
            progress = 0;
        }

        status = Status.notWaiting;
    }

    /// <summary>
    /// Called (framework thread) when the game ended the ensemble before Playback.Finished fired.
    /// When every note has already been played, the rest of the file is silence the game
    /// gave up on: the song is treated as finished so auto-advance and song requests
    /// continue. Returns false when notes remain (stopped early on purpose: the performer decides).
    /// </summary>
    internal bool TryFinishEnsembleSongEarly()
    {
        if (_ensembleSongFinished)
            return true;

        var playback = Plugin.CurrentBardPlayback;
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

    // Called from EnsembleManager.MonitorEnsembleState after the ensemble ends.
    // Waits SecondsBetweenTracks, then applies PlayMode logic: loads the next song (if applicable),
    // equips instruments and starts a new ensemble ready check.
    internal void TryEnsembleAutoAdvance()
    {
        if (!_ensembleSongFinished) return;

        // Marked busy before clearing _ensembleSongFinished so IsBetweenSongs never blinks false.
        Interlocked.Increment(ref _autoAdvanceCount);
        _ensembleSongFinished = false;

        Task.Run(async () =>
        {
            try
            {
                if (!Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Any() ?? false) return;

                // Flow: song finished -> ensemble stopped + instruments unequipped (MonitorEnsembleState)
                // -> wait SecondsBetweenTracks -> load next song (equips instruments) -> ready check.
                // The wait must come BEFORE loading: LoadPlayback equips the song's instruments
                // (locally and on every synced client), which would skip the unequipped gap.
                var wait = TimeSpan.FromSeconds(Plugin.Config.SecondsBetweenTracks);
                if (wait < MinEnsembleGap) wait = MinEnsembleGap;
                DalamudApi.PluginLog.Information($"[EnsembleEnd] Ensemble ended; next song in {wait.TotalSeconds:F1}s.");
                PerformWaiting(wait, ref ensembleWaitProgress, ref ensembleWaitStatus);
                if (ensembleWaitStatus == Status.canceled) return;

                // Pending song requests win over every play mode. The request is a playlist
                // index, so LoadPlayback(sync: true) keeps every ensemble client on it.
                if (Plugin.SongRequests.TryTakeNextRequestIndex() is int requestIndex)
                {
                    if (!await Plugin.PlaylistManager.LoadPlayback(requestIndex, false, true)) return;
                }
                else if (Plugin.SongRequests.IsRequestsOnly)
                {
                    // Requests-only: an empty queue ends the set instead of continuing the list.
                    return;
                }
                else
                {
                    var navigationIndex = Plugin.SongRequests.NavigationBaseIndex(
                        Plugin.PlaylistManager.CurrentSongIndex);

                    switch ((PlayMode)Plugin.Config.PlayMode)
                    {
                        case PlayMode.Single:
                            return;

                        case PlayMode.SingleRepeat:
                            // Same song again - no index change needed.
                            break;

                        case PlayMode.ListOrdered
                            when navigationIndex >=
                                 (Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Count ?? 0) - 1:
                            return;

                        case PlayMode.ListOrdered:
                        case PlayMode.ListRepeat:
                        case PlayMode.Random:
                            // Leader picks the index and LoadPlayback(sync: true) broadcasts it so
                            // every client lands on the same song. Awaited so the instruments are
                            // equipped before the ready check starts.
                            var nextIndex = Plugin.MidiPlayerControl.GetSongIndex(navigationIndex, true);
                            if (!await Plugin.PlaylistManager.LoadPlayback(nextIndex, false, true)) return;
                            break;
                    }
                }

                Plugin.EnsembleManager.EquipInstrumentsAndBeginReadyCheck();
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
