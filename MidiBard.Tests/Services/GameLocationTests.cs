using MidiBard.RemoteControl;
using MidiBard.Util;

namespace MidiBard.Tests.Services;

public class GameLocationTests
{
    private static GameLocation OpenWorld(int? instance = null) => new(
        "Gilgamesh", "Aether", "Gilgamesh", "Limsa Lominsa Lower Decks", "La Noscea",
        instance, 9.53f, 11.24f, null, null, null, false, false);

    private static GameLocation HousePlot() => new(
        "Gilgamesh", "Aether", "Faerie", "Mist", "La Noscea",
        null, null, null, 5, 12, null, false, false);

    private static GameLocation Apartment() => new(
        "Gilgamesh", "Aether", "Gilgamesh", "Mist", "La Noscea",
        null, null, null, 5, null, 34, true, true);

    [Fact]
    public void Format_DefaultTemplate_OpenWorld_UsesCoords()
    {
        OpenWorld().Format(null).ShouldBe("Gilgamesh (Aether) · Limsa Lominsa Lower Decks · X 9.5, Y 11.2");
    }

    [Fact]
    public void Format_DefaultTemplate_HousePlot_UsesHousing()
    {
        HousePlot().Format(GameLocation.DefaultTemplate).ShouldBe("Gilgamesh (Aether) · Mist · Ward 5, Plot 12");
    }

    [Fact]
    public void Format_DefaultTemplate_Apartment_ShowsSubdivisionAndNumber()
    {
        Apartment().Format(GameLocation.DefaultTemplate).ShouldBe("Gilgamesh (Aether) · Mist · Ward 5, Subdivision, Apartment 34");
    }

    [Fact]
    public void Format_TokensAreCaseInsensitive()
    {
        OpenWorld().Format("{world}@{DATACENTER} {x}/{y}").ShouldBe("Gilgamesh@Aether 9.5/11.2");
    }

    [Fact]
    public void Format_UnknownToken_IsLeftVisible()
    {
        OpenWorld().Format("{World} {Wrold}").ShouldBe("Gilgamesh {Wrold}");
    }

    [Fact]
    public void Format_EmptyTokens_DropLeftoverSeparatorsAndParens()
    {
        // Indoors: no coords; not in housing: no ward -> {Location} empty
        var noCoords = OpenWorld() with { X = null, Y = null };
        noCoords.Format("{World} ({Instance}) · {Zone} · {Location}").ShouldBe("Gilgamesh · Limsa Lominsa Lower Decks");
    }

    [Fact]
    public void Format_Instance_WhenPresent()
    {
        OpenWorld(2).Format("{Zone} ({Instance})").ShouldBe("Limsa Lominsa Lower Decks (2)");
    }

    [Fact]
    public void Format_BlankTemplate_FallsBackToDefault()
    {
        HousePlot().Format("   ").ShouldBe(HousePlot().Format(GameLocation.DefaultTemplate));
    }

    [Fact]
    public void Options_Normalized_ClipsAndTrimsLocation()
    {
        var options = new SongRequestOptions
        {
            PerformanceLocation = "  " + new string('a', SongRequestOptions.MaxLocationLength + 10) + "  ",
            LocationTemplate = "  ",
        }.Normalized();

        options.PerformanceLocation!.Length.ShouldBe(SongRequestOptions.MaxLocationLength);
        options.LocationTemplate.ShouldBe(GameLocation.DefaultTemplate);
    }

    [Fact]
    public void Options_Normalized_EmptyLocation_BecomesNull()
    {
        new SongRequestOptions { PerformanceLocation = "   " }.Normalized().PerformanceLocation.ShouldBeNull();
    }
}
