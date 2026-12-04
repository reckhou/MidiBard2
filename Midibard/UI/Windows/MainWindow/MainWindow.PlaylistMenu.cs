using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

using MidiBard.Resources;
using Dalamud.Interface.Utility.Raii;
using System.Linq;

namespace MidiBard;

public partial class MainWindow
{
    private void DrawPlaylistMenu()
    {
        if (_importHelper.IsImporting)
        {
            DrawImportProgress();
        }

        if (Plugin.Config.TempPlaylistMode)
        {
            ImGuiUtil.DrawColoredBanner("Temp Playlist (not saved)", Style.Colors.Orange);
        }

        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGuiHelpers.ScaledVector2(4, 4)))
        {
            using (ImRaii.Disabled(_importHelper.IsRunning))
            {
                using (ImRaii.Group())
                {
                    if (ImGuiUtil.IconButton(FontAwesomeIcon.Plus, "##btnPlaylistImportFile", Language.main_btn_import_file, size: Style.Dimensions.ButtonLarge))
                        RunImportFileTask();

                    ImGui.SameLine();
                    if (ImGuiUtil.IconButton(FontAwesomeIcon.FolderOpen, "##btnPlaylistImportFolder",
                            Language.main_btn_import_folder, size: Style.Dimensions.ButtonLarge))
                        RunImportFolderTask();
                }
            }

            //-------------------

            ImGui.SameLine();
            Vector4? color = Plugin.Config.enableSearching ? Plugin.Config.themeColor : null;
            if (ImGuiUtil.IconButton(FontAwesomeIcon.Search, "##PlaylistSearchBtn", Language.main_btn_search_playlist, color, size: Style.Dimensions.ButtonLarge))
            {
                Plugin.Config.enableSearching ^= true;
            }

            //-------------------

            ImGui.SameLine();
            ImGuiUtil.IconButton(FontAwesomeIcon.TrashAlt, "##PlaylistClearPlaylistBtn", Language.main_btn_clear_playlist_double_click, size: Style.Dimensions.ButtonLarge);
            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                Plugin.PlaylistManager.Clear();
            }

            //-------------------

            // ImGui.SameLine();
            // var fontAwesomeIcon = Plugin.Config.UseStandalonePlaylistWindow
            //     ? FontAwesomeIcon.Compress
            //     : FontAwesomeIcon.Expand;
            // if (ImGuiUtil.IconButton(fontAwesomeIcon, "##btnPlaylistStandalonePlaylist",
            //         Language.setting_interface_standalone_playlist, size: Style.Dimensions.ButtonLarge))
            // {
            //     Plugin.Config.UseStandalonePlaylistWindow ^= true;
            // }

            //-------------------

            ImGui.SameLine();
            ImGuiUtil.IconButton(FontAwesomeIcon.Eraser, "##ResetPlaylistPlayedStatusBtn", Language.playlist_tooltip_reset_played, size: Style.Dimensions.ButtonLarge);
            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                Plugin.PlaylistManager.ResetAllSongsPlayedStatusSync();
                // reset filter
                Plugin.Config.SearchFilterPlayedOption = FilterPlayedSongOptions.ShowAll;
            }

            //-------------------

            ImGui.SameLine();
            if (ImGuiUtil.IconButton(FontAwesomeIcon.List,
                "#ShowPlaylistsBtn",
                "Playlist Editor",
                size: Style.Dimensions.ButtonLarge)
            )
            {
                Plugin.Windows.Toggle<PlaylistWindow>();
            }
            //-------------------

            ImGui.SameLine();
            if (ImGuiUtil.IconButton(FontAwesomeIcon.Music,
                "##ShowSongCollectionBtn",
                "Song Collection",
                size: Style.Dimensions.ButtonLarge)
            )
            {
                Plugin.Windows.Toggle<SongsWindow>();
            }

            //-------------------

            ImGui.SameLine();
            if (ImGuiUtil.IconButton(FontAwesomeIcon.EllipsisH,
                "##PlaylistMoreContextMenuBtn",
                Language.main_btn_playlist_menu,
                size: Style.Dimensions.ButtonLarge)
            )
            {
                ImGui.OpenPopup("PlaylistPopupMenu");
            }
        }

        DrawMoreMenu();

        if (Plugin.Config.enableSearching)
        {
            DrawPlaylistSearchBar();

            var isPlaylistFilteredWithoutMatches = searchedPlaylistIndexs.Count == 0
                && (Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Count ?? 0) > 0
                && Plugin.Config.enableSearching
                && (!string.IsNullOrEmpty(PlaylistSearchString) || Plugin.Config.SearchFilterPlayedOption != FilterPlayedSongOptions.ShowAll);

            if (isPlaylistFilteredWithoutMatches)
            {
                ImGuiUtil.DrawColoredBanner(Language.playlist_status_no_matches, Style.Colors.RedVivid);
            }
        }
    }

    private void DrawMoreMenu()
    {
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popUp = ImRaii.Popup("PlaylistPopupMenu");
        if (!popUp) return;

        if (ImGui.Checkbox("Temporary Playlist Mode", ref Plugin.Config.TempPlaylistMode))
        {
            Plugin.IpcProvider.SyncAllSettings();

            // If the leader is enabling Temp mode and already has a temp playlist loaded,
            // push it to clients that may have missed the original LoadTempPlaylist broadcast
            // (e.g. clients that connected after the playlist was created).
            if (Plugin.Config.TempPlaylistMode)
            {
                var tempPlaylist = Plugin.PlaylistManager.CurrentPlaylist;
                if (tempPlaylist?.IsTemp == true)
                {
                    var filePaths = tempPlaylist.Songs
                        .Where(s => s.Song?.FilePath != null)
                        .Select(s => s.Song!.FilePath)
                        .ToArray();

                    if (filePaths.Length > 0)
                        Plugin.IpcProvider.LoadTempPlaylist(filePaths);
                }
            }
        }

        ImGuiUtil.ToolTip("Use Temporary Playlist Mode to try out songs without adding them to your song collection");

        ImGui.Separator();

        // if (ImGui.MenuItem("Playlist Editor"))
        // {
        //     Plugin.Windows.Toggle<PlaylistWindow>();
        // }

        // if (ImGui.MenuItem("Song Collection"))
        // {
        //     Plugin.Windows.Toggle<SongsWindow>();
        // }

        if (ImGui.MenuItem("Tags"))
        {
            Plugin.Windows.Toggle<TagsWindow>();
        }

        if (ImGui.MenuItem("Import Rules"))
        {
            Plugin.Windows.Toggle<ExtractionRulesWindow>();
        }

        if (ImGui.MenuItem("Midi Editor"))
        {
            Plugin.Windows.Toggle<MidiEditorWindow>();
        }

        if (ImGui.MenuItem("Backup"))
        {
            Plugin.Windows.Toggle<BackupWindow>();
        }

        ImGui.Separator();

        if (ImGui.MenuItem(Language.window_online_midi_browser))
        {
            Plugin.Windows.Toggle<BardMusicLibraryWindow>();
        }
    }
}
