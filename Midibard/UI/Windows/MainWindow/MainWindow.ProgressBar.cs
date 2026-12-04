using System;

using Melanchall.DryWetMidi.Interaction;

namespace MidiBard;

public partial class MainWindow
{
    private const float ProgressBarHeight = 3f;

    private void ProgressBar()
    {
        var playback = Plugin.CurrentBardPlayback;
        var fill = Plugin.FilePlayback.IsWaiting ? Style.Colors.White : Plugin.Config.themeColor;

        if (!playback.IsLoaded)
        {
            ImUi.ProgressBarThin(0, fill, Plugin.Config.themeColorDark, ProgressBarHeight);
            ImUi.TimeLabels(TimeSpan.Zero, TimeSpan.Zero);
            return;
        }

        ImUi.ProgressBarThin(playback.GetPlaybackProgress(), fill, Plugin.Config.themeColorDark, ProgressBarHeight);
        DrawTimeLabels(playback.GetCurrentTime<MetricTimeSpan>(), playback.GetDuration<MetricTimeSpan>());
    }
}
