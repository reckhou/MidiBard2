namespace MidiBard.Ipc;

internal partial class IpcProvider
{
    public void LoadPlaylist(int playlistId)
    {
        var message = IpcMessage.Create(IpcMessageType.LoadPlaylist, playlistId).Serialize();
        BroadCast(message);
    }

    public void RemoveTrackIndex(int songIndex)
    {
        var message = IpcMessage.Create(IpcMessageType.RemoveTrackIndex, songIndex).Serialize();
        BroadCast(message);
    }

    public void MoveSongToIndex(int songIndex, int targetIndex)
    {
        var message = IpcMessage.Create(IpcMessageType.MoveSongToIndex, (songIndex, targetIndex)).Serialize();
        BroadCast(message);
    }

    public void ChangeSongPlayedStatus(int songIndex, bool newStatus)
    {
        var message = IpcMessage.Create(IpcMessageType.ChangeSongPlayedStatus, (songIndex, newStatus)).Serialize();
        BroadCast(message);
    }

    public void ResetAllSongsPlayedStatus()
    {
        var message = IpcMessage.Create(IpcMessageType.ResetAllSongsPlayedStatus).Serialize();
        BroadCast(message);
    }

    public void LoadTempPlaylist(string[] filePaths)
    {
        var message = IpcMessage.Create(IpcMessageType.LoadTempPlaylist, filePaths).Serialize();
        BroadCast(message);
    }
}
