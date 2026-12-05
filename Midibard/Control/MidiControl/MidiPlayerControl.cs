using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.SongFlow;

namespace MidiBard.Control.MidiControl;

internal class MidiPlayerControl
{
    private Plugin Plugin { get; }
    private readonly PlaylistShuffleSession _shuffleSession = new();
    private CancellationTokenSource _postSongCts;
    private readonly TransitionWaits _waits;
    private readonly PlaybackSession _session;

    private readonly PlaylistNavigator _navigator;

    internal MidiPlayerControl(Plugin plugin, TransitionWaits waits, PlaybackSession session, PlaylistNavigator navigator)
    {
        Plugin = plugin;
        _navigator = navigator;
        _waits = waits;
        _session = session;
    }

    public void Play()
    {
        if (!_session.IsLoaded)
        {
            if (!_navigator.CurrentPlaylist?.Songs?.Any() ?? false)
            {
                DalamudApi.PluginLog.Information("empty playlist");
                return;
            }

            if (_navigator.CurrentSongIndex < 0)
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
                _session.MoveToStartIfFinished();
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
        if (!_session.IsLoaded) return;

        _postSongCts?.Cancel();
        _postSongCts?.Dispose();
        _postSongCts = new CancellationTokenSource();
        var token = _postSongCts.Token;

        var songIndex = _navigator.CurrentSongIndex;

        // Single send point for PostSong notifications across all play modes and ensemble paths.
        // SendSongToChat guards against resume-after-pause via the session status != Paused check inside it.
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
                        if (!token.IsCancellationRequested && _session.Status == PlaybackStatus.Playing && _session.IsRunning)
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

        _session.Start();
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
        _session.Pause();
        Plugin.RemotePlaybackLifecycle.OnPlaybackPaused();
    }

    public void PlayPause()
    {
        if (_waits.SongGap.IsWaiting)
        {
            _waits.SongGap.Skip();
        }
        else
        {
            if (_session.IsRunning)
            {
                Pause();
                var TimeSpan = _session.Current.GetCurrentTime<MetricTimeSpan>();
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
        _session.Unload();
        Plugin.LyricsPlayer.Stop();
    }

    public void Next(bool startPlaying = false) => _ = NextAsync(startPlaying);

    /// <summary>Same as <see cref="Next"/>, completing once the next song has loaded.</summary>
    public Task<bool> NextAsync(bool startPlaying = false)
    {
        _postSongCts?.Cancel();
        Plugin.RemotePlaybackLifecycle.OnPlaybackStopped();
        Plugin.LyricsPlayer.Stop();
        _session.MarkStopped();
        // Pending song requests play before the play-mode order; once they are done the
        // playlist resumes from where it was before the first request.
        var songIndex = Plugin.SongRequests.TryTakeNextRequestIndex()
            ?? GetSongIndex(
                Plugin.SongRequests.NavigationBaseIndex(_navigator.CurrentSongIndex),
                true);
        return Plugin.PlaylistManager.LoadPlayback(songIndex, _session.IsRunning || startPlaying);
    }

    /// <summary>
    /// Loads the next pending song request, if any, and completes once it has loaded.
    /// Returns false when none is pending, so the caller can fall back to its play-mode behaviour.
    /// </summary>
    public async Task<bool> TryPlayNextRequestAsync(bool startPlaying)
    {
        if (Plugin.SongRequests.TryTakeNextRequestIndex() is not int songIndex)
            return false;

        await PlayRequestAsync(songIndex, startPlaying);
        return true;
    }

    /// <summary>Loads a song request already taken from the queue, completing once it has loaded.</summary>
    public async Task PlayRequestAsync(int songIndex, bool startPlaying)
    {
        _postSongCts?.Cancel();
        Plugin.RemotePlaybackLifecycle.OnPlaybackStopped();
        Plugin.LyricsPlayer.Stop();
        _session.MarkStopped();
        await Plugin.PlaylistManager.LoadPlayback(songIndex, startPlaying);
    }

    public void Prev()
    {
        _postSongCts?.Cancel();
        Plugin.RemotePlaybackLifecycle.OnPlaybackStopped();
        Plugin.LyricsPlayer.Stop();
        _session.MarkStopped();
        var songIndex = GetSongIndex(_navigator.CurrentSongIndex, false);
        Plugin.PlaylistManager.LoadPlayback(songIndex, _session.IsRunning);

    }

    internal void OnPlayModeChanged(PlayMode previous, PlayMode current)
    {
        _shuffleSession.OnPlayModeChanged(previous, current);
    }

    public int GetSongIndex(int songIndex, bool next)
    {
        var playMode = (PlayMode)Plugin.Config.PlayMode;
        var playlist = _navigator.CurrentPlaylist;

        if (playMode == PlayMode.Random)
        {
            return next
                ? _shuffleSession.NextIndex(playlist, songIndex)
                : _shuffleSession.PreviousIndex(playlist, songIndex);
        }

        _shuffleSession.Reset();

        return NextSongResolver.StepIndex(playMode, songIndex, playlist?.Songs?.Count ?? 0, next);
    }

    public void SetTime(ITimeSpan time) => _session.SeekTo(time);

    public void MoveTime(double timeInSeconds) => _session.MoveBy(timeInSeconds);

    internal void StopLrc()
    {
        Plugin.LyricsPlayer.Stop();
        _session.MarkStopped();
    }
}
