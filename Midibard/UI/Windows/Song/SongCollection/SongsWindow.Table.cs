using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Resources;
using MidiBard.Playlist;
using MidiBard.Util.Lyrics;

namespace MidiBard;

public partial class SongsWindow
{
    private void DrawSongTable()
    {
        // Compute dynamic column count: # and Actions are always visible
        var tableColumnCount = 3;
        if (Plugin.Config.SongsWindowColumns.Name) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.Artist) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.Year) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.Duration) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.PlayCount) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.LastPlayed) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.Rating) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.FilePath) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.Tags) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.Comments) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.FileModified) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.SongCreatedAt) tableColumnCount++;
        if (Plugin.Config.SongsWindowColumns.IsValid) tableColumnCount++;

        var tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX | // ImGuiTableFlags.NoSavedSettings
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Reorderable |
                ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY;

        using var table = ImRaii.Table("##SongsTable", tableColumnCount, tableFlags, new Vector2(-1, 0));
        if (!table) return;
        // Setup columns
        var frameH = ImGui.GetFrameHeight();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var fixedNoResize = ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoResize;
        ImGui.TableSetupColumn("##ColCheckbox", fixedNoResize, frameH);
        ImGui.TableSetupColumn("##ColNumber", fixedNoResize, ImGui.CalcTextSize("0000").X);
        ImGui.TableSetupColumn(Language.common_label_actions, fixedNoResize, frameH * 2 + spacing);
        if (Plugin.Config.SongsWindowColumns.Name) ImGui.TableSetupColumn(Language.common_label_name, ImGuiTableColumnFlags.WidthFixed, 180f);
        if (Plugin.Config.SongsWindowColumns.Artist) ImGui.TableSetupColumn(Language.common_label_artist, ImGuiTableColumnFlags.WidthFixed, 140f);
        if (Plugin.Config.SongsWindowColumns.Year) ImGui.TableSetupColumn(Language.common_label_year, ImGuiTableColumnFlags.WidthFixed);
        if (Plugin.Config.SongsWindowColumns.Duration) ImGui.TableSetupColumn(Language.common_label_duration, ImGuiTableColumnFlags.WidthFixed);
        if (Plugin.Config.SongsWindowColumns.PlayCount) ImGui.TableSetupColumn(Language.common_label_play_count, ImGuiTableColumnFlags.WidthFixed);
        if (Plugin.Config.SongsWindowColumns.LastPlayed) ImGui.TableSetupColumn(Language.playlist_col_last_played, ImGuiTableColumnFlags.WidthFixed);
        if (Plugin.Config.SongsWindowColumns.Rating) ImGui.TableSetupColumn(Language.common_label_rating, ImGuiTableColumnFlags.WidthFixed);
        if (Plugin.Config.SongsWindowColumns.FilePath) ImGui.TableSetupColumn(Language.common_label_file_path, ImGuiTableColumnFlags.WidthFixed, 250f);
        if (Plugin.Config.SongsWindowColumns.Tags) ImGui.TableSetupColumn(Language.common_label_tags, ImGuiTableColumnFlags.WidthFixed, 140f);
        if (Plugin.Config.SongsWindowColumns.Comments) ImGui.TableSetupColumn(Language.common_label_comments, ImGuiTableColumnFlags.WidthFixed, 140f);
        if (Plugin.Config.SongsWindowColumns.FileModified) ImGui.TableSetupColumn(Language.playlist_col_file_modified, ImGuiTableColumnFlags.WidthFixed);
        if (Plugin.Config.SongsWindowColumns.SongCreatedAt) ImGui.TableSetupColumn(Language.playlist_col_song_created, ImGuiTableColumnFlags.WidthFixed);
        if (Plugin.Config.SongsWindowColumns.IsValid) ImGui.TableSetupColumn(Language.songs_col_valid, ImGuiTableColumnFlags.WidthFixed);

        // Freeze 3 utility columns (checkbox, #, actions) + 1 header row
        ImGui.TableSetupScrollFreeze(3, 1);

        // Combined label + filter row
        ImGui.TableNextRow();
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.TableHeaderBg));

        ImGui.TableNextColumn();
        ImGui.Text(""); // for checkbox show in 2nd line
        if (ImGui.Checkbox($"##GlobalMacroCheckbox", ref _isGlobalSongsCheckboxChecked))
        {
            if (_isGlobalSongsCheckboxChecked)
                SelectAllSongs();
            else
                ClearSongsSelection();
        }
        ImGuiUtil.ToolTip(Language.songs_tooltip_select_all);

        ImGui.TableNextColumn();
        ImGui.Text("#");

        ImGui.TableNextColumn();
        ImGui.Text(Language.common_label_actions);

        // if (Plugin.Config.SongsWindowColumns.Name)
        // {
        //     ImGui.TableNextColumn();
        //     DrawColSortButton(Language.common_label_name, SongSortColumn.Name);
        //     ImGui.SameLine();
        //     ImGui.Text(Language.common_label_name);
        //     ImGui.SetNextItemWidth(-1);
        //     if (ImGui.InputTextWithHint("##filterName", Language.common_input_hint_filter, ref _filterName, 100))
        //         Search();
        // }
        if (Plugin.Config.SongsWindowColumns.Name)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.Name");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_name, SongSortColumn.Name);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_name);

            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##filterName", Language.common_input_hint_filter, ref _filterName, 100))
                Search();
        }
        if (Plugin.Config.SongsWindowColumns.Artist)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.Artist");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_artist, SongSortColumn.Artist);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_artist);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##filterArtist", Language.common_input_hint_filter, ref _filterArtist, 100))
                Search();
        }
        if (Plugin.Config.SongsWindowColumns.Year)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.Year");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_year, SongSortColumn.Year);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_year);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##filterYear", Language.common_input_hint_filter, ref _filterYear, 10))
                Search();
        }
        if (Plugin.Config.SongsWindowColumns.Duration)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.Duration");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_duration, SongSortColumn.Duration);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_duration);
        }
        if (Plugin.Config.SongsWindowColumns.PlayCount)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.PlayCount");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_play_count, SongSortColumn.PlayCount);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_play_count);
        }
        if (Plugin.Config.SongsWindowColumns.LastPlayed)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.LastPlayed");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.playlist_col_last_played, SongSortColumn.LastPlayed);
            ImGui.SameLine();
            ImGui.Text(Language.playlist_col_last_played);
        }
        if (Plugin.Config.SongsWindowColumns.Rating)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.Rating");
            ImGui.SameLine(0, 0);
            DrawColSortButton(Language.common_label_rating, SongSortColumn.Rating);
            ImGui.SameLine();
            ImGui.Text(Language.common_label_rating);
        }
        if (Plugin.Config.SongsWindowColumns.FilePath)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.FilePath");
            ImGui.SameLine(0, 0);
            ImGui.Text(Language.common_label_file_path);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##filterFilePath", Language.common_input_hint_filter, ref _filterFilePath, 200))
                Search();
        }
        if (Plugin.Config.SongsWindowColumns.Tags)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.Tags");
            ImGui.SameLine(0, 0);
            ImGui.Text(Language.common_label_tags);
            ImGui.SetNextItemWidth(-1);
            if (_filterTagsCombo.Draw("##filterTags", _availableTagNames, ref _filterTags, 10))
                Search();
            if (!string.IsNullOrEmpty(_filterTags))
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(-1);
                if (ImGuiUtil.DangerIconButton(FontAwesomeIcon.Times, "##ClearTagFilter", Language.common_tooltip_clear_filter))
                {
                    _filterTags = string.Empty;
                    Search();
                }
            }
        }
        if (Plugin.Config.SongsWindowColumns.Comments)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.Comments");
            ImGui.SameLine(0, 0);
            ImGui.Text(Language.common_label_comments);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##filterComments", Language.common_input_hint_filter, ref _filterComments, 200))
                Search();
        }
        if (Plugin.Config.SongsWindowColumns.FileModified)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.FileModified");
            ImGui.SameLine(0, 0);
            DrawColSortButton("FileModified", SongSortColumn.FileModified);
            ImGui.SameLine();
            ImGui.Text(Language.playlist_col_file_modified);
        }
        if (Plugin.Config.SongsWindowColumns.SongCreatedAt)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.SongCreatedAt");
            ImGui.SameLine(0, 0);
            DrawColSortButton("SongCreatedAt", SongSortColumn.SongCreatedAt);
            ImGui.SameLine();
            ImGui.Text(Language.playlist_col_song_created);
        }
        if (Plugin.Config.SongsWindowColumns.IsValid)
        {
            ImGui.TableNextColumn();
            ImGui.TableHeader($"##SongsWindowColumns.IsValid");
            ImGui.SameLine(0, 0);
            DrawColSortButton("Valid", SongSortColumn.IsValid);
            ImGui.SameLine();
            ImGui.Text(Language.songs_col_valid);
        }

        // Use clipper for performance with large lists
        var clipper = new ImGuiListClipper();
        clipper.Begin(_searchIndexes.Count);

        while (clipper.Step())
        {
            for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
            {
                if (i >= _searchIndexes.Count) break;

                var songIndex = _searchIndexes[i];
                if (songIndex >= _songs.Count) continue;

                var song = _songs[songIndex];
                DrawSongRow(i, song, songIndex);
            }
        }

        clipper.End();
    }

    private void DrawSongRow(int displayIndex, Song song, int songIndex)
    {
        ImGui.PushID($"##SongEntry_{song.Id}");

        using (ImRaii.PushColor(ImGuiCol.Text, Style.Colors.Red, !song.IsValid))
        {
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            bool isChecked = _selectedSongIds.Contains(song.Id);
            if (ImGui.Checkbox($"##{song.Id}", ref isChecked))
            {
                if (isChecked)
                    _selectedSongIds.Add(song.Id);
                else
                    _selectedSongIds.Remove(song.Id);
            }

            // # column - always visible
            ImGui.TableNextColumn();
            ImGui.Text($"{displayIndex + 1:0000}");

            // Actions column - always visible
            ImGui.TableNextColumn();
            if (ImGuiUtil.IconButton(FontAwesomeIcon.TrashAlt, $"##DeleteSongBtn_{songIndex}", Language.common_tooltip_confirm))
            {
                if (ImGui.GetIO().KeyCtrl)
                {
                    _ = DeleteSongAsync(song.Id);
                }
            }

            ImGui.SameLine();
            if (ImGuiUtil.IconButton(FontAwesomeIcon.Edit, $"##EditSongBtn_{songIndex}", Language.common_action_edit))
            {
                Plugin.Windows.Get<SongEditWindow>().EditSong(song.Id);
            }

            if (Plugin.Config.SongsWindowColumns.Name)
            {
                ImGui.TableNextColumn();
                // ImGui.Text($"({song.Id}) ");
                // ImGui.SameLine();
                if (ImGui.Selectable($"{song.Name}##Song_{song.Id}", false)) { }
                ImGuiUtil.ToolTip(song.FilePath);
                ImGui.OpenPopupOnItemClick("##SWSongContextMenu", ImGuiPopupFlags.MouseButtonRight);
            }

            if (Plugin.Config.SongsWindowColumns.Artist)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.Artist ?? "-");
            }

            if (Plugin.Config.SongsWindowColumns.Year)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.ReleaseYear > 0 ? song.ReleaseYear.ToString() : "-");
            }

            if (Plugin.Config.SongsWindowColumns.Duration)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.Duration.ToString(@"mm\:ss"));
            }

            if (Plugin.Config.SongsWindowColumns.PlayCount)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.PlayCount.ToString());
            }

            if (Plugin.Config.SongsWindowColumns.LastPlayed)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.LastPlayedAt.HasValue ? song.LastPlayedAt.Value.ToString("g") : "-");
            }

            if (Plugin.Config.SongsWindowColumns.Rating)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.Rating > 0 ? new string('★', song.Rating) : "-");
            }

            if (Plugin.Config.SongsWindowColumns.FilePath)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.FilePath);
            }

            if (Plugin.Config.SongsWindowColumns.Tags)
            {
                ImGui.TableNextColumn();
                var tagsText = song.Tags.Count > 0 ? string.Join(", ", song.Tags.Select(t => t.Name)) : "-";
                ImGui.Text(tagsText);
            }

            if (Plugin.Config.SongsWindowColumns.Comments)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.Comments);
            }

            if (Plugin.Config.SongsWindowColumns.FileModified)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.FileLastModifiedAt.ToString("g"));
            }

            if (Plugin.Config.SongsWindowColumns.SongCreatedAt)
            {
                ImGui.TableNextColumn();
                ImGui.Text(song.CreatedAt.ToString("g"));
            }

            if (Plugin.Config.SongsWindowColumns.IsValid)
            {
                ImGui.TableNextColumn();
                var (icon, color) = song.IsValid
                    ? (FontAwesomeIcon.Check, Plugin.Config.playedSongColor)
                    : (FontAwesomeIcon.Times, Style.Colors.Red);
                using (ImRaii.PushColor(ImGuiCol.Text, color))
                using (ImRaii.PushFont(UiBuilder.IconFont))
                    ImGui.Text(icon.ToIconString());
            }
        }
        DrawSongContextMenu(song);
        ImGui.PopID();
    }

    private void DrawSongContextMenu(Song song)
    {
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1f);
        using var popup = ImRaii.Popup("##SWSongContextMenu");
        if (!popup) return;

        using (ImRaii.PushColor(ImGuiCol.Button, Style.Components.ButtonInfoNormal)
            .Push(ImGuiCol.ButtonHovered, Style.Components.ButtonInfoNormal)
            .Push(ImGuiCol.ButtonActive, Style.Components.ButtonInfoNormal))
        {
            ImGui.Button(song.Name ?? song.FilePath, new Vector2(ImGui.GetContentRegionAvail().X, 0));
        }

        ImGui.Separator();

        if (ImGui.MenuItem(Language.playlist_menu_edit_midi))
            Plugin.Windows.Get<MidiEditorWindow>().OpenFromFile(song.FilePath);

        if (ImGui.MenuItem(Language.playlist_menu_edit_lyric))
        {
            Plugin.Windows.Get<LyricsEditorWindow>().LoadLrcToEditor(new Lyrics(song.FilePath));
            Plugin.Windows.Open<LyricsEditorWindow>(focus: false);
        }

        if (ImGui.MenuItem(Language.common_action_open_in_explorer))
            WindowsApi.OpenFileLocation(song.FilePath);
    }
}
