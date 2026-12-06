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

        DrawSyncCard();
        ImGui.Spacing();
        DrawTimingsCard();
        ImGui.Spacing();
        DrawInstrumentsCard();
        ImGui.Spacing();
        DrawGameSettingsCard();
        ImGui.Spacing();
        DrawTrackAssignmentCard();
        ImGui.Spacing();
        DrawEnsembleMembersSettings();
        ImGui.Spacing();
        DrawDefaultPlaylistOptions();
    }

    /// <summary>Keeping the clients together: settings sync, multiple devices, heartbeat sync.</summary>
    private void DrawSyncCard()
    {
        var cfg = Config;
        using (ImUi.Card($"{Language.ensemble_settings_card_sync}###EnsembleSyncCard", FontAwesomeIcon.Sync))
        {
            if (ImGui.Checkbox(Language.setting_ensemble_sync_clients, ref cfg.SyncClients))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_ensemble_sync_clients_tooltip);

            ImGui.SameLine(ImUi.GetWindowContentRegionWidth() - ImGui.GetFrameHeightWithSpacing() - ImUi.CalcIconSize(FontAwesomeIcon.ExchangeAlt).X);
            if (ImUi.IconButtonStyled(FontAwesomeIcon.ExchangeAlt, ImUiTone.Success, "##BtnSyncSettings", Language.main_btn_sync_settings))
            {
                IpcProvider.SyncAllSettings();
                DalamudApi.ShowNotification(Language.ensemble_settings_settings_synced, NotificationType.Info, 5000);
            }

            if (ImGui.Checkbox(Language.setting_ensemble_monitor, ref cfg.MonitorOnEnsemble))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_ensemble_monitor_tooltip);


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
                    if (ImGui.Checkbox($"{Language.ensemble_settings_chat_playlist_sync}##useChatPlaylistSync", ref cfg.useChatPlaylistSync))
                    {
                        if (chatWasOn || cfg.useChatPlaylistSync)
                            ChatWatcher.SendUseChatPlaylistSync(cfg.useChatPlaylistSync);
                    }
                    ImUi.HelpMarker(Language.ensemble_settings_chat_playlist_sync_help);

                    ImGuiHelpers.ScaledDummy(0, 8);

                    if (ImGui.Checkbox($"{Language.ensemble_settings_file_sharing}##usingFileSharingServices", ref cfg.usingFileSharingServices))
                        IpcProvider.SyncAllSettings();
                    ImUi.ToolTip(Language.ensemble_settings_file_sharing_tooltip);
                }
            }


            if (ImGui.Checkbox($"{Language.ensemble_settings_use_heartbeat}##UseHeartbeatSync", ref cfg.UseHeartbeatSync))
                IpcProvider.SyncAllSettings();
            ImUi.HelpMarker(Language.ensemble_settings_heartbeat_help);

            if (cfg.UseHeartbeatSync)
            {
                using (ImRaii.PushIndent())
                {
                    ImGui.Text(Language.ensemble_settings_heartbeat_start_delay);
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
                    ImUi.ToolTip(Language.ensemble_settings_heartbeat_start_delay_tooltip);

                    ImGui.SameLine();
                    if (ImUi.IconButtonStyled(FontAwesomeIcon.SatelliteDish, ImUiTone.Primary, "##HeartbeatStartDelayFromPing", Language.ensemble_settings_sync_from_ping))
                    {
                        Task.Run(async () =>
                        {
                            var offset = await PingHelper.GetFfxivPingOffsetSecondsAsync();
                            if (offset != null)
                            {
                                cfg.HeartbeatStartDelay = 4.0f - offset.Value;
                                IpcProvider.SyncAllSettings();
                                DalamudApi.PluginLog.Information($"Ping detected. HeartbeatStartDelay updated to: {cfg.HeartbeatStartDelay:F3}s");
                                DalamudApi.ShowNotification(string.Format(Language.ensemble_settings_ping_synced, cfg.HeartbeatStartDelay), NotificationType.Success, 5000);
                            }
                            else
                            {
                                DalamudApi.ShowNotification(Language.ensemble_settings_ping_failed, NotificationType.Error, 5000);
                            }
                        });
                    }

                    bool armed = EnsembleManager.HeartbeatSyncArmed;
                    if (armed)
                    {
                        ImGui.Spacing();
                        ImGui.TextColored(Style.Colors.GrassGreen, Language.ensemble_settings_armed_waiting);
                        ImGui.SameLine();
                        if (ImUi.ButtonStyled($"{Language.ensemble_settings_disarm}##DisarmHeartbeatSync", ImUiTone.Danger))
                            EnsembleManager.DisarmHeartbeatSync();
                    }
                    else
                    {
                        ImGui.Spacing();
                        ImGui.Text(Language.ensemble_settings_listen_to_character);
                        if (ImGui.InputText("##HeartbeatSyncListenToCharacterName", ref cfg.HeartbeatSyncListenToCharacterName))
                        {
                            IpcProvider.SyncAllSettings();
                        }
                        ImGui.SameLine();
                        if (ImUi.IconButton(FontAwesomeIcon.Crosshairs, $"##SetFromTargetName", Language.ensemble_settings_set_from_target))
                        {
                            cfg.HeartbeatSyncListenToCharacterName = DalamudApi.ObjectTable.LocalPlayer?.TargetObject?.GetPlayerNameWorld() ?? string.Empty;
                        }

                        ImGui.Spacing();
                        if (ImUi.ButtonStyled($"{Language.heartbeat_arm}##ArmHeartbeatSync", ImUiTone.Primary))
                        {
                            EnsembleManager.ArmAndBroadcastHeartbeatSync();
                        }
                        ImUi.ToolTip(Language.ensemble_settings_arm_tooltip);
                    }
                }
            }

            if (ImGui.Checkbox($"{Language.ensemble_settings_enable_playmode}##EnableEnsemblePlayMode", ref cfg.EnableEnsemblePlayMode))
            {
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.ensemble_settings_enable_playmode_tooltip);
        }
    }

    /// <summary>When the notes sound: the metronome delay, the end of the ensemble, the instrument compensation.</summary>
    private void DrawTimingsCard()
    {
        var cfg = Config;
        using (ImUi.Card($"{Language.ensemble_settings_card_timings}###EnsembleTimingsCard", FontAwesomeIcon.Stopwatch))
        {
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
            ImUi.ToolTip(Language.ensemble_settings_indicator_delay_tooltip);

            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.4f);
            if (ImGui.DragFloat($"{Language.ensemble_settings_stop_delay}##EnsembleStopDelay", ref cfg.EnsembleStopDelay, 1, 0, 10, "%.1fs"))
            {
                cfg.EnsembleStopDelay = Math.Clamp(cfg.EnsembleStopDelay, 0, 10);
                IpcProvider.SyncAllSettings();
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                cfg.EnsembleStopDelay = 3;
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.ensemble_settings_stop_delay_tooltip);

            using (ImRaii.Disabled(!cfg.UpdateInstrumentBeforeReadyCheck))
            {
                ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.4f);
                if (ImGui.DragInt($"{Language.ensemble_settings_pre_ready_delay}##PreReadyCheckDelay", ref cfg.PreReadyCheckDelayMs, 1, 0, 3000))
                {
                    cfg.PreReadyCheckDelayMs = Math.Clamp(cfg.PreReadyCheckDelayMs, 0, 3000);
                    IpcProvider.SyncAllSettings();
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    cfg.PreReadyCheckDelayMs = 500;
                    IpcProvider.SyncAllSettings();
                }
                ImUi.ToolTip(Language.ensemble_settings_pre_ready_delay_tooltip);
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
                if (ImUi.IconButton(FontAwesomeIcon.SlidersH, "##InstrumentCompensations", Language.ensemble_settings_instrument_compensations))
                    Windows.Toggle<InstrumentCompensationWindow>();
            }
        }
    }

    /// <summary>Equipping and unequipping the instruments around an ensemble.</summary>
    private void DrawInstrumentsCard()
    {
        var cfg = Config;
        using (ImUi.Card($"{Language.ensemble_settings_card_instruments}###EnsembleInstrumentsCard", FontAwesomeIcon.Guitar))
        {
            if (ImGui.Checkbox(Language.setting_ensemble_update_instrument_on_begin, ref cfg.UpdateInstrumentBeforeReadyCheck))
            {
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.ensemble_settings_update_instruments_tooltip);

            if (ImGui.Checkbox($"{Language.ensemble_settings_unequip_on_end}##UnequipInstrumentsOnEnsembleEnd", ref cfg.UnequipInstrumentsOnEnsembleEnd))
                IpcProvider.SyncAllSettings();
        }
    }

    /// <summary>Game settings changed during performance mode and restored afterward.</summary>
    private void DrawGameSettingsCard()
    {
        var cfg = Config;
        using (ImUi.Card($"{Language.ensemble_settings_card_game_settings}###EnsembleGameSettingsCard", FontAwesomeIcon.Cogs))
        {
            if (ImGui.Checkbox($"{Language.ensemble_settings_auto_afk}##AutoSetOffAFKSwitchingTime", ref cfg.AutoSetOffAFKSwitchingTime))
            {
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.ensemble_settings_auto_afk_tooltip);

            if (ImGui.Checkbox($"{Language.ensemble_settings_auto_fps}##AutoSetFps", ref cfg.AutoSetFps))
            {
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.ensemble_settings_auto_fps_tooltip);

            if (ImGui.Checkbox($"{Language.ensemble_settings_auto_limit_fps}##AutoSetLimitFpsWhenInactive", ref cfg.AutoSetLimitFpsWhenInactive))
            {
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.ensemble_settings_auto_limit_fps_tooltip);

            if (ImGui.Checkbox($"{Language.ensemble_settings_auto_object_limit}##AutoSetDisplayObjectLimit", ref cfg.AutoSetDisplayObjectLimit))
            {
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.ensemble_settings_auto_object_limit_tooltip);
        }
    }

    /// <summary>
    /// Where the ensemble track assignment comes from, in this order: the song's JSON file, the track assignment
    /// rules, the default performer, then each client's own track selection.
    /// </summary>
    private void DrawTrackAssignmentCard()
    {
        using var card = ImUi.CollapsibleCard($"{Language.ensemble_settings_card_track_assignment}###EnsembleTrackAssignmentCard", FontAwesomeIcon.UserCog, defaultOpen: false);
        if (!card.Open) return;

        var cfg = Config;
        ImUi.TextMuted(Language.ensemble_settings_assign_order);
        ImGui.Spacing();

        using (ImUi.Card($"{Language.ensemble_settings_card_json}###EnsembleJsonCard", FontAwesomeIcon.FileCode, style: ImUiCardStyle.Outlined))
        {
            if (ImGui.Checkbox($"{Language.ensemble_settings_ignore_json}##IgnoreJsonConfigFile", ref cfg.IgnoreJsonConfigFile))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.ensemble_settings_ignore_json_tooltip);

            if (ImGui.Checkbox($"{Language.ensemble_settings_ignore_json_check}##IgnoreJsonConfigFileCheck", ref cfg.IgnoreJsonConfigFileCheck))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.ensemble_settings_ignore_json_check_tooltip);
        }

        ImGui.Spacing();
        using (ImUi.Card($"{Language.ensemble_settings_card_rules}###EnsembleRulesCard", FontAwesomeIcon.Random, style: ImUiCardStyle.Outlined))
            DrawTrackAssignmentRules();

        ImGui.Spacing();
        using (ImUi.Card(Language.setting_ensemble_default_performer, FontAwesomeIcon.UsersLine, style: ImUiCardStyle.Outlined))
        {
            if (ImGui.Checkbox(Language.setting_ensemble_ignore_default_performer, ref cfg.IgnoreDefaultPerformer))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.ensemble_settings_ignore_default_performer_tooltip);

            DrawDefaultPerformerOptions();
        }
    }

    // Default performer editor: the tracks text of the row being edited, and the performer to add
    private ulong _editingPerformerCid;
    private string _editingPerformerTracks = string.Empty;

    private void DrawDefaultPerformerOptions()
    {
        ImGui.Text(Language.setting_ensemble_default_performer_folder);
        ImUi.HelpMarker("""
            The default performer is a configuration file used by the ensemble to assign default tracks to bards.
            Edit it below, or assign tracks in the ensemble panel and use Export to Default Performer.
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
            FileDialogService.FileDialogManager.OpenFolderDialog(Language.ensemble_settings_set_default_performer_folder, (result, filePath) =>
            {
                if (!result) return;
                MidiFileConfigManager.SetDefaultPerformerFolder(filePath);
                IpcProvider.SyncAllSettings();
                IpcProvider.UpdateDefaultPerformer(MidiFileConfigManager.defaultPerformer);
            }, Config.defaultPerformerFolder);
        }

        ImGui.SameLine();
        if (ImUi.IconButtonStyled(FontAwesomeIcon.RedoAlt, ImUiTone.Danger, "##BtnResetDefaultPerformerFolder", Language.ensemble_settings_reset_default_performer + "\n" + Language.common_tooltip_confirm))
        {
            if (ImGui.GetIO().KeyCtrl)
                MidiFileConfigManager.ResetDefaultPerformer();
        }

        ImGui.Spacing();
        ImGui.Text(Language.setting_ensemble_default_performer_tracks);
        ImUi.HelpMarker(Language.ensemble_settings_tracks_help);
        DrawDefaultPerformerEditor();
    }

    /// <summary>The default performer's performers and tracks: edit the tracks, swap, remove, add.</summary>
    private void DrawDefaultPerformerEditor()
    {
        MidiFileConfigManager.defaultPerformer ??= new DefaultPerformer();
        var mapping = MidiFileConfigManager.defaultPerformer.TrackMappingDict;
        var names = GetKnownPerformerNames();
        var memberOrder = Config.EnsembleMemberConfigs
            .SelectMany(m => new[] { m.Cid }.Concat(m.LinkedEnsembleMembers?.Select(l => l.Cid) ?? []));
        var performers = DefaultPerformerEditing.OrderPerformers(mapping, memberOrder);

        var changed = false;
        ulong? toRemove = null;
        (ulong, ulong)? toSwap = null;

        if (performers.Count == 0)
        {
            ImUi.TextMuted(Language.common_label_empty);
        }
        else if (ImGui.BeginTable("##DefaultPerformerTable", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoSavedSettings))
        {
            ImGui.TableSetupColumn(Language.common_label_name, ImGuiTableColumnFlags.WidthStretch, 1);
            ImGui.TableSetupColumn(Language.main_tracks, ImGuiTableColumnFlags.WidthStretch, 1);
            ImGui.TableSetupColumn(Language.common_label_actions, ImGuiTableColumnFlags.WidthFixed);

            for (var i = 0; i < performers.Count; i++)
            {
                var cid = performers[i];
                using var id = ImRaii.PushId(i);
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(names.GetValueOrDefault(cid, string.Format(Language.ensemble_settings_unknown_cid, cid)));

                ImGui.TableNextColumn();
                var text = _editingPerformerCid == cid ? _editingPerformerTracks : DefaultPerformerEditing.FormatTracks(mapping[cid]);
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputText("##tracks", ref text, 128))
                {
                    _editingPerformerCid = cid;
                    _editingPerformerTracks = text;
                }
                if (ImGui.IsItemDeactivatedAfterEdit())
                {
                    mapping[cid] = DefaultPerformerEditing.ParseTracks(_editingPerformerTracks);
                    _editingPerformerCid = 0;
                    changed = true;
                }

                ImGui.TableNextColumn();
                using (ImRaii.Disabled(i == 0))
                {
                    if (ImUi.IconButton(FontAwesomeIcon.ArrowUp, "##swapUp", Language.ensemble_settings_swap_up))
                        toSwap = (cid, performers[i - 1]);
                }
                ImGui.SameLine();
                using (ImRaii.Disabled(i == performers.Count - 1))
                {
                    if (ImUi.IconButton(FontAwesomeIcon.ArrowDown, "##swapDown", Language.ensemble_settings_swap_down))
                        toSwap = (cid, performers[i + 1]);
                }
                ImGui.SameLine();
                if (ImUi.IconButtonStyled(FontAwesomeIcon.TrashAlt, ImUiTone.Danger, "##remove", Language.common_tooltip_confirm) && ImGui.GetIO().KeyCtrl)
                    toRemove = cid;
            }

            ImGui.EndTable();
        }

        if (toSwap is var (first, second))
        {
            DefaultPerformerEditing.SwapTracks(mapping, first, second);
            changed = true;
        }

        if (toRemove is ulong removed)
        {
            mapping.Remove(removed);
            changed = true;
        }

        var candidates = names.Where(pair => !mapping.ContainsKey(pair.Key)).ToList();
        using (ImRaii.Disabled(candidates.Count == 0))
        {
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.5f);
            var picked = string.Empty;
            var options = candidates.Select(pair => pair.Value).ToList();
            if (ImUi.SearchCombo("##AddDefaultPerformer", options, ref picked, Language.ensemble_settings_add_performer))
            {
                var index = options.IndexOf(picked);
                if (index >= 0 && DefaultPerformerEditing.AddPerformer(mapping, candidates[index].Key))
                    changed = true;
            }
        }
        ImUi.ToolTip(Language.ensemble_settings_add_performer_tooltip);

        if (changed)
            MidiFileConfigManager.SaveEditedDefaultPerformer();
    }

    /// <summary>Names of the performers we know: the configured ensemble members, then the party.</summary>
    private Dictionary<ulong, string> GetKnownPerformerNames()
    {
        var names = new Dictionary<ulong, string>();
        foreach (var member in Config.EnsembleMemberConfigs)
        {
            names.TryAdd(member.Cid, member.Name);
            foreach (var linked in member.LinkedEnsembleMembers ?? [])
                names.TryAdd(linked.Cid, linked.Name);
        }

        foreach (var partyMember in DalamudApi.PartyList.Select(p => p.GetPartyMemberData()))
        {
            if (partyMember.Cid != 0)
                names.TryAdd(partyMember.Cid, $"{partyMember.Name}@{partyMember.World}");
        }

        return names;
    }

    private void DrawDefaultPlaylistOptions()
    {
        using var card = ImUi.CollapsibleCard($"{Language.ensemble_settings_card_playlist}###EnsemblePlaylistCard", FontAwesomeIcon.List, defaultOpen: false);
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
                FileDialogService.FileDialogManager.OpenFolderDialog(Language.ensemble_settings_set_playlist_folder, (result, filePath) =>
                {
                    if (result) _ = ChangeDatabaseFolderAsync(filePath);
                }, Config.defaultPlaylistFolder);
            }

            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.RedoAlt, "##BtnResetPlaylistFolder", Language.ensemble_settings_reset_playlist_folder))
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
                DalamudApi.ShowNotification(Language.ensemble_settings_db_already_here, NotificationType.Info, 5000);
                return;
            }

            var newDbPath = Path.Combine(newFolderPath, dbFileName);
            if (File.Exists(newDbPath))
            {
                DalamudApi.ShowNotification(Language.ensemble_settings_db_exists, NotificationType.Warning, 5000);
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

                DalamudApi.ShowNotification(string.Format(Language.ensemble_settings_db_moved, newFolderPath), NotificationType.Success, 5000);
            }
            catch (Exception ex)
            {
                DalamudApi.PluginLog.Error(ex, "[Database] Failed to move database to new folder");
                DalamudApi.ShowNotification(Language.ensemble_settings_db_move_failed, NotificationType.Error, 5000);
            }
            finally
            {
                IpcProvider.BroadcastReconnectDatabase();
            }
        });
    }

    private void DrawTrackAssignmentRules()
    {
        {
            var cfg = Config;

            var enabled = cfg.TrackAssignment.Enabled;
            if (ImGui.Checkbox($"{Language.ensemble_settings_ta_enable}##TAGlobalEnabled", ref enabled))
            {
                cfg.TrackAssignment.Enabled = enabled;
                IpcProvider.SyncAllSettings();
            }
            ImUi.HelpMarker(Language.ensemble_settings_ta_enable_help);

            using (ImRaii.Disabled(!cfg.TrackAssignment.Enabled))
            {
                var assignUnmatched = cfg.TrackAssignment.AssignUnmatchedTracksSequentially;
                if (ImGui.Checkbox($"{Language.ensemble_settings_ta_unmatched}##TAUnmatched", ref assignUnmatched))
                {
                    cfg.TrackAssignment.AssignUnmatchedTracksSequentially = assignUnmatched;
                    IpcProvider.SyncAllSettings();
                }
                ImUi.HelpMarker(Language.ensemble_settings_ta_unmatched_help);

                var compactAbsent = cfg.TrackAssignment.CompactAbsentMembers;
                if (ImGui.Checkbox($"{Language.ensemble_settings_ta_compact}##TACompact", ref compactAbsent))
                {
                    cfg.TrackAssignment.CompactAbsentMembers = compactAbsent;
                    IpcProvider.SyncAllSettings();
                }
                ImUi.HelpMarker(Language.ensemble_settings_ta_compact_help);

                var stopAfterMax = cfg.TrackAssignment.StopAssignmentAfterMaxPerformers;
                if (ImGui.Checkbox($"{Language.ensemble_settings_ta_stop_max}##TAStopAfterMax", ref stopAfterMax))
                {
                    cfg.TrackAssignment.StopAssignmentAfterMaxPerformers = stopAfterMax;
                    IpcProvider.SyncAllSettings();
                }
                ImUi.HelpMarker(Language.ensemble_settings_ta_stop_max_help);

                var maxPerformers = cfg.TrackAssignment.MaxPerformers;
                ImGui.Text(Language.ensemble_settings_max_performers);
                ImGui.SetNextItemWidth(80f * ImGuiHelpers.GlobalScale);
                if (ImGui.InputInt("##TAMaxPerformers", ref maxPerformers, 1, 1, default, ImGuiInputTextFlags.AutoSelectAll))
                {
                    cfg.TrackAssignment.MaxPerformers = Math.Clamp(maxPerformers, 1, 32);
                    IpcProvider.SyncAllSettings();
                }

                if (ImUi.ButtonStyled($"{Language.ensemble_settings_edit_global_rules}##OpenGlobalCaptureRules", ImUiTone.Primary))
                    Windows.Get<TrackAssignmentRulesWindow>().OpenForGlobalRules();

                ImUi.ToolTip(Language.ensemble_settings_global_rules_tooltip);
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
                ImGui.TableSetupColumn(Language.common_label_name, ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn(Language.ensemble_settings_col_options, ImGuiTableColumnFlags.WidthFixed);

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
                            if (ImUi.IconButtonStyled(FontAwesomeIcon.Unlink, ImUiTone.Danger, $"##UnlinkEnsembleMember_{j}", Language.ensemble_settings_unlink_member))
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
                        if (ImUi.IconButton(FontAwesomeIcon.Link, $"##LinkEnsembleMember_{i}", Language.ensemble_settings_link_member))
                            ImGui.OpenPopup("LinkEnsembleMember");

                        if (ImGui.BeginPopup("LinkEnsembleMember"))
                        {
                            ImGui.Text(Language.ensemble_settings_associate_with);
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
                            if (ImUi.IconButton(FontAwesomeIcon.SlidersH, $"##EditTrackRules_{i}", Language.ensemble_settings_edit_individual_rules))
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
                if (ImGui.BeginCombo("##PartyMemberSelectList", Language.ensemble_settings_select_member))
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
