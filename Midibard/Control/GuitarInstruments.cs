namespace MidiBard.Control;

/// <summary>
/// The electric guitar rows of the game's Perform sheet. They are one instrument with five tones,
/// in this order, which is also the game's tone index (0-4).
/// </summary>
public static class GuitarInstruments
{
    public const uint Overdriven = 24;
    public const uint Clean = 25;
    public const uint Muted = 26;
    public const uint PowerChords = 27;
    public const uint Special = 28;

    public static bool IsGuitar(uint instrumentId) => instrumentId is >= Overdriven and <= Special;

    /// <summary>The tone index (0-4) of a guitar row, or -1 for any other instrument.</summary>
    public static int GetTone(uint instrumentId) => IsGuitar(instrumentId) ? (int)(instrumentId - Overdriven) : -1;

    /// <summary>The guitar row of a tone index (0-4).</summary>
    public static uint FromTone(int tone) => Overdriven + (uint)tone;
}
