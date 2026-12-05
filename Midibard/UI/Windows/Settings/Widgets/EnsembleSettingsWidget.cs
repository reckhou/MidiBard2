using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Ipc;
using MidiBard.Managers;
using MidiBard.Resources;
using MidiBard.Util;
using MidiBard.Util.ImGuiExt;

namespace MidiBard;

internal sealed class EnsembleSettingsWidget : Widget
{
    private static CultureInfo? _labelsCulture;
    private static string[]? _compensationModeLabels;

    private static void EnsureLabelsValid()
    {
        if (_labelsCulture == Language.Culture) return;
        _labelsCulture = Language.Culture;
        _compensationModeLabels =
        [
            Language.ensemble_comp_mode_none,
            Language.ensemble_comp_mode_manual,
            Language.ensemble_comp_mode_default,
        ];
    }

    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }
    private WindowManager Windows { get; }
    private FileDialogService FileDialogService { get; }
    private MidiFileConfigManager MidiFileConfigManager { get; }
    private EnsembleManager EnsembleManager { get; }
    private ChatWatcher ChatWatcher { get; }

    public EnsembleSettingsWidget(Configuration config, IpcProvider ipcProvider, WindowManager windows, FileDialogService fileDialogService, MidiFileConfigManager midiFileConfigManager, EnsembleManager ensembleManager, ChatWatcher chatWatcher)
    {
        Config = config;
        IpcProvider = ipcProvider;
        Windows = windows;
        FileDialogService = fileDialogService;
        MidiFileConfigManager = midiFileConfigManager;
        EnsembleManager = ensembleManager;
        ChatWatcher = chatWatcher;
    }

    public override void Draw()
    {
        EnsureLabelsValid();
        var cfg = Config;

        using (ImUi.Card("Sync", FontAwesomeIcon.Sync))
        {
            if (ImGui.Checkbox(Language.setting_ensemble_sync_clients, ref cfg.SyncClients))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_ensemble_sync_clients_tooltip);

            ImGui.SameLine(ImUi.GetWindowContentRegionWidth() - ImGui.GetFrameHeightWithSpacing() - ImUi.CalcIconSize(FontAwesomeIcon.ExchangeAlt).X);
            if (ImUi.IconButtonStyled(FontAwesomeIcon.ExchangeAlt, ImUiTone.Success, "##BtnSyncSettings", Language.main_btn_sync_settings))
            {
                IpcProvider.SyncAllSettings();
                DalamudApi.ShowNotification("Settings synced", NotificationType.Info, 5000);
            }

            if (ImGui.Checkbox(Language.setting_ensemble_monitor, ref cfg.MonitorOnEnsemble))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_ensemble_monitor_tooltip);

            ImGui.Text(Language.setting_ensemble_indicator_delay);
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.4f);
            if (ImGui.DragFloat("##EnsembleIndicatorDelay", ref cfg.EnsembleIndicatorDelay, 0.1f, 0, 10, "%.1fs"))
            {
                cfg.EnsembleIndicatorDelay = Math.Clamp(cfg.EnsembleIndicatorDelay, 0.0f, 10.0f);
                IpcProvider.SyncAllSettings();
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                cfg.EnsembleIndicatorDelay = 4.0f;
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip("Metronometer delay start time. Right-click to reset");

            if (ImGui.Checkbox("Use Heartbeat Sync##UseHeartbeatSync", ref cfg.UseHeartbeatSync))
                IpcProvider.SyncAllSettings();
            ImUi.HelpMarker("""
                When enabled, playback start is triggered by the game's performance broadcast packet
                (~3-second heartbeat sent to all nearby players) instead of the game-party ensemble packet.

                This allows groups of players that span multiple parties - or have members outside any party -
                to synchronise playback. All players must be in the same zone/instance.

                How to use:
                  1. Enable on all clients.
                  2. Leader clicks "Arm Heartbeat Sync" (arms all same-machine clients + party-chat members).
                  3. Non-party players on other machines click "Arm" on their own UI.
                  4. Leader equips an instrument (needed to generate the heartbeat packets).
                  5. The next heartbeat triggers DoPlay on all armed clients simultaneously.

                Party mode hybrid: when a party ensemble ready-check completes, all party members arm automatically.
                Non-party players on other machines still need to arm manually.
                """);

            if (cfg.UseHeartbeatSync)
            {
                using (ImRaii.PushIndent())
                {
                    ImGui.Text("Heartbeat Start Delay:");
                    ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.4f);
                    if (ImGui.DragFloat("##HeartbeatStartDelay", ref cfg.HeartbeatStartDelay, 0.001f, 0f, 10f, "%.3fs"))
                    {
                        cfg.HeartbeatStartDelay = Math.Clamp(cfg.HeartbeatStartDelay, 0.0f, 10.0f);
                        IpcProvider.SyncAllSettings();
                    }
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    {
                        cfg.HeartbeatStartDelay = 4.0f;
                        IpcProvider.SyncAllSettings();
                    }
                    ImUi.ToolTip("Non party delay start time (Usually same as Metronometer). Right-click to reset");

                    ImGui.SameLine();
                    if (ImUi.IconButtonStyled(FontAwesomeIcon.SatelliteDish, ImUiTone.Primary, "##HeartbeatStartDelayFromPing", "Sync from Ping"))
                    {
                        Task.Run(async () =>
                        {
                            var offset = await PingHelper.GetFfxivPingOffsetSecondsAsync();
                            if (offset != null)
                            {
                                cfg.HeartbeatStartDelay = 4.0f - offset.Value;
                                IpcProvider.SyncAllSettings();
                                DalamudApi.PluginLog.Information($"Ping detected. HeartbeatStartDelay updated to: {cfg.HeartbeatStartDelay:F3}s");
                                DalamudApi.ShowNotification($"Ping offset synchronized ({cfg.HeartbeatStartDelay:F3}s)", NotificationType.Success, 5000);
                            }
                            else
                            {
                                DalamudApi.ShowNotification("Failed to read ping", NotificationType.Error, 5000);
                            }
                        });
                    }

                    bool armed = EnsembleManager.HeartbeatSyncArmed;
                    if (armed)
                    {
                        ImGui.Spacing();
                        ImGui.TextColored(Style.Colors.GrassGreen, "  ARMED - waiting for heartbeat...");
                        ImGui.SameLine();
                        if (ImUi.ButtonStyled("Disarm##DisarmHeartbeatSync", ImUiTone.Danger))
                            EnsembleManager.DisarmHeartbeatSync();
                    }
                    else
                    {
                        ImGui.Spacing();
                        ImGui.Text("Listen To Character Name:");
                        if (ImGui.InputText("##HeartbeatSyncListenToCharacterName", ref cfg.HeartbeatSyncListenToCharacterName))
                        {
                            IpcProvider.SyncAllSettings();
                        }
                        ImGui.SameLine();
                        if (ImUi.IconButton(FontAwesomeIcon.Crosshairs, $"##SetFromTargetName", "Set From Target"))
                        {
                            cfg.HeartbeatSyncListenToCharacterName = DalamudApi.ObjectTable.LocalPlayer?.TargetObject?.GetPlayerNameWorld() ?? string.Empty;
                        }

                        ImGui.Spacing();
                        if (ImUi.ButtonStyled("Arm Heartbeat Sync##ArmHeartbeatSync", ImUiTone.Primary))
                        {
                            EnsembleManager.ArmAndBroadcastHeartbeatSync();
                        }
                        ImUi.ToolTip("Arms all same-machine clients and in-party cross-machine clients.\nPlayers on other machines outside the party must click Arm on their own UI.");
                    }
                }
            }

            if (ImGui.Checkbox("Enable Ensemble PlayMode", ref cfg.EnableEnsemblePlayMode))
            {
                IpcProvider.SyncAllSettings();
            }
        }

        ImGui.Spacing();

        using (ImUi.Card(Language.setting_ensembe_title, FontAwesomeIcon.Users))
        {
            bool pmdWasOn = cfg.playOnMultipleDevices;
            if (ImGui.Checkbox(Language.setting_ensemble_play_on_multiple_devices, ref cfg.playOnMultipleDevices))
            {
                if (pmdWasOn || cfg.playOnMultipleDevices)
                    ChatWatcher.SendPlayOnMultipleDevices(cfg.playOnMultipleDevices);
            }
            ImUi.HelpMarker("""
            Choose this if your bards are spread between different devices.
            Enables Party Chat Commands:
                pmd => Toggle play on multiple devices
                switchto [song index] => switch to song number
                startensemble => start ensemble
                stopensemble => stop ensemble

                play => start solo play
                stop => stop solo play
                close => stop playing

                speed [speed amount] => set playback speed
                transpose [transpose amount] => transpose global by octaves
                updateinstrument => update instrument
                updatedefaultperformer => updatedefaultperformer

                usechatplaylistsync =>use chat playlist sync, allow control playlist via chat
                playlistmove [song index] [to position] => move
                playlistremove [song index] => remove song from playlist
                reloadplaylist => reload playlist

                downloadsong [song url] => download song from xivmidi.com
            """);

            if (cfg.playOnMultipleDevices)
            {
                using (ImRaii.PushIndent())
                {
                    bool chatWasOn = cfg.useChatPlaylistSync;
                    if (ImGui.Checkbox("Use party chat for playlist sync", ref cfg.useChatPlaylistSync))
                    {
                        if (chatWasOn || cfg.useChatPlaylistSync)
                            ChatWatcher.SendUseChatPlaylistSync(cfg.useChatPlaylistSync);
                    }
                    ImUi.HelpMarker("When this option is active, only the party leader can remove and reorder songs from the playlist, these options are blocked for other members.");

                    ImGuiHelpers.ScaledDummy(0, 8);

                    if (ImGui.Checkbox("Using File Sharing Services", ref cfg.usingFileSharingServices))
                        IpcProvider.SyncAllSettings();
                    ImUi.ToolTip("Using File Sharing Services like Google Drive to sync songs and performer settings.");
                }
            }

            if (ImGui.Checkbox(Language.setting_ensemble_ignore_default_performer, ref cfg.IgnoreDefaultPerformer))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip("Ignores the default performer settings");

            if (ImGui.Checkbox("Ignore JSON files", ref cfg.IgnoreJsonConfigFile))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip("Allows testing track assignment rules without using the JSON files");

            if (ImGui.Checkbox("Ignore JSON check", ref cfg.IgnoreJsonConfigFileCheck))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip("Allows using JSON files that differ from the MIDI file (track order/name).");

            if (ImGui.Checkbox("Unequip Instruments On Ensemble End", ref cfg.UnequipInstrumentsOnEnsembleEnd))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_ensemble_update_instrument_on_begin, ref cfg.UpdateInstrumentBeforeReadyCheck))
            {
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip("Update instruments before start ensemble (Local bards only)");

            if (cfg.UpdateInstrumentBeforeReadyCheck)
            {
                ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.4f);
                if (ImGui.DragInt("Pre-ready check delay (ms)##PreReadyCheckDelay", ref cfg.PreReadyCheckDelayMs, 1, 0, 3000))
                {
                    cfg.PreReadyCheckDelayMs = Math.Clamp(cfg.PreReadyCheckDelayMs, 0, 3000);
                    IpcProvider.SyncAllSettings();
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    cfg.PreReadyCheckDelayMs = 500;
                    IpcProvider.SyncAllSettings();
                }
                ImUi.ToolTip("Delay between sending instrument update and triggering the ready check.");
            }

            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.4f);
            if (ImGui.DragFloat("Ensemble Stop Delay##EnsembleStopDelay", ref cfg.EnsembleStopDelay, 1, 0, 10, "%.1fs"))
            {
                cfg.EnsembleStopDelay = Math.Clamp(cfg.EnsembleStopDelay, 0, 10);
                IpcProvider.SyncAllSettings();
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                cfg.EnsembleStopDelay = 3;
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip("Automatically stops the ensemble while the metronome is running.");

            ImGui.Spacing();
            ImGui.Spacing();

            using (ImUi.Card("Auto Set Game Settings", FontAwesomeIcon.Cogs, style: ImUiCardStyle.Outlined))
            {
                if (ImGui.Checkbox("Auto set off AFK switching time", ref cfg.AutoSetOffAFKSwitchingTime))
                {
                    IpcProvider.SyncAllSettings();
                }
                ImUi.ToolTip("Disable afk switching time while in performance mode");

                if (ImGui.Checkbox("Auto set FPS to 60", ref cfg.AutoSetFps))
                {
                    IpcProvider.SyncAllSettings();
                }
                ImUi.ToolTip("Set FPS to 60 during perfomance mode, restoring the original setting afterward");

                if (ImGui.Checkbox("Auto set limit FPS when inactive", ref cfg.AutoSetLimitFpsWhenInactive))
                {
                    IpcProvider.SyncAllSettings();
                }
                ImUi.ToolTip("Enable/disable inactive FPS limiting during performance mode, restoring the original setting afterward");

                if (ImGui.Checkbox("Auto set display object limit", ref cfg.AutoSetDisplayObjectLimit))
                {
                    IpcProvider.SyncAllSettings();
                }
                ImUi.ToolTip("Set display object limit to minimun during performance mode, restoring the original setting afterward");
            }

            ImGui.AlignTextToFramePadding();
            ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
            ImGui.Text(Language.setting_ensemble_compensation_mode);
            if (ImUi.EnumCombo("##CompensationMode", ref cfg.CompensationMode, labelsOverride: _compensationModeLabels))
                IpcProvider.SyncAllSettings();
            ImUi.HelpMarker("""
              Ensemble instrument compensation mode selection:

              None:
              No instrument delay compensation for instruments is performed during ensemble mode.

              Manual:
              Allows you to adjust the delay compensation value for each instrument.

              Default:
              New default instrument delay compensation mode, with different compensation times for notes of different pitches.
              """);

            ImGui.SameLine();
            using (ImRaii.Disabled(cfg.CompensationMode != CompensationModes.ByInstrument))
            {
                if (ImUi.IconButton(FontAwesomeIcon.SlidersH, "##InstrumentCompensations", "Instrument Compensations"))
                    Windows.Toggle<InstrumentCompensationWindow>();
            }
        }
        ImGui.Spacing();
        DrawDefaultPerformerOptions();
        ImGui.Spacing();
        DrawDefaultPlaylistOptions();
        ImGui.Spacing();
        DrawTrackAssignmentGlobalSettings();
        ImGui.Spacing();
        DrawEnsembleMembersSettings();
    }

    private void DrawDefaultPerformerOptions()
    {
        using var card = ImUi.CollapsibleCard(Language.setting_ensemble_default_performer, FontAwesomeIcon.UserCog, defaultOpen: false);
        if (!card.Open) return;

        ImGui.Spacing();
        using (ImRaii.PushIndent())
        {
            ImGui.Text(Language.setting_ensemble_default_performer_folder);
            ImUi.HelpMarker("""
            The default performer is a configuration file used by the ensemble to assign default tracks to bards.
            You can set it up in the ensemble panel by assigning tracks to each bard and then using the Export to Default Performer option.
            This way, every time you load a song, the bards will always have the same tracks assigned. If a specific JSON configuration file exists for the song, it will override this configuration.
            """);

            ImGui.Text(Path.ChangeExtension(Config.defaultPerformerFolder, null).EllipsisPath(40));

            ImGui.SameLine();
            ImGuiHelpers.ScaledDummy(20);
            ImGui.SameLine();

            if (ImUi.IconButton(FontAwesomeIcon.FolderOpen, "##BtnOpenDefaultPerformerFolder", Language.common_action_open_folder))
                WindowsApi.OpenFolder(Config.defaultPerformerFolder);

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.FolderPlus, "##BtnChangeDefaultPerformerFolder", Language.common_action_change_folder))
            {
                FileDialogService.FileDialogManager.OpenFolderDialog("Set Default Performer Folder", (result, filePath) =>
                {
                    if (!result) return;
                    MidiFileConfigManager.SetDefaultPerformerFolder(filePath);
                    IpcProvider.SyncAllSettings();
                    IpcProvider.UpdateDefaultPerformer(MidiFileConfigManager.defaultPerformer);
                }, Config.defaultPerformerFolder);
            }

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.RedoAlt, "##BtnResetDefaultPerformerFolder", "Reset default performer"))
                MidiFileConfigManager.ResetDefaultPerformer();

            ImGui.Separator();
            ImGui.Spacing();
            ImGui.Text(Language.setting_ensemble_default_performer_tracks);

            var partyMembers = DalamudApi.PartyList
                .Select(p => p.GetPartyMemberData())
                .Where(p => MidiFileConfigManager.defaultPerformer?.TrackMappingDict?.ContainsKey(p.Cid) == true)
                .ToList();

            if (partyMembers.Count == 0)
            {
                using (ImRaii.PushIndent())
                {
                    ImGui.Text(Language.common_label_empty);
                }
            }

            foreach (var partyMember in partyMembers)
            {
                var playerInfo = $"{partyMember.Name}@{partyMember.World}";
                var playerTracks = string.Join(", ", MidiFileConfigManager.defaultPerformer.TrackMappingDict
                    .GetValueOrDefault(partyMember.Cid).Select(n => n + 1));
                ImGui.Text(playerInfo);
                using (ImRaii.PushIndent())
                {
                    ImGui.Text($"Tracks: {playerTracks}");
                }
            }
        }
        ImGui.Spacing();
    }

    private void DrawDefaultPlaylistOptions()
    {
        using var card = ImUi.CollapsibleCard("Playlist", FontAwesomeIcon.List, defaultOpen: false);
        if (!card.Open) return;

        ImGui.Spacing();
        using (ImRaii.PushIndent())
        {
            ImGui.Text(Language.setting_ensemble_playlist_folder);
            ImUi.HelpMarker("""
        Folder where the song database and playlists are stored.
        Clients with separate configuration folders must set the same playlist folder so they can share a single database file.
        """);
            ImGui.Text(Path.ChangeExtension(Config.defaultPlaylistFolder, null).EllipsisPath(40));
            ImGui.SameLine();
            ImGui.Dummy(ImGuiHelpers.ScaledVector2(20));
            ImGui.SameLine();

            if (ImUi.IconButton(FontAwesomeIcon.FolderOpen, "##BtnOpenPlaylistFolder", Language.common_action_open_folder))
                WindowsApi.OpenFolder(Config.defaultPlaylistFolder);

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.FolderPlus, "##BtnChangePlaylistFolder", Language.common_action_change_folder))
            {
                FileDialogService.FileDialogManager.OpenFolderDialog("Set Playlist Folder", (result, filePath) =>
                {
                    if (result) _ = ChangeDatabaseFolderAsync(filePath);
                }, Config.defaultPlaylistFolder);
            }

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.RedoAlt, "##BtnResetPlaylistFolder", "Reset playlist folder"))
                _ = ChangeDatabaseFolderAsync(DalamudApi.PluginInterface.ConfigDirectory.FullName);
        }
        ImGui.Spacing();
    }

    private Task ChangeDatabaseFolderAsync(string newFolderPath)
    {
        return Task.Run(async () =>
        {
            const string dbFileName = "midibard.db";
            const string logFileName = "midibard-log.db";

            var currentFolder = Config.defaultPlaylistFolder ?? DalamudApi.PluginInterface.GetPluginConfigDirectory();

            if (string.Equals(Path.GetFullPath(newFolderPath), Path.GetFullPath(currentFolder), StringComparison.OrdinalIgnoreCase))
            {
                DalamudApi.ShowNotification("Database is already in this folder.", NotificationType.Info, 5000);
                return;
            }

            var newDbPath = Path.Combine(newFolderPath, dbFileName);
            if (File.Exists(newDbPath))
            {
                DalamudApi.ShowNotification("A database file already exists at the destination folder.", NotificationType.Warning, 5000);
                return;
            }

            IpcProvider.BroadcastDisconnectDatabase();
            await Task.Delay(2500);

            var currentDbPath = Path.Combine(currentFolder, dbFileName);
            var currentLogPath = Path.Combine(currentFolder, logFileName);
            var newLogPath = Path.Combine(newFolderPath, logFileName);

            try
            {
                BackupService.MoveDatabaseFiles(currentDbPath, newDbPath, currentLogPath, newLogPath);

                Config.defaultPlaylistFolder = newFolderPath;
                IpcProvider.SyncAllSettings();
                await Task.Delay(300);

                DalamudApi.ShowNotification($"Database moved to: {newFolderPath}", NotificationType.Success, 5000);
            }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Error(ex, "[Database] Failed to move database to new folder");
                DalamudApi.ShowNotification("Failed to move database. Check log for details.", NotificationType.Error, 5000);
            }
            finally
            {
                IpcProvider.BroadcastReconnectDatabase();
            }
        });
    }

    private void DrawTrackAssignmentGlobalSettings()
    {
        using var card = ImUi.CollapsibleCard("Global Track Assignment Rules", FontAwesomeIcon.Random, defaultOpen: false);
        if (!card.Open) return;
        using (ImRaii.PushIndent())
        {
            var cfg = Config;

            var enabled = cfg.TrackAssignment.Enabled;
            if (ImGui.Checkbox("Enable track assignment rules##TAGlobalEnabled", ref enabled))
            {
                cfg.TrackAssignment.Enabled = enabled;
                IpcProvider.SyncAllSettings();
            }
            ImUi.HelpMarker("When enabled, tracks are automatically assigned to ensemble members based on each member's regex rules");

            using (ImRaii.Disabled(!cfg.TrackAssignment.Enabled))
            {
                var assignUnmatched = cfg.TrackAssignment.AssignUnmatchedTracksSequentially;
                if (ImGui.Checkbox("Assign unmatched tracks sequentially##TAUnmatched", ref assignUnmatched))
                {
                    cfg.TrackAssignment.AssignUnmatchedTracksSequentially = assignUnmatched;
                    IpcProvider.SyncAllSettings();
                }
                ImUi.HelpMarker("Tracks that match no member's rules are assigned to members in order (1, 2, 3, ...)");

                var compactAbsent = cfg.TrackAssignment.CompactAbsentMembers;
                if (ImGui.Checkbox("Compact absent members##TACompact", ref compactAbsent))
                {
                    cfg.TrackAssignment.CompactAbsentMembers = compactAbsent;
                    IpcProvider.SyncAllSettings();
                }
                ImUi.HelpMarker("When enabled, members not in the party are skipped and slots are remapped sequentially against only the present members");

                var stopAfterMax = cfg.TrackAssignment.StopAssignmentAfterMaxPerformers;
                if (ImGui.Checkbox("Stop assignment after max performers##TAStopAfterMax", ref stopAfterMax))
                {
                    cfg.TrackAssignment.StopAssignmentAfterMaxPerformers = stopAfterMax;
                    IpcProvider.SyncAllSettings();
                }
                ImUi.HelpMarker("When enabled, once all MaxPerformers slots are filled no further tracks are assigned");

                var maxPerformers = cfg.TrackAssignment.MaxPerformers;
                ImGui.Text("Max performers:");
                ImGui.SetNextItemWidth(80f * ImGuiHelpers.GlobalScale);
                if (ImGui.InputInt("##TAMaxPerformers", ref maxPerformers, 1, 1, default, ImGuiInputTextFlags.AutoSelectAll))
                {
                    cfg.TrackAssignment.MaxPerformers = Math.Clamp(maxPerformers, 1, 32);
                    IpcProvider.SyncAllSettings();
                }

                if (ImUi.ButtonStyled("Edit Global Track Assign Rules##OpenGlobalCaptureRules", ImUiTone.Primary))
                    Windows.Get<TrackAssignmentRulesWindow>().OpenForGlobalRules();

                ImUi.ToolTip("Rules that dynamically group tracks by a captured value and assign them to players in order");
            }
        }
    }

    private void DrawEnsembleMembersSettings()
    {
        using var card = ImUi.CollapsibleCard(Language.setting_ensemble_party_members, FontAwesomeIcon.Users, defaultOpen: false);
        if (!card.Open) return;

        using (ImRaii.PushIndent())
        {
            var partyMembers = DalamudApi.PartyList.Select(p => p.GetPartyMemberData()).ToList();
            ImGui.Text(Language.setting_ensemble_display_order);
            ImUi.HelpMarker("""
            The order used to show bards in the ensemble panel (Drag to reorder)

            Linked members let you automatically apply the same JSON configuration to multiple performers.
            Any track assigned to the parent member is also assigned to the linked member.
            """);

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            var cfg = Config;
            (ulong parentCid, ulong linkedCid)? pendingUnlink = null;
            (ulong parentCid, ulong targetCid)? pendingLink = null;

            if (ImGui.BeginTable("##EnsembleMemberTable", 3,
                    ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX |
                    ImGuiTableFlags.NoSavedSettings | ImGuiTableFlags.BordersInnerV))
            {
                ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Options", ImGuiTableColumnFlags.WidthFixed);

                for (int i = 0; i < cfg.EnsembleMemberConfigs.Count; i++)
                {
                    var member = cfg.EnsembleMemberConfigs[i];
                    ImGui.PushID(i);
                    ImGui.TableNextRow();

                    ImGui.TableNextColumn();
                    ImGui.Text($"{i + 1:00}");

                    ImGui.TableNextColumn();
                    ImGui.Selectable($"{member.Name}");

                    if (ImGui.BeginDragDropSource())
                    {
                        unsafe
                        {
                            ImGui.SetDragDropPayload("DND_ENSEMBLE_MEMBER", new System.ReadOnlySpan<byte>(&i, sizeof(int)), ImGuiCond.None);
                            ImGui.Button($"({i + 1}) {member.Name}");
                        }
                        ImGui.EndDragDropSource();
                    }

                    using (ImRaii.PushColor(ImGuiCol.DragDropTarget, Style.Components.DragDropTarget))
                    {
                        if (ImGui.BeginDragDropTarget())
                        {
                            var payload = ImGui.AcceptDragDropPayload("DND_ENSEMBLE_MEMBER");
                            bool isDropping;
                            unsafe { isDropping = !payload.IsNull; }

                            if (isDropping && payload.IsDelivery())
                            {
                                int originalIndex;
                                unsafe { originalIndex = *(int*)payload.Data; }
                                int offset = i - originalIndex;
                                if (offset != 0 && originalIndex + offset >= 0)
                                {
                                    cfg.EnsembleMemberConfigs.MoveItemToIndex(originalIndex, originalIndex + offset);
                                    IpcProvider.SyncAllSettings();
                                }
                            }
                            ImGui.EndDragDropTarget();
                        }
                    }

                    using (ImRaii.PushIndent())
                    {
                        for (int j = 0; j < member.LinkedEnsembleMembers.Count; j++)
                        {
                            var linkedMember = member.LinkedEnsembleMembers[j];
                            if (ImUi.IconButtonStyled(FontAwesomeIcon.Unlink, ImUiTone.Danger, $"##UnlinkEnsembleMember_{j}", "Unlink Ensemble Member"))
                            {
                                if (ImGui.GetIO().KeyCtrl)
                                {
                                    pendingUnlink = (member.Cid, linkedMember.Cid);
                                }
                            }
                            ImUi.ToolTip(Language.common_tooltip_confirm);

                            ImGui.SameLine();
                            ImGui.Text($"{linkedMember.Name}");

                        }
                    }

                    ImGui.TableNextColumn();
                    using (ImRaii.Disabled(member.LinkedEnsembleMembers.Count != 0))
                    {
                        if (ImUi.IconButton(FontAwesomeIcon.Link, $"##LinkEnsembleMember_{i}", "Link Ensemble Member"))
                            ImGui.OpenPopup("LinkEnsembleMember");

                        if (ImGui.BeginPopup("LinkEnsembleMember"))
                        {
                            ImGui.Text("Associate with:");
                            ImGui.Separator();
                            for (int t = 0; t < cfg.EnsembleMemberConfigs.Count; t++)
                            {
                                if (t == i) continue;
                                var target = cfg.EnsembleMemberConfigs[t];
                                if (ImGui.MenuItem(target.Name))
                                {
                                    pendingLink = (member.Cid, target.Cid);
                                }
                            }
                            ImGui.EndPopup();
                        }
                    }

                    ImGui.SameLine();
                    using (ImRaii.Disabled(!cfg.TrackAssignment.Enabled))
                    {
                        var hasActiveRules = member.TrackAssignmentEnabled && member.TrackRules?.Count > 0;
                        using (ImRaii.PushColor(ImGuiCol.Text, Style.Colors.Blue, hasActiveRules))
                        {
                            if (ImUi.IconButton(FontAwesomeIcon.SlidersH, $"##EditTrackRules_{i}", "Edit Individual Track Assignment Rules"))
                            {
                                Windows.Get<TrackAssignmentRulesWindow>().OpenForMember(member);
                                Windows.Open<TrackAssignmentRulesWindow>(focus: false);
                            }
                        }
                    }

                    ImGui.SameLine();
                    if (ImUi.IconButton(FontAwesomeIcon.ArrowAltCircleUp, $"##MoveUpMember_{i}"))
                    {
                        cfg.EnsembleMemberConfigs.MoveItemToIndex(i, i - 1);
                        IpcProvider.SyncAllSettings();
                    }
                    ImGui.SameLine();
                    if (ImUi.IconButton(FontAwesomeIcon.ArrowCircleDown, $"##MoveDownMember_{i}"))
                    {
                        cfg.EnsembleMemberConfigs.MoveItemToIndex(i, i + 1);
                        IpcProvider.SyncAllSettings();
                    }
                    ImGui.SameLine();
                    if (ImUi.IconButtonStyled(FontAwesomeIcon.TrashAlt, ImUiTone.Danger, $"##RemoveMember_{i}", Language.common_tooltip_confirm))
                    {
                        if (ImGui.GetIO().KeyCtrl)
                        {
                            cfg.EnsembleMemberConfigs.SafeRemoveAt(i);
                            IpcProvider.SyncAllSettings();
                        }
                    }

                    ImGui.PopID();
                }
                ImGui.EndTable();
            }

            // scheduled actions
            if (pendingUnlink is { } u)
            {
                cfg.UnlinkEnsembleMember(u.parentCid, u.linkedCid);
                IpcProvider.SyncAllSettings();
            }
            if (pendingLink is { } l)
            {
                cfg.LinkEnsembleMember(l.parentCid, l.targetCid);
                IpcProvider.SyncAllSettings();
            }

            ImGui.Spacing();

            bool allPartyMembersInConfig = partyMembers.All(p => ContainsCidDeep(cfg.EnsembleMemberConfigs, p.Cid));
            using (ImRaii.Disabled(allPartyMembersInConfig))
            {
                ImGui.Text(Language.setting_ensemble_available_party_members);
                if (ImGui.BeginCombo("##PartyMemberSelectList", "Select"))
                {
                    foreach (var partyMember in partyMembers)
                    {
                        if (!ContainsCidDeep(cfg.EnsembleMemberConfigs, partyMember.Cid))
                        {
                            var playerInfo = $"{partyMember.Name}@{partyMember.World}";
                            if (ImGui.Selectable($"{playerInfo}##{partyMember.Cid}", false))
                            {
                                cfg.AddEnsembleMemberConfig(new EnsembleMemberConfig
                                {
                                    Cid = partyMember.Cid,
                                    Name = playerInfo,
                                });
                                IpcProvider.SyncAllSettings();
                            }
                        }
                    }
                    ImGui.EndCombo();
                }
            }
        }
    }

    // private unsafe void ChangeEnsembleSoundSettings()
    // {
    //     var perfModule = PerformanceModule.Instance();
    //     if (perfModule == null) return;
    //     bool muteOthers = perfModule->Settings1.HasFlag(PerformanceModule.PerformanceSetting1Flag.MuteOtherPerformers);
    //     bool playbackTypeAllMembers = perfModule->Settings1.HasFlag(PerformanceModule.PerformanceSetting1Flag.PlaybackTypeAllMembers);

    //     DalamudApi.PluginLog.Warning($"muteOthers: {muteOthers}");
    //     DalamudApi.PluginLog.Warning($"playbackTypeAllMembers: {playbackTypeAllMembers}");
    //     // disable MuteOtherPerformers
    //     perfModule->Settings1 &= ~PerformanceModule.PerformanceSetting1Flag.MuteOtherPerformers;
    //     // set PlaybackTypeAllMembers
    //     perfModule->Settings1 |= PerformanceModule.PerformanceSetting1Flag.PlaybackTypeAllMembers;
    // }

    private static bool ContainsCidDeep(List<EnsembleMemberConfig> list, ulong cid)
    {
        foreach (var config in list)
        {
            if (config.Cid == cid) return true;
            if (config.LinkedEnsembleMembers?.Any(m => m.Cid == cid) ?? false) return true;
        }
        return false;
    }
}
