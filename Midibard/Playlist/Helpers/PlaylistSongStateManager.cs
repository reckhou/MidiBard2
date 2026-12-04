using System;
using System.Linq;
using System.Threading.Tasks;

namespace MidiBard.Playlist.Helpers;

/// <summary>
/// Manages song state within playlists: add, remove, reorder, mark played.
/// Consolidates local mutations, DB persistence, and IPC broadcasting with flags.
/// </summary>
internal class PlaylistSongStateManager
{
    private readonly CurrentSongController _songController;
    private readonly Plugin _plugin;

    // Callback for IPC broadcast
    private readonly Action<Action> _broadcastToIpc; // Delegate: pass closure with IPC call

    private readonly DatabaseAccessor _database;

    public PlaylistSongStateManager(
        CurrentSongController songController,
        DatabaseAccessor database,
        Plugin plugin,
        Action<Action> broadcastToIpc)
    {
        _songController = songController;
        _database = database;
        _plugin = plugin;
        _broadcastToIpc = broadcastToIpc;
    }

    /// <summary>
    /// Remove song at index from current playlist.
    /// </summary>
    public async Task RemoveSongAsync(Playlist? currentPlaylist, int songIndex, bool persistToDb = true, bool broadcastToIpc = true)
    {
        if (currentPlaylist == null || !currentPlaylist.IsValid)
            return;

        if (!currentPlaylist.IsValidSongIndex(songIndex))
            return;

        try
        {
            // Capture the song being removed to check later if it was current (O(1) identity check)
            PlaylistSong? removedSong = currentPlaylist.Songs[songIndex];
            var removedSongId = removedSong.Song?.Id;

            // 1. Local modification
            if (!currentPlaylist.RemoveSongAt(songIndex))
                return;

            // Adjust current song if needed
            if (_songController.CurrentPlayingSong == removedSong)
            {
                // Current song was removed - move to next available
                _songController.CurrentPlayingSong = songIndex < currentPlaylist.Songs.Count
                    ? currentPlaylist.Songs[songIndex]
                    : currentPlaylist.Songs.LastOrDefault();
            }

            // 2. Persist via service if requested
            if (persistToDb && removedSongId.HasValue)
            {
                var success = await _database.PlaylistSongService.RemoveSongAsync(currentPlaylist.Id, removedSongId.Value);
                if (!success)
                {
                    DalamudApi.PluginLog.Error("[PlaylistManager] Failed to persist song removal");
                    return;
                }
            }

            // 3. Notify other clients if requested
            if (broadcastToIpc)
            {
                _broadcastToIpc(() => _plugin.IpcProvider.RemoveTrackIndex(songIndex));
            }
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[PlaylistSongStateManager] Error removing song at index {songIndex}");
        }
    }

    /// <summary>
    /// Move song from one index to another.
    /// </summary>
    public async Task MoveSongToIndexAsync(Playlist? currentPlaylist, int songIndex, int targetIndex, bool persistToDb = true, bool broadcastToIpc = true)
    {
        if (currentPlaylist == null || !currentPlaylist.IsValid)
            return;

        if (!currentPlaylist.IsValidSongIndex(songIndex))
            return;

        if (songIndex == targetIndex)
            return;

        try
        {
            // Clamp target index
            targetIndex = Math.Clamp(targetIndex, 0, currentPlaylist.Songs.Count - 1);

            // 1. Local modification
            if (!currentPlaylist.MoveSongToIndex(songIndex, targetIndex))
                return;

            // With reference-based tracking, current song identity survives reordering

            // 2. Persist via service if requested
            if (persistToDb)
            {
                var success = await _database.PlaylistSongService.ReorderSongAsync(currentPlaylist.Id, songIndex, targetIndex);
                if (!success)
                {
                    DalamudApi.PluginLog.Error("[PlaylistSongStateManager] Failed to persist song reorder");
                    return;
                }
            }

            // 3. Notify other clients if requested
            if (broadcastToIpc)
            {
                _broadcastToIpc(() => _plugin.IpcProvider.MoveSongToIndex(songIndex, targetIndex));
            }
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[PlaylistSongStateManager] Error moving song from {songIndex} to {targetIndex}");
        }
    }

