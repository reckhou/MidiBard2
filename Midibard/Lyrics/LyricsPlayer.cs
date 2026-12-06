using System;
using System.Diagnostics;
using System.IO;
using System.Text;

using Dalamud.Plugin.Services;

using MidiBard.Control.MidiControl;
using MidiBard.Extensions.Dalamud.Party;
using MidiBard.Managers;

namespace MidiBard.Util.Lyrics;

/// <summary>
/// Posts the lyrics of the playing song to the chat. Times: the lines are in song time; the "lyrics time"
/// is the playback time minus the ensemble lag (in an ensemble the MIDI runs ahead of what is heard),
/// plus the .lrc <c>[offset:]</c> and the sync setting (both make the lines come earlier).
/// </summary>
internal sealed class LyricsPlayer : IDisposable
{
    /// <summary>A jump in lyrics time this far off the expected advance is a seek: the lines in between are skipped.</summary>
    private static readonly TimeSpan SeekThreshold = TimeSpan.FromSeconds(1);

    private readonly Configuration _config;
    private readonly PlaybackSession _session;

    private Lyrics _currentLyrics = new();
    /// <summary>The [offset:] of <see cref="CurrentLyrics"/>, parsed once when it is set.</summary>
    private long _lrcOffsetMs;

    public Lyrics CurrentLyrics
    {
        get => _currentLyrics;
        private set
        {
            _currentLyrics = value ?? new Lyrics();
            _lrcOffsetMs = _currentLyrics.GetOffset();
        }
    }

    /// <summary>Raised when <see cref="LoadLyrics"/> read the .lrc of a new song (the lyrics editor shows it).</summary>
    public event Action<Lyrics>? LyricsLoadedFromFile;

    /// <summary>The next line to post, in <see cref="CurrentLyrics"/> (sorted by time).</summary>
    private int _nextLine;
    private TimeSpan? _lastLyricsTime;
    private readonly Stopwatch _sinceLastTick = new();
    private TimeSpan _ensembleLag = TimeSpan.Zero;
    private bool _isEnsemble;
    private bool _songTitlePosted;

    public LyricsPlayer(Configuration config, PlaybackSession session)
    {
        _config = config;
        _session = session;
        CurrentLyrics = new Lyrics();
        DalamudApi.Framework.Update += Tick;
    }

    public void Dispose()
    {
        DalamudApi.Framework.Update -= Tick;
    }

    /// <summary>Lyrics sync in ms (positive = earlier). Persisted.</summary>
    public int SyncMs
    {
        get => _config.LyricsSyncMs;
        set => _config.LyricsSyncMs = Math.Clamp(value, -5000, 5000);
    }

    public void ResetState()
    {
        CurrentLyrics = new Lyrics();
        ResetPosition();
        _ensembleLag = TimeSpan.Zero;
        _isEnsemble = false;
        _songTitlePosted = false;
    }

    private void ResetPosition()
    {
        _nextLine = 0;
        _lastLyricsTime = null;
        _sinceLastTick.Reset();
    }

    /// <summary>The song starts or resumes. In an ensemble the heard audio lags the MIDI by the ensemble indicator delay.</summary>
    public void Play(bool isEnsemble)
    {
        _isEnsemble = isEnsemble;
        _ensembleLag = isEnsemble ? TimeSpan.FromSeconds(Math.Max(0, _config.EnsembleIndicatorDelay)) : TimeSpan.Zero;
        // a resume keeps the position: the lines already posted are not posted again.
        // Only solo can pause; an ensemble plays from its start to its end.
    }

    public void Stop()
    {
        ResetState();
    }

    public bool LyricsLoaded() => HasLyric();

    public bool HasLyric() => CurrentLyrics?.LrcLines.Count > 0;

