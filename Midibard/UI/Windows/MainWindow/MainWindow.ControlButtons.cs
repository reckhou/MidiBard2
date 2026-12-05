using System;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Resources;

namespace MidiBard;

internal partial class MainWindow
{
    private static readonly int s_playModeCount = Enum.GetValues<PlayMode>().Length;

    // Read Language.* directly each call so label updates when culture changes.
    private static string GetPlayModeLabel(int index) => index switch
    {
        (int)PlayMode.Single => Language.playmode_single,
        (int)PlayMode.SingleRepeat => Language.playmode_single_repeat,
        (int)PlayMode.ListOrdered => Language.playmode_list_ordered,
        (int)PlayMode.ListRepeat => Language.playmode_list_repeat,
        (int)PlayMode.Random => Language.playmode_random,
        _ => string.Empty,
    };

    private void DrawButtonPlayPause(bool ensembleRunning)
    {
        var ensembleStartMode = Config.PlayButtonShowEnsembleStart && DalamudApi.PartyList.IsInParty();

        bool disabled;
        FontAwesomeIcon icon;
        if (ensembleStartMode)
        {
            disabled = ensembleRunning || !DalamudApi.PartyList.IsPartyLeader()
                       || !_session.IsLoaded || _session.IsRunning;
            icon = FontAwesomeIcon.UserCheck;
        }
        else
        {
            disabled = ensembleRunning;
            icon = _session.IsRunning ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play;
        }

        using (ImRaii.Disabled(disabled))
        {
            if (ImUi.IconButton(icon, "##btnPlayPause", size: Style.Dimensions.ButtonLarge))
            {
                if (ensembleStartMode)
                {
                    _songFlow.BeginEnsembleReadyCheck();
                }
                else
                {
                    DalamudApi.PluginLog.Debug($"PlayPause pressed. was playing: {_session.IsRunning}");
                    _songFlow.PlayPause();
                }
            }
        }
        ImGui.SameLine();
    }

    private void DrawButtonStop()
    {
        if (ImUi.IconButton(FontAwesomeIcon.Stop, "##btnStop", "Stop", size: Style.Dimensions.ButtonLarge))
        {
            _songFlow.Stop();
        }
    }

