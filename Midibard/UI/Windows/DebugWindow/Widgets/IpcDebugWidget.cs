using Dalamud.Bindings.ImGui;

namespace MidiBard;

public sealed class IpcDebugWidget : Widget
{
    private readonly Plugin _plugin;

    public IpcDebugWidget(Plugin plugin)
    {
        _plugin = plugin;
    }

    public override void Draw()
    {
        if (ImGui.Button("SyncAllSettings"))
        {
            _plugin.IpcProvider.SyncAllSettings();
            DalamudApi.PluginLog.Warning($"IpcProvider.SyncAllSettings");
        }
    }
}

