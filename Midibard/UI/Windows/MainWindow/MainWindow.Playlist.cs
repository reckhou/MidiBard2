using System;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Extensions.Time;
using MidiBard.Playlist;
using MidiBard.Resources;
using MidiBard.Structs;

namespace MidiBard;

internal partial class MainWindow
{
    private int songTargetIndexInputValue = 1;

    private void DrawCurrentPlaylist()
    {
        if (Config.UseStandalonePlaylistWindow)
        {
            DrawStandalonePlaylistWindow();
        }
        else if (!Config.miniPlayer)
        {
            DrawContent();
            ImGui.Spacing();
        }
    }

    private void DrawStandalonePlaylistWindow()
    {
        var playlist = _navigator.CurrentPlaylist;
        var title = Language.window_playlist +
            (playlist?.IsTemp == true ? " [Quick Load]" : "") +
            $" ({playlist?.Songs?.Count ?? 0})" +
            (playlist?.Duration > TimeSpan.Zero ? $" Duration: {playlist.Duration.GetDurationString()}" : "") +
            "###MidibardPlaylist";

        ImGui.SetNextWindowSize(new(ImGui.GetWindowSize().Y), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(ImGui.GetWindowPos() - new Vector2(2, 0), ImGuiCond.FirstUseEver, new Vector2(1, 0));

        using var _ = ImRaii.PushColor(ImGuiCol.TitleBgActive, Style.Components.WindowBg)
            .Push(ImGuiCol.TitleBg, Style.Components.WindowBg);

        if (ImGui.Begin(title, ref Config.UseStandalonePlaylistWindow, ImGuiWindowFlags.NoDocking))
            DrawContent();

        ImGui.End();
    }

    private void DrawContent()
    {
        DrawPlaylistMenu();

        if (_navigator.CurrentPlaylist?.Songs?.Any() ?? false)
        {
            DrawPlaylistTable();
        }
        else
        {
            if (ImGui.Button(Language.main_status_playlist_empty, new Vector2(-1, ImGui.GetFrameHeight())))
            {
                RunImportFileTask();
            }
        }
    }

    private void DrawPlaylistTable()
    {
        var isFiltered = Config.enableSearching &&
            (!string.IsNullOrEmpty(PlaylistSearchString) ||
            Config.SearchFilterPlayedOption != FilterPlayedSongOptions.ShowAll);

        var currentPlaylistId = _navigator.CurrentPlaylist?.Id ?? -1;
        if (isFiltered && currentPlaylistId != _lastRefreshedPlaylistId)
            RefreshPlaylistSearchResult();

        var itemCount = isFiltered ? searchedPlaylistIndexs.Count : _navigator.CurrentPlaylist?.Songs?.Count ?? 0;

        var childSize = Config.UseStandalonePlaylistWindow
            ? Vector2.Zero
            : new Vector2(-1, ImGui.GetTextLineHeightWithSpacing() * Math.Min(Config.PlaylistMaxVisibleRows, itemCount));

        using var child = ImRaii.Child("playlistchild", childSize);
        if (!child) return;
        var tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX |
            ImGuiTableFlags.NoSavedSettings | ImGuiTableFlags.BordersInnerV;

        if (ImGui.BeginTable("##PlaylistTable", 4, tableFlags, ImGui.GetWindowSize()))
        {
            ImGui.TableSetupColumn("##songNumberColumn", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("##deleteColumn", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort);
            ImGui.TableSetupColumn("##durationColumn", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("##fileNameColumn", ImGuiTableColumnFlags.WidthStretch);

            bool lockMultipleDevicesOptions = Config.playOnMultipleDevices
                                        && Config.useChatPlaylistSync
                                        && DalamudApi.PartyList.IsInParty()
                                        && !DalamudApi.PartyList.IsPartyLeader();

            var clipper = new ImGuiListClipper();
            clipper.Begin(itemCount);

            while (clipper.Step())
            {
                for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                {
                    if (i >= itemCount) break;

                    int realIndex = isFiltered ? searchedPlaylistIndexs[i] : i;

                    if (realIndex >= (_navigator.CurrentPlaylist?.Songs?.Count ?? 0)) continue;

                    DrawPlayListEntry(realIndex, lockMultipleDevicesOptions);
                }
            }

            if (_playlistScrollToCurrentSong)
            {
                _playlistScrollToCurrentSong = false;
                int targetIndex = isFiltered
                    ? searchedPlaylistIndexs.FindIndex(i1 => i1 == _navigator.CurrentSongIndex)
                    : _navigator.CurrentSongIndex;

                if (targetIndex >= 0 && targetIndex < itemCount)
                {
                    var scrollY = targetIndex * clipper.ItemsHeight;
                    ImGui.SetScrollY(scrollY);
                }
            }

            clipper.End();
            ImGui.EndTable();
        }
    }

    private void DrawPlayListEntry(int i, bool lockMultipleDevicesOptions)
    {
        var isInvalidSongIndex = i < 0 || i >= (_navigator.CurrentPlaylist?.Songs?.Count ?? 0);
        if (isInvalidSongIndex) return;

        var entry = _navigator.CurrentPlaylist?.Songs?[i];

        // Use stable identity for ImGui ID: PlaylistSong.Id for DB entries, file path for temp playlist
        if (entry?.Id > 0)
            ImGui.PushID(entry.Id);
        else
            ImGui.PushID(entry?.GetFilePath() ?? $"temp_{i}");

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        DrawPlaylistItemSelectable(i, lockMultipleDevicesOptions);

        ImGui.TableNextColumn();
        ImGui.BeginDisabled(lockMultipleDevicesOptions);
        DrawPlaylistDeleteButton(i);
        ImGui.EndDisabled();

        ImGui.TableNextColumn();
        DrawPlaylistTrackDuration(entry);

        ImGui.TableNextColumn();
        DrawPlaylistTrackName(entry);

        ImGui.PopID();
    }

    private void DrawPlaylistItemSelectable(int songIndex, bool lockMultipleDevicesOptions)
    {
        if (ImGui.Selectable($"{songIndex + 1:000}##playlistItem", _navigator.CurrentSongIndex == songIndex,
                ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowDoubleClick | ImGuiSelectableFlags.AllowItemOverlap))
        {
            if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                if (!AgentPerformanceMetronome.IsEnsembleModeRunning)
                {
                    _ = _songFlow.LoadPlaylistSong(songIndex);
                }
            }
        }

        DrawPlaylistContextMenu(songIndex, lockMultipleDevicesOptions);

        // Drag & Drop
        ImGui.BeginDisabled(lockMultipleDevicesOptions);
        if (ImGui.BeginDragDropSource())
        {
            unsafe
            {
                ImGui.SetDragDropPayload("DND_PLAYLIST_ITEM", new ReadOnlySpan<byte>(&songIndex, sizeof(int)), ImGuiCond.None);
                ImGui.PushStyleColor(ImGuiCol.Button, Style.Components.ButtonInfoActive);
                ImGui.Button($"({songIndex + 1}) {_navigator.CurrentPlaylist?.Songs?[songIndex].GetDisplayName(Config.PlaylistDisplayTemplate)}");
                ImGui.PopStyleColor();
            }
            ImGui.EndDragDropSource();
        }

        ImGui.PushStyleColor(ImGuiCol.DragDropTarget, Style.Components.DragDropTarget);
        if (ImGui.BeginDragDropTarget())
        {
            ImGuiPayloadPtr dragDropPayload = ImGui.AcceptDragDropPayload("DND_PLAYLIST_ITEM");

            bool isDropping = !dragDropPayload.IsNull;

            if (isDropping && dragDropPayload.IsDelivery())
            {
                unsafe
                {
                    int originalIndex = *(int*)dragDropPayload.Data;

                    int offset = songIndex - originalIndex;
                    if (offset != 0 && originalIndex + offset >= 0)
                    {
                        int targetIndex = originalIndex + offset;
                        PlaylistManager.MoveSongToIndexSync(originalIndex, targetIndex);
                    }
                }
            }
            ImGui.EndDragDropTarget();
        }
        ImGui.PopStyleColor();
        ImGui.EndDisabled();
    }

    private void DrawPlaylistContextMenu(int songIndex, bool lockMultipleDevicesOptions)
    {
        ImGui.OpenPopupOnItemClick($"##PlaylistContextMenu", ImGuiPopupFlags.MouseButtonRight);
        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1f);
        using (var popUp = ImRaii.Popup($"##PlaylistContextMenu"))
        {
            if (!popUp) return;

            var song = _navigator.CurrentPlaylist?.Songs?[songIndex];
            var isFilePlayed = song.IsPlayed;

            using (ImRaii.PushColor(ImGuiCol.Button, Style.Components.ButtonInfoNormal)
            .Push(ImGuiCol.ButtonHovered, Style.Components.ButtonInfoNormal)
            .Push(ImGuiCol.ButtonActive, Style.Components.ButtonInfoNormal))
            {
                float fullWidth = ImGui.GetContentRegionAvail().X;
                ImGui.Button($"({songIndex + 1}) {_navigator.CurrentPlaylist?.Songs?[songIndex].GetDisplayName(Config.PlaylistDisplayTemplate)}", new Vector2(fullWidth, 0));
            }

            ImGui.Separator();

            if (ImGui.MenuItem(Language.playlist_menu_toggle_played))
            {
                PlaylistManager.ChangeSongPlayedStatusSync(songIndex, !isFilePlayed);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (ImGui.MenuItem(Language.playlist_menu_send_song_to_chat))
            {
                PlaylistManager.SendSongToChat(songIndex);
            }

            if (ImGui.MenuItem(Language.playlist_menu_copy_song_name))
            {
                var songName = PlaylistManager.GetPostSongName(songIndex);
                ImGui.SetClipboardText($"{songName}");
                DalamudApi.ShowNotification(Language.main_notify_song_name_copied, NotificationType.Info, 5000);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.BeginDisabled(lockMultipleDevicesOptions);
            if (ImGui.MenuItem(Language.playlist_menu_move_to_top))
            {
                PlaylistManager.MoveSongToIndexSync(songIndex, 0);
            }

            if (ImGui.MenuItem(Language.playlist_menu_move_to_bottom))
            {
                var lastIndex = (_navigator.CurrentPlaylist?.Songs?.Count ?? 1) - 1;
                PlaylistManager.MoveSongToIndexSync(songIndex, lastIndex);
            }

            ImGui.Spacing();

            ImGui.Text(Language.playlist_menu_move_to_position);
            ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
            if (ImGui.InputInt("##btnMoveSongToIndex", ref songTargetIndexInputValue, 1, 10, default, ImGuiInputTextFlags.AutoSelectAll))
            {
                if (songTargetIndexInputValue <= 0)
                    songTargetIndexInputValue = 1;
            }

            ImGui.SameLine();
            if (ImGui.Button("Move"))
            {
                PlaylistManager.MoveSongToIndexSync(songIndex, songTargetIndexInputValue - 1);
            }
            ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (ImGui.MenuItem("Edit MIDI"))
            {
                var entry = _navigator.CurrentPlaylist?.Songs?[songIndex];
                Windows.Get<MidiEditorWindow>().OpenFromFile(entry.GetFilePath());
            }

            if (ImGui.MenuItem("Edit Lyric"))
            {
                var entry = _navigator.CurrentPlaylist?.Songs?[songIndex];
                Windows.Get<LyricsEditorWindow>().OpenForSong(entry.GetFilePath());
                Windows.Open<LyricsEditorWindow>(focus: false);
            }

            if (ImGui.MenuItem(Language.common_action_open_in_explorer))
            {
                var entry = _navigator.CurrentPlaylist?.Songs?[songIndex];
                WindowsApi.OpenFileLocation(entry.GetFilePath());
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.BeginDisabled(lockMultipleDevicesOptions);
            if (ImGui.MenuItem(Language.playlist_menu_remove_song))
            {
                PlaylistManager.RemoveSync(songIndex);
            }
            ImGui.EndDisabled();
        }
    }

    private void DrawPlaylistDeleteButton(int songIndex)
    {
        using (ImRaii.PushColor(ImGuiCol.Button, Style.Colors.Transparent)
        .Push(ImGuiCol.ButtonHovered, Style.Colors.Transparent)
        .Push(ImGuiCol.ButtonActive, Style.Colors.Transparent))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
            if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, $"##DeletePlaylistSongBtn##{songIndex}"))
            {
                PlaylistManager.RemoveSync(songIndex);
            }
            ImGui.PopStyleVar();
        }
    }

    private void DrawPlaylistTrackDuration(PlaylistSong entry)
    {
        ImGui.Text(entry.GetSongLengthFormated());
    }

    private void DrawPlaylistTrackName(PlaylistSong entry)
    {
        var displayName = entry.GetDisplayName(Config.PlaylistDisplayTemplate);
        using (ImRaii.PushColor(ImGuiCol.Text, Config.playedSongColor, entry.IsPlayed))
        {
            ImGui.Text(displayName);
        }
        var fileName = entry.GetFileName();
        var songTooltipText = displayName == fileName
            ? $"{displayName}\n\n{entry.GetFileDirectory()}"
            : $"{displayName}\n\n{fileName}\n{entry.GetFileDirectory()}";
        ImUi.ToolTip(songTooltipText + "\n\n(Drag to reorder - right click for more options)");
    }
}
