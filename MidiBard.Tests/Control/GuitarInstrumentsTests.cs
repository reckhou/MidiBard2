using MidiBard.Control;
using MidiBard.Util;

namespace MidiBard.Tests.Control;

public class GuitarInstrumentsTests
{
    [Theory]
    [InlineData(GuitarInstruments.Overdriven, 0)]
    [InlineData(GuitarInstruments.Clean, 1)]
    [InlineData(GuitarInstruments.Muted, 2)]
    [InlineData(GuitarInstruments.PowerChords, 3)]
    [InlineData(GuitarInstruments.Special, 4)]
    public void GuitarRowsMapToTheirToneAndBack(uint instrumentId, int tone)
    {
        GuitarInstruments.IsGuitar(instrumentId).ShouldBeTrue();
        GuitarInstruments.GetTone(instrumentId).ShouldBe(tone);
        GuitarInstruments.FromTone(tone).ShouldBe(instrumentId);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(23u)]
    [InlineData(29u)]
    public void OtherRowsAreNotGuitars(uint instrumentId)
    {
        GuitarInstruments.IsGuitar(instrumentId).ShouldBeFalse();
        GuitarInstruments.GetTone(instrumentId).ShouldBe(-1);
    }

    [Theory]
    [InlineData("Electric Guitar: Clean", "Electric Guitar Clean")]
    [InlineData("Electric Guitar: Power Chords", "Electric Guitar Power Chords")]
    [InlineData("エレキギター：クリーントーン", "エレキギター クリーントーン")]
    [InlineData("Harp", "Harp")]
    [InlineData("Électrique : Saturée", "Électrique Saturée")]
    [InlineData("", "")]
    public void ToTrackNameReplacesTheColonAndKeepsEverythingElse(string instrumentName, string expected)
    {
        InstrumentHelper.ToTrackName(instrumentName).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Electric Guitar: Overdriven", GuitarInstruments.Overdriven)]
    [InlineData("Electric Guitar: Clean", GuitarInstruments.Clean)]
    [InlineData("Electric Guitar: Muted", GuitarInstruments.Muted)]
    [InlineData("Electric Guitar: Power Chords", GuitarInstruments.PowerChords)]
    [InlineData("Electric Guitar: Special", GuitarInstruments.Special)]
    public void DefaultGuitarTrackNamesStillResolveToTheirInstrument(string instrumentName, uint instrumentId)
    {
        TrackInfo.GetInstrumentIdByName(InstrumentHelper.ToTrackName(instrumentName)).ShouldBe(instrumentId);
    }
}
