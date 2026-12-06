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

    private void DrawButtonPrevious(bool disabled)
    {
        using (ImRaii.Disabled(disabled))
        {
            if (ImUi.IconButton(FontAwesomeIcon.StepBackward, "##btnPrevious", Language.main_previous_song, size: Style.Dimensions.ButtonLarge))
                _ = _songFlow.Prev();
        }
        ImGui.SameLine();
    }

    /// <summary>Posts the song's lyrics to chat while it plays, solo or ensemble (synced to the other clients).</summary>
    private void DrawButtonLyrics()
    {
        ImGui.SameLine();
        var icon = Config.playLyrics ? FontAwesomeIcon.Microphone : FontAwesomeIcon.MicrophoneSlash;
        Vector4? color = Config.playLyrics ? Config.themeColor : null;
        if (ImUi.IconButton(icon, "##btnLyrics", Config.playLyrics ? Language.main_lyrics_on : Language.main_lyrics_off, color, size: Style.Dimensions.ButtonLarge))
        {
            Config.playLyrics = !Config.playLyrics;
            IpcProvider.SyncAllSettings();
        }
    }

    private void DrawButtonPlayPause(bool ensembleRunning)
    {
        // the ensemble starts from the ready check button of the ensemble toolbar
        var icon = _session.IsRunning ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play;
        using (ImRaii.Disabled(ensembleRunning))
        {
            if (ImUi.IconButton(icon, "##btnPlayPause", size: Style.Dimensions.ButtonLarge))
            {
                DalamudApi.PluginLog.Debug($"PlayPause pressed. was playing: {_session.IsRunning}");
                _songFlow.PlayPause();
            }
        }
        ImGui.SameLine();
    }

    private void DrawButtonStop()
    {
        if (ImUi.IconButton(FontAwesomeIcon.Stop, "##btnStop", Language.main_stop, size: Style.Dimensions.ButtonLarge))
        {
            _songFlow.Stop();
        }
    }

    private void DrawButtonFastForward(bool disabled)
    {
        ImGui.BeginDisabled(disabled);
        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.FastForward, "##btnFastForward", Language.main_fast_forward, size: Style.Dimensions.ButtonLarge))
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
}
