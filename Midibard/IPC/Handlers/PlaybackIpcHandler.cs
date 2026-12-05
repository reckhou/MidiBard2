using System;
using System.IO;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.CharacterControl;
using MidiBard.Control.MidiControl;
using MidiBard.Managers;

namespace MidiBard.Ipc;

/// <summary>Applies the playback messages: song loads, track config, instruments, speed, transpose and seek.</summary>
[AutoConstruct]
internal sealed partial class PlaybackIpcHandler : IIpcHandler
{
    private readonly Configuration _config;
    private readonly IpcProvider _ipc;
    private readonly PlaybackSession _session;
    private readonly PlaylistNavigator _navigator;
    private readonly PlaylistManager _playlistManager;
    private readonly SongLoader _songLoader;
    private readonly SongPlayer _songPlayer;
    private readonly InstrumentSwitcher _instrumentSwitcher;
    private readonly EnsembleManager _ensembleManager;

    [IpcHandle(IpcMessageType.LoadPlaybackIndex)]
    private void HandleLoadPlayback(IpcMessage message)
    {
        _navigator.SelectSong(message.DataStruct<int>());
        _playlistManager.LoadPlayback(null, false, false);
    }

    [IpcHandle(IpcMessageType.UpdateMidiFileConfig)]
    private void HandleUpdateMidiFileConfig(IpcMessage message)
    {
        var midiFileConfig = message.StringData[0].JsonDeserialize<MidiFileConfig>();
        _session.Current.MidiFileConfig = midiFileConfig;
        _session.Current.SyncTrackStatusWithMidiFileConfig();
    }

    [IpcHandle(IpcMessageType.SetInstrument)]
    private void HandleSetInstrument(IpcMessage message)
    {
        var takeout = message.DataStruct<bool>();
        if (!takeout)
        {
            _instrumentSwitcher.SwitchToContinue(0);
            _songPlayer.Stop();
            return;
        }
        _ = ApplyEquipInstrumentAsync();
    }

    private async Task ApplyEquipInstrumentAsync()
    {
        // Wait up to 5 s for an async LoadPlayback to finish before giving up
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!_session.IsLoaded && DateTime.UtcNow < deadline)
            await Task.Delay(100);

        if (!_session.IsLoaded || _session.Current.MidiFileConfig == null)
        {
            var characterName = DalamudApi.PlayerState.CharacterName;
            if (string.IsNullOrEmpty(characterName))
                characterName = "unknown";
            _ipc.ErrPlaybackNull(characterName);
            return;
        }

        uint? instrument = null;
        foreach (var track in _session.Current.MidiFileConfig.Tracks)
        {
            if (track.Enabled && MidiFileConfig.IsCidOnTrack(DalamudApi.PlayerState.ContentId, track, _config.EnsembleMemberConfigs))
            {
                instrument = track.Instrument;
                break;
            }
        }
        if (instrument != null)
            _instrumentSwitcher.SwitchToContinue((uint)instrument);
    }

    [IpcHandle(IpcMessageType.PlaybackSpeed)]
    private void HandlePlaybackSpeed(IpcMessage message)
    {
        _config.PlaySpeed = message.DataStruct<float>();
        if (_session.IsLoaded)
            _session.Current.Speed = _config.PlaySpeed;
    }

    [IpcHandle(IpcMessageType.GlobalTranspose)]
    private void HandleGlobalTranspose(IpcMessage message)
    {
        _session.SetTransposeGlobal(message.DataStruct<int>());
    }

    [IpcHandle(IpcMessageType.MoveToTime)]
    private void HandleMoveToTime(IpcMessage message)
    {
        if (!_session.IsLoaded) return;
        _session.SeekTo(new MetricTimeSpan(message.DataStruct<TimeSpan>()));
    }

    [IpcHandle(IpcMessageType.SendDownloadedSong)]
    private void HandleSendDownloadedSong(IpcMessage message)
    {
        _ = _songLoader.LoadAsync("NONE", new MemoryStream(message.Data));
    }

    [IpcHandle(IpcMessageType.ErrPlaybackNull)]
    private void HandleErrPlaybackNull(IpcMessage message)
    {
        var characterName = message.StringData[0];
        DalamudApi.PluginLog.Warning($"Playback Null on character: {characterName}");
        Chat.PrintError($"Load song failed on character: {characterName}, please try to switch the song again.");
    }

    [IpcHandle(IpcMessageType.ArmHeartbeatSync)]
    private void HandleArmHeartbeatSync(IpcMessage message)
    {
        _ensembleManager.ArmHeartbeatSync(message.DataStruct<uint>());
    }
}
