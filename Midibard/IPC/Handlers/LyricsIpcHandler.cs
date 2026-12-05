using Dalamud.Interface.ImGuiNotification;

using MidiBard.Util.Lyrics;

namespace MidiBard.Ipc;

/// <summary>Applies the lyrics messages.</summary>
[AutoConstruct]
internal sealed partial class LyricsIpcHandler : IIpcHandler
{
    private readonly LyricsPlayer _lyricsPlayer;

    [IpcHandle(IpcMessageType.ReloadLyrics)]
    private void HandleReloadLyrics(IpcMessage message)
    {
        var lrcPath = message.StringData[0];
        try
        {
            _lyricsPlayer.LoadLyrics(lrcPath);
            DalamudApi.ShowNotification("Lrc Reloaded " + lrcPath, NotificationType.Info, 5000);
        }
        catch
        {
            DalamudApi.ShowNotification("Error when reloading Lrc " + lrcPath, NotificationType.Error, 5000);
        }
    }
}
