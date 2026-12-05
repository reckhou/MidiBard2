using System;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Resources;

namespace MidiBard;

internal partial class PlaylistWindow
{
    private void DrawSplitter(ref float leftWidth, float minWidth, float maxWidth)
    {
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(0, 0)))
        {
            ImGui.InvisibleButton("##PlaylistSplitter", ImGuiHelpers.ScaledVector2(5, -1));
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);

            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                var io = ImGui.GetIO();
                leftWidth += io.MouseDelta.X;
                leftWidth = MathF.Max(minWidth, MathF.Min(leftWidth, maxWidth));
            }
        }
    }

    private void DrawLeftPanel()
    {
        // fixed header
        using (ImRaii.Group())
        {
            if (ImUi.IconButtonStyled(FontAwesomeIcon.Plus, ImUiTone.Primary, "##NewPlaylistBtn", Language.playlist_new_name))
            {
                ImGui.OpenPopup("##NewPlaylistPopup");
            }

            // Search playlists
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##PlaylistSearchInput", Language.common_label_search, ref _playlistSearch, 150, ImGuiInputTextFlags.AutoSelectAll))
            {
                SearchPlaylists();
            }
            DrawNewPlaylistPopup();
        }
        ImGui.Separator();

        ImGui.Text(Language.playlist_label_playlists);
        ImGui.Spacing();

        // Draw playlist list using indexes
        ImGui.BeginChild("##PlaylistScrolableArea");
        for (var i = 0; i < _playlistSearchIndexes.Count; i++)
        {
            var idx = _playlistSearchIndexes[i];
            var playlist = _playlists[idx];
            if (ImGui.Selectable($"{playlist.Name}##Song_{playlist.Id}", _selectedPlaylist?.Id == playlist.Id))
            {
                _selectedPlaylist = playlist;
                _ = LoadPlaylistSongsAsync(playlist.Id);
            }
        }
        ImGui.EndChild();
    }

    private void DrawRightPanel()
    {
        // Fixed header at top
        using (ImRaii.Group())
        {
            DrawRightPanelHeader();
        }

        // Scrollable content area with songs table
        DrawRightPanelContent();

        // Popups must be outside BeginChild to work properly
        DrawClearPlaylistPopup();
        DrawEditPlaylistPopup();
    }

    private void DrawRightPanelHeader()
    {
        if (ImUi.IconButton(FontAwesomeIcon.Bars, "##ShowLeftPanelBtn", Language.playlist_tooltip_toggle_panel))
        {
            _showPlaylistEditorLeftPanel = !_showPlaylistEditorLeftPanel;
        }

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, "##DeletePlaylistBtn", Language.playlist_delete))
        {
            if (ImGui.GetIO().KeyCtrl)
            {
                DeleteSelectedPlaylistAsync();
            }
        }
        ImUi.ToolTip(Language.common_tooltip_confirm);

        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.Edit, "##EditPlaylistBtn", Language.playlist_tooltip_edit_name))
        {
            if (_selectedPlaylist != null)
            {
                _editPlaylistName = _selectedPlaylist.Name ?? string.Empty;
                ImGui.OpenPopup("##EditPlaylistPopup");
            }
        }

        ImGui.SameLine();
        // Playlist header with delete button
        ImGui.Text($"{Language.playlist_label_playlist_prefix}{_selectedPlaylist?.Name}");
        ImGui.Separator();

        // Import buttons + column visibility button
        DrawMenuButtons();

        ImGui.Spacing();
        ImGui.Separator();

        // Search for songs
        if (ImUi.IconButtonStyled(FontAwesomeIcon.Sync, ImUiTone.Success, "##ReloadPlaylistSongsBtn", Language.playlist_tooltip_reload_songs))
        {
            if (_selectedPlaylist != null)
                _ = LoadPlaylistSongsAsync(_selectedPlaylist.Id);
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##PlaylistSearchSongInput", Language.common_label_search, ref _songSearch, 250, ImGuiInputTextFlags.AutoSelectAll))
            SearchSongs();

        ImGui.Separator();
        ImGui.Spacing();
        // ImGuiHelpers.ScaledDummy(0, 5);
    }

    private void DrawRightPanelContent()
    {
        if (_isLoading)
        {
            // ImUi.DrawColoredBanner("Loading...", Style.Colors.Violet);
            return;
        }
        DrawSongList();
    }
}
