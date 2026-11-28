using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.MidiControl.PlaybackInstance;
using MidiBard.Extensions.General;

namespace MidiBard.Control.MidiControl;

internal class MidiPlayerControl
{
    private Plugin Plugin { get; }
    private readonly PlaylistShuffleSession _shuffleSession = new();
    public int playDeltaTime = 0;
    public MidiPlayerStatus _status = MidiPlayerStatus.Stopped;
    private CancellationTokenSource _postSongCts;

    public MidiPlayerControl(Plugin plugin)
    {
        Plugin = plugin;
    }

    public void Play()
    {
        if (!Plugin.CurrentBardPlayback.IsLoaded)
        {
            if (!Plugin.PlaylistManager.CurrentPlaylist?.Songs?.Any() ?? false)
            {
                DalamudApi.PluginLog.Information("empty playlist");
                return;
            }

            if (Plugin.PlaylistManager.CurrentSongIndex < 0)
            {
                var firstIndex = (PlayMode)Plugin.Config.PlayMode == PlayMode.Random
                    ? GetSongIndex(-1, true)
                    : 0;
                Plugin.PlaylistManager.LoadPlayback(firstIndex, true);
            }
            else
            {
                Plugin.PlaylistManager.LoadPlayback(null, true);
            }
        }
        else
        {
            try
            {
                if (Plugin.CurrentBardPlayback.GetCurrentTime<MidiTimeSpan>() == Plugin.CurrentBardPlayback.GetDuration<MidiTimeSpan>())
                {
                    Plugin.CurrentBardPlayback.MoveToTime(new MidiTimeSpan(0));
                }

                DoPlay();
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Error(e, "error when try to start playing, maybe the playback has been disposed?");
            }
        }
    }

