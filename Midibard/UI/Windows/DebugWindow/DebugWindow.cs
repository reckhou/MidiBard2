using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Resources;

namespace MidiBard;

public class DebugWindow : ThemedWindow
{
    private Plugin Plugin { get; }

    private string _searchString = string.Empty;
    private readonly List<WidgetEntry> _searchResults = new();

    private readonly WidgetManager _widgetManager = new(nameof(DebugWindow));

    private readonly DatabaseAccessor _database;

    public DebugWindow(Plugin plugin, DatabaseAccessor database) : base($"{Plugin.Name} Debug###DebugWindow")
    {
        _database = database;
        Plugin = plugin;

        Size = ImGuiHelpers.ScaledVector2(550, 450);
        SizeCondition = ImGuiCond.FirstUseEver;
        // SizeCondition = ImGuiCond.Always;
        // Flags = ImGuiWindowFlags.NoResize;

        _widgetManager.Add("general", "General", FontAwesomeIcon.None, () => new GeneralDebugWidget());
        _widgetManager.Add("imgui-components", "ImGui Components", FontAwesomeIcon.None, () => new ImGuiComponentsDebug());
        _widgetManager.Add("ipc", "IPC", FontAwesomeIcon.None, () => new IpcDebugWidget(plugin));
        _widgetManager.Add("agents", "Agents & Offsets", FontAwesomeIcon.None, () => new AgentInfoDebugWidget());
        _widgetManager.Add("midi-device", "Midi Device", FontAwesomeIcon.None, () => new MidiDeviceDebugWidget(plugin));
        _widgetManager.Add("key-stroke", "Key Stroke", FontAwesomeIcon.None, () => new KeyStrokeDebugWidget());
        _widgetManager.Add("misc", "Misc", FontAwesomeIcon.None, () => new MiscDebugWidget(plugin));
        _widgetManager.Add("database", "Database", FontAwesomeIcon.None, () => new DatabaseDebugWidget(plugin, database));
        _widgetManager.Add("network", "Network", FontAwesomeIcon.None, () => new NetworkDebugWidget(plugin));
        _widgetManager.Add("performance-samples", "Performance Samples", FontAwesomeIcon.VolumeUp, () => new PerformanceSampleProbeWidget(plugin));
        _widgetManager.Add("font-awesome", "Font Awesome", FontAwesomeIcon.None, () => new FontAwesomeDebugWidget());
    }

    public override void Draw()
    {
        using (ImRaii.Group())
        {
            DrawHeader();
        }

        using (ImRaii.Child("##DebugScrollableContent", new Vector2(-1, 0), false, ImGuiWindowFlags.HorizontalScrollbar))
        {
            DrawDebugTypeList();

            ImGui.SameLine();
            DrawTypeContent();
        }
    }

    private void DrawDebugTypeList()
    {
        var isFiltered = !string.IsNullOrEmpty(_searchString);
        var entries = isFiltered ? _searchResults : _widgetManager.Widgets;
        var currentId = _widgetManager.CurrentId;

        // left pane
        using (ImRaii.Child("##DebugTypeList", ImGuiHelpers.ScaledVector2(200, 0), true))
        {
            foreach (var entry in entries)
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

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
        }
    }

    private void DrawTypeContent()
    {
        if (_widgetManager.Widgets.Count == 0) return;

        // First frame: nothing is current yet - select the first page before drawing its banner.
        if (_widgetManager.Current == null)
            _widgetManager.Show(_widgetManager.Widgets[0].Id);

        using (ImRaii.Group())
        {
            using (ImRaii.Child("##DebugContent", new Vector2(0, -ImGui.GetFrameHeightWithSpacing())))
            {
                ImUi.DrawColoredBanner(_widgetManager.Current!.Title, Style.Components.ButtonBlueHovered);

                ImGui.Spacing();

                _widgetManager.DrawCurrent();

            }
        }
    }

    public override void OnClose()
    {
        _widgetManager.HideCurrent();
        base.OnClose();
    }

    private void DrawHeader()
    {
        ImGui.Spacing();

        if (ImGui.InputTextWithHint("##DebugSearchInput", Language.common_label_search, ref _searchString, 255, ImGuiInputTextFlags.AutoSelectAll))
        {
            Search();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
    }

    private void Search()
    {
        // Matches on the entry title only - searching never instantiates a widget.
        _searchResults.Clear();
        _searchResults.AddRange(_widgetManager.Widgets
            .Where(x => x.Title.Contains(_searchString, StringComparison.OrdinalIgnoreCase)));
    }
}
