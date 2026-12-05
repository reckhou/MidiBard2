using System;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.MidiControl;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;
using MidiBard.RemoteControl;
using MidiBard.Structs;

namespace MidiBard.Control.SongFlow;

/// <summary>
/// <see cref="ISongFlowHost"/> over the plugin's services.
/// </summary>
/// <remarks>
/// Transition (refactor phase 3g): song requests, the playlist manager, MidiPlayerControl and the instrument
/// switcher are still read from <see cref="Plugin"/>, which resolves them before any song can finish.
/// </remarks>
internal sealed class PluginSongFlowHost : ISongFlowHost
{
    private readonly Plugin _plugin;
    private readonly PlaybackSession _session;
    private readonly EnsembleTiming _timing;
    private readonly EnsembleController _ensemble;
    private readonly RemotePlaybackLifecycle _lifecycle;

    public PluginSongFlowHost(
        Plugin plugin,
        PlaybackSession session,
        EnsembleTiming timing,
        EnsembleController ensemble,
        RemotePlaybackLifecycle lifecycle)
    {
        _plugin = plugin;
        _session = session;
        _timing = timing;
        _ensemble = ensemble;
        _lifecycle = lifecycle;
    }

    public bool IsEnsembleRunning => AgentPerformanceMetronome.IsEnsembleModeRunning;

    public bool IsInParty => DalamudApi.PartyList.IsInParty();

    public bool IsPartyLeader => DalamudApi.PartyList.IsPartyLeader();

    public TimeSpan EnsembleElapsed => _timing.Elapsed;

    public bool SongRequestsEnabled => _plugin.SongRequests.IsEnabled;

    public bool SongRequestsOnly => _plugin.SongRequests.IsRequestsOnly;

    public int? TakeNextSongRequest() => _plugin.SongRequests.TryTakeNextRequestIndex();

    public int NavigationBaseIndex(int currentIndex) => _plugin.SongRequests.NavigationBaseIndex(currentIndex);

    public void OnTransitionStepEnded() => _plugin.SongRequests.OnSongTransitionStepEnded();

    public bool CompletePlayback(Guid playbackId) => _lifecycle.OnPlaybackCompleted(playbackId);

    public bool TryCompletePlaybackEarly(TimeSpan audioLag)
    {
        var playback = _session.Current;
        if (playback == null || !playback.HasPlayedLastNote(audioLag))
            return false;

        var snapshot = _lifecycle.GetSnapshot();
        if (snapshot.PlaybackId is not Guid playbackId ||
            snapshot.State is not (RemotePlaybackState.Playing or RemotePlaybackState.Paused))
        {
            return false;
        }

        // Stop() does not raise Finished, and OnPlaybackCompleted only succeeds once, so a
        // late Finished for this playback is ignored.
        playback.Stop();
        return _lifecycle.OnPlaybackCompleted(playbackId);
    }

    public void OnSongFinished()
    {
        _plugin.SongRequests.OnCurrentSongFinished();
        _plugin.PlaylistManager.SetCurrentSongAsPlayed();
    }

    public void Replay()
    {
        _session.Current.MoveToTime(new MidiTimeSpan(0));
        _plugin.MidiPlayerControl.DoPlay();
    }

    public Task PlayRequestAsync(int songIndex) => _plugin.MidiPlayerControl.PlayRequestAsync(songIndex, true);

    public Task PlayNextAsync() => _plugin.MidiPlayerControl.NextAsync(true);

    public int NextIndex(int songIndex) => _plugin.MidiPlayerControl.GetSongIndex(songIndex, true);

    // sync: the leader's index is broadcast so every client lands on the same song.
    public Task<bool> LoadSongForEnsembleAsync(int songIndex) => _plugin.PlaylistManager.LoadPlayback(songIndex, false, true);

    public void Pause() => _plugin.MidiPlayerControl.Pause();

    public void StopEnsemble() => _ensemble.Stop();

    public void OnEnsembleStopped()
    {
        _timing.Reset();
        _lifecycle.OnEnsembleStopped();
    }

    public void UnequipInstrument() => _plugin.InstrumentSwitcher.SwitchToContinue(0);

    public void EquipInstrumentsAndBeginReadyCheck() => _ensemble.EquipInstrumentsAndBeginReadyCheck();
}
