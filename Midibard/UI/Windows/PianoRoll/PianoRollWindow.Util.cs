using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Extensions.Time;

namespace MidiBard;

internal partial class PianoRollWindow
{
    public void RefreshPlotData()
    {
        var currentFilePath = _session.Current?.FilePath;
        bool fileChanged = currentFilePath != State.LastLoadedFilePath;
        if (fileChanged)
        {
            State.LastLoadedFilePath = currentFilePath;
            State.Tracks = null;
            State.CameraTime = 0;
            _cachedTempoMap = null;  // Invalidate cached tempo map
            _voiceLimitCacheKey = -1;
        }

        // Skip rebuild if tracks are already populated - MIDI data doesn't change mid-song.
        if (State.Tracks != null)
        {
            UpdateVoiceLimitRegions();
            return;
        }

        try
        {
            if (_session.Current?.TrackInfos == null)
            {
                // DalamudApi.PluginLog.Debug("try RefreshPlotData but CurrentTracks is null");
                return;
            }

            var tmap = _session.Current.TempoMap;

            State.Tracks = _session.Current.TrackChunks.Select((trackChunk, index) =>
                {
                    var notes = trackChunk.GetNotes()
                        .Select(j => (j.TimeAs<MetricTimeSpan>(tmap).GetTotalSeconds(),
                            j.EndTimeAs<MetricTimeSpan>(tmap).GetTotalSeconds(), (int)j.NoteNumber))
                        .ToArray();

                    return new TrackDisplayState
                    {
                        TrackInfo = _session.Current.TrackInfos[index],
                        Notes = notes,
                    };
                })
                .ToArray();

            RefreshTrackAutoColors(State.Tracks);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e, "error when refreshing piano roll plot data");
        }

