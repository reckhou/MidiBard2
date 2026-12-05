using System;
using System.Linq;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.MidiControl.PlaybackInstance;

namespace MidiBard.Control.MidiControl;

/// <summary>Where the loaded song stands, as the user sees it.</summary>
internal enum PlaybackStatus
{
    Stopped,
    Paused,
    Playing,
}

/// <summary>
/// Owns the current <see cref="BardPlayback"/> (the loaded song) and its transport: load, start, pause,
/// unload and seek. Services take it as a dependency.
/// </summary>
/// <remarks>
/// Refactor phase 3c: this is the transport only. What happens around it (post song to chat, lyrics,
/// remote-control lifecycle, song changes) stays in MidiPlayerControl and FilePlayback until the
/// SongFlowCoordinator (phase 3g) takes it over.
/// </remarks>
[AutoConstruct]
internal sealed partial class PlaybackSession
{
    private readonly Configuration _config;
    private readonly BardPlaybackFactory _factory;

    /// <summary>The loaded playback; an empty one when no song is loaded. Replaced on every load and unload.</summary>
    public BardPlayback Current { get; private set; }

    /// <summary>
    /// Set by <see cref="Start"/>, <see cref="Pause"/>, <see cref="Unload"/> and <see cref="MarkStopped"/>.
    /// Loading a song does not change it.
    /// </summary>
    public PlaybackStatus Status { get; private set; } = PlaybackStatus.Stopped;

    public bool IsLoaded => Current.IsLoaded;

    public bool IsRunning => Current.IsRunning;

    [AutoPostConstruct]
    private void Initialize()
    {
        Current = _factory.CreateEmpty();
    }

    /// <summary>
    /// Prepares <paramref name="midiFile"/> off the calling thread, then replaces the loaded playback with it
    /// (the old one is disposed). Returns the new playback.
    /// </summary>
    public async Task<BardPlayback> LoadAsync(MidiFile midiFile, string? filePath)
    {
        var playback = await Task.Run(() =>
        {
            var created = _factory.Create(midiFile, filePath);
            created.Speed = _config.PlaySpeed;
            return created;
        });

        var previous = Current;
        Current = playback;
        previous?.Dispose();
        return playback;
    }

    /// <summary>Starts or resumes the loaded playback from its current time.</summary>
    public void Start()
    {
        Current.Start();
        Status = PlaybackStatus.Playing;
    }

    /// <summary>Stops the loaded playback where it is; <see cref="Start"/> resumes from there.</summary>
    public void Pause()
    {
        Current.Stop();
        Status = PlaybackStatus.Paused;
    }

    /// <summary>Disposes the loaded playback and leaves an empty one.</summary>
    public void Unload()
    {
        var previous = Current;
        Current = _factory.CreateEmpty();
        previous.Dispose();
        Status = PlaybackStatus.Stopped;
    }

    /// <summary>Marks the session stopped without unloading, while the next song replaces this one.</summary>
    public void MarkStopped()
    {
        Status = PlaybackStatus.Stopped;
    }

    /// <summary>Moves back to the start when the playback is at its end, so playing again starts over.</summary>
    public void MoveToStartIfFinished()
    {
        if (Current.GetCurrentTime<MidiTimeSpan>() == Current.GetDuration<MidiTimeSpan>())
            Current.MoveToTime(new MidiTimeSpan(0));
    }

    /// <summary>
    /// Moves to <paramref name="time"/>. When stopped, also makes it the playback's start, so the next
    /// <see cref="Start"/> begins there.
    /// </summary>
    public void SeekTo(ITimeSpan time)
    {
        var playback = Current;
        try
        {
            playback.MoveToTime(time);
            if (!playback.IsRunning)
                playback.PlaybackStart = time;
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e, "error when try setting current playback time");
        }
    }

    /// <summary>Moves the current time by <paramref name="seconds"/> (negative goes back), kept within the song.</summary>
    public void MoveBy(double seconds)
    {
        var playback = Current;
        try
        {
            var current = playback.GetCurrentTime<MetricTimeSpan>();
            var duration = playback.GetDuration<MetricTimeSpan>();
            var totalMicroseconds = current.TotalMicroseconds + (long)(seconds * 1_000_000);
            totalMicroseconds = Math.Clamp(totalMicroseconds, 0, duration.TotalMicroseconds);
            playback.MoveToTime(new MetricTimeSpan(totalMicroseconds));
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e, "error when try moving current playback time");
        }
    }

    /// <summary>Stops and disposes the loaded playback when the plugin unloads.</summary>
    public void Shutdown()
    {
        Current?.Stop();
        Current?.Dispose();
    }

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
