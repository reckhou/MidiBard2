using System;

using Melanchall.DryWetMidi.Core;

using MidiBard.Ipc;
using MidiBard.Managers;

namespace MidiBard.Control.MidiControl.PlaybackInstance;

/// <summary>
/// Creates <see cref="BardPlayback"/> instances with the services they use.
/// </summary>
[AutoConstruct]
internal sealed partial class BardPlaybackFactory
{
    private readonly Configuration _config;
    private readonly EnsembleTiming _timing;
    private readonly IpcProvider _ipc;
    // Lazy: both depend on PlaybackSession, which depends on this factory
    private readonly Lazy<MidiFileConfigManager> _midiFileConfigs;
    private readonly Lazy<BardPlayDevice> _device;

    /// <summary>A playback with no song (<see cref="BardPlayback.IsLoaded"/> is false).</summary>
    public BardPlayback CreateEmpty() => New();

    /// <summary>
    /// Prepares the file for playback and resolves its track configuration. Slow: call it off the framework thread.
    /// </summary>
    public BardPlayback Create(MidiFile midiFile, string? filePath) => New().CreatePlayback(midiFile, filePath);

    private BardPlayback New() => new(_config, _timing, _ipc, _midiFileConfigs, _device);
}
