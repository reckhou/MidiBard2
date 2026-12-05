using Dalamud.Bindings.ImGui;

namespace MidiBard;

// Template. Title and icon belong to the registration, not the widget, so listing pages never creates them:
//   _widgetManager.Add("example", "Example Debug", FontAwesomeIcon.None, () => ActivatorUtilities.CreateInstance<ExampleDebugWidget>(services));
// Take only the services the widget needs through the constructor.
public sealed class ExampleDebugWidget : Widget
{
    private readonly Configuration _config;

    public ExampleDebugWidget(Configuration config)
    {
        _config = config;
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
            DalamudApi.PluginLog.Warning($"{_config.defaultPlaylistFolder}");
        }

    }
}