    /// <summary>Loads the .lrc next to a new song (none: no lyrics). Loaded even when lyrics are off, so turning them on mid-song works.</summary>
    public void LoadLyrics(string midiFilePath)
    {
        ResetState();

        var lrcFilePath = Path.ChangeExtension(midiFilePath, "lrc");
        if (!File.Exists(lrcFilePath)) return;

        try
        {
            CurrentLyrics = new Lyrics(lrcFilePath);
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Warning(e, $"Could not load LRC: {lrcFilePath}");
            ResetState();
            return;
        }

        DalamudApi.PluginLog.Debug($"Load LRC: {lrcFilePath}");
        if (_config.playLyrics && HasLyric())
            Chat.Print($"Lyrics Loaded: {lrcFilePath}");
        LyricsLoadedFromFile?.Invoke(CurrentLyrics);
    }

    /// <summary>
    /// Reads the .lrc again after it was saved (from this client or another one). Only when it belongs to the
    /// loaded song; the position, the title already posted and the ensemble lag are kept, so nothing is posted twice.
    /// </summary>
    /// <returns>False when the file is not the loaded song's.</returns>
    public bool ReloadLyrics(string lrcFilePath)
    {
        if (!IsLyricsOfLoadedSong(lrcFilePath)) return false;

        var lyrics = File.Exists(lrcFilePath) ? new Lyrics(lrcFilePath) : new Lyrics();
        lyrics.FilePath ??= lrcFilePath;
        CurrentLyrics = lyrics;

        // continue from the current time without posting what is already behind
        var time = GetLyricsTime(_lrcOffsetMs);
        _nextLine = time is { } t ? lyrics.CountLinesAt(t) : 0;
        _lastLyricsTime = time;
        _sinceLastTick.Restart();
        return true;
    }

    /// <summary>True when <paramref name="lrcFilePath"/> is the .lrc of the loaded song.</summary>
    public bool IsLyricsOfLoadedSong(string? lrcFilePath)
    {
        if (string.IsNullOrEmpty(lrcFilePath)) return false;
        var songPath = _session.IsLoaded ? _session.Current?.FilePath : null;
        return SamePath(lrcFilePath, CurrentLyrics?.FilePath)
            || (songPath != null && SamePath(lrcFilePath, Path.ChangeExtension(songPath, "lrc")));
    }

    private static bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Playback time as the lyrics see it (see the class summary); null when no song is loaded.</summary>
    /// <param name="lrcOffsetMs">The lyrics' <c>[offset:]</c>.</param>
    public TimeSpan? GetLyricsTime(long lrcOffsetMs)
    {
        if (!_session.IsLoaded) return null;
        var playback = _session.Current;
        return playback.GetCurrentTimeSpan() - ScaledEnsembleLag(playback.Speed)
               + TimeSpan.FromMilliseconds(lrcOffsetMs + SyncMs);
    }

    /// <summary>The playback time where a line at <paramref name="lyricsTime"/> is posted; the inverse of <see cref="GetLyricsTime"/>.</summary>
    public TimeSpan ToPlaybackTime(TimeSpan lyricsTime, long lrcOffsetMs)
    {
        var speed = _session.IsLoaded ? _session.Current.Speed : 1;
        var time = lyricsTime + ScaledEnsembleLag(speed) - TimeSpan.FromMilliseconds(lrcOffsetMs + SyncMs);
        return time < TimeSpan.Zero ? TimeSpan.Zero : time;
    }

    /// <summary>The index of the line on screen now in <paramref name="lyrics"/>, -1 before the first or without a song.</summary>
    public int FindLrcIdx(Lyrics lyrics)
    {
        if (lyrics is null || lyrics.LrcLines.Count == 0) return -1;
        return GetLyricsTime(lyrics.GetOffset()) is { } time && time >= TimeSpan.Zero ? lyrics.FindLrcIdx(time) : -1;
    }

    // the lag is wall-clock time; playback time runs at the play speed
    private TimeSpan ScaledEnsembleLag(double speed) => _ensembleLag * Math.Max(speed, 0.01);

