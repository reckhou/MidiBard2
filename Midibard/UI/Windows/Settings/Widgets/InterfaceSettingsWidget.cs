using System;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Ipc;
using MidiBard.Resources;

namespace MidiBard;

internal sealed class InterfaceSettingsWidget : Widget
{
    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }
    private FileDialogService FileDialogService { get; }
    private ServerBarProvider ServerBarProvider { get; }

    public InterfaceSettingsWidget(Configuration config, IpcProvider ipcProvider, FileDialogService fileDialogService, ServerBarProvider serverBarProvider)
    {
        Config = config;
        IpcProvider = ipcProvider;
        FileDialogService = fileDialogService;
        ServerBarProvider = serverBarProvider;
    }

    public override void Draw()
    {
        var cfg = Config;

        using (ImUi.Card("Main Window", FontAwesomeIcon.WindowMaximize))
        {
            if (ImGui.Checkbox(Language.setting_interface_show_now_playing, ref cfg.showNowPlayingInfo))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_interface_show_now_playing);

            if (ImGui.Checkbox(Language.setting_interface_hide_player_info, ref cfg.hidePlayerInformationFromUi))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_interface_hide_player_info);

            if (ImGui.Checkbox(Language.setting_general_show_server_bar_icon, ref cfg.ShowServerBarIcon))
            {
                IpcProvider.SyncAllSettings();
                ServerBarProvider.Update();
            }
        }

        ImGui.Spacing();

        using (ImUi.Card(Language.setting_interface_show_hide_elements, FontAwesomeIcon.Eye))
        {

            if (ImGui.Checkbox(Language.setting_perf_track_selection, ref cfg.ShowTrackSelection))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_perf_auto_align_midi, ref cfg.UiShowAutoAlignMidi))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_perf_auto_adapt_notes, ref cfg.UiShowAdaptNotesOOR))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_perf_tone_mode, ref cfg.UiShowGuitarToneMode))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_perf_play_speed, ref cfg.UiShowPlaySpeed))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_perf_global_transpose, ref cfg.UiShowTransposeGlobal))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_perf_ads_links, ref cfg.UiShowAdsLinks))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_perf_ensemble_panel, ref cfg.UiShowEnsemblePanel))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_perf_ensemble_start_mode, ref cfg.PlayButtonShowEnsembleStart))
                IpcProvider.SyncAllSettings();
        }

        ImGui.Spacing();

        using (ImUi.Card("Lists", FontAwesomeIcon.ListOl))
        {

            ImGui.Text(Language.setting_perf_playlist_rows);
            ImGui.SetNextItemWidth(ImGui.GetFrameHeight() * 4f);
            if (ImUi.InputIntWithReset("##PlaylistMaxRows", ref cfg.PlaylistMaxVisibleRows, 1, () => 15))
                cfg.PlaylistMaxVisibleRows = Math.Clamp(cfg.PlaylistMaxVisibleRows, 1, 20);
            ImUi.ToolTip(Language.setting_perf_playlist_rows_tooltip);

            ImGui.Text(Language.setting_perf_track_selection_rows);
            ImGui.SetNextItemWidth(ImGui.GetFrameHeight() * 4f);
            if (ImUi.InputIntWithReset("##TrackMaxRows", ref cfg.TrackSelectionMaxVisibleRows, 1, () => 8))
                cfg.TrackSelectionMaxVisibleRows = Math.Clamp(cfg.TrackSelectionMaxVisibleRows, 1, 20);
            ImUi.ToolTip(Language.setting_perf_track_selection_rows_tooltip);
        }

        ImGui.Spacing();

        DrawPinnedImportFolders();
    }

    private void DrawPinnedImportFolders()
    {
        using var card = ImUi.CollapsibleCard(Language.setting_interface_pinned_import_folders, FontAwesomeIcon.Thumbtack,
            defaultOpen: false, badge: Config.PinnedImportFolders.Count.ToString());
        if (!card.Open) return;

        {
            if (ImUi.IconButtonStyled(FontAwesomeIcon.Plus, ImUiTone.Primary, "##BtnAddPinnedFolder", Language.common_action_add_folder))
                AddPinnedFolderDialog();
            ImUi.HelpMarker(Language.setting_perf_pinned_folder_tooltip);

            ImGui.Spacing();

            var cfg = Config;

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
                                    IpcProvider.SyncAllSettings();
                                    FileDialogService.OverwriteCustomPinnedFolders(cfg.PinnedImportFolders);
                                }
                            }
                            ImGui.EndDragDropTarget();
                        }
                    }

                    ImGui.TableNextColumn();
                    if (ImUi.IconButton(FontAwesomeIcon.FolderOpen, $"##OpenPinned_{i}", Language.common_action_open_folder))
                        WindowsApi.OpenFolder(cfg.PinnedImportFolders[i]);

                    ImGui.SameLine();
                    if (ImUi.IconButtonStyled(FontAwesomeIcon.TrashAlt, ImUiTone.Danger, $"##RemovePinned_{i}", Language.common_tooltip_confirm))
                    {
                        if (ImGui.GetIO().KeyCtrl)
                        {
                            cfg.PinnedImportFolders.SafeRemoveAt(i);
                            FileDialogService.OverwriteCustomPinnedFolders(cfg.PinnedImportFolders);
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
        var cfg = Config;
        FileDialogService.FileDialogManager.OpenFolderDialog(
            "Select pinned folder",
            (result, filePath) =>
            {
                if (!result) return;
                cfg.PinnedImportFolders.Add(filePath);
                IpcProvider.SyncAllSettings();
                FileDialogService.OverwriteCustomPinnedFolders(cfg.PinnedImportFolders);
            },
            cfg.lastOpenedFolderPath);
    }
}
