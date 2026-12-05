using Dalamud.Bindings.ImGui;

using MidiBard.Resources;

namespace MidiBard;

internal partial class MainWindow
{
    private void InstrumentPickerSolo()
    {
        RefreshUICurrentInstrument();

        if (InstrumentPicker.Draw($"##instrumentPicker", ref UIcurrentInstrument))
        {
            InstrumentSwitcher.SwitchToContinue(UIcurrentInstrument);
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }
        ImUi.ToolTip(Language.setting_perf_instrument_tooltip);
    }
}
