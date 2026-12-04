using System.Linq;

using MidiBard.Control.MidiControl.PlaybackInstance;

namespace MidiBard.Control.MidiControl;

/// <summary>
/// Owns the current <see cref="BardPlayback"/> (the loaded song), so services can take it as a
/// dependency instead of reading <c>Plugin.CurrentBardPlayback</c>.
/// </summary>
/// <remarks>
/// Refactor phase 3c starts here: for now it holds the instance and the playback-wide controls that only
/// depend on it. Loading, play/pause/stop and the Finished event move in from FilePlayback and
/// MidiPlayerControl in later steps.
/// </remarks>
[AutoConstruct]
internal sealed partial class PlaybackSession
{
    private readonly Configuration _config;

    /// <summary>The loaded playback; an empty one when no song is loaded. Replaced on every load and stop.</summary>
    public BardPlayback Current { get; set; }

    /// <summary>
    /// Sets the global transpose, unless an enabled track of the loaded song plays drums
    /// (drums are not transposed, so the global transpose is forced to 0).
    /// </summary>
    public void SetTransposeGlobal(int transpose)
    {
        _config.TransposeGlobal = IsDrumTrackEnabled() ? 0 : transpose;
    }

    private bool IsDrumTrackEnabled()
    {
        var trackInfos = Current?.TrackInfos;
        if (trackInfos == null)
            return false;

        return trackInfos.Any(trackInfo =>
        {
            var instrumentId = trackInfo.InstrumentIdFromTrackName((ushort)_config.DefaultInstrumentId, _config.ForceDefaultInstrument);
            return trackInfo.IsEnabled(_config.TrackStatus) && instrumentId >= 10 && instrumentId <= 14;
        });
    }
}
