using System;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using Microsoft.Extensions.DependencyInjection;

namespace MidiBard;

internal class DebugWindow : ThemedWindow
{
    private readonly WidgetManager _widgetManager;
    private readonly SidebarNav _nav = new("Debug", 200f);

    public DebugWindow(WindowManager windows, IServiceProvider services) : base($"{Plugin.Name} Debug###DebugWindow")
    {
        Size = ImGuiHelpers.ScaledVector2(550, 450);
        SizeCondition = ImGuiCond.FirstUseEver;

        // Title and icon come from the registration: the page header draws them, the widgets don't.
        _widgetManager = new WidgetManager(nameof(DebugWindow), windows);
        _widgetManager.Add("general", "General", FontAwesomeIcon.InfoCircle, () => new GeneralDebugWidget());
        _widgetManager.Add("imgui-components", "ImGui Components", FontAwesomeIcon.Shapes, () => new ImGuiComponentsDebug());
        _widgetManager.Add("ipc", "IPC", FontAwesomeIcon.ExchangeAlt, () => ActivatorUtilities.CreateInstance<IpcDebugWidget>(services));
        _widgetManager.Add("agents", "Agents & Offsets", FontAwesomeIcon.Memory, () => new AgentInfoDebugWidget());
        _widgetManager.Add("midi-device", "Midi Device", FontAwesomeIcon.Keyboard, () => ActivatorUtilities.CreateInstance<MidiDeviceDebugWidget>(services));
        _widgetManager.Add("key-stroke", "Key Stroke", FontAwesomeIcon.Keyboard, () => new KeyStrokeDebugWidget());
        _widgetManager.Add("misc", "Misc", FontAwesomeIcon.Toolbox, () => ActivatorUtilities.CreateInstance<MiscDebugWidget>(services));
        _widgetManager.Add("database", "Database", FontAwesomeIcon.Database, () => ActivatorUtilities.CreateInstance<DatabaseDebugWidget>(services));
        _widgetManager.Add("network", "Network", FontAwesomeIcon.NetworkWired, () => ActivatorUtilities.CreateInstance<NetworkDebugWidget>(services));
        _widgetManager.Add("performance-samples", "Performance Samples", FontAwesomeIcon.VolumeUp, () => ActivatorUtilities.CreateInstance<PerformanceSampleProbeWidget>(services));
        _widgetManager.Add("font-awesome", "Font Awesome", FontAwesomeIcon.Font, () => new FontAwesomeDebugWidget());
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

        using var content = ImRaii.Child("##DebugContent", default, false, ImGuiWindowFlags.HorizontalScrollbar);
        if (content)
            _widgetManager.DrawCurrent();
    }
}
