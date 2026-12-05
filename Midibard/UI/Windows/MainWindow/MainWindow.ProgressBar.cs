using System;

using Melanchall.DryWetMidi.Interaction;

namespace MidiBard;

internal partial class MainWindow
{
    private const float ProgressBarHeight = 3f;

    private void ProgressBar()
    {
        var playback = _session.Current;
        var fill = _waits.SongGap.IsWaiting ? Style.Colors.White : Config.themeColor;

        if (!playback.IsLoaded)
        {
            ImUi.ProgressBarThin(0, fill, Config.themeColorDark, ProgressBarHeight);
            ImUi.TimeLabels(TimeSpan.Zero, TimeSpan.Zero);
            return;
        }

        ImUi.ProgressBarThin(playback.GetPlaybackProgress(), fill, Config.themeColorDark, ProgressBarHeight);
        DrawTimeLabels(playback.GetCurrentTime<MetricTimeSpan>(), playback.GetDuration<MetricTimeSpan>());
    }
}