    /// <summary>
    /// Set played status (played or unplayed) for a song.
    /// </summary>
    public async Task ChangeSongPlayedStatusAsync(Playlist? currentPlaylist, int songIndex, bool isFilePlayed, bool persistToDb = true, bool broadcastToIpc = true, bool incrementPlayCount = false)
    {
        if (currentPlaylist == null || !currentPlaylist.IsValid)
            return;

        if (!currentPlaylist.IsValidSongIndex(songIndex))
            return;

        try
        {
            // 1. Local modification
            if (!currentPlaylist.SetSongPlayedStatus(songIndex, isFilePlayed))
                return;

            // 2. Persist via service if requested
            if (persistToDb)
            {
                var success = await _database.PlaylistSongService.SetSongPlayedStatusAsync(currentPlaylist.Id, songIndex, isFilePlayed, incrementPlayCount);
                if (!success)
                {
                    DalamudApi.PluginLog.Error("[PlaylistSongStateManager] Failed to persist song played status");
                    return;
                }
            }

            // 3. Notify other clients if requested
            if (broadcastToIpc)
            {
                _broadcastToIpc(() => _plugin.IpcProvider.ChangeSongPlayedStatus(songIndex, isFilePlayed));
            }
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, $"[PlaylistSongStateManager] Error changing song played status at index {songIndex}");
        }
    }

    /// <summary>
    /// Reset all songs' played status.
    /// </summary>
    public async Task ResetAllSongsPlayedStatusAsync(Playlist? currentPlaylist, bool persistToDb = true, bool broadcastToIpc = true)
    {
        if (currentPlaylist == null || currentPlaylist.Songs.Count == 0)
            return;

        try
        {
            // 1. Local modification
            currentPlaylist.ResetAllSongsPlayedStatus();

            // 2. Persist via service if requested
            if (persistToDb)
            {
                var success = await _database.PlaylistSongService.ResetAllSongsPlayedStatusAsync(currentPlaylist.Id);
                if (!success)
                {
                    DalamudApi.PluginLog.Error("[PlaylistSongStateManager] Failed to persist reset played status");
                    return;
                }
            }

            // 3. Notify other clients if requested
            if (broadcastToIpc)
            {
                _broadcastToIpc(() => _plugin.IpcProvider.ResetAllSongsPlayedStatus());
            }
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "[PlaylistSongStateManager] Error resetting all songs played status");
        }
    }

    /// <summary>
    /// Sort playlist by custom key function.
    /// </summary>
    public async Task SortByAsync(Playlist? currentPlaylist, Func<PlaylistSong, IComparable>? orderBy = null, bool descending = false)
    {
        if (orderBy == null || currentPlaylist == null) return;
        if (currentPlaylist.Songs == null || currentPlaylist.Songs.Count == 0) return;

        try
        {
            // 1. Local mutation
            currentPlaylist.SortBy(orderBy, descending);

            // 2. Persist via service
            await _database.PlaylistService.UpdateAsync(currentPlaylist);

            // 3. Broadcast to other clients
            _broadcastToIpc(() => _plugin.IpcProvider.LoadPlaylist(currentPlaylist.Id));

            DalamudApi.PluginLog.Debug("[PlaylistSongStateManager] Playlist sorted successfully");
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "Error sorting playlist");
        }
    }

    /// <summary>
    /// Clear all songs from playlist locally and optionally persist.
    /// </summary>
    public void ClearLocal(Playlist? currentPlaylist)
    {
        try
        {
            if (currentPlaylist != null)
            {
                currentPlaylist.Songs.Clear();
                _songController.Clear();
                _broadcastToIpc(() => _plugin.IpcProvider.LoadPlaylist(currentPlaylist.Id));
            }
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex, "Error clearing playlist");
        }
    }

}
