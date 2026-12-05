using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using Dalamud.Plugin.Services;

using MidiBard.Control.MidiControl;
using MidiBard.Extensions.Dalamud.Party;

namespace MidiBard.Util.Lyrics;

internal sealed class LyricsPlayer : IDisposable
{
    private readonly Configuration _config;

    public Lyrics CurrentLyrics { get; set; }

    /// <summary>Raised when <see cref="LoadLyrics"/> read the .lrc next to a song (the lyrics editor shows it).</summary>
    public event Action<Lyrics>? LyricsLoadedFromFile;

    public long Offset { get; set; }
    public int LrcIdx = -1;
    internal int LRCDeltaTime = 50;
    private bool SongTitlePosted = false;

    private static readonly Regex ParsePoster = new Regex(@"^(?<poster>.+?):(?<text>.+)$", RegexOptions.Compiled);

    private readonly PlaybackSession _session;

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

    public void ResetState()
    {
        CurrentLyrics = new Lyrics();
        Offset = 0;
        SongTitlePosted = false;
        LRCDeltaTime = 50;
        LrcIdx = -1;
    }

    public void Play()
    {
        if (!HasLyric()) return;

        // if (!DalamudApi.PartyList.IsInParty())
        // {
        //     DalamudApi.ChatGui.Print(string.Format("[MidiBard 2] Not in a party, Lyrics will not be posted."));
        //     return;
        // }

        // Assume usual delay between sending and other clients receiving the message would be ~100ms
        LRCDeltaTime = 100;
        CurrentLyrics.Sort();

        if (_session.Status != PlaybackStatus.Paused)
        {
            LrcIdx = -1;
        }
    }

    public void Stop()
    {
        ResetState();
    }

    public bool LyricsLoaded()
    {
        return HasLyric();
        // return DalamudApi.PartyList.IsInParty() && HasLyric();
    }

    public void LoadLyrics(string midiFilePath)
    {
        if (!_config.playLyrics) return;

        bool loadSuccessfull = true;
        var lrcFilePath = Path.ChangeExtension(midiFilePath, "lrc");
        if (!File.Exists(lrcFilePath)) return;

        ResetState();

        try
        {
            CurrentLyrics = new Lyrics(lrcFilePath);
            LyricsLoadedFromFile?.Invoke(CurrentLyrics);
        }
        catch
        {
            ResetState();
            loadSuccessfull = false;
        }

        if (loadSuccessfull)
        {
            DalamudApi.PluginLog.Debug($"Load LRC: {lrcFilePath}");
            Chat.Print($"Lyrics Loaded: {lrcFilePath}");
        }
    }

    public bool HasLyric()
    {
        return CurrentLyrics?.LrcLines.Count > 0;
    }

