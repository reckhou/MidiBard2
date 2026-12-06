using System;
using System.IO;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.CharacterControl;
using MidiBard.Control.MidiControl;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;
using MidiBard.RemoteControl;
using MidiBard.Structs;

namespace MidiBard.Control.SongFlow;

/// <summary>
/// <see cref="ISongFlowHost"/> over the plugin's services.
/// </summary>
internal sealed class PluginSongFlowHost : ISongFlowHost
{
    private const int ChatLoadTimeoutMs = 10000;
    private const int ChatLoadPollMs = 50;

    private readonly Configuration _config;
    private readonly PlaybackSession _session;
    private readonly EnsembleTiming _timing;
    private readonly EnsembleController _ensemble;
    private readonly RemotePlaybackLifecycle _lifecycle;
    private readonly PlaylistNavigator _navigator;
    private readonly PlaylistManager _playlistManager;
    private readonly SongPlayer _songPlayer;
    private readonly InstrumentSwitcher _instrumentSwitcher;
    // Lazy: both depend on SongFlowCoordinator, which depends on this host
    private readonly Lazy<SongRequestService> _songRequests;
    private readonly Lazy<ChatWatcher> _chatWatcher;

    public PluginSongFlowHost(
        Configuration config,
        PlaybackSession session,
        EnsembleTiming timing,
        EnsembleController ensemble,
        RemotePlaybackLifecycle lifecycle,
        PlaylistNavigator navigator,
        PlaylistManager playlistManager,
        SongPlayer songPlayer,
        InstrumentSwitcher instrumentSwitcher,
        Lazy<SongRequestService> songRequests,
        Lazy<ChatWatcher> chatWatcher)
    {
        _config = config;
        _playlistManager = playlistManager;
        _songPlayer = songPlayer;
        _instrumentSwitcher = instrumentSwitcher;
        _songRequests = songRequests;
        _chatWatcher = chatWatcher;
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

    public bool SongRequestsEnabled => _songRequests.Value.IsEnabled;

    public bool SongRequestsOnly => _songRequests.Value.IsRequestsOnly;

    public int? TakeNextSongRequest() => _songRequests.Value.TryTakeNextRequestIndex();

    public int NavigationBaseIndex(int currentIndex) => _songRequests.Value.NavigationBaseIndex(currentIndex);

    public void OnTransitionStepEnded() => _songRequests.Value.OnSongTransitionStepEnded();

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
        _songRequests.Value.OnCurrentSongFinished();
        _playlistManager.SetCurrentSongAsPlayed();
    }

    public bool IsPlaybackRunning => _session.IsRunning;

    public void Replay()
    {
        _session.Current.MoveToTime(new MidiTimeSpan(0));
        _songPlayer.DoPlay();
    }

    public Task<bool> ChangeSongAsync(int songIndex, bool startPlaying) =>
        _songPlayer.ChangeSongAsync(songIndex, startPlaying);

    public int NextIndex(int songIndex) => _navigator.StepIndex(songIndex, (PlayMode)_config.PlayMode, true);

    public int PreviousIndex(int songIndex) => _navigator.StepIndex(songIndex, (PlayMode)_config.PlayMode, false);

    public bool UsesChatPlaylistSync => UseChatPlaylistSync(_config.playOnMultipleDevices, DalamudApi.PartyList.Length);

    internal static bool UseChatPlaylistSync(bool playOnMultipleDevices, int partyMemberCount)
        => playOnMultipleDevices && partyMemberCount > 1;

    public async Task<bool> LoadSongThroughPartyChatAsync(int songIndex)
    {
        var song = _navigator.CurrentPlaylist?.Songs[songIndex].Song;
        var expectedFileName = song == null ? null : Path.GetFileName(song.FilePath);

        _chatWatcher.Value.SendSwitchTo(songIndex);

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
        _songPlayer.StopLrc();
        return _playlistManager.LoadPlayback(songIndex);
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
            _config.MonitorOnEnsemble,
            _config.SyncClients);
        return (availability.CanStartEnsemble, availability.CanPlay);
    }

    public void Play() => _songPlayer.Play();

    public void TogglePlayPause() => _songPlayer.TogglePlayPause();

    public void StopPlayback() => _songPlayer.Stop();

    // sync: the leader's index is broadcast so every client lands on the same song.
    public Task<bool> LoadSongForEnsembleAsync(int songIndex) => _playlistManager.LoadPlayback(songIndex, false, true);

    public void Pause() => _songPlayer.Pause();

    public void StopEnsemble() => _ensemble.Stop();

    public void OnEnsembleStopped()
    {
        _timing.Reset();
        _lifecycle.OnEnsembleStopped();
    }

    public void UnequipInstrument() => _instrumentSwitcher.SwitchToContinue(0);

    public void EquipInstrumentsAndBeginReadyCheck() => _ensemble.EquipInstrumentsAndBeginReadyCheck();

    public void BroadcastEquipInstruments() => _ensemble.BroadcastEquipInstruments();

    public void BroadcastUnequipInstruments() => _ensemble.BroadcastUnequipInstruments();

    public void BeginReadyCheck(int delayMs) => _ensemble.BeginReadyCheck(delayMs);
}
