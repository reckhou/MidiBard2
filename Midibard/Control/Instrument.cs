using Lumina.Excel.Sheets;

using Melanchall.DryWetMidi.Common;

using MidiBard.Extensions.Dalamud;
using MidiBard.Extensions.DryWetMidi;

namespace MidiBard.Control;

public class Instrument
{
    public Instrument(Perform perform)
    {
        Row = perform;
        IconId = (uint)perform.Icon;
        GuitarTone = perform.GetGuitarTone();
        IsGuitar = perform.IsGuitar();
        ProgramNumber = perform.GetMidiProgramId();
        FFXIVDisplayName = perform.GetInstrumentDisplayName();
        TrackName = perform.RowId == 0 ? "None" : MidiBard.Util.InstrumentHelper.ToTrackName(FFXIVDisplayName);
        FFXIVProgramName = perform.GetGameProgramName();
        GeneralMidiProgramName = ProgramNumber.GetGMProgramName();
        InstrumentString = TrackName;
    }

    public Perform Row { get; }
    public uint IconId { get; }
    public bool IsGuitar { get; }
    public int GuitarTone { get; }
    public SevenBitNumber ProgramNumber { get; }
    /// <summary>The name as the game shows it ("Electric Guitar: Clean"); use it to parse, not to display.</summary>
    public string FFXIVDisplayName { get; }
    /// <summary>The name shown everywhere and used for track names: no colons, no spaces ("ElectricGuitarClean").</summary>
    public string TrackName { get; }
    public string FFXIVProgramName { get; }
    public string GeneralMidiProgramName { get; }
    public readonly string InstrumentString;
    public override string ToString() => InstrumentString;
}
