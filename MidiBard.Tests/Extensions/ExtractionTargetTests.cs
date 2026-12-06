using MidiBard.Playlist;
using MidiBard.Playlist.Helpers;
using MidiBard.Tests.Infrastructure;

using Shouldly;

namespace MidiBard.Tests.Extensions;

public class ExtractionTargetTests
{
    public ExtractionTargetTests() => DalamudTestSetup.Initialize();

    private const string FileName = "8x - Rock - (Queen) Bohemian Rhapsody _ 1975";
    private const string FilePath = @"D:\band\ready\relax\8x - Rock - (Queen) Bohemian Rhapsody _ 1975 [12].mid";

    private static ExtractionRule TagRule(string tag, string pattern, ExtractionTarget target) => new()
    {
        Field = ExtractionField.Tags,
        Enabled = true,
        RegexPattern = pattern,
        OutputFormat = tag,
        Target = target,
    };

    [Fact]
    public void Extract_FolderRule_MatchesTheFolderOnly()
    {
        var rules = new List<ExtractionRule>
        {
            TagRule("Relax", "relax", ExtractionTarget.Folder),
            TagRule("FolderHasQueen", "Queen", ExtractionTarget.Folder),
        };

        var metadata = SongMetadataExtractor.Extract(FileName, rules, filePath: FilePath);

        metadata.Tags.ShouldBe(["Relax"]);
    }

    [Fact]
    public void Extract_FileNameRule_DoesNotSeeTheFolder()
    {
        var rules = new List<ExtractionRule> { TagRule("Relax", "relax", ExtractionTarget.FileName) };

        SongMetadataExtractor.Extract(FileName, rules, filePath: FilePath).Tags.ShouldBeEmpty();
    }

    [Fact]
    public void Extract_FullPathRule_SeesFolderAndFileName()
    {
        var rules = new List<ExtractionRule>
        {
            TagRule("Relax", @"\\relax\\", ExtractionTarget.FullPath),
            TagRule("Mid", @"\.mid$", ExtractionTarget.FullPath),
        };

        SongMetadataExtractor.Extract(FileName, rules, filePath: FilePath).Tags.ShouldBe(["Relax", "Mid"]);
    }

    [Fact]
    public void Extract_WithoutPath_FolderRuleMatchesNothingAndFullPathUsesFileName()
    {
        var rules = new List<ExtractionRule>
        {
            TagRule("Relax", "relax", ExtractionTarget.Folder),
            TagRule("Queen", "Queen", ExtractionTarget.FullPath),
        };

        SongMetadataExtractor.Extract(FileName, rules).Tags.ShouldBe(["Queen"]);
    }

    [Fact]
    public void Transfer_KeepsTheTarget()
    {
        var json = ExtractionRulesTransfer.Export([TagRule("Relax", "relax", ExtractionTarget.Folder)]);

        ExtractionRulesTransfer.TryImport(json, out var rules, out var error).ShouldBeTrue(error);
        rules.ShouldHaveSingleItem().Target.ShouldBe(ExtractionTarget.Folder);
    }

    [Fact]
    public void Transfer_RuleWithoutTarget_UsesFileName()
    {
        ExtractionRulesTransfer.TryImport("""[{ "Field": "Tags", "RegexPattern": "x" }]""", out var rules, out var error)
            .ShouldBeTrue(error);
        rules.ShouldHaveSingleItem().Target.ShouldBe(ExtractionTarget.FileName);
    }

    [Theory]
    [InlineData("", "file name")]
    [InlineData("{SongName} - {Artist}", "Bohemian Rhapsody - Queen")]
    [InlineData("{Comments}", "file name")]
    public void GetDisplayName_UsesTemplateOrFileName(string template, string expected)
    {
        var entry = new PlaylistSong
        {
            Song = new Song { FilePath = @"D:\band\file name.mid", Name = "Bohemian Rhapsody", Artist = "Queen" },
        };

        entry.GetDisplayName(template).ShouldBe(expected);
    }
}
