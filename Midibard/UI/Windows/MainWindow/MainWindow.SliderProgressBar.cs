using System;
using System.Linq;

using Dalamud.Bindings.ImGui;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control;
using MidiBard.Structs;
using MidiBard.Resources;
using MidiBard.Util;


namespace MidiBard;

public partial class MainWindow
{
    private void SliderProgressBar()
    {
        var playback = Plugin.CurrentBardPlayback;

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
            Plugin.MidiPlayerControl.SetTime(new MetricTimeSpan(seekTo));
            Plugin.IpcProvider.SetPlaybackTime(seekTo);
        }

        DrawTimeLabels(currentTime, duration);
    }

    /// <summary>Elapsed / total times with the ensemble timer or the current instrument in the middle.</summary>
    private void DrawTimeLabels(TimeSpan current, TimeSpan total)
    {
        if (AgentPerformanceMetronome.IsEnsembleModeRunning)
        {
            var ensembleText = $"{Language.main_status_ensemble_running} {Plugin.EnsembleManager.EnsembleTimer.Elapsed:mm\\:ss\\:ff}";
            ImUi.TimeLabels(current, total, ensembleText, Plugin.Config.themeColor);
        }
        else
        {
            ImUi.TimeLabels(current, total, GetInstrumentLabel());
        }
    }

    private string? GetInstrumentLabel()
    {
        var isAuto = PerformanceState.PlayingGuitar && Plugin.Config.GuitarToneMode != GuitarToneMode.OverrideByTrack;
        var instrumentId = isAuto
            ? (uint)(InstrumentHelper.GuitarGroup[0] + AgentPerformanceMode.CurrentGroupTone)
            : PerformanceState.CurrentInstrument;

        if (instrumentId == 0)
            return null;

        var instrumentName = InstrumentHelper.GetDisplayName(instrumentId);
        return isAuto ? instrumentName.Split(':', '：').First() + ": Auto" : instrumentName;
    }
}
