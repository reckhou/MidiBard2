using System;
using System.Linq;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

using Melanchall.DryWetMidi.Multimedia;

using MidiBard.Extensions.DryWetMidi;

namespace MidiBard;

internal sealed class MidiDeviceDebugWidget : Widget
{
    private Configuration Config { get; }
    private InputDeviceManager InputDeviceManager { get; }

    public MidiDeviceDebugWidget(Configuration config, InputDeviceManager inputDeviceManager)
    {
        Config = config;
        InputDeviceManager = inputDeviceManager;
    }

    public override void Draw()
    {
        try
        {
            DrawConfigState();
            ImGui.Spacing();
            DrawEventControls();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            DrawInputDevices();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            DrawOutputDevices();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            DrawCurrentDevice();
        }
        catch (Exception e)
        {
            ImGui.TextColored(Style.Colors.Red, $"Error: {e.Message}");
            DalamudApi.PluginLog.Error(e.ToString());
        }
    }

    // Config state

    private void DrawConfigState()
    {
        var cfg = Config;
        ImGui.Text("Config");
        ImGui.Separator();

        ImGui.Text("UseMidiInputDevice:");
        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Text, cfg.UseMidiInputDevice
            ? Style.Colors.GrassGreen
            : Style.Colors.Yellow))
        {
            ImGui.Text(cfg.UseMidiInputDevice.ToString());
        }

        ImGui.Text($"Last Used Device:  {(string.IsNullOrEmpty(cfg.LastUsedMidiDeviceName) ? "(none)" : cfg.LastUsedMidiDeviceName)}");
    }

    // Event listening controls

    private void DrawEventControls()
    {
        ImGui.Text("Event Listening");
        ImGui.Separator();

        bool hasDevice = InputDeviceManager.CurrentInputDevice is not null;

        using (ImRaii.Disabled(!hasDevice))
        {
            if (ImGui.SmallButton("Start Event Listening"))
                InputDeviceManager.CurrentInputDevice?.StartEventsListening();

            ImGui.SameLine();
            if (ImGui.SmallButton("Stop Event Listening"))
                InputDeviceManager.CurrentInputDevice?.StopEventsListening();
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Manual Scan"))
            InputDeviceManager.TriggerManualScan();
    }

    // Input device list

    private void DrawInputDevices()
    {
        var cached = InputDeviceManager.Devices;
        var live = GetDevicesSafe(() => InputDevice.GetAll().OrderBy(i => i.Name).ToArray());

        ImGui.Text($"Input Devices (cached: {cached.Length}  live: {live.Length})");
        ImGui.Separator();

        if (live.Length == 0)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Style.Colors.Gray))
                ImGui.Text("  (none)");
            return;
        }

        foreach (var d in live)
        {
            bool isCurrent = d.DeviceName() == InputDeviceManager.CurrentInputDevice?.DeviceName();
            using (ImRaii.PushColor(ImGuiCol.Text, Style.Colors.GrassGreen, isCurrent))
            {
                ImGui.Text($"  [{d.Name}]  ({d.DeviceName()})  {(isCurrent ? "← active" : "")}");
            }
        }
    }

    // Output device list

    private void DrawOutputDevices()
    {
        OutputDevice[] live;
        try { live = OutputDevice.GetAll().OrderBy(i => i.Name).ToArray(); }
        catch { live = []; }

        ImGui.Text($"Output Devices ({live.Length})");
        ImGui.Separator();

        if (live.Length == 0)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Style.Colors.Gray))
                ImGui.Text("  (none)");
            return;
        }

        foreach (var d in live)
            ImGui.Text($"  [{d.Name}]");
    }

    // Current device detail

    private void DrawCurrentDevice()
    {
        ImGui.Text("Current Input Device");
        ImGui.Separator();

        var dev = InputDeviceManager.CurrentInputDevice;
        if (dev is null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Style.Colors.Gray))
                ImGui.Text("  (none)");
            return;
        }

        ImGui.Text($"  Name:      {dev.Name}");
        ImGui.Text($"  DeviceName:{dev.DeviceName()}");

        bool listening = InputDeviceManager.IsListeningForEvents;
        ImGui.Text("  Listening: ");
        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Text, listening ? Style.Colors.GrassGreen : Style.Colors.Yellow))
            ImGui.Text(listening.ToString());
    }

    // Helpers

    private static T[] GetDevicesSafe<T>(Func<T[]> getter)
    {
        try { return getter(); }
        catch { return []; }
    }
}
