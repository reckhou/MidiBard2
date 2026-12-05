using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

using MidiBard.Resources;

namespace MidiBard;

// Template. Register it in Plugin.RegisterWindows (RegisterWindow<ExampleWindow>()) and take only the
// services the window needs through the constructor; the container supplies them.
internal sealed class ExampleWindow : ThemedWindow
{
    private readonly Configuration _config;

    public ExampleWindow(Configuration config) : base($"{Plugin.Name} {Language.window_settings}###ExampleWindow")
    {
        _config = config;

        Size = ImGuiHelpers.ScaledVector2(400, 300);
        SizeCondition = ImGuiCond.FirstUseEver;
        // SizeCondition = ImGuiCond.Always;
        // Flags = ImGuiWindowFlags.NoResize;
        // Namespace = "Example";
    }

    public override void OnOpen()
    {
        base.OnOpen();
    }

    public override void Draw()
    {
        ImGui.Text("Example Window");
    }
}
