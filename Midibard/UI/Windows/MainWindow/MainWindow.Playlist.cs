using System;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Extensions.Time;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Util.Lyrics;
using MidiBard.Playlist;
using MidiBard.Resources;
using MidiBard.Structs;

namespace MidiBard;

public partial class MainWindow
{
    private int songTargetIndexInputValue = 1;

    private void DrawCurrentPlaylist()
    {
        if (Plugin.Config.UseStandalonePlaylistWindow)
        {
            DrawStandalonePlaylistWindow();
        }
        else if (!Plugin.Config.miniPlayer)
        {
            DrawContent();
            ImGui.Spacing();
        }
    }

    private void DrawStandalonePlaylistWindow()
    {
        var playlist = Plugin.PlaylistManager.CurrentPlaylist;
        var title = Language.window_playlist +
            (playlist?.IsTemp == true ? " [Quick Load]" : "") +
            $" ({playlist?.Songs?.Count ?? 0})" +
            (playlist?.Duration > TimeSpan.Zero ? $" Duration: {playlist.Duration.GetDurationString()}" : "") +
            "###MidibardPlaylist";

        ImGui.SetNextWindowSize(new(ImGui.GetWindowSize().Y), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(ImGui.GetWindowPos() - new Vector2(2, 0), ImGuiCond.FirstUseEver, new Vector2(1, 0));

        using var _ = ImRaii.PushColor(ImGuiCol.TitleBgActive, Style.Components.WindowBg)
            .Push(ImGuiCol.TitleBg, Style.Components.WindowBg);

        if (ImGui.Begin(title, ref Plugin.Config.UseStandalonePlaylistWindow, ImGuiWindowFlags.NoDocking))
            DrawContent();

        ImGui.End();
    }

    private void DrawContent()
    {
        DrawPlaylistMenu();

        if (Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Any() ?? false)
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
        var isFiltered = Plugin.Config.enableSearching &&
            (!string.IsNullOrEmpty(PlaylistSearchString) ||
            Plugin.Config.SearchFilterPlayedOption != FilterPlayedSongOptions.ShowAll);

        var currentPlaylistId = Plugin.PlaylistManager.CurrentPlaylist?.Id ?? -1;
        if (isFiltered && currentPlaylistId != _lastRefreshedPlaylistId)
            RefreshPlaylistSearchResult();

        var itemCount = isFiltered ? searchedPlaylistIndexs.Count : Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Count ?? 0;

        var childSize = Plugin.Config.UseStandalonePlaylistWindow
            ? Vector2.Zero
            : new Vector2(-1, ImGui.GetTextLineHeightWithSpacing() * Math.Min(Plugin.Config.PlaylistMaxVisibleRows, itemCount));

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

            bool lockMultipleDevicesOptions = Plugin.Config.playOnMultipleDevices
                                        && Plugin.Config.useChatPlaylistSync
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

                    if (realIndex >= (Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Count ?? 0)) continue;

                    DrawPlayListEntry(realIndex, lockMultipleDevicesOptions);
                }
            }

