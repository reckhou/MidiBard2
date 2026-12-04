using System;
using System.IO;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Resources;

namespace MidiBard;

public sealed class StreamSupportWidget : Widget
{
    private readonly Plugin _plugin;

    public StreamSupportWidget(Plugin plugin)
    {
        _plugin = plugin;
    }

    public override void Draw()
    {
        var cfg = _plugin.Config;

        using (ImUi.Card("Now Playing", FontAwesomeIcon.FileAlt))
        {
            if (ImGui.Checkbox(Language.setting_pref_stream_wite_song_name_to_file, ref cfg.EnableNowPlayingFileOutput))
                _plugin.IpcProvider.SyncAllSettings();

            ImGui.Text(Language.common_output_folder_label);
            var folder = Path.GetDirectoryName(cfg.NowPlayingFilePath) ?? "";
            using (ImRaii.Disabled())
                ImGui.InputText("##NowPlayingFolderPath", ref folder, 512, ImGuiInputTextFlags.ReadOnly);

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.Folder, "##BtnPickNowPlayingFolder", Language.common_action_change_folder))
                _ = PickFolderAsync();

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.FolderOpen, "##BtnOpenNowPlayingFolder", Language.common_action_open_folder))
                WindowsApi.OpenFolder(Path.GetDirectoryName(cfg.NowPlayingFilePath));

            ImGui.Text(Language.common_file_name_label);
            var fileName = Path.GetFileName(cfg.NowPlayingFilePath);
            ImGui.InputText("##NowPlayingFileName", ref fileName, 256);
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                var valid = string.IsNullOrWhiteSpace(fileName)
                    ? "midibard-now-playing.txt"
                    : !fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                        ? fileName.TrimEnd('.') + ".txt"
                        : fileName;
                cfg.NowPlayingFilePath = Path.Combine(folder, valid);
                _plugin.IpcProvider.SyncAllSettings();
            }

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.File, "##BtnOpenNowPlayingFile", Language.common_action_open_file))
                WindowsApi.OpenFile(cfg.NowPlayingFilePath);
        }
    }

    private async Task PickFolderAsync()
    {
        var tcs = new TaskCompletionSource<string?>();
        var currentFolder = Path.GetDirectoryName(_plugin.Config.NowPlayingFilePath) ?? "";

        _plugin.FileDialogService.FileDialogManager.OpenFolderDialog(
            "Select Now Playing Output Folder",
            (result, path) => tcs.TrySetResult(result && Directory.Exists(path) ? path : null),
            currentFolder);

        var selected = await tcs.Task;
        if (selected == null) return;

        var currentFileName = Path.GetFileName(_plugin.Config.NowPlayingFilePath);
        _plugin.Config.NowPlayingFilePath = Path.Combine(selected, currentFileName);
        _plugin.IpcProvider.SyncAllSettings();
    }
}
