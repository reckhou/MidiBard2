using MidiBard.Playlist.Helpers;
using MidiBard.Tests.Infrastructure;

using Shouldly;

namespace MidiBard.Tests.Extensions;

public class ExtractionRulesTransferTests
{
    public ExtractionRulesTransferTests() => DalamudTestSetup.Initialize();

    private const string ConfigExcerpt = """
        "ExtractionRules": [
            {
              "$type": "MidiBard.ExtractionRule, ZuneBard",
              "Field": 5,
              "Enabled": true,
              "Label": "Tag: Rock",
              "RegexPattern": "^8x\\s*-\\s*rock\\s*-",
              "OutputFormat": "Rock",
              "IgnoreCase": false,
              "Separator": null,
              "SanitizePattern": null,
              "SanitizeReplacement": null,
              "UnmappedTags": 1
            },
            {
              "$type": "MidiBard.ExtractionRule, ZuneBard",
              "Field": 0,
              "Enabled": false,
              "Label": "Song name",
              "RegexPattern": "(.+)",
              "OutputFormat": "$1"
            }
          ],
        """;

    [Fact]
    public void TryImport_ConfigExcerptFromOtherBuild_ReadsRulesAndIgnoresType()
    {
        ExtractionRulesTransfer.TryImport(ConfigExcerpt, out var rules, out var error).ShouldBeTrue(error);

        rules.Count.ShouldBe(2);
        rules[0].Field.ShouldBe(ExtractionField.Tags);
        rules[0].Enabled.ShouldBeTrue();
        rules[0].Label.ShouldBe("Tag: Rock");
        rules[0].RegexPattern.ShouldBe(@"^8x\s*-\s*rock\s*-");
        rules[0].OutputFormat.ShouldBe("Rock");
        rules[0].IgnoreCase.ShouldBeFalse();
        rules[0].UnmappedTags.ShouldBe(UnmappedTagMode.ExistingOnly);
        rules[1].Field.ShouldBe(ExtractionField.SongName);
        rules[1].Enabled.ShouldBeFalse();
    }

    [Fact]
    public void TryImport_WholeConfigObject_ReadsExtractionRules()
    {
        var json = "{ \"Version\": 1, " + ConfigExcerpt.Trim().TrimEnd(',') + " }";

        ExtractionRulesTransfer.TryImport(json, out var rules, out var error).ShouldBeTrue(error);

        rules.Count.ShouldBe(2);
    }

    [Fact]
    public void ExportThenImport_KeepsEveryField()
    {
        var original = new List<ExtractionRule>
        {
            new()
            {
                Field = ExtractionField.Tags,
                Enabled = true,
                Label = "Tags",
                RegexPattern = @"_\s(.+)$",
                OutputFormat = "$1",
                IgnoreCase = false,
                Separator = " ",
                SanitizePattern = @"\d{4}",
                SanitizeReplacement = "",
                UnmappedTags = UnmappedTagMode.Ignore,
            },
        };

        var json = ExtractionRulesTransfer.Export(original);
        json.ShouldNotContain("$type");
        json.ShouldContain("\"Tags\"");

        ExtractionRulesTransfer.TryImport(json, out var rules, out var error).ShouldBeTrue(error);

        var rule = rules.ShouldHaveSingleItem();
        rule.Field.ShouldBe(ExtractionField.Tags);
        rule.Label.ShouldBe("Tags");
        rule.RegexPattern.ShouldBe(@"_\s(.+)$");
        rule.IgnoreCase.ShouldBeFalse();
        rule.Separator.ShouldBe(" ");
        rule.SanitizePattern.ShouldBe(@"\d{4}");
        rule.SanitizeReplacement.ShouldBe("");
        rule.UnmappedTags.ShouldBe(UnmappedTagMode.Ignore);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{ \"Other\": [] }")]
    [InlineData("[]")]
    public void TryImport_NoRules_Fails(string json)
    {
        ExtractionRulesTransfer.TryImport(json, out _, out var error).ShouldBeFalse();
        error.ShouldNotBeEmpty();
    }
}
