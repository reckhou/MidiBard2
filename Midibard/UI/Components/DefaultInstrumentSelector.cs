using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Ipc;
using MidiBard.Resources;
using MidiBard.Util;

namespace MidiBard;

/// <summary>
/// The default instrument (for tracks whose name names none) and its Force option, on one line. Shared by the
/// Settings window and the music controls of the main window, so both look and work the same.
/// </summary>
internal static class DefaultInstrumentSelector
{
    /// <summary>Draws the label, the combo and the Force checkbox. Changes are synced to the other clients.</summary>
    /// <param name="comboWidth">Width of the combo in unscaled pixels.</param>
    public static void Draw(Configuration config, IpcProvider ipc, float comboWidth = 180)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(Language.setting_perf_default_instrument);
        ImUi.ToolTip(Language.setting_perf_default_instrument_tooltip);
        ImGui.SameLine();

        ImGui.SetNextItemWidth(ImGuiHelpers.GlobalScale * comboWidth);
        if (DrawCombo(ref config.DefaultInstrumentId))
            ipc.SyncAllSettings();

        ImGui.SameLine();
        using (ImRaii.Disabled(config.DefaultInstrumentId == 0))
        {
            if (ImGui.Checkbox(Language.setting_perf_force_default_instrument, ref config.ForceDefaultInstrument))
                ipc.SyncAllSettings();
            ImUi.ToolTip(Language.setting_perf_force_default_instrument_tooltip);
        }
    }

    /// <summary>The instrument name as shown here: "None" for 0, no colon in the guitar names.</summary>
    public static string GetName(uint instrumentId)
    {
        var instruments = InstrumentHelper.Instruments;
        if (instrumentId == 0 || instruments == null || instrumentId >= instruments.Length) return Language.common_label_none;
        return InstrumentHelper.ToTrackName(instruments[instrumentId].FFXIVDisplayName);
    }

    private static bool DrawCombo(ref uint instrumentId)
    {
        using var combo = ImRaii.Combo("##DefaultInstrumentCombo", GetName(instrumentId), ImGuiComboFlags.HeightLarge);
        if (!combo) return false;

        var changed = false;
        var instruments = InstrumentHelper.Instruments;
        var iconSize = new System.Numerics.Vector2(ImGui.GetTextLineHeightWithSpacing());
        for (uint i = 0; i < instruments.Length; i++)
        {
            using var id = ImRaii.PushId((int)i);
            var selected = instrumentId == i;

            // the selectable spans the row, the icon is drawn over it
            var start = ImGui.GetCursorPos();
            if (ImGui.Selectable($"##instrument", selected, ImGuiSelectableFlags.None, new System.Numerics.Vector2(0, iconSize.Y)))
            {
                instrumentId = i;
                changed = true;
            }
            if (selected && ImGui.IsWindowAppearing())
                ImGui.SetScrollHereY();

            ImGui.SetCursorPos(start);
            if (i == 0) ImGui.Dummy(iconSize);
            else DalamudApi.TextureProvider.DrawIcon(instruments[i].IconId, iconSize);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(GetName(i));
        }

        return changed;
    }
}