    public void DoPlay(bool isEnsemble = false)
    {
        if (!Plugin.CurrentBardPlayback.IsLoaded) return;

        _postSongCts?.Cancel();
        _postSongCts?.Dispose();
        _postSongCts = new CancellationTokenSource();
        var token = _postSongCts.Token;

        var songIndex = Plugin.PlaylistManager.CurrentSongIndex;

        // Single send point for PostSong notifications across all play modes and ensemble paths.
        // SendSongToChat guards against resume-after-pause via the _status != Paused check inside it.
        if (Plugin.Config.PostSong.Enabled)
        {
            float delayInSeconds = Plugin.Config.PostSong.DelayBeforeSend;
            if (delayInSeconds > 0)
            {
                Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(delayInSeconds), token);
                        if (!token.IsCancellationRequested && _status == MidiPlayerStatus.Playing && Plugin.CurrentBardPlayback.IsRunning)
                        {
                            Plugin.PlaylistManager.SendSongToChat(songIndex);
                        }
                    }
                    catch (TaskCanceledException) { }
                }, token);
            }
            else
            {
                Plugin.PlaylistManager.SendSongToChat(songIndex);
            }
        }

        playDeltaTime = 0;
        Plugin.CurrentBardPlayback.Start();
        _status = MidiPlayerStatus.Playing;
        Plugin.RemotePlaybackLifecycle.OnPlaybackStarted();

        if (isEnsemble)
        {
            Plugin.LyricsPlayer.EnsembleStart();
        }

        Plugin.LyricsPlayer.Play();
    }

    public void Pause()
    {
        _postSongCts?.Cancel();
        Plugin.CurrentBardPlayback.Stop();
        _status = MidiPlayerStatus.Paused;
        Plugin.RemotePlaybackLifecycle.OnPlaybackPaused();
    }

    public void PlayPause()
    {
        if (Plugin.FilePlayback.IsWaiting)
        {
            Plugin.FilePlayback.SkipWaiting();
        }
        else
        {
            if (Plugin.CurrentBardPlayback.IsRunning)
            {
                Pause();
                var TimeSpan = Plugin.CurrentBardPlayback.GetCurrentTime<MetricTimeSpan>();
                DalamudApi.PluginLog.Information($"Timespan: [{TimeSpan.Minutes}:{TimeSpan.Seconds}:{TimeSpan.Milliseconds}]");
            }
            else
            {
                Play();
            }
        }
    }

    public void Stop()
    {
        _postSongCts?.Cancel();
        Plugin.RemotePlaybackLifecycle.OnPlaybackStopped();
        // Set song as played if stoped
        Plugin.PlaylistManager.SetCurrentSongAsPlayed();
        Plugin.CurrentBardPlayback.Dispose();
        // TODO: reset state?
        Plugin.CurrentBardPlayback = new BardPlayback(Plugin);
        Plugin.LyricsPlayer.Stop();
        _status = MidiPlayerStatus.Stopped;
    }

    public void Next(bool startPlaying = false) => _ = NextAsync(startPlaying);

    /// <summary>Same as <see cref="Next"/>, completing once the next song has loaded.</summary>
    public Task<bool> NextAsync(bool startPlaying = false)
    {
        _postSongCts?.Cancel();
        Plugin.RemotePlaybackLifecycle.OnPlaybackStopped();
        Plugin.LyricsPlayer.Stop();
        _status = MidiPlayerStatus.Stopped;
        // Pending song requests play before the play-mode order; once they are done the
        // playlist resumes from where it was before the first request.
        var songIndex = Plugin.SongRequests.TryTakeNextRequestIndex()
            ?? GetSongIndex(
                Plugin.SongRequests.NavigationBaseIndex(Plugin.PlaylistManager.CurrentSongIndex),
                true);
        return Plugin.PlaylistManager.LoadPlayback(songIndex, Plugin.CurrentBardPlayback.IsRunning || startPlaying);
    }

    /// <summary>
    /// Loads the next pending song request, if any, and completes once it has loaded.
    /// Returns false when none is pending, so the caller can fall back to its play-mode behaviour.
    /// </summary>
    public async Task<bool> TryPlayNextRequestAsync(bool startPlaying)
    {
        if (Plugin.SongRequests.TryTakeNextRequestIndex() is not int songIndex)
            return false;

        _postSongCts?.Cancel();
        Plugin.RemotePlaybackLifecycle.OnPlaybackStopped();
        Plugin.LyricsPlayer.Stop();
        _status = MidiPlayerStatus.Stopped;
        await Plugin.PlaylistManager.LoadPlayback(songIndex, startPlaying);
        return true;
    }

    public void Prev()
    {
        _postSongCts?.Cancel();
        Plugin.RemotePlaybackLifecycle.OnPlaybackStopped();
        Plugin.LyricsPlayer.Stop();
        _status = MidiPlayerStatus.Stopped;
        var songIndex = GetSongIndex(Plugin.PlaylistManager.CurrentSongIndex, false);
        Plugin.PlaylistManager.LoadPlayback(songIndex, Plugin.CurrentBardPlayback.IsRunning);

    }

    internal void OnPlayModeChanged(PlayMode previous, PlayMode current)
    {
        _shuffleSession.OnPlayModeChanged(previous, current);
    }

    public int GetSongIndex(int songIndex, bool next)
    {
        var playMode = (PlayMode)Plugin.Config.PlayMode;
        var playlist = Plugin.PlaylistManager.CurrentPlaylist;

        if (playMode == PlayMode.Random)
        {
            return next
                ? _shuffleSession.NextIndex(playlist, songIndex)
                : _shuffleSession.PreviousIndex(playlist, songIndex);
        }

        _shuffleSession.Reset();

        switch (playMode)
        {
            case PlayMode.Single:
            case PlayMode.SingleRepeat:
            case PlayMode.ListOrdered:
            case PlayMode.ListRepeat:
                songIndex += next ? 1 : -1;
                break;
        }

        if (playMode == PlayMode.ListRepeat)
        {
            songIndex = songIndex.Cycle(
                0,
                (playlist?.Songs?.Count ?? 0) - 1);
        }

        return songIndex;
    }

    public void SetTime(ITimeSpan time)
    {
        var bardPlayback = Plugin.CurrentBardPlayback;
        if (bardPlayback is null) return;

        try
        {
            if (bardPlayback.IsRunning)
            {
                bardPlayback.MoveToTime(time);
            }
            else
            {
                bardPlayback.MoveToTime(time);
                bardPlayback.PlaybackStart = time;
            }
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e.ToString(), "error when try setting current playback time");
        }
    }

    public void MoveTime(double timeInSeconds)
    {
        try
        {
            var metricTimeSpan = Plugin.CurrentBardPlayback.GetCurrentTime<MetricTimeSpan>();
            var dura = Plugin.CurrentBardPlayback.GetDuration<MetricTimeSpan>();
            var totalMicroseconds = metricTimeSpan.TotalMicroseconds + (long)(timeInSeconds * 1_000_000);
            if (totalMicroseconds < 0) totalMicroseconds = 0;
            if (totalMicroseconds > dura.TotalMicroseconds) totalMicroseconds = dura.TotalMicroseconds;
            Plugin.CurrentBardPlayback.MoveToTime(new MetricTimeSpan(totalMicroseconds));
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e.ToString(), "error when try moving current playback time");
        }
    }

    public bool ChangeDeltaTime(int delta)
    {
        if (!Plugin.CurrentBardPlayback.IsLoaded || !Plugin.CurrentBardPlayback.IsRunning)
        {
            playDeltaTime = 0;
            return false;
        }

        var currentTime = Plugin.CurrentBardPlayback.GetCurrentTime<MetricTimeSpan>();
        long msTime = currentTime.TotalMicroseconds;
        //DalamudApi.PluginLog.Debug("curTime:" + msTime);
        if (msTime + delta * 1000 < 0)
        {
            return false;
        }
        msTime += delta * 1000;
        MetricTimeSpan newTime = new MetricTimeSpan(msTime);
        //DalamudApi.PluginLog.Debug("newTime:" + newTime.TotalMicroseconds);
        Plugin.CurrentBardPlayback.MoveToTime(newTime);
        playDeltaTime += delta;

        return true;
    }

    internal void StopLrc()
    {
        Plugin.LyricsPlayer.Stop();
        _status = MidiPlayerStatus.Stopped;
        playDeltaTime = 0;
    }

    public enum MidiPlayerStatus
    {
        Stopped,
        Paused,
        Playing
    }
}

