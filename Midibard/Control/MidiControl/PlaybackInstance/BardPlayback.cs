using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;
using Melanchall.DryWetMidi.Multimedia;

using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Extensions.DryWetMidi;
using MidiBard.Extensions.Time;
using MidiBard.Ipc;
using MidiBard.Managers;
using MidiBard.Util;
using MidiBard.Util.MidiPreprocessor;

namespace MidiBard.Control.MidiControl.PlaybackInstance;

internal sealed class BardPlayback : IDisposable
{
    private readonly Configuration _config;
    private readonly IpcProvider _ipc;
    // Lazy: both depend on PlaybackSession, which creates playbacks through BardPlaybackFactory
    private readonly Lazy<MidiFileConfigManager> _midiFileConfigs;
    private readonly Lazy<BardPlayDevice> _device;
    private Playback _playback;
    internal MidiFileConfig MidiFileConfig { get; set; }
    internal MidiFile MidiFile { get; init; }
    internal string FilePath { get; init; }
    internal TrackChunk[] TrackChunks { get; init; }
    internal TrackInfo[] TrackInfos { get; init; }
    internal string DisplayName { get; init; }
    private ulong[] Cids = new ulong[100];
    public MidiFileConfig ReloadMidiFileConfig(MidiFileConfig midiFileConfig) => _midiFileConfigs.Value.LoadDefaultPerformer(midiFileConfig, ref Cids);

    private readonly EnsembleTiming _timing;

    public BardPlayback(
        Configuration config,
        EnsembleTiming timing,
        IpcProvider ipc,
        Lazy<MidiFileConfigManager> midiFileConfigs,
        Lazy<BardPlayDevice> device)
    {
        _config = config;
        _timing = timing;
        _ipc = ipc;
        _midiFileConfigs = midiFileConfigs;
        _device = device;
    }

    public void Dispose()
    {
        try
        {
            _playback?.Dispose();
            _playback = null;
        }
        catch
        {
            // ignored
        }
    }

    public BardPlayback CreatePlayback(MidiFile file, string filePath)
    {
        PreparePlaybackData(
            file,
            out var tempoMap,
            out var trackChunks,
            out var trackInfos,
            out var timedEvents
        );

        var midiFileConfig = ResolveMidiConfig(filePath, trackInfos);

        // create an internal Playback which delegates TryPlayEvent to our plugin device
        var playbackSettings = new PlaybackSettings
        {
            ClockSettings = new MidiClockSettings
            {
                CreateTickGeneratorCallback = () => new HighPrecisionTickGenerator()
            },
        };

        var internalPlayback = new InternalPlayback(
            timedEvents,
            tempoMap,
            playbackSettings,
            SendMidiEvent)
        {
            InterruptNotesOnStop = true,
            TrackNotes = true,
            TrackProgram = true,
            Speed = _config.PlaySpeed,
            // When two tracks share the same channel+pitch, DryWetMidi 8.x filters duplicate
            // NoteOn/NoteOff via _activeNotesMetadata BEFORE calling TryPlayEvent. This breaks
            // per-track enabled/disabled filtering: a disabled track can block the enabled
            // track's NoteOn (TryAdd fails) or drop the enabled track's NoteOff (TryRemove
            // already consumed by the disabled track). Setting these properties to true bypasses
            // those gates so every event always reaches our TryPlayEvent override, which handles
            // the enabled/disabled check correctly.
            SendNoteOnEventsForActiveNotes = true,
            SendNoteOffEventsForNonActiveNotes = true,
        };

        // Per track (same index as TrackInfos / MidiFileConfig.Tracks): every client loads
        // every track of the file and only filters at play time, so this covers the notes
        // of the whole ensemble, not just this client's.
        var lastNoteOnTicksByTrack = trackChunks
            .Select(chunk => chunk.GetTimedEvents()
                .Where(timedEvent => timedEvent.Event is NoteOnEvent noteOn && noteOn.Velocity > 0)
                .Select(timedEvent => timedEvent.Time)
                .DefaultIfEmpty(0)
                .Max())
            .ToArray();

        var wrapper = new BardPlayback(_config, _timing, _ipc, _midiFileConfigs, _device)
        {
            _playback = internalPlayback,
            LastNoteOnTicksByTrack = lastNoteOnTicksByTrack,
            MidiFile = file,
            FilePath = filePath,
            TrackChunks = trackChunks,
            TrackInfos = trackInfos,
            MidiFileConfig = midiFileConfig,
            DisplayName = Path.GetFileNameWithoutExtension(filePath)
        };

        return wrapper;
    }

