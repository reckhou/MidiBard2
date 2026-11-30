using System;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using MidiBard.Resources;

namespace MidiBard;

public class SettingsWindow : ThemedWindow
{
    private Plugin Plugin { get; }
    private readonly WidgetManager _widgetManager = new();
    private float _sidebarWidth = 150f;

    public SettingsWindow(Plugin plugin) : base($"{Plugin.Name} {Language.window_settings}###SettingsWindow")
    {
        Plugin = plugin;
        Size = ImGuiHelpers.ScaledVector2(650, 500);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = ImGuiHelpers.ScaledVector2(500, 300) };

        _widgetManager.Add("general", () => Language.setting_general_title, FontAwesomeIcon.Cog, () => new GeneralSettingsWidget(plugin));
        _widgetManager.Add("appearance", () => Language.setting_appearance_title, FontAwesomeIcon.PaintBrush, () => new AppearanceSettingsWidget(plugin));
        _widgetManager.Add("interface", () => Language.setting_interface_title, FontAwesomeIcon.Desktop, () => new InterfaceSettingsWidget(plugin));
        _widgetManager.Add("performance", () => Language.setting_performance_title, FontAwesomeIcon.SlidersH, () => new PerformanceSettingsWidget(plugin));
        _widgetManager.Add("ensemble", () => Language.setting_ensembe_title, FontAwesomeIcon.Users, () => new EnsembleSettingsWidget(plugin));
        _widgetManager.Add("chat-lyrics", () => Language.setting_chat_lyrics_title, FontAwesomeIcon.CommentDots, () => new ChatLyricsSettingsWidget(plugin));
        _widgetManager.Add("stream", () => Language.setting_stream_title, FontAwesomeIcon.Stream, () => new StreamSupportWidget(plugin));
        _widgetManager.Add("remote-control", () => Language.setting_remote_title, FontAwesomeIcon.Wifi, () => new RemoteControlSettingsWidget(plugin));
        _widgetManager.Add("midi-devices", () => Language.setting_midi_devices_title, FontAwesomeIcon.Keyboard, () => new MidiDeviceSettingsWidget(plugin));
        _widgetManager.Add("midi-maps", "MIDI Editor Maps", FontAwesomeIcon.Map, () => new MidiMapsSettingsWidget(plugin));
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.None;
        if (!Plugin.Config.AllowMovement) Flags |= ImGuiWindowFlags.NoMove;
        if (!Plugin.Config.AllowResize) Flags |= ImGuiWindowFlags.NoResize;
        base.PreDraw();
    }

    public override void OnClose()
    {
        _widgetManager.HideCurrent();
        base.OnClose();
    }

    public override void Draw()
    {
        DrawSidePanel();
        ImGui.SameLine();
        DrawSplitter();
        ImGui.SameLine();
        DrawContent();
    }

    private void DrawSidePanel()
    {
        var scaledWidth = _sidebarWidth * ImGuiHelpers.GlobalScale;
        using var listChild = ImRaii.Child("##List", new Vector2(scaledWidth, 0), true);
        if (!listChild) return;

        var currentId = _widgetManager.CurrentId;
        foreach (var entry in _widgetManager.Widgets)
        {
            bool isSelected = entry.Id == currentId;

            using (ImRaii.PushColor(ImGuiCol.Header, Style.Components.ButtonBlueHovered, isSelected)
                         .Push(ImGuiCol.HeaderHovered, Style.Components.ButtonBlueHovered, isSelected)
                         .Push(ImGuiCol.HeaderActive, Style.Components.ButtonBlueHovered, isSelected))
            {
                if (ImGui.Selectable($"{entry.Title}##{entry.Id}", isSelected))
                    _widgetManager.Show(entry.Id);
            }
        }
    }

    private void DrawSplitter()
    {
        const float minWidthPx = 80f;
        const float maxWidthPx = 250f;

        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, Vector2.Zero))
        {
            ImGui.InvisibleButton("##SettingsSplitter", ImGuiHelpers.ScaledVector2(5, -1));
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);

            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                _sidebarWidth += ImGui.GetIO().MouseDelta.X / ImGuiHelpers.GlobalScale;
                _sidebarWidth = Math.Clamp(_sidebarWidth, minWidthPx, maxWidthPx);
            }
        }
    }

    private void DrawContent()
    {
        if (_widgetManager.Widgets.Count == 0) return;

        using var contentChild = ImRaii.Child("##Content", new Vector2(0, 0));
        if (!contentChild) return;

        // First frame: nothing is current yet - select the first page before drawing its banner.
        if (_widgetManager.Current == null)
            _widgetManager.Show(_widgetManager.Widgets[0].Id);

        ImGuiUtil.DrawColoredBanner(_widgetManager.Current!.Title, Style.Components.ButtonBlueHovered);
        ImGui.Spacing();
        _widgetManager.DrawCurrent();
    }
}
