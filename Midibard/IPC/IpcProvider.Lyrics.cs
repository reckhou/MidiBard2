namespace MidiBard.Ipc;

internal partial class IpcProvider
{
    public void ReloadLyrics(string lyricsFilePath)
    {
        var message = IpcMessage.Create(IpcMessageType.ReloadLyrics, lyricsFilePath).Serialize();
        BroadCast(message, includeSelf: true);
    }
}