        InitTrackList();
        UpdateVoiceLimitRegions();
    }

    private static void RefreshTrackAutoColors(TrackDisplayState[] tracks)
    {
        int count = tracks.Length;
        for (int i = 0; i < count; i++)
        {
            var t = tracks[i];
            var color = t.Color ?? GetTrackColor(t.TrackInfo.Index, count);
            t.AutoColorU32 = ImGui.ColorConvertFloat4ToU32(color);
        }
    }

    private double GetMaxScrollTime()
    {
        if (_session.IsLoaded == true)
        {
            var duration = _session.Current.GetDuration<MetricTimeSpan>();
            return duration.GetTotalSeconds();
        }

        return 10;
    }

    private void ClampCamera(float height, float noteHeight)
    {
        float visibleNotes = height / State.NoteMinHeight;
        float minTop = visibleNotes;
        float maxTop = 127;
        State.CameraTopNote = Math.Clamp(State.CameraTopNote, minTop, maxTop);
    }

    private void CenterViewOnNote(int note, float viewportHeight)
    {
        float visibleNotes = viewportHeight / State.NoteMinHeight;
        State.CameraTopNote = note + (visibleNotes / 2f);
        ClampCamera(viewportHeight, State.NoteMinHeight);
    }

    private void CenterViewOnTime(double time, float viewportWidth)
    {
        float visibleTime = viewportWidth / State.TimePixelsPerSecond;
        State.CameraTime = time - (visibleTime * 0.3);

        if (State.CameraTime < 0)
            State.CameraTime = 0;

        var maxTime = GetMaxScrollTime();
        if (State.CameraTime > maxTime)
            State.CameraTime = maxTime;
    }

    private void FollowPlaybackCursor(float width, float pixelsPerSecond, double timelinePos)
    {
        if (State.AutoFollowPlayback)
        {
            double visibleTime = width / pixelsPerSecond;
            State.CameraTime = timelinePos - visibleTime * 0.3;

            if (State.CameraTime < 0)
                State.CameraTime = 0;

            var midiMaxTime = GetMaxScrollTime();
            if (State.CameraTime > midiMaxTime)
                State.CameraTime = midiMaxTime;
        }
    }

    private void InitTrackList()
    {
        if (State.Tracks == null) return;

        try
        {
            var cfgTracks = _session.Current?.MidiFileConfig?.Tracks;
            if (cfgTracks != null && cfgTracks.Count > 0)
            {
                // Start with all hidden; enable only tracks that have an active assignment.
                foreach (var t in State.Tracks) t.Visible = false;
                foreach (var cfgTrack in cfgTracks)
                {
                    if (cfgTrack == null) continue;
                    var track = State.Tracks.FirstOrDefault(t => t.TrackInfo.Index == cfgTrack.Index);
                    if (track != null)
                        track.Visible = cfgTrack.Enabled && cfgTrack.AssignedCids.Count >= 1;
                }
            }
            else
            {
                foreach (var t in State.Tracks) t.Visible = true;
            }
        }
        catch
        {
            foreach (var t in State.Tracks) t.Visible = true;
        }
    }

    private void UpdateVoiceLimitRegions()
    {
        // Skip expensive O(N log N) recomputation when nothing affecting voice regions has changed
        var key = ComputeVoiceLimitCacheKey();
        if (key == _voiceLimitCacheKey) return;
        _voiceLimitCacheKey = key;
        State.VoiceLimitRegions = ComputeSimultaneousNoteRegions(State.MaxVoiceLimit, State.GroupVoiceLimitRegions);
    }

    private int ComputeVoiceLimitCacheKey()
    {
        var h = new HashCode();
        h.Add(State.MaxVoiceLimit);
        h.Add(State.GroupVoiceLimitRegions);
        if (State.Tracks != null)
        {
            foreach (var track in State.Tracks)
            {
                h.Add(track.Visible);
                h.Add(track.TrackInfo.Index);
            }
        }
        return h.ToHashCode();
    }

    private List<(double start, double end, int noteCount)> ComputeSimultaneousNoteRegions(int maxSimultaneousNotes, bool groupRegions = false)
    {
        if (State.Tracks is not { Length: > 0 } || !_session.IsLoaded)
            return new List<(double start, double end, int noteCount)>();
        return ComputeVoiceLimitRegions(State.Tracks, maxSimultaneousNotes, groupRegions);
    }

    internal static List<(double start, double end, int noteCount)> ComputeVoiceLimitRegions(
        TrackDisplayState[] tracks, int maxSimultaneousNotes, bool groupRegions = false)
    {
        var result = new List<(double start, double end, int noteCount)>();

        var events = new List<(double time, int delta)>();

        foreach (var track in tracks)
        {
            if (!track.Visible) continue;
            foreach (var note in track.Notes)
            {
                events.Add((note.Item1, +1));
                events.Add((note.Item2, -1));
            }
        }

        if (events.Count == 0)
            return result;

        events = events
            .OrderBy(e => e.time)
            .ThenBy(e => e.delta)
            .ToList();

        int activeNotes = 0;
        double? regionStart = null;
        int maxNoteCountInRegion = 0;

        foreach (var ev in events)
        {
            int previous = activeNotes;
            activeNotes += ev.delta;

            if (previous < maxSimultaneousNotes && activeNotes >= maxSimultaneousNotes)
            {
                regionStart = ev.time;
                maxNoteCountInRegion = activeNotes;
            }

            if (regionStart.HasValue && activeNotes > maxNoteCountInRegion)
            {
                maxNoteCountInRegion = activeNotes;
            }

            if (previous >= maxSimultaneousNotes && activeNotes < maxSimultaneousNotes && regionStart.HasValue)
            {
                result.Add((regionStart.Value, ev.time, maxNoteCountInRegion));
                regionStart = null;
                maxNoteCountInRegion = 0;
            }
        }

        if (regionStart.HasValue)
        {
            result.Add((regionStart.Value, events.Last().time, maxNoteCountInRegion));
        }

        if (groupRegions && result.Count > 0)
        {
            var groupedResult = new List<(double start, double end, int noteCount)>();
            var currentGroup = result[0];

            for (int i = 1; i < result.Count; i++)
            {
                var region = result[i];
                if (region.start - currentGroup.end < 1.0)
                {
                    if (region.noteCount > currentGroup.noteCount)
                    {
                        currentGroup = region;
                    }
                }
                else
                {
                    groupedResult.Add(currentGroup);
                    currentGroup = region;
                }
            }
            groupedResult.Add(currentGroup);
            return groupedResult;
        }

        return result;
    }

    internal void DrawSplitter(string id, ref float leftWidth, float minWidth, float maxWidth)
    {
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(0, 0)))
        {
            ImGui.InvisibleButton(id, ImGuiHelpers.ScaledVector2(5, -1));
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);

            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                leftWidth += ImGui.GetIO().MouseDelta.X;
                leftWidth = MathF.Max(minWidth, MathF.Min(leftWidth, maxWidth));
            }
        }
    }
}
