using MidiBard.Playlist;
using MidiBard.Playlist.Helpers;
using MidiBard.Tests.Infrastructure;

namespace MidiBard.Tests.Extensions;

public class SongMetadataExtractorTests
{
    public SongMetadataExtractorTests() => DalamudTestSetup.Initialize();

    [Fact]
    public void Extract_SongNameAndArtist_UsesFirstMatchingRulePerField()
    {
        var rules = new List<ExtractionRule>
        {
            new()
            {
                Field = ExtractionField.Artist,
                Enabled = true,
                RegexPattern = @"^(.+?)\s*-\s*",
                OutputFormat = "$1",
            },
            new()
            {
                Field = ExtractionField.SongName,
                Enabled = true,
                RegexPattern = @"^.+?\s*-\s*(.+)$",
                OutputFormat = "$1",
            },
            new()
            {
                Field = ExtractionField.SongName,
                Enabled = true,
                RegexPattern = @"^(.+)$",
                OutputFormat = "should-not-win",
            },
        };

        var result = SongMetadataExtractor.Extract("Beethoven - Moonlight Sonata", rules);

        result.Artist.ShouldBe("Beethoven");
        result.SongName.ShouldBe("Moonlight Sonata");
    }

    [Fact]
    public void Extract_WithSanitizePatternAndReplacement_ReplacesAllMatches()
    {
        var rules = new List<ExtractionRule>
        {
            new()
            {
                Field = ExtractionField.SongName,
                Enabled = true,
                RegexPattern = @"^(.+)$",
                OutputFormat = "$1",
                SanitizePattern = @"[_\-()]",
                SanitizeReplacement = " ",
            },
        };

        var result = SongMetadataExtractor.Extract("My_Song-(Live)", rules);

        result.SongName.ShouldBe("My Song  Live");
    }

    [Fact]
    public void Extract_WithSanitizePatternAndEmptyReplacement_RemovesMatches()
    {
        var rules = new List<ExtractionRule>
        {
            new()
            {
                Field = ExtractionField.SongName,
                Enabled = true,
                RegexPattern = @"^(.+)$",
                OutputFormat = "$1",
                SanitizePattern = @"[_\-()]",
                SanitizeReplacement = null,
            },
        };

        var result = SongMetadataExtractor.Extract("My_Song-(Live)", rules);

        result.SongName.ShouldBe("MySongLive");
    }

    [Fact]
    public void Extract_Tags_WithSeparator_SplitsAndAggregatesFromMultipleRules()
    {
        var rules = new List<ExtractionRule>
        {
            new()
            {
                Field = ExtractionField.Tags,
                Enabled = true,
                RegexPattern = @"_([^_]+)_",
                OutputFormat = "$1",
                Separator = ",",
            },
            new()
            {
                Field = ExtractionField.Tags,
                Enabled = true,
                RegexPattern = @"\[(.+?)\]",
                OutputFormat = "$1",
                Separator = "|",
            },
        };

        var result = SongMetadataExtractor.Extract("Song _jazz,live_ [piano|solo]", rules);

        result.Tags.ShouldBe(new List<string> { "jazz", "live", "piano", "solo" });
    }

    [Fact]
    public void Extract_Rating_OnlyAcceptsRangeZeroToFive()
    {
        var rules = new List<ExtractionRule>
        {
            new()
            {
                Field = ExtractionField.Rating,
                Enabled = true,
                RegexPattern = @"rate=(\d+)",
                OutputFormat = "$1",
            },
        };

        var valid = SongMetadataExtractor.Extract("name rate=5", rules);
        var invalid = SongMetadataExtractor.Extract("name rate=9", rules);

        valid.Rating.ShouldBe(5);
        invalid.Rating.ShouldBeNull();
    }

    // ---------- tag mappings ----------

    // "song name _ tag1 tag2 year": tags are the words after the underscore
    private static ExtractionRule TagsAfterUnderscore(UnmappedTagMode mode = UnmappedTagMode.Create) => new()
    {
        Field = ExtractionField.Tags,
        Enabled = true,
        RegexPattern = @"_\s*(.+)$",
        OutputFormat = "$1",
        Separator = " ",
        UnmappedTags = mode,
    };

    private static readonly List<Tag> RegisteredTags =
    [
        new() { Id = 1, Name = "EDM / Techno" },
        new() { Id = 2, Name = "Rock" },
    ];

    private static TagMappingContext Context(params TagMapping[] mappings) => TagMappingContext.Create(RegisteredTags, mappings);

    [Fact]
    public void Extract_MappedValue_BecomesTheMappedTag()
    {
        var context = Context(new TagMapping { Value = "techno", TagId = 1 });

        var result = SongMetadataExtractor.Extract("Rock Lobster _ Techno jazz", [TagsAfterUnderscore()], context);

        // "Rock" in the song name is not a tag: only the words after "_" are
        result.Tags.ShouldBe(["EDM / Techno", "jazz"]);
    }

    [Fact]
    public void Extract_CreateMode_UsesTheRegisteredNameOfAnExistingTag()
    {
        var result = SongMetadataExtractor.Extract("Song _ rock", [TagsAfterUnderscore()], Context());

        result.Tags.ShouldBe(["Rock"]);
    }

    [Fact]
    public void Extract_ExistingOnlyMode_DropsValuesWithoutATag()
    {
        var context = Context(new TagMapping { Value = "techno", TagId = 1 });

        var result = SongMetadataExtractor.Extract("Song _ techno rock jazz 2001", [TagsAfterUnderscore(UnmappedTagMode.ExistingOnly)], context);

        result.Tags.ShouldBe(["EDM / Techno", "Rock"]);
    }

    [Fact]
    public void Extract_IgnoreMode_KeepsOnlyMappedValues()
    {
        var context = Context(new TagMapping { Value = "techno", TagId = 1 });

        var result = SongMetadataExtractor.Extract("Song _ techno rock 2001", [TagsAfterUnderscore(UnmappedTagMode.Ignore)], context);

        result.Tags.ShouldBe(["EDM / Techno"]);
    }

    [Fact]
    public void Extract_MappingToDeletedTagOrDisabled_IsSkipped()
    {
        var context = Context(
            new TagMapping { Value = "techno", TagId = 99 },
            new TagMapping { Value = "house", TagId = 1, Enabled = false });

        var result = SongMetadataExtractor.Extract("Song _ techno house", [TagsAfterUnderscore(UnmappedTagMode.Ignore)], context);

        result.Tags.ShouldBeEmpty();
    }

    [Fact]
    public void Extract_TwoValuesMappedToTheSameTag_GiveItOnce()
    {
        var context = Context(
            new TagMapping { Value = "techno", TagId = 1 },
            new TagMapping { Value = "house", TagId = 1 });

        var result = SongMetadataExtractor.Extract("Song _ techno house", [TagsAfterUnderscore()], context);

        result.Tags.ShouldBe(["EDM / Techno"]);
    }

    [Fact]
    public void ExtractTagValues_ReportsTheOutcomeOfEachValue()
    {
        var context = Context(new TagMapping { Value = "techno", TagId = 1 });

        var values = SongMetadataExtractor.ExtractTagValues("Song _ techno rock jazz", [TagsAfterUnderscore()], context);

        values.Select(v => (v.Value, v.Tag, v.Outcome)).ShouldBe(
        [
            ("techno", "EDM / Techno", TagValueOutcome.Mapped),
            ("rock", "Rock", TagValueOutcome.Existing),
            ("jazz", "jazz", TagValueOutcome.New),
        ]);
    }
}