    bool SendMidiEvent(MidiEvent midiEvent, object metadata)
    {
        try
        {
            return _device.Value.SendEventWithMetadata(midiEvent, metadata);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e, "error sending event via BardPlayDevice");
            return false;
        }
    }

    // Internal Playback subclass which delegates TryPlayEvent to provided callback
    private sealed class InternalPlayback : Playback
    {
        private readonly Func<MidiEvent, object, bool> _tryPlayCallback;

        public InternalPlayback(IEnumerable<TimedEventWithMetadata> timedObjects, TempoMap tempoMap, PlaybackSettings settings, Func<MidiEvent, object, bool> tryPlayCallback)
            : base(timedObjects, tempoMap, settings)
        {
            _tryPlayCallback = tryPlayCallback;
        }

        protected override bool TryPlayEvent(MidiEvent midiEvent, object metadata)
        {
            return _tryPlayCallback != null
                ? _tryPlayCallback(midiEvent, metadata)
                : base.TryPlayEvent(midiEvent, metadata);
        }
    }

    private Tempo GetCurrentTempo()
    {
        var currentTime = GetCurrentTime(TimeSpanType.Midi);
        return currentTime != null ? TempoMap?.GetTempoAtTime(currentTime) : null;
    }

    public double GetBpm()
    {
        var bpm = GetCurrentTempo();
        return bpm != null ? bpm.BeatsPerMinute : 0;
    }

    public string GetBpmLabel()
    {
        var bpm = GetCurrentTempo();
        var label = $" {_config.PlaySpeed:F2}";
        if (bpm != null) label += $" ({bpm.BeatsPerMinute * _config.PlaySpeed:F1} bpm)";
        return label;
    }

    public void SetSpeed(float playSpeed)
    {
        playSpeed = playSpeed.Clamp(0.1f, 10f);
        var currenttime = GetCurrentTime(TimeSpanType.Midi);
        if (currenttime == null) return;

        Speed = playSpeed;
        MoveToTime(currenttime);

        if (DalamudApi.PartyList.IsPartyLeader())
            _ipc.PlaybackSpeed(playSpeed);
    }

    // Delegate common Playback members to the internal playback instance
    public bool IsRunning => _playback?.IsRunning == true;
    public bool IsLoaded => _playback != null;

    /// <summary>MIDI time of the last note start in each track.</summary>
    internal long[] LastNoteOnTicksByTrack { get; init; } = Array.Empty<long>();

    /// <summary>
    /// True once playback has gone past the last note any ensemble member plays, i.e. only
    /// silence remains. A file with a long silent tail can outlast the game's ensemble,
    /// which ends on its own when nobody plays.
    ///
    /// Only tracks enabled and assigned to someone in the party count (the leader's config
    /// holds every member's assignment); unassigned tracks are never heard. Without an
    /// assignment, every track counts, which can only make this answer false (safe side).
    /// </summary>
    /// <param name="audioLag">
    /// How far the game's audio runs behind this playback. In an ensemble the MIDI is
    /// dispatched EnsembleIndicatorDelay ahead of the game's zero point, so a note sent
    /// now is heard that much later: the last note only counts once it has been heard.
    /// </param>
    internal bool HasPlayedLastNote(TimeSpan audioLag)
    {
        if (_playback == null || LastNoteOnTicksByTrack.Length == 0 || TempoMap == null)
            return false;

        if (GetCurrentTime(TimeSpanType.Metric) is not MetricTimeSpan current)
            return false;

        var lastNote = TimeConverter.ConvertTo<MetricTimeSpan>(LastHeardNoteOnTicks(), TempoMap);
        // Playback time is file time; the lag is wall-clock time, scaled by the play speed.
        var lagMicroseconds = (long)(Math.Max(0, audioLag.TotalMilliseconds) * 1000 * Math.Max(Speed, 0.01));
        return current.TotalMicroseconds - lagMicroseconds >= lastNote.TotalMicroseconds;
    }

    private long LastHeardNoteOnTicks()
    {
        var configTracks = MidiFileConfig?.Tracks;
        long last = -1;
        if (configTracks != null)
        {
            for (var i = 0; i < LastNoteOnTicksByTrack.Length && i < configTracks.Count; i++)
            {
                var track = configTracks[i];
                if (track.Enabled &&
                    MidiFileConfig.GetFirstCidInParty(track, _config.EnsembleMemberConfigs) != 0)
                {
                    last = Math.Max(last, LastNoteOnTicksByTrack[i]);
                }
            }
        }

        return last >= 0 ? last : LastNoteOnTicksByTrack.Max();
    }
    public double Speed
    {
        get => _playback?.Speed ?? 1;
        set { if (_playback != null) _playback.Speed = value; }
    }
    public TempoMap TempoMap { get => _playback?.TempoMap; }
    public void Start() => _playback?.Start();
    public void Stop() => _playback?.Stop();
    public void MoveToStart() => _playback?.MoveToStart();
    public void MoveToTime(ITimeSpan time) => _playback?.MoveToTime(time);
    public T GetCurrentTime<T>() where T : ITimeSpan, new()
    {
        return _playback != null
            ? _playback.GetCurrentTime<T>()
            : new T();
    }
    public ITimeSpan GetCurrentTime(TimeSpanType timeType)
    {
        return _playback != null
            ? _playback.GetCurrentTime(timeType)
            : null;
    }
    public TimeSpan GetCurrentTimeSpan()
    {
        return GetCurrentTime<MetricTimeSpan>()?.GetTimeSpan() ?? TimeSpan.Zero;
    }
    public T GetDuration<T>() where T : ITimeSpan => _playback != null ? _playback.GetDuration<T>() : default;
    public ITimeSpan PlaybackStart { get => _playback?.PlaybackStart; set { if (_playback != null) _playback.PlaybackStart = value; } }
    // public ITimeSpan PlaybackEnd { get => _playback?.PlaybackEnd; set { if (_playback != null) _playback.PlaybackEnd = value; } }
    // public event EventHandler Started { add { if (_playback != null) _playback.Started += value; } remove { if (_playback != null) _playback.Started -= value; } }
    // public event EventHandler Stopped { add { if (_playback != null) _playback.Stopped += value; } remove { if (_playback != null) _playback.Stopped -= value; } }
    public event EventHandler Finished { add { if (_playback != null) _playback.Finished += value; } remove { if (_playback != null) _playback.Finished -= value; } }
    // public event EventHandler RepeatStarted { add { if (_playback != null) _playback.RepeatStarted += value; } remove { if (_playback != null) _playback.RepeatStarted -= value; } }
    // public event EventHandler<NotesEventArgs> NotesPlaybackStarted { add { if (_playback != null) _playback.NotesPlaybackStarted += value; } remove { if (_playback != null) _playback.NotesPlaybackStarted -= value; } }
    // public event EventHandler<NotesEventArgs> NotesPlaybackFinished { add { if (_playback != null) _playback.NotesPlaybackFinished += value; } remove { if (_playback != null) _playback.NotesPlaybackFinished -= value; } }
    // public event EventHandler<MidiEventPlayedEventArgs> EventPlayed { add { if (_playback != null) _playback.EventPlayed += value; } remove { if (_playback != null) _playback.EventPlayed -= value; } }

    private static bool IsMidiTracksEqualJsonConfigFileTracks(MidiFileConfig midiFileConfig, TrackInfo[] trackInfos)
    {
        if (midiFileConfig == null)
            return false;

        // check track count
        if (midiFileConfig.Tracks.Count != trackInfos.Length)
        {
            var message = $"""
            The number of tracks in the JSON file doesn't match the MIDI file
                JSON: {midiFileConfig.Tracks.Count}
                MIDI: {trackInfos.Length}
            """;

            DalamudApi.ChatGui.PrintError(message, "MidiBard JSON Reset", Style.Colors.SeYellow);

            return false;
        }

        // check track name
        for (int i = 0; i < trackInfos.Length; i++)
        {
            DbTrack dbTrack = midiFileConfig.Tracks[i];
            TrackInfo info = trackInfos[i];

            bool isSameTrackName = string.Equals(dbTrack.Name, info.TrackName, StringComparison.OrdinalIgnoreCase);
            bool isSameTrackIndex = dbTrack.Index == info.Index;

            if (!isSameTrackName || !isSameTrackIndex)
            {
                var message = $"""
                Track {i + 1} name mismatch:
                  JSON: {dbTrack.Name}
                  MIDI: {info.TrackName}
                """;

                DalamudApi.ChatGui.PrintError(message, "MidiBard JSON Reset", Style.Colors.SeYellow);
                return false;
            }
        }

        return true;
    }

    private MidiFileConfig ResolveMidiConfig(string filePath, TrackInfo[] trackInfos)
    {
        MidiFileConfig? fileConfig = null;
        if (!_config.IgnoreJsonConfigFile)
        {
            fileConfig = _midiFileConfigs.Value.GetMidiConfigFromFile(filePath);
            if (fileConfig?.InstrumentCompensation != null)
                _timing.SetPerSongCompensation(fileConfig.InstrumentCompensation);
            else
                _timing.ClearPerSongCompensation();
        }
        else
        {
            _timing.ClearPerSongCompensation();
        }

        // Not in party: solo play, no ensemble config needed
        if (!DalamudApi.PartyList.IsInParty())
        {
            DalamudApi.PluginLog.Debug($"[LoadPlayback] not in party, skipping ensemble config");
            return null;
        }

        var midiConfigFromTrack = _midiFileConfigs.Value.GetMidiConfigFromTrack(trackInfos);

        // JSON file config (not affected by IgnoreDefaultPerformer)
        if (fileConfig != null)
        {
            var isMidiTracksEqualJsonConfigFileTracks = _config.IgnoreJsonConfigFileCheck ? true : IsMidiTracksEqualJsonConfigFileTracks(fileConfig, trackInfos);
            if (isMidiTracksEqualJsonConfigFileTracks)
            {
                DalamudApi.PluginLog.Debug($"[LoadPlayback] using json midi file config");
                return LoadMidiConfigFromJson(fileConfig);
            }
        }

        // Track assignment rules (not affected by IgnoreDefaultPerformer)
        if (_config.TrackAssignment.Enabled)
        {
            DalamudApi.PluginLog.Debug($"[LoadPlayback] using track assignment rules");
            return LoadMidiConfigFromTrackAssignmentRules(midiConfigFromTrack);
        }

        // PMD
        if (_config.playOnMultipleDevices)
        {
            if (_config.usingFileSharingServices && !_config.IgnoreDefaultPerformer)
            {
                DalamudApi.PluginLog.Debug($"[LoadPlayback] using shared default performer");
                return LoadMidiConfigFromDefaultPerformer(midiConfigFromTrack);
            }

            DalamudApi.PluginLog.Debug($"[LoadPlayback] PMD using config TrackStatus");
            return LoadMidiConfigFromTrackStatus(midiConfigFromTrack);
        }

        // Default performer (skipped when IgnoreDefaultPerformer)
        if (!_config.IgnoreDefaultPerformer)
        {
            var defaultPerformerTrackMapping = _midiFileConfigs.Value.defaultPerformer?.TrackMappingDict ?? new();
            if (defaultPerformerTrackMapping.Count > 0)
            {
                DalamudApi.PluginLog.Debug($"[LoadPlayback] using default performer");
                return LoadMidiConfigFromDefaultPerformer(midiConfigFromTrack);
            }
        }

        // Fallback: use _config.TrackStatus
        DalamudApi.PluginLog.Debug($"[LoadPlayback] using config TrackStatus");
        return LoadMidiConfigFromTrackStatus(midiConfigFromTrack);
    }

    private MidiFileConfig LoadMidiConfigFromJson(MidiFileConfig midiFileConfig)
    {
        _midiFileConfigs.Value.TrackAssignSource = TrackAssignSource.JsonFile;
        for (int i = 0; i < midiFileConfig.Tracks.Count; i++)
        {
            var cid = MidiFileConfig.GetFirstCidInParty(
                midiFileConfig.Tracks[i],
                _config.EnsembleMemberConfigs);

            if (cid is ulong value)
            {
                Cids[i] = value;
            }
            else
            {
                Cids[i] = 0;
            }
        }

        return midiFileConfig;
    }

    private MidiFileConfig LoadMidiConfigFromTrackStatus(MidiFileConfig midiConfigFromTrack)
    {
        _midiFileConfigs.Value.TrackAssignSource = TrackAssignSource.TrackStatus;
        Cids = new ulong[100];

        var bardCid = DalamudApi.PlayerState.ContentId;
        for (int i = 0; i < midiConfigFromTrack.Tracks.Count; i++)
        {
            if (_config.TrackStatus[i].Enabled)
            {
                midiConfigFromTrack.Tracks[i].Enabled = true;
                midiConfigFromTrack.Tracks[i].AssignedCids.Add(bardCid);
                Cids[i] = bardCid;
            }
        }

        return midiConfigFromTrack;
    }

    private MidiFileConfig LoadMidiConfigFromDefaultPerformer(MidiFileConfig midiConfigFromTrack)
    {
        // PMD
        if (_config.usingFileSharingServices)
            _midiFileConfigs.Value.LoadDefaultPerformer();

        return _midiFileConfigs.Value.LoadDefaultPerformer(midiConfigFromTrack, ref Cids);
    }

    private MidiFileConfig LoadMidiConfigFromTrackAssignmentRules(MidiFileConfig midiConfigFromTrack)
    {
        return _midiFileConfigs.Value.BuildMidiConfigFromRules(midiConfigFromTrack, ref Cids);
    }

    private void PreparePlaybackData(MidiFile file, out TempoMap tempoMap, out TrackChunk[] trackChunks, out TrackInfo[] trackInfos, out TimedEventWithMetadata[] timedEventWithMetadata)
    {
        if (_config.AntiStackType != AntiStackType.Off)
            file = MidiPreprocessor.RemoveStackedNotes(file, _config.AntiStackType);
        if (_config.AlignMidi)
            file = MidiPreprocessor.RealignMidiFile(file, _config.AlignMidiStartOffset);

        tempoMap = TryGetTempoMap(file);
        var map = tempoMap;
        trackChunks = MidiPreprocessor.ProcessTracks(GetNoteTracks(file).ToArray(), map);
        trackInfos = trackChunks.Select((chunk, index) => GetTrackInfos(chunk, index, map)).ToArray();
        timedEventWithMetadata = GetTimedEventWithMetadata(trackChunks).ToArray();
    }

    public float GetPlaybackProgress()
    {
        var currentTime = GetCurrentTime<MetricTimeSpan>();
        var duration = GetDuration<MetricTimeSpan>();
        float progress = currentTime.SafeDivideMetricTimeSpan(duration);
        return progress;
    }

    private TempoMap TryGetTempoMap(MidiFile midiFile)
    {
        try
        {
            return midiFile.GetTempoMap();
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e, "[LoadPlayback] error when getting file TempoMap, using default TempoMap instead.");
            return TempoMap.Default;
        }
    }

    private IEnumerable<TrackChunk> GetNoteTracks(MidiFile midifile)
    {
        try
        {
            return midifile.GetTrackChunks().Where(i => i.Events.Any(j => j is NoteOnEvent));
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e, $"[LoadPlayback] error when parsing tracks, falling back to generated NoteEvent playback.");
            try
            {
                DalamudApi.PluginLog.Debug($"[LoadPlayback] file.Chunks.Count {midifile.Chunks.Count}");
                var trackChunks = midifile.GetTrackChunks().ToArray();
                DalamudApi.PluginLog.Debug($"[LoadPlayback] file.GetTrackChunks.Count {trackChunks.Length}");
                DalamudApi.PluginLog.Debug($"[LoadPlayback] file.GetTrackChunks.First {trackChunks.First()}");
                DalamudApi.PluginLog.Debug($"[LoadPlayback] file.GetTrackChunks.Events.Count {trackChunks.First().Events.Count}");
                DalamudApi.PluginLog.Debug($"[LoadPlayback] file.GetTrackChunks.Events.OfType<NoteEvent>.Count {trackChunks.First().Events.OfType<NoteEvent>().Count()}");

                return trackChunks.Where(i => i.Events.Any(j => j is NoteOnEvent))
                    .Select((i) =>
                    {
                        var noteEvents = i.Events.Where(midiEvent => midiEvent is NoteEvent or ProgramChangeEvent or TextEvent);
                        return new TrackChunk(noteEvents);
                    });
            }
            catch (Exception exception2)
            {
                DalamudApi.PluginLog.Error(exception2, "[LoadPlayback] still errors? check your file");
                throw;
            }
        }
    }

    private TrackInfo GetTrackInfos(TrackChunk i, int index, TempoMap tempoMap)
    {
        var notes = i.GetNotes();
        var eventsCollection = i.Events;
        var TrackNameEventsText = eventsCollection.OfType<SequenceTrackNameEvent>().Select(j => j.Text.Replace("\0", string.Empty).Trim()).Distinct().ToArray();
        var TrackName = TrackNameEventsText.FirstOrDefault() ?? "Untitled";
        var IsProgramControlled = Regex.IsMatch(TrackName, @"^Program:.+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        var timedNoteOffEvent = notes.LastOrDefault()?.GetTimedNoteOffEvent();

        var trackInfo = new TrackInfo
        {
            //TextEventsText = eventsCollection.OfType<TextEvent>().Select(j => j.Text.Replace("\0", string.Empty).Trim()).Distinct().ToArray(),
            ProgramChangeEventsText = eventsCollection.OfType<ProgramChangeEvent>().Select(j => $"channel {j.Channel}, {j.GetGMProgramName()}").Distinct().ToArray(),
            TrackNameEventsText = TrackNameEventsText,
            HighestNote = notes.MaxElement(j => (int)j.NoteNumber),
            LowestNote = notes.MinElement(j => (int)j.NoteNumber),
            NoteCount = notes.Count,
            DurationMetric = timedNoteOffEvent?.TimeAs<MetricTimeSpan>(tempoMap) ?? new MetricTimeSpan(),
            DurationMidi = timedNoteOffEvent?.Time ?? 0,
            TrackName = TrackName,
            IsProgramControlled = IsProgramControlled,
            Index = index,
            IsProgramElectricGuitar = TrackInfo.IsProgramElectricGuitarTrackName(TrackName),
            //Channels = i.Events.OfType<ProgramChangeEvent>().Select(j => j.Channel).Distinct().Union(notes.Select(note => note.Channel).Distinct()).ToArray()
        };

        return trackInfo;
    }

    // private readonly Dictionary<long, Dictionary<SevenBitNumber, int>> timeEventsDictionary =
    //     new Dictionary<long, Dictionary<SevenBitNumber, int>>();

    // internal static List<Dictionary<long, Dictionary<int, int>>> TrimDict;

    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.AggressiveInlining)]
    private IEnumerable<TimedEventWithMetadata> GetTimedEventWithMetadata(IEnumerable<TrackChunk> tracks)
    {
        var timedEvents = tracks
            .SelectMany((track, index) => track.GetTimedEvents()
                    .Where(i => i.Event.EventType is not MidiEventType.ControlChange and not MidiEventType.UnknownMeta)
                    .Select(timedEvent => new TimedEventWithMetadata(timedEvent.Event, timedEvent.Time, GetMetadataForEvent(timedEvent.Event, timedEvent.Time, index))))
            .OrderBy(e => e.Time)
            .ThenBy(i => ((BardPlayDevice.MidiPlaybackMetaData)i.Metadata).EventValue);
        return timedEvents;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.AggressiveInlining)]
    BardPlayDevice.MidiPlaybackMetaData GetMetadataForEvent(MidiEvent midiEvent, long time, int trackIndex)
    {
        var compareValue = midiEvent switch
        {
            // order chords so they always play from low to high
            NoteEvent noteEvent => noteEvent.NoteNumber,
            // order program change events so they always get processed before notes (must be lower than any possible negative transposed note)
            ProgramChangeEvent => -10000,
            // keep other unimportant events order
            _ => -9999
        };
        return new BardPlayDevice.MidiPlaybackMetaData(_device.Value, trackIndex, time, compareValue);
    }

    public uint GetInstrumentId()
    {
        // find instrument from config file
        uint? configInstrumentId = MidiFileConfig?.Tracks?
            .FirstOrDefault(track => track.Enabled && MidiFileConfig.IsCidOnTrack(DalamudApi.PlayerState.ContentId, track, _config.EnsembleMemberConfigs))
            ?.Instrument;

        // find instrument from first enabled track
        uint? trackInstrumentId = TrackInfos?
            .FirstOrDefault(i => i.IsEnabled(_config.TrackStatus))
            ?.InstrumentIdFromTrackName((ushort)_config.DefaultInstrumentId, _config.ForceDefaultInstrument);

        uint defaultInstrumentId = 0;
        return (configInstrumentId ?? trackInstrumentId) ?? defaultInstrumentId;
    }

    internal void ApplyTransposeToTracks()
    {
        foreach (var trackInfo in TrackInfos)
        {
            var transposePerTrack = trackInfo.TransposeFromTrackName;
            if (transposePerTrack != 0)
            {
                DalamudApi.PluginLog.Information($"applying transpose {transposePerTrack:+#;-#;0} for track [{trackInfo.Index + 1}] {trackInfo.TrackName}");
            }

            _config.TrackStatus[trackInfo.Index].Transpose = transposePerTrack;
        }

        _config.TransposeGlobal = 0;
    }

    internal void UpdateGuitarToneByConfig()
    {
        foreach (var (trackInfo, index) in TrackInfos.Select((info, i) => (info, i)))
        {
            var trackInstrumentId = trackInfo.InstrumentIdFromTrackName((ushort)_config.DefaultInstrumentId, _config.ForceDefaultInstrument);
            if (trackInstrumentId is uint instrumentId && InstrumentHelper.Instruments[instrumentId].IsGuitar)
            {
                _config.TrackStatus[index].Tone = InstrumentHelper.Instruments[instrumentId].GuitarTone;
            }
        }
    }

    internal void SyncTrackStatusWithMidiFileConfig()
    {
        if (MidiFileConfig == null)
            return;

        var tracks = MidiFileConfig.Tracks;
        _config.ResetTrackStatus();
        DalamudApi.PluginLog.Debug($"[LoadPlayback] SyncTrackStatusWithMidiFileConfig");
        for (var trackIndex = 0; trackIndex < MidiFileConfig.Tracks.Count; trackIndex++)
        {
            try
            {
                var isBardAssignedToTrack = MidiFileConfig.GetFirstCidInParty(tracks[trackIndex], _config.EnsembleMemberConfigs) == DalamudApi.PlayerState.ContentId;
                _config.TrackStatus[trackIndex].Enabled = tracks[trackIndex].Enabled && isBardAssignedToTrack;
                _config.TrackStatus[trackIndex].Transpose = tracks[trackIndex].Transpose;
                _config.TrackStatus[trackIndex].Tone = InstrumentHelper.GetGuitarTone(tracks[trackIndex].Instrument);
                _config.SoloedTrack = null;
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Error(e, $"error when updating track {trackIndex}");
            }
        }
    }
}

