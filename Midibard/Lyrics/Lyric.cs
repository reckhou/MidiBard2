using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MidiBard.Util.Lyrics;

public class Lyrics
{
    public string FilePath { get; set; }
    public string Title => LrcMetadata.GetValueOrDefault("ti");
    public string Artist => LrcMetadata.GetValueOrDefault("ar");
    public string Album => LrcMetadata.GetValueOrDefault("al");
    public string LrcBy => LrcMetadata.GetValueOrDefault("by");
    public Dictionary<string, string> LrcMetadata { get; set; }
    public List<LyricEntry> LrcLines { get; set; }

    // one or more timestamps ([mm:ss], [mm:ss.ff] or [mm:ss:ff]) then the text
    private static readonly Regex ParseTimeLyric = new(@"^(?<stamps>(?:\[\d+:\d{1,2}(?:[.:]\d+)?\])+)(?<text>.*)$", RegexOptions.Compiled);
    private static readonly Regex ParseStamp = new(@"\[(?<min>\d+):(?<sec>\d{1,2})(?:[.:](?<ff>\d+))?\]", RegexOptions.Compiled);
    private static readonly Regex ParseMetadata = new(@"^\[(?<idTag>.+?):(?<tagContent>.*)\]\s*$", RegexOptions.Compiled);
    private static readonly Regex LrcTimeFormat = new(@"^\s*(?<min>\d+):(?<sec>\d{1,2})(?:[.:](?<ff>\d+))?\s*$", RegexOptions.Compiled);

    public static string ToLrcTime(TimeSpan timeSpan)
    {
        if (timeSpan < TimeSpan.Zero) timeSpan = TimeSpan.Zero;
        return $"{(int)timeSpan.TotalMinutes:00}:{timeSpan.Seconds:00}.{timeSpan:ff}";
    }

    /// <summary>Parses an LRC time: <c>mm:ss</c>, <c>mm:ss.ff</c> (any number of fraction digits) or <c>mm:ss:ff</c>.</summary>
    public static bool TryParseLrcTime(string? input, out TimeSpan timeSpan)
    {
        timeSpan = TimeSpan.Zero;
        if (input is null) return false;
        var match = LrcTimeFormat.Match(input);
        if (!match.Success) return false;
        timeSpan = ToTimeSpan(match.Groups["min"].Value, match.Groups["sec"].Value, match.Groups["ff"].Value);
        return true;
    }

    private static TimeSpan ToTimeSpan(string minutes, string seconds, string fraction)
    {
        var fractionSecond = fraction.Length == 0 ? 0 : double.Parse($"0.{fraction}", CultureInfo.InvariantCulture);
        return TimeSpan.FromMinutes(int.Parse(minutes, CultureInfo.InvariantCulture))
               + TimeSpan.FromSeconds(int.Parse(seconds, CultureInfo.InvariantCulture) + fractionSecond);
    }

    /// <summary>Sorts the lines by time. Stable: lines with the same time keep their order.</summary>
    public void Sort()
    {
        var sorted = LrcLines.OrderBy(l => l.TimeStamp).ToList();
        LrcLines.Clear();
        LrcLines.AddRange(sorted);
    }

    // empty lyrics
    public Lyrics()
    {
        LrcMetadata = new Dictionary<string, string>();
        LrcLines = new List<LyricEntry>();
        FilePath = null;
    }

    // loads from file
    public Lyrics(string filePath)
    {
        LrcMetadata = new Dictionary<string, string>();
        LrcLines = new List<LyricEntry>();
        LoadLyrics(filePath);
    }

    public Lyrics(IEnumerable<string> lines)
    {
        LrcMetadata = new Dictionary<string, string>();
        LrcLines = new List<LyricEntry>();
        ParseLyricsData(lines.ToArray());
    }

    /// <summary>A deep copy: the editor edits a copy, not the lyrics being played.</summary>
    public Lyrics Clone() => new()
    {
        FilePath = FilePath,
        LrcMetadata = new Dictionary<string, string>(LrcMetadata),
        LrcLines = LrcLines.Select(l => l.Clone()).ToList(),
    };

    public void LoadLyrics(string midiFilePath)
    {
        try
        {
            var lrcFilePath = Path.ChangeExtension(midiFilePath, "lrc");
            if (!File.Exists(lrcFilePath)) return;

            var encoding = FileHelpers.GetEncoding(lrcFilePath);
            var lrcLines = File.ReadAllLines(lrcFilePath, encoding);
            ParseLyricsData(lrcLines);
            FilePath = lrcFilePath;
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Error(ex.ToString());
        }
    }

