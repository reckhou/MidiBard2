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
        using var card = ImUi.CollapsibleCard($"{Language.pmd_commands_title}###PmdPartyCommands", FontAwesomeIcon.CommentDots,
            defaultOpen: false, style: ImUiCardStyle.Outlined);
        if (!card.Open) return;

        var inParty = DalamudApi.PartyList.IsInParty();
        ImUi.TextMuted(inParty ? Language.pmd_commands_help : Language.pmd_commands_not_in_party);
        ImGuiHelpers.ScaledDummy(0, 2);

        using var disabled = ImRaii.Disabled(!inParty);

        // commands without arguments, grouped like the player buttons
        CommandButton(FontAwesomeIcon.Play, "play", Language.pmd_cmd_play);
        CommandButton(FontAwesomeIcon.Stop, "stop", Language.pmd_cmd_stop);
        CommandButton(FontAwesomeIcon.PowerOff, "close", Language.pmd_cmd_close);
        GroupGap();
        CommandButton(FontAwesomeIcon.UserCheck, "startensemble", Language.pmd_cmd_startensemble);
        CommandButton(FontAwesomeIcon.StopCircle, "stopensemble", Language.pmd_cmd_stopensemble);
        GroupGap();
        CommandButton(FontAwesomeIcon.Guitar, "updateinstrument", Language.pmd_cmd_updateinstrument);
        CommandButton(FontAwesomeIcon.UserCog, "updatedefaultperformer", Language.pmd_cmd_updatedefaultperformer);
        CommandButton(FontAwesomeIcon.Sync, "reloadplaylist", Language.pmd_cmd_reloadplaylist, last: true);

        ImGuiHelpers.ScaledDummy(0, 4);

        var inputWidth = 90f * ImGuiHelpers.GlobalScale;
        using var table = ImRaii.Table("##PmdArgCommands", 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings);
        if (!table) return;

        ImGui.TableSetupColumn("##cmd", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("##args", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("##send", ImGuiTableColumnFlags.WidthFixed);

        CommandRow("switchto", Language.pmd_cmd_switchto);
        ImGui.SetNextItemWidth(inputWidth);
        ImGui.InputInt("##PmdSwitchTo", ref _pmdSwitchTo);
        _pmdSwitchTo = Math.Max(1, _pmdSwitchTo);
        SendCell("switchto", $"switchto {_pmdSwitchTo}", Language.pmd_cmd_switchto);

        CommandRow("speed", Language.pmd_cmd_speed);
        ImGui.SetNextItemWidth(inputWidth);
        ImGui.InputFloat("##PmdSpeed", ref _pmdSpeed, 0.1f, 0.5f, "%.2f");
        _pmdSpeed = Math.Clamp(_pmdSpeed, 0.1f, 10f);
        SendCell("speed", $"speed {_pmdSpeed.ToString("0.##", CultureInfo.InvariantCulture)}", Language.pmd_cmd_speed);

        CommandRow("transpose", Language.pmd_cmd_transpose);
        ImGui.SetNextItemWidth(inputWidth);
        ImGui.InputInt("##PmdTranspose", ref _pmdTranspose);
        SendCell("transpose", $"transpose {_pmdTranspose}", Language.pmd_cmd_transpose);

        CommandRow("playlistmove", Language.pmd_cmd_playlistmove);
        ImGui.SetNextItemWidth(inputWidth);
        ImGui.InputInt("##PmdMoveFrom", ref _pmdMoveFrom);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(inputWidth);
        ImGui.InputInt("##PmdMoveTo", ref _pmdMoveTo);
        _pmdMoveFrom = Math.Max(1, _pmdMoveFrom);
        _pmdMoveTo = Math.Max(1, _pmdMoveTo);
        SendCell("playlistmove", $"playlistmove {_pmdMoveFrom} {_pmdMoveTo}", Language.pmd_cmd_playlistmove);

        CommandRow("playlistremove", Language.pmd_cmd_playlistremove);
        ImGui.SetNextItemWidth(inputWidth);
        ImGui.InputInt("##PmdRemove", ref _pmdRemove);
        _pmdRemove = Math.Max(1, _pmdRemove);
        SendCell("playlistremove", $"playlistremove {_pmdRemove}", Language.pmd_cmd_playlistremove);

        CommandRow("downloadsong", Language.pmd_cmd_downloadsong);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##PmdDownloadUrl", "https://...", ref _pmdDownloadUrl, 500);
        using (ImRaii.Disabled(string.IsNullOrWhiteSpace(_pmdDownloadUrl)))
            SendCell("downloadsong", $"downloadsong {_pmdDownloadUrl.Trim()}", Language.pmd_cmd_downloadsong);
    }

    /// <summary>An icon button that sends a command without arguments; the tooltip names the command.</summary>
    private static void CommandButton(FontAwesomeIcon icon, string command, string description, bool last = false)
    {
        if (ImUi.IconButton(icon, $"##PmdCmd_{command}", $"/p {command}\n{description}"))
            ChatWatcher.SendPartyCommand(command);
        if (!last)
            ImGui.SameLine();
    }

    private static void GroupGap() => ImGui.SameLine(0, 12f * ImGuiHelpers.GlobalScale);

    /// <summary>Starts a table row for a command with arguments: the command name, then the argument cell.</summary>
    private static void CommandRow(string command, string description)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(command);
        ImUi.ToolTip(description);
        ImGui.TableNextColumn();
    }

    private static void SendCell(string id, string commandLine, string description)
    {
        ImGui.TableNextColumn();
        if (ImUi.IconButton(FontAwesomeIcon.PaperPlane, $"##PmdSend_{id}", $"/p {commandLine}\n{description}"))
            ChatWatcher.SendPartyCommand(commandLine);
    }
}
