using System;
using System.Linq;

using MidiBard.Util.Lyrics;

namespace MidiBard.Tests.Lyrics;

public class LyricsTests
{
    [Fact]
    public void Parse_ReadsTagsAndSortsLinesStably()
    {
        var lyrics = new MidiBard.Util.Lyrics.Lyrics(new[]
        {
            "[ti:Song]",
            "[offset:250]",
            "[00:15.40]Line 4",
            "[00:07.40]Line 1",
            "[00:15.40]Line 5",
            "[00:15.40]Line 6",
        });

        lyrics.Title.ShouldBe("Song");
        lyrics.GetOffset().ShouldBe(250);
        lyrics.LrcLines.Select(l => l.Text).ShouldBe(new[] { "Line 1", "Line 4", "Line 5", "Line 6" });
    }

    [Fact]
    public void Parse_AcceptsTimesWithoutFractionAndSeveralTimestamps()
    {
        var lyrics = new MidiBard.Util.Lyrics.Lyrics(new[] { "[00:40.00][00:10]Chorus", "[01:02:50]Colon fraction" });

        lyrics.LrcLines.Select(l => (l.TimeStamp, l.Text)).ShouldBe(new[]
        {
            (TimeSpan.FromSeconds(10), "Chorus"),
            (TimeSpan.FromSeconds(40), "Chorus"),
            (TimeSpan.FromSeconds(62.5), "Colon fraction"),
        });
    }

    [Fact]
    public void CountLinesAt_CountsEveryLineDueIncludingSameTime()
    {
        var lyrics = new MidiBard.Util.Lyrics.Lyrics(new[] { "[00:01.00]a", "[00:02.00]b", "[00:02.00]c", "[00:03.00]d" });

        lyrics.CountLinesAt(TimeSpan.FromSeconds(0.5)).ShouldBe(0);
        lyrics.CountLinesAt(TimeSpan.FromSeconds(2)).ShouldBe(3);
        lyrics.CountLinesAt(TimeSpan.FromSeconds(10)).ShouldBe(4);
    }

    [Theory]
    [InlineData(0.5, 3, 0)]   // seek back to before the first line
    [InlineData(2.0, 1, 3)]   // forward from the hint
    [InlineData(2.5, 3, 3)]   // nothing new
    [InlineData(10, 0, 4)]    // seek forward to the end
    [InlineData(1.5, 4, 1)]   // seek back to the middle
    [InlineData(2.0, 99, 3)]  // hint past the end
    public void CountLinesAt_WithHint_MatchesTheFullCount(double seconds, int hint, int expected)
    {
        var lyrics = new MidiBard.Util.Lyrics.Lyrics(new[] { "[00:01.00]a", "[00:02.00]b", "[00:02.00]c", "[00:03.00]d" });
        var time = TimeSpan.FromSeconds(seconds);

        lyrics.CountLinesAt(time, hint).ShouldBe(expected);
        lyrics.CountLinesAt(time).ShouldBe(expected);
    }

    [Fact]
    public void ToLrcString_RoundTrips()
    {
        var lyrics = new MidiBard.Util.Lyrics.Lyrics(new[] { "[ar:Artist]", "[00:01.25]Alice:hi", "[00:02.00]:Note: x" });

        var again = new MidiBard.Util.Lyrics.Lyrics(lyrics.ToLrcString("1.0").Split('\n').Select(l => l.TrimEnd('\r')));

        again.Artist.ShouldBe("Artist");
        again.LrcLines.Select(l => (l.TimeStamp, l.Text)).ShouldBe(lyrics.LrcLines.Select(l => (l.TimeStamp, l.Text)));
    }

    [Theory]
    [InlineData("1:05.5", 65.5)]
    [InlineData("01:05", 65)]
    [InlineData(" 2:00.25 ", 120.25)]
    public void TryParseLrcTime_Parses(string input, double seconds)
    {
        MidiBard.Util.Lyrics.Lyrics.TryParseLrcTime(input, out var time).ShouldBeTrue();
        time.ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.5")]
    public void TryParseLrcTime_RejectsInvalid(string input)
        => MidiBard.Util.Lyrics.Lyrics.TryParseLrcTime(input, out _).ShouldBeFalse();
}

public class LyricLineTests
{
    [Theory]
    [InlineData("Alice:Hello", new[] { "Alice" }, "Hello")]
    [InlineData("Alice, Bob :Hello", new[] { "Alice", "Bob" }, "Hello")]
    [InlineData("Hello", new string[0], "Hello")]
    [InlineData(":Note: text", new string[0], "Note: text")]
    [InlineData("Ends with:", new string[0], "Ends with:")]
    public void Split_SeparatesPerformersFromLyric(string line, string[] performers, string lyric)
    {
        var (p, l) = LyricLine.Split(line);
        p.ShouldBe(performers);
        l.ShouldBe(lyric);
    }

    [Theory]
    [InlineData("Alice, Bob", "Hello", "Alice,Bob:Hello")]
    [InlineData("", "Hello", "Hello")]
    [InlineData("", "Note: text", ":Note: text")]
    [InlineData("", ":x", "::x")]
    public void Join_IsTheInverseOfSplit(string performers, string lyric, string expected)
    {
        var line = LyricLine.Join(performers, lyric);
        line.ShouldBe(expected);
        LyricLine.Split(line).Lyric.ShouldBe(lyric);
    }

    [Theory]
    [InlineData("Alice", "Alice Smith", true)]
    [InlineData("alice smith", "Alice Smith", true)]
    [InlineData("Smith", "Alice Smith", true)]
    [InlineData("Alice Smith@Gilgamesh", "Alice Smith", true)]
    [InlineData("Al", "Alice Smith", false)]
    [InlineData("Bob", "Alice Smith", false)]
    [InlineData("", "Alice Smith", false)]
    public void NamesCharacter_MatchesFullNameOrAWord(string performer, string character, bool expected)
        => LyricLine.NamesCharacter(performer, character).ShouldBe(expected);
}
