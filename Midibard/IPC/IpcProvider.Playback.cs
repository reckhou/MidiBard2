using System;

using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;

namespace MidiBard.Ipc;

internal partial class IpcProvider
{
    public void LoadPlayback(int index, bool includeSelf = false)
    {
        if (!DalamudApi.PartyList.IsPartyLeader() || _config.playOnMultipleDevices) return;

        var message = IpcMessage.Create(IpcMessageType.LoadPlaybackIndex, index).Serialize();
        BroadCast(message, includeSelf);
    }

    public void UpdateMidiFileConfig(MidiFileConfig midiFileConfig)
    {
        var message = IpcMessage.Create(IpcMessageType.UpdateMidiFileConfig, midiFileConfig.JsonSerialize()).Serialize();
        BroadCast(message, includeSelf: true);
    }

    public void UpdateInstrument(bool takeout)
    {
        if (!DalamudApi.PartyList.IsPartyLeader() || _config.playOnMultipleDevices) return;

        var message = IpcMessage.Create(IpcMessageType.SetInstrument, takeout).Serialize();
        BroadCast(message, includeSelf: true);
    }

    public void PlaybackSpeed(float playbackSpeed)
    {
        if (!DalamudApi.PartyList.IsPartyLeader()) return;

        var message = IpcMessage.Create(IpcMessageType.PlaybackSpeed, playbackSpeed).Serialize();
        BroadCast(message);
    }

    public void GlobalTranspose(int transpose)
    {
        var message = IpcMessage.Create(IpcMessageType.GlobalTranspose, transpose).Serialize();
        BroadCast(message);
    }

    public void SetPlaybackTime(TimeSpan time)
    {
        var message = IpcMessage.Create(IpcMessageType.MoveToTime, time).Serialize();
        BroadCast(message);
    }

    public void SendDownloadedSong(string filename, byte[] mididata)
    {
        if (!DalamudApi.PartyList.IsPartyLeader() || _config.playOnMultipleDevices) return;

        var message = IpcMessage.Create(IpcMessageType.SendDownloadedSong, mididata).Serialize();
        BroadCast(message);
    }

    public void ErrPlaybackNull(string characterName)
    {
        var message = IpcMessage.Create(IpcMessageType.ErrPlaybackNull, characterName).Serialize();
        BroadCast(message, includeSelf: true);
    }

    // Broadcasts arm-heartbeat-sync to all same-machine clients (includeSelf: true arms the leader too).
    // targetActorId = 0 means "accept the first heartbeat from any valid performer".
    public void ArmHeartbeatSync(uint targetEntityId)
    {
        var message = IpcMessage.Create(IpcMessageType.ArmHeartbeatSync, targetEntityId).Serialize();
        BroadCast(message, includeSelf: true);
    }
}
