using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;


namespace MidiBard;

internal partial class MainWindow
{
    private async Task RunImportDialogAsync(Func<Task<IEnumerable<string>?>> getFilesAsync)
    {
        if (_importHelper.IsRunning) return;
        try
        {
            var files = await getFilesAsync();
            if (files != null)
                StartImportToCurrentPlaylist(files);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error($"Error when importing: {e}");
        }
    }

    /// <summary>
    /// Import goes to the in-memory temp playlist when the current playlist is not a saved one
    /// (the temp playlist, or the in-memory fallback): adding to the DB would only reach the
    /// song collection, since there is no saved playlist to add the songs to.
    /// Temp mode mirrors the current playlist, so this also covers Temp mode.
    /// </summary>
    private bool ImportToTempPlaylist =>
        _navigator.CurrentPlaylist is not { IsTemp: false, Id: > 0 };

    public async void RunImportFileTask() =>
        await (ImportToTempPlaylist
            ? RunQuickLoadDialogAsync(_importHelper.GetMidiFilesFromFileDialogAsync)
            : RunImportDialogAsync(_importHelper.GetMidiFilesFromFileDialogAsync));

    public async void RunImportFolderTask() =>
        await (ImportToTempPlaylist
            ? RunQuickLoadDialogAsync(_importHelper.GetMidiFilesFromFolderDialogAsync)
            : RunImportDialogAsync(_importHelper.GetMidiFilesFromFolderDialogAsync));

    public async void RunQuickLoadFileTask() =>
        await RunQuickLoadDialogAsync(_importHelper.GetMidiFilesFromFileDialogAsync);

    public async void RunQuickLoadFolderTask() =>
        await RunQuickLoadDialogAsync(_importHelper.GetMidiFilesFromFolderDialogAsync);

    private async Task RunQuickLoadDialogAsync(Func<Task<IEnumerable<string>?>> getFilesAsync)
    {
        if (_importHelper.IsRunning) return;
        try
        {
            var files = await getFilesAsync();
            if (files != null)
            {
                var fileList = files.ToArray();
                if (fileList.Length > 0)
                {
                    _importHelper.SetProgress(0, fileList.Length);
                    var progress = new Progress<(int current, int total)>(p =>
                    {
                        if (_importHelper.IsRunning) _importHelper.SetProgress(p.current, p.total);
                    });
                    try
                    {
                        await PlaylistManager.LoadTempPlaylistAsync(fileList, progress);
                        IpcProvider.LoadTempPlaylist(fileList);
                    }
                    finally
                    {
                        _importHelper.StopProgress();
                    }
                }
            }
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error($"Error when quick loading: {e}");
        }
    }

    private void StartImportToCurrentPlaylist(IEnumerable<string> files)
    {
        var currentPlaylist = _navigator.CurrentPlaylist;
        if (currentPlaylist == null || !currentPlaylist.IsValid || currentPlaylist.IsTemp || currentPlaylist.Id <= 0)
        {
            DalamudApi.PluginLog.Warning("[MainWindow] Cannot import - no saved current playlist");
            return;
        }

        var playlistId = currentPlaylist.Id;
        var existingSongIds = currentPlaylist.Songs
            .Select(ps => ps.Song?.Id ?? 0)
            .Where(id => id > 0)
            .ToHashSet();
        var baseOrder = currentPlaylist.Songs.Count;

        _importHelper.OnImportCompleted = async () =>
        {
            await PlaylistManager.ReloadAsync();
            // Broadcast to other clients so they also pick up the new songs
            IpcProvider.LoadPlaylist(playlistId);
        };

        _importHelper.StartImport(files, async (filePath, _) =>
        {
            var song = await _database.SongRepository.GetByFilePathAsync(filePath);
            if (song == null) return;

            if (!existingSongIds.Contains(song.Id))
            {
                var order = baseOrder + _importHelper.CurrentCount;
                await _database.PlaylistRepository.AddSongToPlaylistAsync(playlistId, song.Id, order);
                existingSongIds.Add(song.Id);
            }
        });
    }

    private void DrawImportProgress()
    {
        var value = _importHelper.TotalCount > 0 ? _importHelper.GetProgressValue() : -1f;
        var text = _importHelper.TotalCount > 0 ? _importHelper.GetProgressText() : "Loading...";

        ZuneCommon.Ui.ImUi.ProgressBarLabeled(value, text, Style.Colors.GrassGreen);

        if (ImUi.ButtonStyled("Cancel##MainWindowImport", ImUiTone.Danger))
            _importHelper.Cancel();
    }
}
