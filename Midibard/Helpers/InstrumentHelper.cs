using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

using Dalamud.Utility;

using Lumina.Excel;
using Lumina.Excel.Sheets;

using Melanchall.DryWetMidi.Common;

using MidiBard.Control;
using MidiBard.Extensions.Dalamud;
using MidiBard.Structs;

namespace MidiBard.Util;

internal static class InstrumentHelper
{
    // Populated once at plugin startup by Initialize().
    public static ExcelSheet<Perform> InstrumentSheet { get; private set; }
    public static Instrument[] Instruments { get; private set; }
    public static Instrument[] Guitars { get; private set; }
    public static string[] InstrumentStrings { get; private set; }
    public static IDictionary<SevenBitNumber, uint> ProgramInstruments { get; private set; }
    // Maps instrument rowId → sanitized display name (letters only). Used for compensation dict keys.
    public static Dictionary<int, string> RowIdToName { get; private set; }

    // Call once during plugin initialisation to load all instrument data from the game sheets.
    internal static void Initialize()
    {
        InstrumentSheet = DalamudApi.DataManager.GetExcelSheet<Perform>(DalamudApi.ClientState.ClientLanguage);
        Instruments = InstrumentSheet
            .Where(i => !string.IsNullOrWhiteSpace(i.Instrument.ToDalamudString().TextValue) || i.RowId == 0)
            .Select(i => new Instrument(i))
            .ToArray();

        Guitars = Instruments.Where(i => i.IsGuitar).ToArray();
        InstrumentStrings = Instruments.Select(i => i.TrackName).ToArray();

        ProgramInstruments = new Dictionary<SevenBitNumber, uint>();
        foreach (var (programNumber, instrument) in Instruments.Select((i, index) => (i.ProgramNumber, index)))
            ProgramInstruments[programNumber] = (uint)instrument;

        RowIdToName = Instruments
            .Where(i => i.Row.RowId != 0)
            .ToDictionary(i => (int)i.Row.RowId, i => SanitizeName(i.FFXIVDisplayName));
    }

    // Strips all non-letter characters. Used as the key format for compensation dictionaries.
    public static string SanitizeName(string input) => Regex.Replace(input, "[^a-zA-Z]", "");

    // Reverse lookup: sanitized name → rowId.
    // Used by InstrumentCompensationConverter to migrate legacy string-keyed JSON
    // (e.g. "Harp" → 1) to the new int-keyed format transparently on load.
    public static bool TryGetRowIdBySanitizedName(string sanitizedName, out int rowId)
    {
        foreach (var (id, name) in RowIdToName)
        {
            if (name == sanitizedName)
            {
                rowId = id;
                return true;
            }
        }

        rowId = 0;
        return false;
    }

    public static string GetDisplayName(uint rowId) =>
           InstrumentSheet.GetRow(rowId).GetInstrumentDisplayName();

    /// <summary>
    /// The instrument this client plays now, for display: its track name, or "ElectricGuitar (Auto)" while the
    /// guitar tone follows the notes (any <paramref name="guitarToneMode"/> but OverrideByTrack). Null when none.
    /// </summary>
    public static string? GetCurrentInstrumentLabel(GuitarToneMode guitarToneMode)
    {
        var isAuto = PerformanceState.PlayingGuitar && guitarToneMode != GuitarToneMode.OverrideByTrack;
        var instrumentId = isAuto
            ? GuitarInstruments.FromTone(AgentPerformanceMode.CurrentGroupTone)
            : PerformanceState.CurrentInstrument;

        if (instrumentId == 0)
            return null;

        return isAuto
            ? ToTrackName(GetDisplayName(instrumentId).Split(':', '：')[0]) + " (Auto)"
            : GetTrackName(instrumentId);
    }

    /// <summary>The name to show for an instrument (see <see cref="ToTrackName"/>); "None" for 0.</summary>
    public static string GetTrackName(uint rowId)
    {
        if (rowId == 0) return "None";
        if (Instruments != null && rowId < Instruments.Length && Instruments[rowId].Row.RowId == rowId)
            return Instruments[rowId].TrackName;
        return ToTrackName(GetDisplayName(rowId));
    }

    internal static bool IsGuitar(uint instrumentId) => GuitarInstruments.IsGuitar(instrumentId);

    internal static int GetGuitarTone(uint instrumentId) => GuitarInstruments.GetTone(instrumentId);

    /// <summary>
    /// An instrument name as a default track name: the colons of the guitar names ("Electric Guitar: Clean",
    /// full-width "：" in Japanese) and the spaces are removed ("ElectricGuitarClean"). Any other character is
    /// kept, so it works in every client language; the track name parser ignores spaces and colons, so the
    /// name still resolves.
    /// </summary>
    public static string ToTrackName(string instrumentName)
        => Regex.Replace(instrumentName ?? string.Empty, @"[:：\s]", "");
}
