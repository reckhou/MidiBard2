using System;

namespace MidiBard.Util.Lyrics;

public class LyricEntry
{
    public TimeSpan TimeStamp;

    /// <summary>The line as written in the .lrc, performer prefix included (see <see cref="LyricLine"/>).</summary>
    public string Text = "";

    public LyricEntry Clone() => new() { TimeStamp = TimeStamp, Text = Text };
}
