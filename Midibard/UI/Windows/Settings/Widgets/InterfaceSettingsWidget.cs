using System;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Extensions.List;
using MidiBard.Resources;
using MidiBard.Util;

namespace MidiBard;

public sealed class InterfaceSettingsWidget : Widget
{
    public override string Title => Language.setting_interface_title;
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Desktop;

    public InterfaceSettingsWidget(WidgetContext ctx) : base(ctx) { }

    public override void Draw()
    {
        var cfg = Context.Plugin.Config;

        // Main window info
        if (ImGui.Checkbox(Language.setting_interface_show_now_playing, ref cfg.showNowPlayingInfo))
            Context.Plugin.IpcProvider.SyncAllSettings();
        ImGuiUtil.ToolTip(Language.setting_interface_show_now_playing);

        if (ImGui.Checkbox(Language.setting_interface_hide_player_info, ref cfg.hidePlayerInformationFromUi))
            Context.Plugin.IpcProvider.SyncAllSettings();
        ImGuiUtil.ToolTip(Language.setting_interface_hide_player_info);

        if (ImGui.Checkbox(Language.setting_general_show_server_bar_icon, ref cfg.ShowServerBarIcon))
        {
            Context.Plugin.IpcProvider.SyncAllSettings();
            Context.Plugin.ServerBarProvider.Update();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Show / hide elements
        ImGui.Text(Language.setting_interface_show_hide_elements);
        ImGui.Spacing();

        if (ImGui.Checkbox(Language.setting_perf_track_selection, ref cfg.ShowTrackSelection))
            Context.Plugin.IpcProvider.SyncAllSettings();

        if (ImGui.Checkbox(Language.setting_perf_auto_align_midi, ref cfg.UiShowAutoAlignMidi))
            Context.Plugin.IpcProvider.SyncAllSettings();

        if (ImGui.Checkbox(Language.setting_perf_auto_adapt_notes, ref cfg.UiShowAdaptNotesOOR))
            Context.Plugin.IpcProvider.SyncAllSettings();

        if (ImGui.Checkbox(Language.setting_perf_tone_mode, ref cfg.UiShowGuitarToneMode))
            Context.Plugin.IpcProvider.SyncAllSettings();

        if (ImGui.Checkbox(Language.setting_perf_play_speed, ref cfg.UiShowPlaySpeed))
            Context.Plugin.IpcProvider.SyncAllSettings();

        if (ImGui.Checkbox(Language.setting_perf_global_transpose, ref cfg.UiShowTransposeGlobal))
            Context.Plugin.IpcProvider.SyncAllSettings();

        if (ImGui.Checkbox(Language.setting_perf_ads_links, ref cfg.UiShowAdsLinks))
            Context.Plugin.IpcProvider.SyncAllSettings();

        if (ImGui.Checkbox(Language.setting_perf_ensemble_panel, ref cfg.UiShowEnsemblePanel))
            Context.Plugin.IpcProvider.SyncAllSettings();

        if (ImGui.Checkbox(Language.setting_perf_ensemble_start_mode, ref cfg.PlayButtonShowEnsembleStart))
            Context.Plugin.IpcProvider.SyncAllSettings();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Row counts
        ImGui.Text(Language.setting_perf_playlist_rows);
        ImGui.SetNextItemWidth(ImGui.GetFrameHeight() * 4f);
        if (ImGuiUtil.InputIntWithReset("##PlaylistMaxRows", ref cfg.PlaylistMaxVisibleRows, 1, () => 15))
            cfg.PlaylistMaxVisibleRows = Math.Clamp(cfg.PlaylistMaxVisibleRows, 1, 20);
        ImGuiUtil.ToolTip(Language.setting_perf_playlist_rows_tooltip);

        ImGui.Text(Language.setting_perf_track_selection_rows);
        ImGui.SetNextItemWidth(ImGui.GetFrameHeight() * 4f);
        if (ImGuiUtil.InputIntWithReset("##TrackMaxRows", ref cfg.TrackSelectionMaxVisibleRows, 1, () => 8))
            cfg.TrackSelectionMaxVisibleRows = Math.Clamp(cfg.TrackSelectionMaxVisibleRows, 1, 20);
        ImGuiUtil.ToolTip(Language.setting_perf_track_selection_rows_tooltip);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Pinned import folders
        DrawPinnedImportFolders();
    }

    private void DrawPinnedImportFolders()
    {
        if (!ImGui.CollapsingHeader(Language.setting_interface_pinned_import_folders, ImGuiTreeNodeFlags.NoAutoOpenOnLog)) return;

        using (ImRaii.PushIndent())
        {
            ImGui.Spacing();
            ImGui.Spacing();

            if (ImGuiUtil.PrimaryIconButton(FontAwesomeIcon.Plus, "##BtnAddPinnedFolder", Language.common_action_add_folder))
                AddPinnedFolderDialog();
            ImGuiUtil.HelpMarker(Language.setting_perf_pinned_folder_tooltip);

            ImGui.Spacing();
            ImGui.Spacing();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            var cfg = Context.Plugin.Config;

            if (ImGui.BeginTable("##PinnedFoldersTable", 3,
                    ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX |
                    ImGuiTableFlags.NoSavedSettings | ImGuiTableFlags.BordersInnerV))
            {
                ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn("Folder", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Options", ImGuiTableColumnFlags.WidthFixed);

                for (int i = 0; i < cfg.PinnedImportFolders.Count; i++)
                {
                    ImGui.PushID(i);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text($"{i + 1:00}");

                    ImGui.TableNextColumn();
                    ImGui.Selectable($"{cfg.PinnedImportFolders[i]}");

                    if (ImGui.BeginDragDropSource())
                    {
                        unsafe
                        {
                            ImGui.SetDragDropPayload("DND_PINNED_IMPORT_FOLDERS", new ReadOnlySpan<byte>(&i, sizeof(int)), ImGuiCond.None);
                            ImGui.Button($"({i + 1}) {cfg.PinnedImportFolders[i]}");
                        }
                        ImGui.EndDragDropSource();
                    }

                    using (ImRaii.PushColor(ImGuiCol.DragDropTarget, Style.Components.DragDropTarget))
                    {
                        if (ImGui.BeginDragDropTarget())
                        {
                            var payload = ImGui.AcceptDragDropPayload("DND_PINNED_IMPORT_FOLDERS");
                            bool isDropping;
                            unsafe { isDropping = !payload.IsNull; }

                            if (isDropping && payload.IsDelivery())
                            {
                                int originalIndex;
                                unsafe { originalIndex = *(int*)payload.Data; }
                                int offset = i - originalIndex;
                                if (offset != 0 && originalIndex + offset >= 0)
                                {
                                    cfg.PinnedImportFolders.MoveItemToIndex(originalIndex, originalIndex + offset);
                                    Context.Plugin.IpcProvider.SyncAllSettings();
                                    Context.Plugin.Ui.FileDialogService.OverwriteCustomPinnedFolders(cfg.PinnedImportFolders);
                                }
                            }
                            ImGui.EndDragDropTarget();
                        }
                    }

                    ImGui.TableNextColumn();
                    if (ImGuiUtil.IconButton(FontAwesomeIcon.FolderOpen, $"##OpenPinned_{i}", Language.common_action_open_folder))
                        WindowsApi.OpenFolder(cfg.PinnedImportFolders[i]);

                    ImGui.SameLine();
                    if (ImGuiUtil.DangerIconButton(FontAwesomeIcon.TrashAlt, $"##RemovePinned_{i}", Language.common_tooltip_confirm))
                    {
                        if (ImGui.GetIO().KeyCtrl)
                        {
                            cfg.PinnedImportFolders.SafeRemoveAt(i);
                            Context.Plugin.Ui.FileDialogService.OverwriteCustomPinnedFolders(cfg.PinnedImportFolders);
                        }
                    }

                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
        }
    }

    private void AddPinnedFolderDialog()
    {
        var cfg = Context.Plugin.Config;
        Context.Plugin.Ui.FileDialogService.FileDialogManager.OpenFolderDialog(
            "Select pinned folder",
            (result, filePath) =>
            {
                if (!result) return;
                cfg.PinnedImportFolders.Add(filePath);
                Context.Plugin.IpcProvider.SyncAllSettings();
                Context.Plugin.Ui.FileDialogService.OverwriteCustomPinnedFolders(cfg.PinnedImportFolders);
            },
            cfg.lastOpenedFolderPath);
    }
}