    private void DrawButtonFastForward(bool disabled)
    {
        ImGui.BeginDisabled(disabled);
        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.FastForward, "##btnFastForward", "Fast forward", size: Style.Dimensions.ButtonLarge))
        {
            _ = _songFlow.Next();
        }
        if (ImGui.IsItemHovered() && ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            _ = _songFlow.Prev();
        }
        ImGui.EndDisabled();
    }

    private void DrawButtonPlayMode()
    {
        ImGui.SameLine();
        FontAwesomeIcon icon = (PlayMode)Config.PlayMode switch
        {
            PlayMode.Single => FontAwesomeIcon.Reply,
            PlayMode.ListOrdered => FontAwesomeIcon.SortAmountDownAlt,
            PlayMode.ListRepeat => FontAwesomeIcon.Sync,
            PlayMode.SingleRepeat => FontAwesomeIcon.Redo,
            PlayMode.Random => FontAwesomeIcon.Random,
            _ => FontAwesomeIcon.Times
        };

        if (ImUi.IconButton(icon, "##btnPlayMode", size: Style.Dimensions.ButtonLarge))
        {
            var previous = (PlayMode)Config.PlayMode;
            Config.PlayMode = (Config.PlayMode + 1) % s_playModeCount;
            _navigator.OnPlayModeChanged(previous, (PlayMode)Config.PlayMode);
            IpcProvider.SyncAllSettings();
        }
        if (ImGui.IsItemHovered() && ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            var previous = (PlayMode)Config.PlayMode;
            Config.PlayMode = (Config.PlayMode + s_playModeCount - 1) % s_playModeCount;
            _navigator.OnPlayModeChanged(previous, (PlayMode)Config.PlayMode);
            IpcProvider.SyncAllSettings();
        }
        ImUi.ToolTip(GetPlayModeLabel(Config.PlayMode));
    }

    private void DrawButtonShowSettingsWindow()
    {
        ImGui.SameLine();
        Vector4? btnColor = Windows.IsOpen<SettingsWindow>() ? Config.themeColor : null;

        if (ImUi.IconButton(FontAwesomeIcon.Cog, "##btnSettingsWindow", color: btnColor, size: Style.Dimensions.ButtonLarge))
        {
            Windows.Toggle<SettingsWindow>();
        }
        ImUi.ToolTip(Language.main_btn_settings_panel);
    }


    private void DrawButtonPianoRollVisualization()
    {
        ImGui.SameLine();
        Vector4? color = Windows.IsOpen<PianoRollWindow>() ? Config.themeColor : null;
        if (ImUi.IconButton(FontAwesomeIcon.Film, "##btnPianoRollVisualizerToggle", Language.main_btn_track_visualization, color, size: Style.Dimensions.ButtonLarge))
        {
            Windows.Toggle<PianoRollWindow>();
        }
    }

    private void DrawButtonShowElements()
    {
        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.LayerGroup, "##btnShowTrackSelection", "Show/Hide Elements", size: Style.Dimensions.ButtonLarge))
        {
            ImGui.OpenPopup("ShowHideControlElementsPopup");
        }

        using var borderColor = ImRaii.PushColor(ImGuiCol.Border, Style.Components.TooltipBorderColor);
        using var popupBorder = ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1);
        using var popUp = ImRaii.Popup("ShowHideControlElementsPopup");
        if (!popUp) return;

        ImGui.Text(Language.setting_interface_show_hide_elements);
        ImGui.Separator();
        if (ImGui.Checkbox("Track Selection", ref Config.ShowTrackSelection))
        {
            IpcProvider.SyncAllSettings();
        }
        if (ImGui.Checkbox(Language.setting_perf_auto_align_midi, ref Config.UiShowAutoAlignMidi))
        {
            IpcProvider.SyncAllSettings();
        }
        if (ImGui.Checkbox(Language.setting_perf_auto_adapt_notes, ref Config.UiShowAdaptNotesOOR))
        {
            IpcProvider.SyncAllSettings();
        }
        if (ImGui.Checkbox(Language.setting_perf_tone_mode, ref Config.UiShowGuitarToneMode))
        {
            IpcProvider.SyncAllSettings();
        }
        if (ImGui.Checkbox(Language.setting_perf_play_speed, ref Config.UiShowPlaySpeed))
        {
            IpcProvider.SyncAllSettings();
        }
        if (ImGui.Checkbox(Language.setting_perf_global_transpose, ref Config.UiShowTransposeGlobal))
        {
            IpcProvider.SyncAllSettings();
        }
        if (ImGui.Checkbox("Show Ads Links", ref Config.UiShowAdsLinks))
        {
            IpcProvider.SyncAllSettings();
        }
        ImGui.Separator();
        if (ImGui.Checkbox("Ensemble Panel", ref Config.UiShowEnsemblePanel))
            IpcProvider.SyncAllSettings();
        if (ImGui.Checkbox("Ensemble Start mode", ref Config.PlayButtonShowEnsembleStart))
            IpcProvider.SyncAllSettings();
    }

    private void DrawButtonShowEnsembleWindow(bool disabled)
    {
        ImGui.BeginDisabled(disabled);
        ImGui.SameLine();

        if (Config.UiShowEnsemblePanel)
        {
            Vector4? btnColor = _ensemblePanelVisible ? Config.themeColor : null;
            if (ImUi.IconButton(FontAwesomeIcon.Users, "##btnEnsemble", color: btnColor, size: Style.Dimensions.ButtonLarge))
                _ensemblePanelVisible ^= true;
        }
        else
        {
            Vector4? btnColor = Windows.IsOpen<EnsembleWindow>() ? Config.themeColor : null;
            if (ImUi.IconButton(FontAwesomeIcon.Users, "##btnEnsemble", color: btnColor, size: Style.Dimensions.ButtonLarge))
                Windows.Toggle<EnsembleWindow>();
        }

        ImGui.EndDisabled();
        ImUi.ToolTip(Language.main_btn_ensemble_panel);
    }
}
