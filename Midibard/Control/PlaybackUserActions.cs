using System;
using System.IO;
using System.Threading.Tasks;

using MidiBard.Control.MidiControl;
using MidiBard.Control.SongFlow;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;
using MidiBard.RemoteControl;
using MidiBard.Structs;

namespace MidiBard.Control;

internal enum PlaybackStartMode
{
    None,
    Solo,
    Ensemble,
}

internal sealed class PlaybackUserActions
{
    private const int ChatLoadTimeoutMs = 10000;
    private const int ChatLoadPollMs = 50;

    private readonly Plugin _plugin;
    private readonly TransitionWaits _waits;

    private readonly PlaybackSession _session;
    private readonly EnsembleController _ensemble;

    private readonly PlaylistNavigator _navigator;

    internal PlaybackUserActions(Plugin plugin, TransitionWaits waits, PlaybackSession session, EnsembleController ensemble, PlaylistNavigator navigator)
    {
        _plugin = plugin;
        _navigator = navigator;
        _session = session;
        _ensemble = ensemble;
        _waits = waits;
    }

    public async Task<bool> LoadPlaylistSong(int songIndex)
    {
        if (AgentPerformanceMetronome.IsEnsembleModeRunning)
            return false;

        var playlist = _navigator.CurrentPlaylist;
        if (playlist == null || songIndex < 0 || songIndex >= playlist.Songs.Count)
            return false;

        if (UseChatPlaylistSync(
                _plugin.Config.playOnMultipleDevices,
                DalamudApi.PartyList.Length))
        {
            var expectedFileName = playlist.Songs[songIndex].Song == null
                ? null
                : Path.GetFileName(playlist.Songs[songIndex].Song.FilePath);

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

        _plugin.MidiPlayerControl.StopLrc();
        return await _plugin.PlaylistManager.LoadPlayback(songIndex);
    }

    public void PlayPause()
    {
        _plugin.MidiPlayerControl.PlayPause();
    }

    public void StopPlayback()
    {
        if (_waits.SongGap.IsWaiting)
            _waits.SongGap.Cancel();
        else
            _plugin.MidiPlayerControl.Stop();

        _ensemble.BroadcastUnequipInstruments();
    }

    /// <summary>
    /// Starts the loaded song the way this client can: an ensemble ready check when it
    /// leads a synchronized party ensemble, otherwise solo playback.
    /// <paramref name="beforeEnsemble"/> runs right before the ready check.
    /// </summary>
    public PlaybackStartMode StartLoadedPlayback(Action? beforeEnsemble = null)
    {
        var snapshot = _plugin.RemotePlaybackLifecycle.GetSnapshot();
        var availability = PlaybackControlAvailability.Evaluate(
            PlaybackControlAvailability.GetPlayerSnapshot(),
            RemoteControlService.ToControlState(snapshot.State),
            snapshot.PlaybackId.HasValue && snapshot.FileName != null,
            AgentPerformanceMetronome.IsEnsembleModeRunning,
            DalamudApi.PartyList.IsInParty(),
            DalamudApi.PartyList.IsPartyLeader(),
            _plugin.Config.MonitorOnEnsemble,
            _plugin.Config.SyncClients);

        if (availability.CanStartEnsemble)
        {
            beforeEnsemble?.Invoke();
            // A song was just loaded, so every client needs its instrument for it.
            _ensemble.EquipInstrumentsAndBeginReadyCheck();
            return PlaybackStartMode.Ensemble;
        }

        if (availability.CanPlay)
        {
            _plugin.MidiPlayerControl.Play();
            return PlaybackStartMode.Solo;
        }

        return PlaybackStartMode.None;
    }

    public void BeginEnsembleReadyCheck()
    {
        if (_plugin.Config.UpdateInstrumentBeforeReadyCheck)
        {
            _ensemble.BroadcastEquipInstruments();
            _ensemble.BeginReadyCheck(
                _plugin.Config.PreReadyCheckDelayMs);
            return;
        }

        _ensemble.BeginReadyCheck();
    }

    internal static bool UseChatPlaylistSync(
        bool playOnMultipleDevices,
        int partyMemberCount)
        => playOnMultipleDevices && partyMemberCount > 1;
}
