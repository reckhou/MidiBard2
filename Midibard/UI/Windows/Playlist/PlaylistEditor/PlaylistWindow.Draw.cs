using System;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Extensions.Time;
using MidiBard.Resources;

namespace MidiBard;

public partial class PlaylistWindow
{
    public override void Draw()
    {
        DrawMenuBar();
        if (_pendingPopup != null) { ImGui.OpenPopup(_pendingPopup); _pendingPopup = null; }
        DrawColumnsPopup();
        // Show import progress if importing
        if (_importHelper.IsImporting)
        {
            DrawImportProgress();
        }

        // Display message if there's one
        _messageDisplay.Draw();

        // if (_isLoading)
        // {
        //     ImGuiUtil.DrawColoredBanner("Loading...", Style.Colors.Violet);
        //     return;
        // }

        if (_showPlaylistEditorLeftPanel)
        {
            // Calculate resizable panel width
            var totalAvail = ImGui.GetContentRegionAvail().X;
            var minPanelPx = 120f * ImGuiHelpers.GlobalScale;
            var maxPanelPx = MathF.Max(minPanelPx, totalAvail - minPanelPx);
            _leftPanelWidth = MathF.Max(minPanelPx, MathF.Min(_leftPanelWidth, maxPanelPx));

            // Left panel - Playlist list
            using (ImRaii.Child("##PlaylistTabs", ImGuiHelpers.ScaledVector2(_leftPanelWidth, -1), true))
            {
                DrawLeftPanel();
            }

            // Splitter for resizing
            ImGui.SameLine();
            DrawSplitter(ref _leftPanelWidth, minPanelPx, maxPanelPx);

            ImGui.SameLine();
        }

        // Right panel - Playlist details
        ImGui.BeginChild("PlaylistDetails", ImGuiHelpers.ScaledVector2(-1, -1), true);
        if (_selectedPlaylist != null)
        {
            DrawRightPanel();
        }
        else
        {
            ImGui.Text("Select a playlist to view details");
        }

        ImGui.EndChild();
    }

    private void DrawMenuBar()
    {
        using (ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor))
        {
            using (ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1))
            {
                using var menuBar = ImRaii.MenuBar();
                if (!menuBar) return;

                DrawFileMenu();

                if (ImGui.MenuItem(Language.playlist_menu_song_collection))
                    Plugin.Windows.Toggle<SongsWindow>();

                if (ImGui.MenuItem(Language.playlist_menu_tags))
                    Plugin.Windows.Toggle<TagsWindow>();

                if (ImGui.MenuItem(Language.playlist_menu_columns))
                    OpenPopup("PlaylistColumnsPopup");
            }
        }
    }

    private void DrawSongCounter()
    {
        var btnLabel = $"{Language.common_label_songs}: {PlaylistSongs.Count} {Language.common_label_duration}: {_playlistTotalDuration.GetDurationString()}";
        var btnWidth = ImGui.CalcTextSize(btnLabel).X + ImGui.GetStyle().FramePadding.X * 2;
        ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - btnWidth - 10 * ImGuiHelpers.GlobalScale);
        using (ImRaii.PushColor(ImGuiCol.Button, Style.Components.ButtonBlueNormal)
            .Push(ImGuiCol.ButtonHovered, Style.Components.ButtonBlueNormal)
            .Push(ImGuiCol.ButtonActive, Style.Components.ButtonBlueNormal))
        {
            ImGui.Button($"{btnLabel}##PlaylistInfo");
        }
    }

    private void DrawFileMenu()
    {
        using var menu = ImRaii.Menu(Language.playlist_menu_file);
        if (!menu) return;

        ImGuiUtil.TextIcon(FontAwesomeIcon.FileImport);
        ImGui.SameLine();
        if (ImGui.Selectable(Language.playlist_menu_import_rules))
            Plugin.Windows.Toggle<ExtractionRulesWindow>();
        ImGuiUtil.ToolTip(Language.playlist_menu_import_rules_tooltip);

        ImGuiUtil.TextIcon(FontAwesomeIcon.FileExport);
        ImGui.SameLine();
        if (ImGui.Selectable(Language.playlist_menu_export))
        {
            if (_selectedPlaylist != null)
                Plugin.Windows.Get<ExportWindow>().OpenForPlaylist(_selectedPlaylist.Name, PlaylistSongs);
        }

        ImGui.Separator();

        ImGuiUtil.TextIcon(FontAwesomeIcon.FileImport);
        ImGui.SameLine();
        if (ImGui.Selectable(Language.playlist_menu_import_json))
            RunImportOldPlaylistTask();
    }

    private void DrawImportProgress()
    {
        ZuneCommon.Ui.ImUi.ProgressBarLabeled(_importHelper.GetProgressValue(), _importHelper.GetProgressText(), Style.Colors.GrassGreen);

        if (ImGuiUtil.DangerButton(Language.common_action_cancel))
            CancelImport();
    }
}
