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
    private readonly PlaybackSession _session;

    private readonly PlaylistNavigator _navigator;

    internal MidiPlayerControl(Plugin plugin, PlaybackSession session, PlaylistNavigator navigator)
    {
        Plugin = plugin;
        _navigator = navigator;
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

    /// <summary>Pauses a playing song, plays a paused or loaded one. Skipping the gap between songs is the song flow's.</summary>
    public void TogglePlayPause()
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

    public void Stop()
    {
        _postSongCts?.Cancel();
        Plugin.RemotePlaybackLifecycle.OnPlaybackStopped();
        // Set song as played if stoped
        Plugin.PlaylistManager.SetCurrentSongAsPlayed();
        _session.Unload();
        Plugin.LyricsPlayer.Stop();
    }

    /// <summary>
    /// Ends the current song (lyrics, post to chat, remote control) and loads the song at
    /// <paramref name="songIndex"/>; plays it when <paramref name="startPlaying"/>. Which song is the
    /// song flow's decision (next, previous, a request).
    /// </summary>
    public Task<bool> ChangeSongAsync(int songIndex, bool startPlaying)
    {
        _postSongCts?.Cancel();
        Plugin.RemotePlaybackLifecycle.OnPlaybackStopped();
        Plugin.LyricsPlayer.Stop();
        _session.MarkStopped();
        return Plugin.PlaylistManager.LoadPlayback(songIndex, startPlaying);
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
