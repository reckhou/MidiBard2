using System;
using System.Globalization;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Resources;

namespace MidiBard;

internal sealed partial class EnsembleSettingsWidget
{
    // party command panel inputs (song numbers are 1-based, as typed in chat)
    private int _pmdSwitchTo = 1;
    private float _pmdSpeed = 1f;
    private int _pmdTranspose;
    private int _pmdMoveFrom = 1;
    private int _pmdMoveTo = 1;
    private int _pmdRemove = 1;
    private string _pmdDownloadUrl = string.Empty;

    /// <summary>Play on multiple devices: the toggle, chat playlist sync and a panel that sends the party commands.</summary>
    private void DrawMultipleDevicesCard()
    {
        var cfg = Config;
        using (ImUi.Card($"{Language.ensemble_settings_card_pmd}###EnsemblePmdCard", FontAwesomeIcon.NetworkWired))
        {
            bool pmdWasOn = cfg.playOnMultipleDevices;
            if (ImGui.Checkbox($"{Language.setting_ensemble_play_on_multiple_devices}##playOnMultipleDevices", ref cfg.playOnMultipleDevices))
            {
                if (pmdWasOn || cfg.playOnMultipleDevices)
                    ChatWatcher.SendPlayOnMultipleDevices(cfg.playOnMultipleDevices);
            }
            ImUi.HelpMarker(Language.setting_ensemble_play_on_multiple_devices_help);

            if (!cfg.playOnMultipleDevices)
                return;

            bool chatWasOn = cfg.useChatPlaylistSync;
            if (ImGui.Checkbox($"{Language.ensemble_settings_chat_playlist_sync}##useChatPlaylistSync", ref cfg.useChatPlaylistSync))
            {
                if (chatWasOn || cfg.useChatPlaylistSync)
                    ChatWatcher.SendUseChatPlaylistSync(cfg.useChatPlaylistSync);
            }
            ImUi.HelpMarker(Language.ensemble_settings_chat_playlist_sync_help);

            ImGuiHelpers.ScaledDummy(0, 4);
            DrawPartyCommands();
        }
    }

    private void DrawPartyCommands()
    {
        ImGui.TextUnformatted(Language.pmd_commands_title);
        ImUi.HelpMarker(Language.pmd_commands_help);

        var inParty = DalamudApi.PartyList.IsInParty();
        if (!inParty)
            ImUi.TextMuted(Language.pmd_commands_not_in_party);

        using var disabled = ImRaii.Disabled(!inParty);

        DrawCommandGroup(Language.pmd_group_playback,
            ("play", Language.pmd_cmd_play),
            ("stop", Language.pmd_cmd_stop),
            ("close", Language.pmd_cmd_close));

        DrawCommandGroup(Language.pmd_group_ensemble,
            ("startensemble", Language.pmd_cmd_startensemble),
            ("stopensemble", Language.pmd_cmd_stopensemble),
            ("updateinstrument", Language.pmd_cmd_updateinstrument),
            ("updatedefaultperformer", Language.pmd_cmd_updatedefaultperformer));

        DrawCommandGroup(Language.pmd_group_playlist,
            ("reloadplaylist", Language.pmd_cmd_reloadplaylist));

        ImGuiHelpers.ScaledDummy(0, 2);

        var inputWidth = 90f * ImGuiHelpers.GlobalScale;
        using var table = ImRaii.Table("##PmdArgCommands", 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings);
        if (!table) return;

        ImGui.TableSetupColumn("##cmd", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("##args", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("##send", ImGuiTableColumnFlags.WidthFixed);

        CommandRow("switchto", Language.pmd_cmd_switchto);
        {
            ImGui.SetNextItemWidth(inputWidth);
            ImGui.InputInt("##PmdSwitchTo", ref _pmdSwitchTo);
            _pmdSwitchTo = Math.Max(1, _pmdSwitchTo);
            SendCell("switchto", $"switchto {_pmdSwitchTo}");
        }

        CommandRow("speed", Language.pmd_cmd_speed);
        {
            ImGui.SetNextItemWidth(inputWidth);
            ImGui.InputFloat("##PmdSpeed", ref _pmdSpeed, 0.1f, 0.5f, "%.2f");
            _pmdSpeed = Math.Clamp(_pmdSpeed, 0.1f, 10f);
            SendCell("speed", $"speed {_pmdSpeed.ToString("0.##", CultureInfo.InvariantCulture)}");
        }

        CommandRow("transpose", Language.pmd_cmd_transpose);
        {
            ImGui.SetNextItemWidth(inputWidth);
            ImGui.InputInt("##PmdTranspose", ref _pmdTranspose);
            SendCell("transpose", $"transpose {_pmdTranspose}");
        }

        CommandRow("playlistmove", Language.pmd_cmd_playlistmove);
        {
            ImGui.SetNextItemWidth(inputWidth);
            ImGui.InputInt("##PmdMoveFrom", ref _pmdMoveFrom);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(inputWidth);
            ImGui.InputInt("##PmdMoveTo", ref _pmdMoveTo);
            _pmdMoveFrom = Math.Max(1, _pmdMoveFrom);
            _pmdMoveTo = Math.Max(1, _pmdMoveTo);
            SendCell("playlistmove", $"playlistmove {_pmdMoveFrom} {_pmdMoveTo}");
        }

        CommandRow("playlistremove", Language.pmd_cmd_playlistremove);
        {
            ImGui.SetNextItemWidth(inputWidth);
            ImGui.InputInt("##PmdRemove", ref _pmdRemove);
            _pmdRemove = Math.Max(1, _pmdRemove);
            SendCell("playlistremove", $"playlistremove {_pmdRemove}");
        }

        CommandRow("downloadsong", Language.pmd_cmd_downloadsong);
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##PmdDownloadUrl", "https://...", ref _pmdDownloadUrl, 500);
            using (ImRaii.Disabled(string.IsNullOrWhiteSpace(_pmdDownloadUrl)))
                SendCell("downloadsong", $"downloadsong {_pmdDownloadUrl.Trim()}");
        }
    }

    /// <summary>A labelled row of buttons that send commands without arguments.</summary>
    private static void DrawCommandGroup(string label, params (string Command, string Tooltip)[] commands)
    {
        ImUi.TextMuted(label);
        foreach (var (command, tooltip) in commands)
        {
            ImGui.SameLine();
            if (ImGui.Button($"{command}##PmdCmd_{command}"))
                ChatWatcher.SendPartyCommand(command);
            ImUi.ToolTip($"/p {command}\n{tooltip}");
        }
    }

    /// <summary>Starts a table row for a command with arguments: the command name, then the argument cell.</summary>
    private static void CommandRow(string command, string tooltip)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(command);
        ImUi.ToolTip(tooltip);
        ImGui.TableNextColumn();
    }

    private static void SendCell(string id, string commandLine)
    {
        ImGui.TableNextColumn();
        if (ImGui.Button($"{Language.pmd_send}##PmdSend_{id}"))
            ChatWatcher.SendPartyCommand(commandLine);
        ImUi.ToolTip($"/p {commandLine}");
    }
}