    public void Tick(IFramework framework)
    {
        try
        {
            if (_session.Status != PlaybackStatus.Playing || !HasLyric())
            {
                _sinceLastTick.Reset();
                return;
            }

            var lyrics = CurrentLyrics;
            if (GetLyricsTime(_lrcOffsetMs) is not { } time) return;

            var dueLines = lyrics.CountLinesAt(time, _nextLine);
            var from = _nextLine;
            if (IsSeek(time) || dueLines < _nextLine)
                from = dueLines; // seek: do not post the lines jumped over
            _nextLine = dueLines;
            _lastLyricsTime = time;
            _sinceLastTick.Restart();

            // most frames: no new line and the title already posted
            if (!_config.playLyrics || (from >= dueLines && _songTitlePosted)) return;

            var chatCommand = _config.LyricsChatTarget.ToChatCommand();
            var isInParty = DalamudApi.PartyList.IsInParty();
            var isPartyLeader = isInParty && DalamudApi.PartyList.IsPartyLeader();
            var postsUnnamedLines = !isInParty || isPartyLeader;
            // playing alone (no ensemble, out of a party or the leader on the solo track list): this
            // character sings every part, so the performer names do not filter the lines
            var postsEveryLine = !_isEnsemble && (!isInParty || (isPartyLeader && TrackListPanel.SoloInParty));

            if (!_songTitlePosted)
            {
                _songTitlePosted = true;
                if (postsUnnamedLines && BuildTitleMessage(lyrics) is { } title)
                {
                    Chat.SendMessage($"{chatCommand}{title}");
                    DalamudApi.PluginLog.Debug("song title posted");
                }
            }

            // every line due since the last tick, in order (lines with the same time included)
            for (var i = from; i < dueLines; i++)
            {
                var (performers, lyric) = LyricLine.Split(lyrics.LrcLines[i].Text);
                var shouldPost = performers.Length > 0 && !postsEveryLine
                    ? LyricLine.ShouldPost(performers, DalamudApi.PlayerState.CharacterName, DalamudApi.PlayerState.ContentId,
                        _config.EnsembleMemberConfigs, isInParty ? PartyWatcher.PartyMemberCIDs : Array.Empty<ulong>())
                    : postsUnnamedLines;

                DalamudApi.PluginLog.Debug($"Lyric ({i}) Performers: [{string.Join(", ", performers)}], Lyric: {lyric}, post: {shouldPost}");
                if (shouldPost && !string.IsNullOrWhiteSpace(lyric))
                    Chat.SendMessage($"{chatCommand}{FormatLyric(lyric)}");
            }
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error($"exception: {ex}");
        }
    }

    private bool IsSeek(TimeSpan time)
    {
        if (_lastLyricsTime is not { } last)
            return time > SeekThreshold; // started mid-song (playback moved before playing)

        if (!_sinceLastTick.IsRunning) // resumed: any move happened while paused
            return (time - last).Duration() > SeekThreshold;

        var speed = _session.Current.Speed;
        var expected = _sinceLastTick.Elapsed * Math.Max(speed, 0.01);
        return (time - last - expected).Duration() > SeekThreshold;
    }

    /// <summary>The chat text of a lyric line.</summary>
    public static string FormatLyric(string lyric) => $"♪ {lyric.Trim()} ♪";

    /// <summary>The song title line posted at the start, null without a title.</summary>
    public static string? BuildTitleMessage(Lyrics lyrics)
    {
        if (string.IsNullOrWhiteSpace(lyrics.Title)) return null;

        var sb = new StringBuilder($"♪ {lyrics.Title.Trim()} ♪ ");
        if (!string.IsNullOrWhiteSpace(lyrics.Artist))
            sb.Append($"Artist: {lyrics.Artist} ♪ ");
        if (!string.IsNullOrWhiteSpace(lyrics.Album))
            sb.Append($"Album: {lyrics.Album} ♪ ");
        if (!string.IsNullOrWhiteSpace(lyrics.LrcBy))
            sb.Append($"Lyric By: {lyrics.LrcBy} ♪ ");
        return sb.ToString().TrimEnd();
    }

    public string GetLrcExportString() => CurrentLyrics?.GetLrcExportString() ?? string.Empty;
}
