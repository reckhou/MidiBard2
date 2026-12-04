using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Control;
using MidiBard.Extensions.DryWetMidi;
using MidiBard.Resources;
using MidiBard.Structs;
using MidiBard.Util;

namespace MidiBard;

public partial class MainWindow
{
    private static uint UIcurrentInstrument;

    private void RefreshUICurrentInstrument()
    {
        UIcurrentInstrument = PerformanceState.CurrentInstrument;
        if (PerformanceState.PlayingGuitar)
        {
            UIcurrentInstrument = (uint)(AgentPerformanceMode.CurrentGroupTone + InstrumentHelper.GuitarGroup[0]);
        }
    }

    // Rebuilt whenever Language.Culture changes so labels stay in sync with runtime language switches
    private static System.Globalization.CultureInfo? s_toneLabelsCulture;
    private static string[]? s_toneModeToolTips;
    private static string[]? s_toneModeLabels;

    private static void EnsureToneModeCacheValid()
    {
        if (s_toneLabelsCulture == Language.Culture) return;
        s_toneLabelsCulture = Language.Culture;
        s_toneModeToolTips =
        [
            Language.perf_tone_mode_off_tooltip,
            Language.perf_tone_mode_standard_tooltip,
            Language.perf_tone_mode_simple_tooltip,
            Language.perf_tone_mode_override_by_track_tooltip,
            Language.perf_tone_mode_program_electric_guitar_tooltip,
        ];
        s_toneModeLabels =
        [
            Language.perf_tone_mode_off,
            Language.perf_tone_mode_standard,
            Language.perf_tone_mode_simple,
            Language.perf_tone_mode_override_by_track,
            Language.perf_tone_mode_program_electric_guitar,
        ];
    }

    private void DrawMusicControlPanel()
    {
        if (Plugin.LyricsPlayer.LyricsLoaded())
        {
            LRCDeltaTime();
        }

        var inputDevices = InputDeviceManager.Devices;
        if (inputDevices.Length > 0)
        {
            if (ImGui.BeginCombo(Language.setting_perf_midi_input, InputDeviceManager.CurrentInputDevice.DeviceName()))
            {
                if (ImGui.Selectable("None##device", InputDeviceManager.CurrentInputDevice is null))
                {
                    Plugin.InputDeviceManager.SetDevice(null);
                }

                for (int i = 0; i < inputDevices.Length; i++)
                {
                    var device = inputDevices[i];
                    if (ImGui.Selectable($"{device.Name}##{i}", device.Name == InputDeviceManager.CurrentInputDevice?.Name))
                    {
                        Plugin.InputDeviceManager.SetDevice(device);
                    }
                }

                ImGui.EndCombo();
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                Plugin.InputDeviceManager.SetDevice(null);
            }
            ImGuiUtil.ToolTip(Language.setting_perf_midi_input_tooltip);
        }

        //-------------------

        // InstrumentComboBox();

        //-------------------

        // SliderProgressBar();

        //-------------------

        if (Plugin.Config.UiShowGuitarToneMode)
        {
            EnsureToneModeCacheValid();
            if (ImGuiUtil.EnumCombo(Language.setting_perf_tone_mode, ref Plugin.Config.GuitarToneMode, labelsOverride: s_toneModeLabels, toolTips: s_toneModeToolTips))
            {
                Plugin.IpcProvider.SyncAllSettings();
            }
            ImGuiUtil.ToolTip(Language.setting_perf_tone_mode_tooltip);
        }

        if (Plugin.Config.UiShowPlaySpeed)
        {
            if (ImGui.InputFloat(Language.setting_perf_play_speed, ref Plugin.Config.PlaySpeed, 0.1f, 0.5f, Plugin.CurrentBardPlayback?.GetBpmLabel(), ImGuiInputTextFlags.AutoSelectAll))
            {
                Plugin.Config.PlaySpeed = Plugin.Config.PlaySpeed.Clamp(0.1f, 10f);
                Plugin.CurrentBardPlayback.SetSpeed(Plugin.Config.PlaySpeed);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                Plugin.Config.PlaySpeed = 1;
                Plugin.CurrentBardPlayback.SetSpeed(Plugin.Config.PlaySpeed);
            }
            ImGuiUtil.ToolTip(Language.setting_perf_play_speed_tooltip);
        }

        if (Plugin.Config.UiShowTransposeGlobal)
        {
            if (ImGui.InputInt(Language.setting_perf_transpose, ref Plugin.Config.TransposeGlobal, 12))
            {
                ApplyTransposeGlobal(Plugin.Config.TransposeGlobal);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                ApplyTransposeGlobal(0);
            }
            ImGuiUtil.ToolTip(Language.setting_perf_transpose_tooltip);
        }

        using (ImRaii.Group())
        {
            if (Plugin.Config.UiShowAdaptNotesOOR)
            {
                if (ImGui.Checkbox(Language.setting_perf_auto_adapt_notes, ref Plugin.Config.AdaptNotesOOR))
                {
                    Plugin.IpcProvider.SyncAllSettings();
                }
                ImGuiUtil.ToolTip(Language.setting_perf_auto_adapt_notes_tooltip);

                ImGui.SameLine();
                ImGuiHelpers.ScaledDummy(20, 0);
                ImGui.SameLine();
            }

            if (Plugin.Config.UiShowAutoAlignMidi)
            {
                if (ImGui.Checkbox(Language.setting_perf_auto_align_midi, ref Plugin.Config.AlignMidi))
                {
                    Plugin.IpcProvider.SyncAllSettings();
                }
                ImGuiUtil.ToolTip(Language.setting_perf_auto_align_midi_tooltip);
            }
        }
    }

    private void ApplyTransposeGlobal(int value)
    {
        Plugin.Config.SetTransposeGlobal(value, Plugin);
        Plugin.IpcProvider.GlobalTranspose(Plugin.Config.TransposeGlobal);
    }

    private void LRCDeltaTime()
    {
        if (ImGui.Button("-50ms"))
        {
            Plugin.LyricsPlayer.ChangeLRCDeltaTime(-50);
        }

        ImGui.SameLine();
        if (ImGui.Button("+50ms"))
        {
            Plugin.LyricsPlayer.ChangeLRCDeltaTime(50);
        }

        ImGui.SameLine();
        ImGui.Text("LRC Sync: " + $"{Plugin.LyricsPlayer.LRCDeltaTime} ms");
        ImGuiUtil.ToolTip("Delay time(ms) add on top of lyrics.");
    }
}