    /// <summary>
    /// process lrc line to get poster character name and lyric
    /// </summary>
    /// <param name="line">input lrc line without timestamp</param>
    /// <param name="characterName">parsed character name if exist</param>
    /// <param name="lyric">parsed lyric text ready to post</param>
    /// <returns>Input line has a character name</returns>
    private bool ProcessLine(string line, out string[] characterNames, out string lyric)
    {
        var match = ParsePoster.Match(line);
        if (match.Success)
        {
            characterNames = match.Groups["poster"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            lyric = match.Groups["text"].Value;
            return true;
        }

        characterNames = Array.Empty<string>();
        lyric = line;
        return false;
    }

    internal void ChangeLRCDeltaTime(int delta)
    {
        if (!_session.IsRunning)
        {
            LRCDeltaTime = 100;
            return;
        }

        LRCDeltaTime += delta;
    }

    public void EnsembleStart()
    {
        // a hack way to get ensemble delay, see MidiFilePlot.cs:90
        Offset += (long)(4.045 * 1000);
    }

    public void Tick(IFramework framework)
    {
        try
        {
            if (!_config.playLyrics || _session.Status != PlaybackStatus.Playing || !HasLyric())
            {
                return;
            }

            var chatComand = _config.LyricsChatTarget.ToChatCommand();
            var isInParty = DalamudApi.PartyList.IsInParty();
            var isPartyLeader = isInParty && DalamudApi.PartyList.IsPartyLeader();

            // post song info at the beginning if not in party or is party leader
            if (!SongTitlePosted && (!isInParty || isPartyLeader))
            {
                var sb = new StringBuilder($"♪ {CurrentLyrics.Title} ♪ ");
                if (!string.IsNullOrWhiteSpace(CurrentLyrics.Artist))
                    sb.Append($"Artist: {CurrentLyrics.Artist} ♪ ");
                if (!string.IsNullOrWhiteSpace(CurrentLyrics.Album))
                    sb.Append($"Album: {CurrentLyrics.Album} ♪ ");
                if (!string.IsNullOrWhiteSpace(CurrentLyrics.LrcBy))
                    sb.Append($"Lyric By: {CurrentLyrics.LrcBy} ♪ ");

                var msg = sb.ToString();
                var chatText = $"{chatComand}{msg}";
                Chat.SendMessage(chatText);
                SongTitlePosted = true;
                DalamudApi.PluginLog.Debug("song title posted");
            }

            // TODO: when lrc multiple lines has same timestamp, all lines should be posted
            // post lyrics
            int idx = FindLrcIdx(_session.Current.GetCurrentTimeSpan());
            if (idx < 0 || idx == LrcIdx || LrcIdx >= CurrentLyrics.LrcLines.Count) return;

            bool isCharacterPostLyric = ProcessLine(CurrentLyrics.LrcLines[idx].Text, out string[] characterNames, out string lyric);
            DalamudApi.PluginLog.Debug($"Lyric ({idx}) Posters: [{string.Join(", ", characterNames)}], Lyric: {lyric}");

            // Determine if lyric should be posted:
            // - If line has character names: only post if current player is in the list
            // - If line has no character names: post if not in party OR is party leader
            bool shouldPostLyric;
            if (isCharacterPostLyric)
                shouldPostLyric = characterNames.Any(n => DalamudApi.PlayerState.CharacterName.ContainsIgnoreCase(n));
            else
                shouldPostLyric = !isInParty || isPartyLeader;

            DalamudApi.PluginLog.Verbose($"Post Lyrics: {shouldPostLyric}");

            if (shouldPostLyric)
            {
                string msg = $"♪ {lyric} ♪";
                DalamudApi.PluginLog.Verbose(lyric);

                string chatText = $"{chatComand}{msg}";
                Chat.SendMessage(chatText);
            }

            LrcIdx = idx;
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error($"exception: {ex}");
        }
    }

    internal int FindLrcIdx(TimeSpan? rawTime)
    {
        if (rawTime is null || CurrentLyrics?.LrcLines.Count is null or 0) return -1;
        var adjusted = rawTime.Value - TimeSpan.FromMilliseconds(Offset) + TimeSpan.FromMilliseconds(LRCDeltaTime);
        return adjusted < TimeSpan.Zero ? -1 : CurrentLyrics.FindLrcIdx(adjusted);
    }

    public string GetLrcExportString()
    {
        return CurrentLyrics?.GetLrcExportString() ?? string.Empty;
    }

    public bool ExportLrcTemplate()
    {
        var sb = new StringBuilder();
        sb.AppendLine("[ar:Artist Name]");
        sb.AppendLine("[ti:Song Title]");
        sb.AppendLine("[al:Album]");
        sb.AppendLine("[by:Lyrics by]");
        sb.AppendLine("[offset:0]");
        sb.AppendLine("[00:07.40]Bard Name:Lyric Line 1");
        sb.AppendLine("[00:08.40]BardA,BardB:Shared Lyric Line 2 (comma-separated names)");
        sb.AppendLine("[00:10.40]Bard Name:Lyric Line 3");
        sb.AppendLine("[00:15.40]Bard Name:Lyric Line 4");
        sb.AppendLine("[00:15.40]Lyric Line 5");
        sb.AppendLine("[00:15.40]Lyric Line 6");
        var fileContent = sb.ToString();

        var filePathInfo = new FileInfo(_config.defaultPerformerFolder + $@"\LyricsTemplateExample.lrc");
        try
        {
            File.WriteAllText(filePathInfo.FullName, fileContent);
            DalamudApi.PluginLog.Warning($"{filePathInfo.FullName} Saved");
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e.ToString());
            return false;
        }

        return true;
    }
}

