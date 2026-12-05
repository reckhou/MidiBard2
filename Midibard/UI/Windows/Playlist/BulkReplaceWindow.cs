using System.Collections.Generic;
using System.IO;
using System.Linq;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Playlist;
using MidiBard.Resources;

namespace MidiBard;

internal class BulkReplaceWindow : ThemedWindow
{
    private Configuration Config { get; }
    private WindowManager Windows { get; }
    private FileDialogService FileDialogService { get; }

    private List<Song> _songs = new();
    private string _oldPrefix = string.Empty;
    private string _newPrefix = string.Empty;
    private int _previewCount = -1;
    private readonly SongImportHelper _importHelper;
    private readonly MessageBanner _messageDisplay = new();

    private readonly DatabaseAccessor _database;

    public BulkReplaceWindow(Configuration config, WindowManager windows, FileDialogService fileDialogService, DatabaseAccessor database, SongImportHelper importHelper) : base($"{Plugin.Name} Bulk Replace Path###BulkReplaceWindow")
    {
        _database = database;
        Config = config;
        Windows = windows;
        FileDialogService = fileDialogService;
        _importHelper = importHelper;
        Flags = ImGuiWindowFlags.AlwaysAutoResize;
    }

    public void Open(List<Song> songs)
    {
        ResetState();
        _songs = songs ?? new List<Song>();
        IsOpen = true;
    }

    public override void OnClose()
    {
        ResetState();
        base.OnClose();
    }

    private void ResetState()
    {
        _oldPrefix = string.Empty;
        _newPrefix = string.Empty;
        _previewCount = -1;
        _songs = new List<Song>();
        _importHelper.Cancel();
        _importHelper.OnSyncCompleted = null;
    }

    public override void Draw()
    {
        if (_importHelper.IsImporting)
        {
            ZuneCommon.Ui.ImUi.ProgressBarLabeled(_importHelper.GetProgressValue(), string.Format(Language.playlist_bulk_replacing_progress, _importHelper.CurrentCount, _importHelper.TotalCount), Style.Colors.GrassGreen);
        }
        else
        {
            _messageDisplay.Draw();
        }

        ImGui.Text(Language.playlist_bulk_old_path);
        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * 310);
        if (ImGui.InputText("##BulkReplaceOldPrefix", ref _oldPrefix, 500))
            _previewCount = -1;

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.FolderOpen, "##BtnPickOldPrefix", Language.common_action_change_folder))
            PickFolder(isOldPrefix: true);

        DrawPathValidation(_oldPrefix, checkExists: false);

        ImGui.Text(Language.playlist_bulk_new_path);
        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * 310);
        if (ImGui.InputText("##BulkReplaceNewPrefix", ref _newPrefix, 500))
            _previewCount = -1;

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.FolderOpen, "##BtnPickNewPrefix", Language.common_action_change_folder))
            PickFolder(isOldPrefix: false);

        DrawPathValidation(_newPrefix, checkExists: true);

        ImGui.Spacing();

        if (ImGui.Button($"{Language.common_action_preview}##BulkReplacePreview"))
        {
            if (!string.IsNullOrWhiteSpace(_oldPrefix))
            {
                _previewCount = _songs
                    .Count(s => s.FilePath != null && s.FilePath.StartsWith(_oldPrefix, System.StringComparison.OrdinalIgnoreCase));
            }
        }

        if (_previewCount >= 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Style.Colors.Violet, string.Format(Language.playlist_bulk_songs_updated_preview, _previewCount));
        }

        ImGui.Spacing();

        var applyDisabled = string.IsNullOrWhiteSpace(_oldPrefix)
            || string.IsNullOrWhiteSpace(_newPrefix)
            || !IsValidPathInput(_oldPrefix)
            || !IsValidPathInput(_newPrefix)
            || _importHelper.IsRunning;

        using (ImRaii.Disabled(applyDisabled))
        {
            if (ImGui.Button($"{Language.common_action_apply}##BulkReplaceApply"))
            {
                if (ImGui.GetIO().KeyCtrl)
                    StartBulkReplace(_oldPrefix, _newPrefix);
            }
            ImUi.ToolTip(Language.common_tooltip_confirm);
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Language.common_action_close}##BulkReplaceClose"))
            IsOpen = false;
    }

    private void PickFolder(bool isOldPrefix)
    {
        var current = isOldPrefix ? _oldPrefix : _newPrefix;
        var startPath = Directory.Exists(current) ? current : Config.lastOpenedFolderPath;

        FileDialogService.FileDialogManager.OpenFolderDialog(
            "Select Folder",
            (result, path) =>
            {
                if (!result || !Directory.Exists(path)) return;
                if (isOldPrefix)
                    _oldPrefix = path;
                else
                    _newPrefix = path;
                _previewCount = -1;
            },
            startPath);
    }

    private void StartBulkReplace(string oldPrefix, string newPrefix)
    {
        var matchingSongs = _songs
            .Where(s => s.FilePath != null && s.FilePath.StartsWith(oldPrefix, System.StringComparison.OrdinalIgnoreCase))
            .ToList();

        var count = matchingSongs.Count;
        _importHelper.OnSyncCompleted = () =>
        {
            Windows.RefreshSongWindows();
            _previewCount = -1;
            _messageDisplay.ShowSuccess(string.Format(Language.playlist_bulk_songs_updated_success, count));
        };

        _importHelper.StartSync(matchingSongs, async song =>
        {
            song.FilePath = newPrefix + song.FilePath![oldPrefix.Length..];
            song.IsValid = File.Exists(song.FilePath);
            if (song.IsValid)
                song.FileLastModifiedAt = File.GetLastWriteTime(song.FilePath!);
            song.UpdatedAt = System.DateTime.UtcNow;
            await _database.SongService.UpdateAsync(song);
        });
    }

    private static void DrawPathValidation(string path, bool checkExists)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!IsValidPathInput(path))
        {
            ImGui.TextColored(Style.Colors.Red, Language.playlist_bulk_invalid_path);
            return;
        }
        if (checkExists && !Directory.Exists(path))
            ImGui.TextColored(Style.Colors.Yellow, Language.playlist_bulk_dir_not_found);
    }

    private static bool IsValidPathInput(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { Path.GetFullPath(path); return true; }
        catch { return false; }
    }
}
