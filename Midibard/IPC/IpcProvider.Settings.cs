using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;

namespace MidiBard.Ipc;

internal partial class IpcProvider
{
    public void SyncAllSettings()
    {
        _config.Save();
        if (!DalamudApi.PartyList.IsPartyLeader()) return;
        var message = IpcMessage.Create(
            IpcMessageType.SyncAllSettings,
            _config.JsonSerialize(),
            _config.SaveConfigAfterSync.ToString()
        ).Serialize();
        BroadCast(message, includeSelf: false);
    }

    public void UpdateDefaultPerformer(DefaultPerformer defaultPerformer)
    {
        var message = IpcMessage.Create(IpcMessageType.UpdateDefaultPerformer, defaultPerformer.JsonSerialize()).Serialize();
        BroadCast(message, includeSelf: true);
    }

    public void SetOption(string option, int value, bool includeSelf)
    {
        var message = IpcMessage.Create(IpcMessageType.SetOption, option, value.ToString()).Serialize();
        BroadCast(message, includeSelf: includeSelf);
    }

    public void ShowWindow(WindowsApi.ShowWindowCommand option)
    {
        var message = IpcMessage.Create(IpcMessageType.ShowWindow, option).Serialize();
        BroadCast(message);
    }
}
