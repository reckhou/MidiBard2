using Melanchall.DryWetMidi.Core;

using MidiBard.Managers;

namespace MidiBard.Control.MidiControl.PlaybackInstance;

/// <summary>
/// Creates <see cref="BardPlayback"/> instances, so <see cref="PlaybackSession"/> does not need <see cref="Plugin"/>.
/// </summary>
/// <remarks>
/// Transition (refactor phase 3c): <see cref="BardPlayback"/> still reads its services from <see cref="Plugin"/>,
/// so the factory carries it. Its constructor must not read any service from it.
/// </remarks>
internal sealed class BardPlaybackFactory
{
    private readonly Plugin _plugin;
    private readonly EnsembleTiming _timing;

    public BardPlaybackFactory(Plugin plugin, EnsembleTiming timing)
    {
        _plugin = plugin;
        _timing = timing;
    }

    /// <summary>A playback with no song (<see cref="BardPlayback.IsLoaded"/> is false).</summary>
    public BardPlayback CreateEmpty() => new(_plugin, _timing);

    /// <summary>
    /// Prepares the file for playback and resolves its track configuration. Slow: call it off the framework thread.
    /// </summary>
    public BardPlayback Create(MidiFile midiFile, string? filePath) => new BardPlayback(_plugin, _timing).CreatePlayback(midiFile, filePath);
}
