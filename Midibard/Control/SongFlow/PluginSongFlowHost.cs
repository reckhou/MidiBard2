using System;
using System.IO;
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
    private const int ChatLoadTimeoutMs = 10000;
    private const int ChatLoadPollMs = 50;

    private readonly Plugin _plugin;
    private readonly PlaybackSession _session;
    private readonly EnsembleTiming _timing;
    private readonly EnsembleController _ensemble;
    private readonly RemotePlaybackLifecycle _lifecycle;
    private readonly PlaylistNavigator _navigator;

    public PluginSongFlowHost(
        Plugin plugin,
        PlaybackSession session,
        EnsembleTiming timing,
        EnsembleController ensemble,
        RemotePlaybackLifecycle lifecycle,
        PlaylistNavigator navigator)
    {
        _plugin = plugin;
        _session = session;
        _timing = timing;
        _ensemble = ensemble;
        _lifecycle = lifecycle;
        _navigator = navigator;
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

    public bool IsPlaybackRunning => _session.IsRunning;

    public void Replay()
    {
        _session.Current.MoveToTime(new MidiTimeSpan(0));
        _plugin.MidiPlayerControl.DoPlay();
    }

    public Task<bool> ChangeSongAsync(int songIndex, bool startPlaying) =>
        _plugin.MidiPlayerControl.ChangeSongAsync(songIndex, startPlaying);

    public int NextIndex(int songIndex) => _plugin.MidiPlayerControl.GetSongIndex(songIndex, true);

    public int PreviousIndex(int songIndex) => _plugin.MidiPlayerControl.GetSongIndex(songIndex, false);

    public bool UsesChatPlaylistSync => UseChatPlaylistSync(_plugin.Config.playOnMultipleDevices, DalamudApi.PartyList.Length);

    internal static bool UseChatPlaylistSync(bool playOnMultipleDevices, int partyMemberCount)
        => playOnMultipleDevices && partyMemberCount > 1;

    public async Task<bool> LoadSongThroughPartyChatAsync(int songIndex)
    {
        var song = _navigator.CurrentPlaylist?.Songs[songIndex].Song;
        var expectedFileName = song == null ? null : Path.GetFileName(song.FilePath);

        _plugin.ChatWatcher.SendSwitchTo(songIndex);

        if (expectedFileName == null)
            return false;

        var deadline = DateTime.UtcNow.AddMilliseconds(ChatLoadTimeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (_navigator.CurrentSongIndex == songIndex &&
                _session.IsLoaded &&
                string.Equals(
                    Path.GetFileName(_session.Current.FilePath),
                    expectedFileName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            await Task.Delay(ChatLoadPollMs);
        }

        return false;
    }

    public Task<bool> LoadSongAsync(int songIndex)
    {
        _plugin.MidiPlayerControl.StopLrc();
        return _plugin.PlaylistManager.LoadPlayback(songIndex);
    }

    public (bool CanStartEnsemble, bool CanPlay) GetStartAvailability()
    {
        var snapshot = _lifecycle.GetSnapshot();
        var availability = PlaybackControlAvailability.Evaluate(
            PlaybackControlAvailability.GetPlayerSnapshot(),
            RemoteControlService.ToControlState(snapshot.State),
            snapshot.PlaybackId.HasValue && snapshot.FileName != null,
            AgentPerformanceMetronome.IsEnsembleModeRunning,
            DalamudApi.PartyList.IsInParty(),
            DalamudApi.PartyList.IsPartyLeader(),
            _plugin.Config.MonitorOnEnsemble,
            _plugin.Config.SyncClients);
        return (availability.CanStartEnsemble, availability.CanPlay);
    }

    public void Play() => _plugin.MidiPlayerControl.Play();

    public void TogglePlayPause() => _plugin.MidiPlayerControl.TogglePlayPause();

    public void StopPlayback() => _plugin.MidiPlayerControl.Stop();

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

    public void BroadcastEquipInstruments() => _ensemble.BroadcastEquipInstruments();

    public void BroadcastUnequipInstruments() => _ensemble.BroadcastUnequipInstruments();

    public void BeginReadyCheck(int delayMs) => _ensemble.BeginReadyCheck(delayMs);
}
