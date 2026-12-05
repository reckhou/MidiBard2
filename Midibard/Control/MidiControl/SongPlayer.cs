using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Melanchall.DryWetMidi.Interaction;

using MidiBard.Control.SongFlow;
using MidiBard.Util.Lyrics;
using MidiBard.RemoteControl;

namespace MidiBard.Control.MidiControl;

/// <summary>
/// Plays the loaded song: start, pause, stop and song changes, with what goes with them (post to chat,
/// lyrics, remote control). Which song plays and when is the <see cref="SongFlowCoordinator"/>'s decision.
/// </summary>
internal class SongPlayer
{
    private CancellationTokenSource _postSongCts;
    private readonly Configuration _config;
    private readonly PlaybackSession _session;
    private readonly PlaylistNavigator _navigator;
    private readonly PlaylistManager _playlistManager;
    private readonly LyricsPlayer _lyrics;
    private readonly RemotePlaybackLifecycle _lifecycle;

    public SongPlayer(
        Configuration config,
        PlaybackSession session,
        PlaylistNavigator navigator,
        PlaylistManager playlistManager,
        LyricsPlayer lyrics,
        RemotePlaybackLifecycle lifecycle)
    {
        _config = config;
        _navigator = navigator;
        _session = session;
        _playlistManager = playlistManager;
        _lyrics = lyrics;
        _lifecycle = lifecycle;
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
                var firstIndex = (PlayMode)_config.PlayMode == PlayMode.Random
                    ? _navigator.StepIndex(-1, PlayMode.Random, true)
                    : 0;
                _playlistManager.LoadPlayback(firstIndex, true);
            }
            else
            {
                _playlistManager.LoadPlayback(null, true);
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
        if (_config.PostSong.Enabled)
        {
            float delayInSeconds = _config.PostSong.DelayBeforeSend;
            if (delayInSeconds > 0)
            {
                Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(delayInSeconds), token);
                        if (!token.IsCancellationRequested && _session.Status == PlaybackStatus.Playing && _session.IsRunning)
                        {
                            _playlistManager.SendSongToChat(songIndex);
                        }
                    }
                    catch (TaskCanceledException) { }
                }, token);
            }
            else
            {
                _playlistManager.SendSongToChat(songIndex);
            }
        }

        _session.Start();
        _lifecycle.OnPlaybackStarted();

        if (isEnsemble)
        {
            _lyrics.EnsembleStart();
        }

        _lyrics.Play();
    }

    public void Pause()
    {
        _postSongCts?.Cancel();
        _session.Pause();
        _lifecycle.OnPlaybackPaused();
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
        _lifecycle.OnPlaybackStopped();
        // Set song as played if stoped
        _playlistManager.SetCurrentSongAsPlayed();
        _session.Unload();
        _lyrics.Stop();
    }

    /// <summary>
    /// Ends the current song (lyrics, post to chat, remote control) and loads the song at
    /// <paramref name="songIndex"/>; plays it when <paramref name="startPlaying"/>. Which song is the
    /// song flow's decision (next, previous, a request).
    /// </summary>
    public Task<bool> ChangeSongAsync(int songIndex, bool startPlaying)
    {
        _postSongCts?.Cancel();
        _lifecycle.OnPlaybackStopped();
        _lyrics.Stop();
        _session.MarkStopped();
        return _playlistManager.LoadPlayback(songIndex, startPlaying);
    }

    internal void StopLrc()
    {
        _lyrics.Stop();
        _session.MarkStopped();
    }
}
