using System;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;

using MidiBard;
using MidiBard.Tests.Infrastructure;

using ZuneCommon.Extensions;
using ZuneCommon.Ui;

namespace MidiBard.Tests.UI;

/// <summary>
/// Themes moved from MidiBard's ThemeVariant/CustomThemeData to ZuneCommon's UiTheme.
/// Covers the configuration migration and importing theme strings exported by older versions.
/// </summary>
public class ThemeTests
{
    private const string MidiBardThemeId = "builtin:midibard";

    public ThemeTests() => DalamudTestSetup.Initialize();

    private static CustomThemeData LegacyTheme(string name = "Vibrant Synthwave") => new()
    {
        Name = name,
        WindowBg = new Vector4(0.1f, 0.2f, 0.3f, 0.9f),
        Text = new Vector4(1f, 1f, 1f, 1f),
        Button = new Vector4(0.8f, 0.2f, 0.5f, 1f),
        WindowRounding = 8f,
        FrameRounding = 4f,
        ScrollbarRounding = null,
    };

    [Fact]
    public void ToUiTheme_MapsEveryColorAndRounding()
    {
        var legacy = LegacyTheme();

        var theme = legacy.ToUiTheme();

        theme.Id.ShouldBe(legacy.Id);
        theme.Name.ShouldBe("Vibrant Synthwave");
        theme.Colors.Count.ShouldBe(55);
        theme.Colors[ImGuiCol.WindowBg].ShouldBe(legacy.WindowBg);
        theme.Colors[ImGuiCol.Text].ShouldBe(legacy.Text);
        theme.Colors[ImGuiCol.Button].ShouldBe(legacy.Button);
        theme.StyleVars[ImGuiStyleVar.WindowRounding].ShouldBe(8f);
        theme.StyleVars[ImGuiStyleVar.FrameRounding].ShouldBe(4f);
        theme.StyleVars.ContainsKey(ImGuiStyleVar.ScrollbarRounding).ShouldBeFalse();
    }

    [Theory]
    [InlineData(ThemeVariant.Default, MidiBardThemeId)]
    [InlineData(ThemeVariant.Dracula, "builtin:dracula")]
    [InlineData(ThemeVariant.BarbiePink, "builtin:barbie-pink")]
    public void MigrateThemes_BuiltInVariant_SelectsMatchingTheme(ThemeVariant variant, string expectedId)
    {
        var config = new Configuration { CurrentTheme = variant };

        config.MigrateThemes();

        config.SelectedThemeId.ShouldBe(expectedId);
        config.Themes.ShouldBeEmpty();
    }

    [Fact]
    public void MigrateThemes_EveryVariant_ResolvesToAnExistingTheme()
    {
        ThemeManager.Initialize(new Configuration(), [MidiBardTheme.Theme], MidiBardTheme.Id);

        foreach (var variant in Enum.GetValues<ThemeVariant>())
            ThemeManager.Find(MidiBardTheme.FromLegacyVariant(variant)).ShouldNotBeNull(variant.ToString());
    }

    [Fact]
    public void MigrateThemes_SelectedCustomTheme_IsConvertedAndSelected()
    {
        var legacy = LegacyTheme();
        var config = new Configuration
        {
            CurrentTheme = ThemeVariant.Dracula,
            SelectedCustomThemeId = legacy.Id,
            LegacyCustomThemes = [legacy, LegacyTheme("Other")],
        };

        config.MigrateThemes();

        config.SelectedThemeId.ShouldBe(legacy.Id);
        config.Themes.Select(t => t.Name).ShouldBe(["Vibrant Synthwave", "Other"]);
        config.Themes[0].Colors[ImGuiCol.Button].ShouldBe(legacy.Button);
    }

    [Fact]
    public void MigrateThemes_AlreadyMigrated_DoesNothing()
    {
        var config = new Configuration
        {
            SelectedThemeId = "builtin:nord",
            CurrentTheme = ThemeVariant.Dracula,
            LegacyCustomThemes = [LegacyTheme()],
        };

        config.MigrateThemes();

        config.SelectedThemeId.ShouldBe("builtin:nord");
        config.Themes.ShouldBeEmpty();
    }

    [Fact]
    public void MigrateThemes_LegacyConfigJson_LoadsAndMigrates()
    {
        // shape of a config saved by older versions (no SelectedThemeId / Themes)
        var legacy = LegacyTheme();
        var json = $$"""
            {
              "CurrentTheme": 8,
              "SelectedCustomThemeId": "{{legacy.Id}}",
              "CustomThemes": [{{Newtonsoft.Json.JsonConvert.SerializeObject(legacy)}}]
            }
            """;

        var config = Newtonsoft.Json.JsonConvert.DeserializeObject<Configuration>(json)!;
        config.MigrateThemes();

        config.SelectedThemeId.ShouldBe(legacy.Id);
        config.Themes.ShouldHaveSingleItem().Name.ShouldBe("Vibrant Synthwave");
    }

    [Fact]
    public void Import_LegacyExportString_UsesLegacyImport()
    {
        var legacy = LegacyTheme();
        var exported = Newtonsoft.Json.JsonConvert.SerializeObject(legacy).Compress(); // old ExportToString format
        var editor = new ThemeEditor(new Configuration(), () => { }) { LegacyImport = CustomThemeData.FromLegacyJson };

        var imported = editor.Import(exported);

        imported.Id.ShouldNotBe(legacy.Id); // fresh id
        imported.Name.ShouldBe("Vibrant Synthwave");
        imported.Colors[ImGuiCol.WindowBg].ShouldBe(legacy.WindowBg);
        imported.StyleVars[ImGuiStyleVar.WindowRounding].ShouldBe(8f);
    }

    [Fact]
    public void Import_UiThemeExportString_RoundTrips()
    {
        var theme = new UiTheme { Name = "New Format" };
        theme.Colors[ImGuiCol.Text] = new Vector4(0.5f, 0.5f, 0.5f, 1f);
        var editor = new ThemeEditor(new Configuration(), () => { }) { LegacyImport = CustomThemeData.FromLegacyJson };

        var imported = editor.Import($"```\n{theme.ExportToString()}\n```");

        imported.Name.ShouldBe("New Format");
        imported.Colors.ShouldHaveSingleItem().Value.ShouldBe(new Vector4(0.5f, 0.5f, 0.5f, 1f));
    }

    [Fact]
    public void Import_EmptyOrInvalid_Throws()
    {
        var editor = new ThemeEditor(new Configuration(), () => { }) { LegacyImport = CustomThemeData.FromLegacyJson };

        Should.Throw<ArgumentException>(() => editor.Import("   "));
        Should.Throw<Exception>(() => editor.Import("not-valid-base64-or-json!@#$%"));
    }
}
