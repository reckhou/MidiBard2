using Dalamud.Bindings.ImGui;

namespace MidiBard;

// Template. Title and icon belong to the registration, not the widget, so listing pages never creates them:
//   _widgetManager.Add("example", "Example Debug", FontAwesomeIcon.None, () => new ExampleDebugWidget(plugin));
// Pass only what the widget needs through the constructor.
public sealed class ExampleDebugWidget : Widget
{
    private readonly Plugin _plugin;

    public ExampleDebugWidget(Plugin plugin)
    {
        _plugin = plugin;
    }

    public override void Draw()
    {
        ImGui.Text("Example Debug");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.SameLine();
        if (ImGui.Button("Test"))
        {
            DalamudApi.PluginLog.Warning($"{_plugin.Config.defaultPlaylistFolder}");
        }

    }
}

