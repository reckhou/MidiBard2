using System;
using System.Linq;

using Dalamud.Bindings.ImGui;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control;
using MidiBard.Resources;
using MidiBard.Structs;
using MidiBard.Util;


namespace MidiBard;

internal partial class MainWindow
{
    private void SliderProgressBar()
    {
        var playback = _session.Current;

        InstrumentPickerSolo();
        ImGui.SameLine();

        if (!playback.IsLoaded)
        {
            ImUi.SeekBar("SliderProgressBar", TimeSpan.Zero, TimeSpan.Zero, out _, Language.setting_perf_progress_tooltip);
            ImUi.TimeLabels(TimeSpan.Zero, TimeSpan.Zero);
            return;
        }

        TimeSpan currentTime = playback.GetCurrentTime<MetricTimeSpan>();
        TimeSpan duration = playback.GetDuration<MetricTimeSpan>();

        if (ImUi.SeekBar("SliderProgressBar", currentTime, duration, out var seekTo, Language.setting_perf_progress_tooltip))
        {
            _session.SeekTo(new MetricTimeSpan(seekTo));
            IpcProvider.SetPlaybackTime(seekTo);
        }

        DrawTimeLabels(currentTime, duration);
    }

    /// <summary>Elapsed / total times with the ensemble timer or the current instrument in the middle.</summary>
    private void DrawTimeLabels(TimeSpan current, TimeSpan total)
    {
        if (AgentPerformanceMetronome.IsEnsembleModeRunning)
        {
            var ensembleText = $"{Language.main_status_ensemble_running} {_timing.Elapsed:mm\\:ss\\:ff}";
            ImUi.TimeLabels(current, total, ensembleText, Config.themeColor);
        }
        else
        {
            ImUi.TimeLabels(current, total, GetInstrumentLabel());
        }
    }

    private string? GetInstrumentLabel()
    {
        var isAuto = PerformanceState.PlayingGuitar && Config.GuitarToneMode != GuitarToneMode.OverrideByTrack;
        var instrumentId = isAuto
            ? GuitarInstruments.FromTone(AgentPerformanceMode.CurrentGroupTone)
            : PerformanceState.CurrentInstrument;

        if (instrumentId == 0)
            return null;

        // guitar names without the colon ("Electric Guitar Clean"), like the default track names
        var instrumentName = InstrumentHelper.GetDisplayName(instrumentId);
        return isAuto
            ? instrumentName.Split(':', '：')[0].Trim() + " (Auto)"
            : InstrumentHelper.ToTrackName(instrumentName);
    }
}