    private void ParseLyricsData(string[] lines)
    {
        foreach (var line in lines)
        {
            var matchLyric = ParseTimeLyric.Match(line);
            if (matchLyric.Success)
            {
                var lyricText = matchLyric.Groups["text"].Value;
                // [00:10.00][00:40.00]chorus: one line per timestamp
                foreach (Match stamp in ParseStamp.Matches(matchLyric.Groups["stamps"].Value))
                {
                    var time = ToTimeSpan(stamp.Groups["min"].Value, stamp.Groups["sec"].Value, stamp.Groups["ff"].Value);
                    LrcLines.Add(new LyricEntry { TimeStamp = time, Text = lyricText });
                }
            }
            else
            {
                var matchMetadata = ParseMetadata.Match(line);
                if (matchMetadata.Success)
                {
                    var idTag = matchMetadata.Groups["idTag"].Value;
                    var tagContent = matchMetadata.Groups["tagContent"].Value;
                    LrcMetadata[idTag] = tagContent;
                }
            }
        }

        Sort();
    }

    /// <summary>The <c>[offset:]</c> tag in milliseconds. LRC standard: positive shows the lyrics earlier.</summary>
    public long GetOffset()
    {
        return LrcMetadata.TryGetValue("offset", out var offsetString) && long.TryParse(offsetString?.Trim(), out var offset) ? offset : 0L;
    }

    public bool HasLyric()
    {
        return LrcLines.Count > 0;
    }

    /// <summary>The index of the last line at or before <paramref name="playbackTime"/> (the line on screen), -1 before the first.</summary>
    internal int FindLrcIdx(TimeSpan playbackTime)
    {
        var result = -1;
        var resultTime = TimeSpan.MinValue;
        for (var i = 0; i < LrcLines.Count; i++)
        {
            var t = LrcLines[i].TimeStamp;
            if (t <= playbackTime && t >= resultTime)
            {
                resultTime = t;
                result = i;
            }
        }
        return result;
    }

    /// <summary>How many lines are due at <paramref name="time"/> (time at or before it). The lines must be sorted.</summary>
    internal int CountLinesAt(TimeSpan time) => CountLinesAt(time, 0);

    /// <summary>
    /// <see cref="CountLinesAt(TimeSpan)"/> starting from <paramref name="hint"/>, the last count: while playing it
    /// moves a line or two at most, so this does not walk the whole list every frame. Goes back after a seek.
    /// </summary>
    internal int CountLinesAt(TimeSpan time, int hint)
    {
        var count = Math.Clamp(hint, 0, LrcLines.Count);
        while (count > 0 && LrcLines[count - 1].TimeStamp > time)
            count--;
        while (count < LrcLines.Count && LrcLines[count].TimeStamp <= time)
            count++;
        return count;
    }

    public string GetLrcExportString() => ToLrcString(DalamudApi.PluginInterface.Manifest.AssemblyVersion.ToString());

    /// <summary>The .lrc text: the tags, then the lines.</summary>
    /// <param name="version">Written to the <c>[ve:]</c> tag.</param>
    public string ToLrcString(string version)
    {
        var sb = new StringBuilder();
        LrcMetadata["re"] = @"midibard";
        LrcMetadata["ve"] = version;

        //write metadatas
        foreach (var metadata in LrcMetadata)
        {
            sb.AppendLine($"[{metadata.Key}:{metadata.Value}]");
        }

        //write time-lyric lines
        foreach (var lyricEntry in LrcLines)
        {
            sb.AppendLine($"[{ToLrcTime(lyricEntry.TimeStamp)}]{lyricEntry.Text}");
        }

        return sb.ToString();
    }

    public static void ExportLrcTemplate(string exportPath)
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
        sb.AppendLine("[00:15.40]Lyric Line 5 (no name: posted by the party leader)");
        sb.AppendLine("[00:15.40]:Note: a line starting with ':' has no name, even with a colon in it");
        var fileContent = sb.ToString();

        var filePathInfo = new FileInfo(exportPath);
        try
        {
            File.WriteAllText(filePathInfo.FullName, fileContent);
            DalamudApi.PluginLog.Warning($"{filePathInfo.FullName} Saved");
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e.ToString());
        }
    }
}
