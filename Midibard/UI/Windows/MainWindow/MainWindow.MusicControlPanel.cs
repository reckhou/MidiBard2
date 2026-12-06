using System;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Control;
using MidiBard.Extensions.DryWetMidi;
using MidiBard.Resources;
using MidiBard.Structs;
using MidiBard.Util;

namespace MidiBard;

internal partial class MainWindow
{
    private static uint UIcurrentInstrument;

    private void RefreshUICurrentInstrument()
    {
        UIcurrentInstrument = PerformanceState.CurrentInstrument;
        if (PerformanceState.PlayingGuitar)
        {
            UIcurrentInstrument = GuitarInstruments.FromTone(AgentPerformanceMode.CurrentGroupTone);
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

    /// <summary>The Settings tab of the main window: every control is shown.</summary>
    private void DrawMusicControlPanel()
    {
        if (LyricsPlayer.LyricsLoaded())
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
                    InputDeviceManager.SetDevice(null);
                }

                for (int i = 0; i < inputDevices.Length; i++)
                {
                    var device = inputDevices[i];
                    if (ImGui.Selectable($"{device.Name}##{i}", device.Name == InputDeviceManager.CurrentInputDevice?.Name))
                    {
                        InputDeviceManager.SetDevice(device);
                    }
                }

                ImGui.EndCombo();
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                InputDeviceManager.SetDevice(null);
            }
            ImUi.ToolTip(Language.setting_perf_midi_input_tooltip);
        }

        //-------------------

        // InstrumentComboBox();

        //-------------------

        // SliderProgressBar();

        //-------------------

        EnsureToneModeCacheValid();
        if (ImUi.EnumCombo(Language.setting_perf_tone_mode, ref Config.GuitarToneMode, labelsOverride: s_toneModeLabels, toolTips: s_toneModeToolTips))
        {
            IpcProvider.SyncAllSettings();
        }
        ImUi.ToolTip(Language.setting_perf_tone_mode_tooltip);

        if (ImGui.InputFloat(Language.setting_perf_play_speed, ref Config.PlaySpeed, 0.1f, 0.5f, _session.Current?.GetBpmLabel(), ImGuiInputTextFlags.AutoSelectAll))
        {
            Config.PlaySpeed = Config.PlaySpeed.Clamp(0.1f, 10f);
            _session.Current.SetSpeed(Config.PlaySpeed);
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            Config.PlaySpeed = 1;
            _session.Current.SetSpeed(Config.PlaySpeed);
        }
        ImUi.ToolTip(Language.setting_perf_play_speed_tooltip);

        if (ImGui.InputInt(Language.setting_perf_transpose, ref Config.TransposeGlobal, 12))
        {
            ApplyTransposeGlobal(Config.TransposeGlobal);
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            ApplyTransposeGlobal(0);
        }
        ImUi.ToolTip(Language.setting_perf_transpose_tooltip);

        if (ImGui.InputFloat(Language.setting_perf_delay_between_songs, ref Config.SecondsBetweenTracks, 0.5f, 0.5f,
                $"{Config.SecondsBetweenTracks:f2} s", ImGuiInputTextFlags.AutoSelectAll))
        {
            Config.SecondsBetweenTracks = Math.Max(0, Config.SecondsBetweenTracks);
            IpcProvider.SyncAllSettings();
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            Config.SecondsBetweenTracks = 3;
            IpcProvider.SyncAllSettings();
        }
        ImUi.ToolTip(Language.setting_perf_song_delay_tooltip);

        // the instrument for tracks whose name names none (right click: none)
        if (InstrumentPicker.Draw("##defaultInstrumentPicker", ref Config.DefaultInstrumentId, new System.Numerics.Vector2(ImGui.GetFrameHeight())))
            IpcProvider.SyncAllSettings();
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(Language.setting_perf_default_instrument);
        ImUi.ToolTip(Language.setting_perf_default_instrument_tooltip);

        using (ImRaii.Group())
        {
            if (ImGui.Checkbox(Language.setting_perf_auto_adapt_notes, ref Config.AdaptNotesOOR))
            {
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.setting_perf_auto_adapt_notes_tooltip);

            ImGui.SameLine();
            ImGuiHelpers.ScaledDummy(20, 0);
            ImGui.SameLine();

            if (ImGui.Checkbox(Language.setting_perf_auto_align_midi, ref Config.AlignMidi))
            {
                IpcProvider.SyncAllSettings();
            }
            ImUi.ToolTip(Language.setting_perf_auto_align_midi_tooltip);
        }
    }

    private void ApplyTransposeGlobal(int value)
    {
        _session.SetTransposeGlobal(value);
        IpcProvider.GlobalTranspose(Config.TransposeGlobal);
    }

    private void LRCDeltaTime()
    {
        if (ImGui.Button("-50ms"))
        {
            LyricsPlayer.ChangeLRCDeltaTime(-50);
        }

        ImGui.SameLine();
        if (ImGui.Button("+50ms"))
        {
            LyricsPlayer.ChangeLRCDeltaTime(50);
        }

        ImGui.SameLine();
        ImGui.Text("LRC Sync: " + $"{LyricsPlayer.LRCDeltaTime} ms");
        ImUi.ToolTip("Delay time(ms) add on top of lyrics.");
    }
}
