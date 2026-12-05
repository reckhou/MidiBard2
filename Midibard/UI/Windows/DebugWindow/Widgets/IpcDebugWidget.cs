using Dalamud.Bindings.ImGui;

using MidiBard.Ipc;

namespace MidiBard;

internal sealed class IpcDebugWidget : Widget
{
    private IpcProvider IpcProvider { get; }

    public IpcDebugWidget(IpcProvider ipcProvider)
    {
        IpcProvider = ipcProvider;
    }

    public override void Draw()
    {
        if (ImGui.Button("SyncAllSettings"))
        {
            IpcProvider.SyncAllSettings();
            DalamudApi.PluginLog.Warning($"IpcProvider.SyncAllSettings");
        }
    }
}

