using System.Collections.Generic;
using System.Numerics;

using MidiBard.Util;

namespace MidiBard;

/// <summary>An instrument icon that opens the grid of game instruments when clicked.</summary>
public static class InstrumentPicker
{
    private const uint UndefinedInstrumentIconId = 60042;

    // The grid starts a new row after these instruments (one row per instrument family)
    private static readonly HashSet<uint> GroupBreaks = [4, 9, 14, 19, 23];

    public static bool IsGroupBreak(uint instrumentId) => GroupBreaks.Contains(instrumentId);

    /// <summary>Returns true when an instrument was picked, or reset to none with a right click.</summary>
    public static bool Draw(string label, ref uint instrumentId, Vector2? size = null)
    {
        var instruments = InstrumentHelper.Instruments;
        var hasInstrument = instruments != null && instrumentId < instruments.Length;
        var iconId = instrumentId == 0 || !hasInstrument ? UndefinedInstrumentIconId : instruments![instrumentId].IconId;
        var tooltip = hasInstrument ? instruments![instrumentId].InstrumentString : "None";

        var items = new List<IconPickerItem>();
        if (instruments != null)
        {
            for (uint i = 1; i < instruments.Length; i++)
                items.Add(new IconPickerItem(i, instruments[i].IconId, instruments[i].FFXIVDisplayName, IsGroupBreak(i)));
        }

        if (!ImUi.IconGridPicker($"InstrumentPopup_{label}", iconId, tooltip, items, out var selected, size, allowRightClickReset: true))
            return false;

        instrumentId = selected;
        return true;
    }
}
