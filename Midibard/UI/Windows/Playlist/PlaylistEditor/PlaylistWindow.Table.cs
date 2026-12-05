using System;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Playlist;
using MidiBard.Resources;
using MidiBard.Structs;
using MidiBard.Util.Lyrics;

namespace MidiBard;

internal partial class PlaylistWindow
{
    private void DrawColumnsPopup()
    {
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popUp = ImRaii.Popup("PlaylistColumnsPopup");
        if (!popUp) return;

        ImGui.Text(Language.playlist_col_popup_title);
        ImGui.Separator();
        if (ImGui.Checkbox(Language.common_label_name, ref Config.PlaylistWindowColumns.Name)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.common_label_artist, ref Config.PlaylistWindowColumns.Artist)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.common_label_year, ref Config.PlaylistWindowColumns.Year)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.common_label_duration, ref Config.PlaylistWindowColumns.Duration)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.common_label_play_count, ref Config.PlaylistWindowColumns.PlayCount)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.playlist_col_last_played, ref Config.PlaylistWindowColumns.LastPlayed)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.common_label_played, ref Config.PlaylistWindowColumns.Played)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.common_label_rating, ref Config.PlaylistWindowColumns.Rating)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.common_label_tags, ref Config.PlaylistWindowColumns.Tags)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.common_label_comments, ref Config.PlaylistWindowColumns.Comments)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.common_label_file_path, ref Config.PlaylistWindowColumns.FilePath)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.playlist_col_file_modified, ref Config.PlaylistWindowColumns.FileModified)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.playlist_col_file_added, ref Config.PlaylistWindowColumns.FileAddedAt)) IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox(Language.playlist_col_song_created, ref Config.PlaylistWindowColumns.SongCreatedAt)) IpcProvider.SyncAllSettings();
    }

    private void DrawColSortButton(string label, SongSortColumn colId)
    {
        var icon = _sortCol == colId
            ? (_sortAsc ? FontAwesomeIcon.SortAmountUp : FontAwesomeIcon.SortAmountDown)
            : FontAwesomeIcon.Sort;

        if (ImUi.IconButton(icon, $"##sortPLCol_{colId}", string.Format(Language.playlist_tooltip_sort_by, label)))
        {
            if (_sortCol == colId)
                _sortAsc = !_sortAsc;
            else
            {
                _sortCol = colId;
                _sortAsc = true;
            }
            ApplySortPlaylistSongs();
        }
    }

    private void DrawPlayedFilterButton()
    {
        var (icon, color, tooltip) = _filterPlayed switch
        {
            1 => (FontAwesomeIcon.Check, (Vector4?)Config.playedSongColor, Language.playlist_filter_played),
            2 => (FontAwesomeIcon.Times, (Vector4?)Style.Colors.Red, Language.playlist_filter_not_played),
            _ => (FontAwesomeIcon.Music, (Vector4?)null, Language.playlist_filter_all)
        };

        if (ImUi.IconButton(icon, "##filterPlayedBtn", tooltip, color))
        {
            _filterPlayed = (_filterPlayed + 1) % 3;
            SearchSongs();
        }
    }

    private void DrawSongList()
    {
        // Compute dynamic column count: # and Actions always visible
        var tableColumnCount = 2;
        if (Config.PlaylistWindowColumns.Name) tableColumnCount++;
        if (Config.PlaylistWindowColumns.Artist) tableColumnCount++;
        if (Config.PlaylistWindowColumns.Year) tableColumnCount++;
        if (Config.PlaylistWindowColumns.Duration) tableColumnCount++;
        if (Config.PlaylistWindowColumns.PlayCount) tableColumnCount++;
        if (Config.PlaylistWindowColumns.LastPlayed) tableColumnCount++;
        if (Config.PlaylistWindowColumns.Played) tableColumnCount++;
        if (Config.PlaylistWindowColumns.Rating) tableColumnCount++;
        if (Config.PlaylistWindowColumns.Tags) tableColumnCount++;
        if (Config.PlaylistWindowColumns.Comments) tableColumnCount++;
        if (Config.PlaylistWindowColumns.FilePath) tableColumnCount++;
        if (Config.PlaylistWindowColumns.FileModified) tableColumnCount++;
        if (Config.PlaylistWindowColumns.FileAddedAt) tableColumnCount++;
        if (Config.PlaylistWindowColumns.SongCreatedAt) tableColumnCount++;

        var tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX | // ImGuiTableFlags.NoSavedSettings
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Reorderable |
                ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY;

        using var table = ImRaii.Table("##SongTable", tableColumnCount, tableFlags, new Vector2(-1, 0));
        if (!table) return;
        // Setup columns
        var frameH = ImGui.GetFrameHeight();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var fixedNoResize = ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoResize;
        ImGui.TableSetupColumn("#", fixedNoResize, ImGui.CalcTextSize("0000").X);
        ImGui.TableSetupColumn(Language.common_label_actions, fixedNoResize, frameH * 3 + spacing * 2);
        if (Config.PlaylistWindowColumns.Name) ImGui.TableSetupColumn(Language.common_label_name, ImGuiTableColumnFlags.WidthFixed, 180f);
        if (Config.PlaylistWindowColumns.Artist) ImGui.TableSetupColumn(Language.common_label_artist, ImGuiTableColumnFlags.WidthFixed, 140f);
        if (Config.PlaylistWindowColumns.Year) ImGui.TableSetupColumn(Language.common_label_year, ImGuiTableColumnFlags.WidthFixed);
        if (Config.PlaylistWindowColumns.Duration) ImGui.TableSetupColumn(Language.common_label_duration, ImGuiTableColumnFlags.WidthFixed);
        if (Config.PlaylistWindowColumns.PlayCount) ImGui.TableSetupColumn(Language.common_label_play_count, ImGuiTableColumnFlags.WidthFixed);
        if (Config.PlaylistWindowColumns.LastPlayed) ImGui.TableSetupColumn(Language.playlist_col_last_played, ImGuiTableColumnFlags.WidthFixed);
        if (Config.PlaylistWindowColumns.Played) ImGui.TableSetupColumn(Language.common_label_played, ImGuiTableColumnFlags.WidthFixed);
        if (Config.PlaylistWindowColumns.Rating) ImGui.TableSetupColumn(Language.common_label_rating, ImGuiTableColumnFlags.WidthFixed);
        if (Config.PlaylistWindowColumns.Tags) ImGui.TableSetupColumn(Language.common_label_tags, ImGuiTableColumnFlags.WidthFixed, 140f);
        if (Config.PlaylistWindowColumns.Comments) ImGui.TableSetupColumn(Language.common_label_comments, ImGuiTableColumnFlags.WidthFixed, 140f);
        if (Config.PlaylistWindowColumns.FilePath) ImGui.TableSetupColumn(Language.common_label_file_path, ImGuiTableColumnFlags.WidthFixed, 250f);
        if (Config.PlaylistWindowColumns.FileModified) ImGui.TableSetupColumn(Language.playlist_col_file_modified, ImGuiTableColumnFlags.WidthFixed);
        if (Config.PlaylistWindowColumns.FileAddedAt) ImGui.TableSetupColumn(Language.playlist_col_file_added, ImGuiTableColumnFlags.WidthFixed);
        if (Config.PlaylistWindowColumns.SongCreatedAt) ImGui.TableSetupColumn(Language.playlist_col_song_created, ImGuiTableColumnFlags.WidthFixed);

        // Freeze 2 utility columns (#, actions) + 1 header row
        ImGui.TableSetupScrollFreeze(2, 1);

        // Combined label + filter row
        ImGui.TableNextRow();
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.TableHeaderBg));

        ImGui.TableNextColumn();
        ImGui.Text("#");

        ImGui.TableNextColumn();
        ImGui.Text(Language.common_label_actions);

        if (Config.PlaylistWindowColumns.Name)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.Name");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_name, SongSortColumn.Name);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_name);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##PLfilterName", Language.common_input_hint_filter, ref _filterName, 100))
                SearchSongs();
        }
        if (Config.PlaylistWindowColumns.Artist)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.Artist");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_artist, SongSortColumn.Artist);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_artist);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##PLfilterArtist", Language.common_input_hint_filter, ref _filterArtist, 100))
                SearchSongs();
        }
        if (Config.PlaylistWindowColumns.Year)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.Year");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_year, SongSortColumn.Year);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_year);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##PLfilterYear", Language.common_input_hint_filter, ref _filterYear, 10))
                SearchSongs();
        }
        if (Config.PlaylistWindowColumns.Duration)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.Duration");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_duration, SongSortColumn.Duration);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_duration);
        }
        if (Config.PlaylistWindowColumns.PlayCount)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.PlayCount");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_play_count, SongSortColumn.PlayCount);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_play_count);
        }
        if (Config.PlaylistWindowColumns.LastPlayed)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.LastPlayed");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.playlist_col_last_played, SongSortColumn.LastPlayed);
            ImGui.SameLine();
            ImGui.Text(Language.playlist_col_last_played);
        }
        if (Config.PlaylistWindowColumns.Played)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.Played");
            ImGui.SameLine(0, 0);
            DrawPlayedFilterButton();
            ImGui.SameLine();
            ImGui.Text(Language.common_label_played);
        }
        if (Config.PlaylistWindowColumns.Rating)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.Rating");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_rating, SongSortColumn.Rating);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_rating);
        }
        if (Config.PlaylistWindowColumns.Tags)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.Tags");
            ImGui.SameLine(0, 0);
            ImGui.Text(Language.common_label_tags);
            ImGui.SetNextItemWidth(-1);
            if (ImUi.SearchCombo("##PLfilterTags", _availableTagNames, ref _filterTags, maxVisible: 10))
                SearchSongs();
            if (!string.IsNullOrEmpty(_filterTags))
            {
                ImGui.SameLine();
                if (ImUi.IconButtonStyled(FontAwesomeIcon.Times, ImUiTone.Danger, "##ClearPLTagFilter", Language.common_tooltip_clear_filter))
                {
                    _filterTags = string.Empty;
                    SearchSongs();
                }
            }
        }
        if (Config.PlaylistWindowColumns.Comments)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.Comments");
            ImGui.SameLine(0, 0);
            ImGui.Text(Language.common_label_comments);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##PLfilterComments", Language.common_input_hint_filter, ref _filterComments, 200))
                SearchSongs();
        }
        if (Config.PlaylistWindowColumns.FilePath)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.FilePath");
            ImGui.SameLine(0, 0);
            ImGui.Text(Language.common_label_file_path);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##PLfilterFilePath", Language.common_input_hint_filter, ref _filterFilePath, 200))
                SearchSongs();
        }
        if (Config.PlaylistWindowColumns.FileModified)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.FileModified");
            ImGui.SameLine(0, 0);
            DrawColSortButton("FileModified", SongSortColumn.FileModified);
            ImGui.SameLine();
            ImGui.Text(Language.playlist_col_file_modified);
        }
        if (Config.PlaylistWindowColumns.FileAddedAt)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.FileAddedAt");
            ImGui.SameLine(0, 0);
            DrawColSortButton("FileAdded", SongSortColumn.FileAddedAt);
            ImGui.SameLine();
            ImGui.Text(Language.playlist_col_file_added);
        }
        if (Config.PlaylistWindowColumns.SongCreatedAt)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##PlaylistWindowColumns.SongCreatedAt");
            ImGui.SameLine(0, 0);
            DrawColSortButton("SongCreatedAt", SongSortColumn.SongCreatedAt);
            ImGui.SameLine();
            ImGui.Text(Language.playlist_col_song_created);
        }

        // Use clipper for performance with large lists
        var clipper = new ImGuiListClipper();
        clipper.Begin(_songSearchIndexes.Count);

        while (clipper.Step())
        {
            for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
            {
                if (i >= _songSearchIndexes.Count) break;

                var songIndex = _songSearchIndexes[i];
                if (songIndex >= PlaylistSongs.Count) continue;

                var ps = PlaylistSongs[songIndex];
                DrawSongEntry(i, ps, songIndex);
            }
        }

        clipper.End();
    }

    private void DrawSongEntry(int displayIndex, PlaylistSong ps, int songIndex)
    {
        var song = ps.Song;
        if (song == null) return;

        ImGui.PushID($"##PlaylistSongEntry_{song.Id}");
        using (ImRaii.PushColor(ImGuiCol.Text, Style.Colors.Red, !song.IsValid))
        {
            // Table row
            ImGui.TableNextRow();

            // # column - always visible
            ImGui.TableNextColumn();
            ImGui.Text($"{displayIndex + 1:0000}");
            ImGui.OpenPopupOnItemClick("##PLSongContextMenu", ImGuiPopupFlags.MouseButtonRight);

            // Actions column - always visible
            ImGui.TableNextColumn();
            if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, $"##RemoveSongBtn_{song.Id}", Language.common_tooltip_confirm))
            {
                if (ImGui.GetIO().KeyCtrl)
                {
                    _ = DeleteSongAsync(song.Id);
                }
            }

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.Edit, $"##EditSongBtn_{song.Id}", Language.common_action_edit))
            {
                _selectedSongIndex = songIndex;
                _selectedSong = song;
                Windows.Get<PlaylistSongEditWindow>().EditPlaylistSong(_selectedPlaylist.Id, song.Id);
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(AgentPerformanceMetronome.IsEnsembleModeRunning || _session.IsRunning))
            {
                if (ImUi.IconButton(FontAwesomeIcon.Play, $"##LoadSongToPlaybackBtn_{song.Id}", Language.playlist_tooltip_load_playback))
                {
                    _selectedSongIndex = songIndex;
                    _selectedSong = song;
                    _ = PlaySongAsync();
                }
            }

            if (Config.PlaylistWindowColumns.Name)
            {
                ImGui.TableNextColumn();
                var isSelected = _selectedSongIndex == songIndex;
                if (ImGui.Selectable($"{song.Name}##Song_{song.Id}", isSelected))
                {
                    _selectedSongIndex = songIndex;
                    _selectedSong = song;
                }
                ImGui.OpenPopupOnItemClick("##PLSongContextMenu", ImGuiPopupFlags.MouseButtonRight);
                ImUi.ToolTip(song.FilePath);

                // DnD payload carries song.Id so reorder works correctly even when a
                // column sort is active (display indices differ from DB order).
                if (ImGui.BeginDragDropSource())
                {
                    unsafe
                    {
                        int id = song.Id;
                        ImGui.SetDragDropPayload("DND_PL_SONG", new ReadOnlySpan<byte>(&id, sizeof(int)), ImGuiCond.None);
                    }
                    ImGui.Text($"({displayIndex + 1}) {song.Name}");
                    ImGui.EndDragDropSource();
                }

                using (ImRaii.PushColor(ImGuiCol.DragDropTarget, Style.Components.DragDropTarget))
                {
                    if (ImGui.BeginDragDropTarget())
                    {
                        var payload = ImGui.AcceptDragDropPayload("DND_PL_SONG");
                        if (!payload.IsNull && payload.IsDelivery())
                        {
                            unsafe
                            {
                                int fromSongId = *(int*)payload.Data;
                                if (fromSongId != song.Id)
                                    _ = ReorderPlaylistSongByIdAsync(fromSongId, song.Id);
                            }
                        }
                        ImGui.EndDragDropTarget();
                    }
                }
            }

            if (Config.PlaylistWindowColumns.Artist)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.Artist ?? "-");
            }

            if (Config.PlaylistWindowColumns.Year)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.ReleaseYear > 0 ? song.ReleaseYear.ToString() : "-");
            }

            if (Config.PlaylistWindowColumns.Duration)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.Duration.ToString(@"mm\:ss"));
            }

            if (Config.PlaylistWindowColumns.PlayCount)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.PlayCount.ToString());
            }

            if (Config.PlaylistWindowColumns.LastPlayed)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.LastPlayedAt?.ToString("g") ?? "-");
            }

            if (Config.PlaylistWindowColumns.Played)
            {
                ImGui.TableNextColumn();
                if (ps.IsPlayed)
                {
                    if (ImUi.IconButtonStyled(FontAwesomeIcon.Check, ImUiTone.Success, $"ToggleIsPlayed_{song.Id}", Language.playlist_tooltip_toggle_status))
                    {
                        _ = UpdatePlaylistSongPlayedStatusAsync(songIndex, false);
                    }
                }
                else
                {
                    if (ImUi.IconButtonStyled(FontAwesomeIcon.Times, ImUiTone.Danger, $"ToggleIsPlayed_{song.Id}", Language.playlist_tooltip_toggle_status))
                    {
                        _ = UpdatePlaylistSongPlayedStatusAsync(songIndex, true);
                    }
                }
            }

            if (Config.PlaylistWindowColumns.Rating)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.Rating > 0 ? new string('★', song.Rating) : "-");
            }

            if (Config.PlaylistWindowColumns.Tags)
            {
                ImGui.TableNextColumn();
                var tagsText = song.Tags.Count > 0 ? string.Join(", ", song.Tags.Select(t => t.Name)) : "-";
                ImGui.Text(tagsText);
            }

            if (Config.PlaylistWindowColumns.Comments)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.Comments ?? string.Empty);
            }

            if (Config.PlaylistWindowColumns.FilePath)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.FilePath);
            }

            if (Config.PlaylistWindowColumns.FileModified)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.FileLastModifiedAt.ToString("g"));
            }

            if (Config.PlaylistWindowColumns.FileAddedAt)
            {
                ImGui.TableNextColumn();
                ImGui.Text(ps.AddedAt.ToString("g"));
            }
            if (Config.PlaylistWindowColumns.SongCreatedAt)
            {
                ImGui.TableNextColumn();
                ImGui.Text(ps.Song.CreatedAt.ToString("g"));
            }
        }
        DrawSongContextMenu(ps, song, songIndex);
        ImGui.PopID();
    }

    private void DrawSongContextMenu(PlaylistSong ps, Song song, int songIndex)
    {
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1f);
        using var popup = ImRaii.Popup("##PLSongContextMenu");
        if (!popup) return;

        var isCurrentPlaylist = _selectedPlaylist?.Id == _navigator.CurrentPlaylist?.Id;
        var isPlayed = ps.IsPlayed;

        using (ImRaii.PushColor(ImGuiCol.Button, Style.Components.ButtonInfoNormal)
            .Push(ImGuiCol.ButtonHovered, Style.Components.ButtonInfoNormal)
            .Push(ImGuiCol.ButtonActive, Style.Components.ButtonInfoNormal))
        {
            ImGui.Button($"{song.Name ?? song.FilePath}", new Vector2(ImGui.GetContentRegionAvail().X, 0));
        }

        ImGui.Separator();

        if (ImGui.MenuItem(Language.playlist_menu_toggle_played))
            _ = UpdatePlaylistSongPlayedStatusAsync(songIndex, !isPlayed);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        using (ImRaii.Disabled(!isCurrentPlaylist))
        {
            if (ImGui.MenuItem(Language.playlist_menu_send_song_to_chat))
                PlaylistManager.SendSongToChat(songIndex);
        }

        if (ImGui.MenuItem(Language.playlist_menu_copy_song_name))
        {
            var songName = isCurrentPlaylist
                ? PlaylistManager.GetPostSongName(songIndex)
                : song.Name ?? string.Empty;
            ImGui.SetClipboardText(songName);
            DalamudApi.ShowNotification(Language.main_notify_song_name_copied, NotificationType.Info, 5000);
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.MenuItem(Language.playlist_menu_edit_midi))
            Windows.Get<MidiEditorWindow>().OpenFromFile(song.FilePath);

        if (ImGui.MenuItem(Language.playlist_menu_edit_lyric))
        {
            Windows.Get<LyricsEditorWindow>().LoadLrcToEditor(new Lyrics(song.FilePath));
            Windows.Open<LyricsEditorWindow>(focus: false);
        }

        if (ImGui.MenuItem(Language.common_action_open_in_explorer))
            WindowsApi.OpenFileLocation(song.FilePath);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.MenuItem(Language.playlist_menu_edit_data))
            Windows.Get<PlaylistSongEditWindow>().EditPlaylistSong(_selectedPlaylist!.Id, song.Id);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.MenuItem(Language.playlist_menu_remove_song))
        {
            if (ImGui.GetIO().KeyCtrl)
                _ = DeleteSongAsync(song.Id);
        }
        ImUi.ToolTip(Language.common_tooltip_confirm);
    }
}
