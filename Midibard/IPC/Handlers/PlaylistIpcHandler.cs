namespace MidiBard.Ipc;

/// <summary>Applies the playlist messages: loading a playlist and the changes to its songs.</summary>
[AutoConstruct]
internal sealed partial class PlaylistIpcHandler : IIpcHandler
{
    private readonly PlaylistManager _playlistManager;

    [IpcHandle(IpcMessageType.LoadPlaylist)]
    private void HandleLoadPlaylist(IpcMessage message)
    {
        _ = _playlistManager.LoadPlaylistByIdAsync(message.DataStruct<int>());
    }

    [IpcHandle(IpcMessageType.RemoveTrackIndex)]
    private void HandleRemoveTrackIndex(IpcMessage message)
    {
        _playlistManager.RemoveSongLocal(message.DataStruct<int>());
    }

    [IpcHandle(IpcMessageType.MoveSongToIndex)]
    private void HandleMoveSongToIndex(IpcMessage message)
    {
        var (from, to) = message.DataStruct<(int, int)>();
        _playlistManager.MoveSongToIndexLocal(from, to);
    }

    [IpcHandle(IpcMessageType.ChangeSongPlayedStatus)]
    private void HandleChangeSongPlayedStatus(IpcMessage message)
    {
        var (index, status) = message.DataStruct<(int, bool)>();
        _playlistManager.ChangeSongPlayedStatusLocal(index, status);
    }

    [IpcHandle(IpcMessageType.ResetAllSongsPlayedStatus)]
    private void HandleResetAllSongsPlayedStatus(IpcMessage message)
    {
        _playlistManager.ResetAllSongsPlayedStatusLocal();
    }

    [IpcHandle(IpcMessageType.LoadTempPlaylist)]
    private void HandleLoadTempPlaylist(IpcMessage message)
    {
        _ = _playlistManager.LoadTempPlaylistAsync(message.StringData);
    }
}
