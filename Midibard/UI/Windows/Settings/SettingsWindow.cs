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
    private readonly WidgetManager _widgetManager = new(nameof(SettingsWindow));
    private readonly SidebarNav _nav = new("Settings", 160f) { MinWidth = 80f, MaxWidth = 250f, Searchable = false };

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
        if (_widgetManager.Widgets.Count == 0) return;

        // First frame: nothing is current yet - select the first page.
        if (_widgetManager.Current == null)
            _widgetManager.Show(_widgetManager.Widgets[0].Id);

        var clicked = _nav.Draw(_widgetManager.ToNavItems(), _widgetManager.CurrentId);
        if (clicked != null)
            _widgetManager.Show(clicked);

        using var content = ImRaii.Child("##SettingsContent");
        if (!content) return;

        var current = _widgetManager.Current!;
        PageHeader.Draw("SettingsPage", current.Icon, current.Title, null, []);
        ImGui.Spacing();

        using var page = ImRaii.Child("##SettingsPageBody");
        if (page)
            _widgetManager.DrawCurrent();
    }
}
