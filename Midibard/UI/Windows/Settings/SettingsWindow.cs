using System;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using Microsoft.Extensions.DependencyInjection;

using MidiBard.Resources;

namespace MidiBard;

internal class SettingsWindow : ThemedWindow
{
    private Configuration Config { get; }
    private readonly WidgetManager _widgetManager = new(nameof(SettingsWindow));
    private readonly SidebarNav _nav = new("Settings", 160f) { MinWidth = 80f, MaxWidth = 250f, Searchable = false };

    public SettingsWindow(Configuration config, IServiceProvider services) : base($"{Plugin.Name} {Language.window_settings}###SettingsWindow")
    {
        Config = config;
        Size = ImGuiHelpers.ScaledVector2(650, 500);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = ImGuiHelpers.ScaledVector2(500, 300) };

        _widgetManager.Add("general", () => Language.setting_general_title, FontAwesomeIcon.Cog, () => ActivatorUtilities.CreateInstance<GeneralSettingsWidget>(services));
        _widgetManager.Add("appearance", () => Language.setting_appearance_title, FontAwesomeIcon.PaintBrush, () => ActivatorUtilities.CreateInstance<AppearanceSettingsWidget>(services));
        _widgetManager.Add("interface", () => Language.setting_interface_title, FontAwesomeIcon.Desktop, () => ActivatorUtilities.CreateInstance<InterfaceSettingsWidget>(services));
        _widgetManager.Add("performance", () => Language.setting_performance_title, FontAwesomeIcon.SlidersH, () => ActivatorUtilities.CreateInstance<PerformanceSettingsWidget>(services));
        _widgetManager.Add("ensemble", () => Language.setting_ensembe_title, FontAwesomeIcon.Users, () => ActivatorUtilities.CreateInstance<EnsembleSettingsWidget>(services));
        _widgetManager.Add("chat-lyrics", () => Language.setting_chat_lyrics_title, FontAwesomeIcon.CommentDots, () => ActivatorUtilities.CreateInstance<ChatLyricsSettingsWidget>(services));
        _widgetManager.Add("stream", () => Language.setting_stream_title, FontAwesomeIcon.Stream, () => ActivatorUtilities.CreateInstance<StreamSupportWidget>(services));
        _widgetManager.Add("remote-control", () => Language.setting_remote_title, FontAwesomeIcon.Wifi, () => ActivatorUtilities.CreateInstance<RemoteControlSettingsWidget>(services));
        _widgetManager.Add("midi-devices", () => Language.setting_midi_devices_title, FontAwesomeIcon.Keyboard, () => ActivatorUtilities.CreateInstance<MidiDeviceSettingsWidget>(services));
        _widgetManager.Add("midi-maps", () => Language.setting_midi_maps_title, FontAwesomeIcon.Map, () => ActivatorUtilities.CreateInstance<MidiMapsSettingsWidget>(services));
        _widgetManager.Add("slash-commands", () => Language.setting_slash_commands_title, FontAwesomeIcon.Terminal, () => ActivatorUtilities.CreateInstance<SlashCommandsSettingsWidget>(services));
        _widgetManager.Add("about", () => Language.setting_about_title, FontAwesomeIcon.InfoCircle, () => ActivatorUtilities.CreateInstance<AboutSettingsWidget>(services));
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.None;
        if (!Config.AllowMovement) Flags |= ImGuiWindowFlags.NoMove;
        if (!Config.AllowResize) Flags |= ImGuiWindowFlags.NoResize;
        base.PreDraw();
    }

    public override void OnClose()
    {
        _widgetManager.HideCurrent();
        base.OnClose();
    }

    public override void Draw()
    {
        if (_widgetManager.Widgets.Count == 0) return;

        // First frame: nothing is current yet - select the first page.
        if (_widgetManager.Current == null)
            _widgetManager.Show(_widgetManager.Widgets[0].Id);

        var clicked = _nav.Draw(_widgetManager.ToNavItems(), _widgetManager.CurrentId);
        if (clicked != null)
            _widgetManager.Show(clicked);

        using var content = ImRaii.Child("##SettingsContent");
        if (content)
            _widgetManager.DrawCurrent();
    }
}