            if (_playlistScrollToCurrentSong)
            {
                _playlistScrollToCurrentSong = false;
                int targetIndex = isFiltered
                    ? searchedPlaylistIndexs.FindIndex(i1 => i1 == Plugin.PlaylistManager.CurrentSongIndex)
                    : Plugin.PlaylistManager.CurrentSongIndex;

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
        var isInvalidSongIndex = i < 0 || i >= (Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Count ?? 0);
        if (isInvalidSongIndex) return;

        var entry = Plugin.PlaylistManager.CurrentPlaylist?.Songs?[i];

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
        if (ImGui.Selectable($"{songIndex + 1:000}##playlistItem", Plugin.PlaylistManager.CurrentSongIndex == songIndex,
                ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowDoubleClick | ImGuiSelectableFlags.AllowItemOverlap))
        {
            if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                if (!AgentPerformanceMetronome.IsEnsembleModeRunning)
                {
                    _ = Plugin.PlaybackUserActions.LoadPlaylistSong(songIndex);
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
                ImGui.Button($"({songIndex + 1}) {Plugin.PlaylistManager.CurrentPlaylist?.Songs?[songIndex].GetFileName()}");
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
                        Plugin.PlaylistManager.MoveSongToIndexSync(originalIndex, targetIndex);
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

            var song = Plugin.PlaylistManager.CurrentPlaylist?.Songs?[songIndex];
            var isFilePlayed = song.IsPlayed;

            using (ImRaii.PushColor(ImGuiCol.Button, Style.Components.ButtonInfoNormal)
            .Push(ImGuiCol.ButtonHovered, Style.Components.ButtonInfoNormal)
            .Push(ImGuiCol.ButtonActive, Style.Components.ButtonInfoNormal))
            {
                float fullWidth = ImGui.GetContentRegionAvail().X;
                ImGui.Button($"({songIndex + 1}) {Plugin.PlaylistManager.CurrentPlaylist?.Songs?[songIndex].GetFileName()}", new Vector2(fullWidth, 0));
            }

            ImGui.Separator();

            if (ImGui.MenuItem(Language.playlist_menu_toggle_played))
            {
                Plugin.PlaylistManager.ChangeSongPlayedStatusSync(songIndex, !isFilePlayed);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (ImGui.MenuItem(Language.playlist_menu_send_song_to_chat))
            {
                Plugin.PlaylistManager.SendSongToChat(songIndex);
            }

            if (ImGui.MenuItem(Language.playlist_menu_copy_song_name))
            {
                var songName = Plugin.PlaylistManager.GetPostSongName(songIndex);
                ImGui.SetClipboardText($"{songName}");
                ImGuiUtil.AddNotification(NotificationType.Info, Language.main_notify_song_name_copied);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.BeginDisabled(lockMultipleDevicesOptions);
            if (ImGui.MenuItem(Language.playlist_menu_move_to_top))
            {
                Plugin.PlaylistManager.MoveSongToIndexSync(songIndex, 0);
            }

            if (ImGui.MenuItem(Language.playlist_menu_move_to_bottom))
            {
                var lastIndex = (Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Count ?? 1) - 1;
                Plugin.PlaylistManager.MoveSongToIndexSync(songIndex, lastIndex);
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
                Plugin.PlaylistManager.MoveSongToIndexSync(songIndex, songTargetIndexInputValue - 1);
            }
            ImGui.EndDisabled();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (ImGui.MenuItem("Edit MIDI"))
            {
                var entry = Plugin.PlaylistManager.CurrentPlaylist?.Songs?[songIndex];
                Plugin.Windows.Get<MidiEditorWindow>().OpenFromFile(entry.GetFilePath());
            }

            if (ImGui.MenuItem("Edit Lyric"))
            {
                var entry = Plugin.PlaylistManager.CurrentPlaylist?.Songs?[songIndex];
                Plugin.Windows.Get<LyricsEditorWindow>().LoadLrcToEditor(new Lyrics(entry.GetFilePath()));
                Plugin.Windows.Open<LyricsEditorWindow>(focus: false);
            }

            if (ImGui.MenuItem(Language.common_action_open_in_explorer))
            {
                var entry = Plugin.PlaylistManager.CurrentPlaylist?.Songs?[songIndex];
                WindowsApi.OpenFileLocation(entry.GetFilePath());
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.BeginDisabled(lockMultipleDevicesOptions);
            if (ImGui.MenuItem(Language.playlist_menu_remove_song))
            {
                Plugin.PlaylistManager.RemoveSync(songIndex);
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
            if (ImGuiUtil.IconButton(FontAwesomeIcon.TrashAlt, $"##DeletePlaylistSongBtn##{songIndex}"))
            {
                Plugin.PlaylistManager.RemoveSync(songIndex);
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
        var displayName = entry.GetFileName();
        using (ImRaii.PushColor(ImGuiCol.Text, Plugin.Config.playedSongColor, entry.IsPlayed))
        {
            ImGui.Text(displayName);
        }
        var songTooltipText = $"{displayName}\n\n{entry.GetFileDirectory()}";
        ImGuiUtil.ToolTip(songTooltipText + "\n\n(Drag to reorder - right click for more options)");
    }
}
