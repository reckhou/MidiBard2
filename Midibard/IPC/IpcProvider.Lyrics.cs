using Dalamud.Interface.ImGuiNotification;

namespace MidiBard.Ipc;

internal partial class IpcProvider
{
    public void ReloadLyrics(string lyricsFilePath)
    {
        var message = IpcMessage.Create(IpcMessageType.ReloadLyrics, lyricsFilePath).Serialize();
        BroadCast(message, includeSelf: true);
    }

    [IpcHandle(IpcMessageType.ReloadLyrics)]
    private void HandleReloadLyrics(IpcMessage message)
    {
        var lrcPath = message.StringData[0];
        try
        {
            Plugin.LyricsPlayer.LoadLyrics(lrcPath);
            DalamudApi.ShowNotification("Lrc Reloaded " + lrcPath, NotificationType.Info, 5000);
        }
        catch
        {
            DalamudApi.ShowNotification("Error when reloading Lrc " + lrcPath, NotificationType.Error, 5000);
        }
    }
}
