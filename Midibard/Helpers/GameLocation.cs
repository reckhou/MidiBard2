using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MidiBard.Util;

/// <summary>
/// Where the local player is, as plain values. Read from the game by <see cref="GameLocationReader"/>;
/// turned into text by <see cref="Format"/> with {Token} placeholders.
/// </summary>
/// <param name="Ward">1-based residential ward, null outside housing.</param>
/// <param name="Plot">1-based plot, null when not on / inside a plot.</param>
/// <param name="Room">Apartment or FC room number, null when none.</param>
/// <param name="IsApartment">Inside or at an apartment building.</param>
/// <param name="IsSubdivision">In the ward's subdivision.</param>
/// <param name="X">Map X coordinate as the game shows it, null when not available (e.g. indoors).</param>
public sealed record GameLocation(
    string World,
    string DataCenter,
    string HomeWorld,
    string Zone,
    string Region,
    int? Instance,
    float? X,
    float? Y,
    int? Ward,
    int? Plot,
    int? Room,
    bool IsApartment,
    bool IsSubdivision)
{
    public const string DefaultTemplate = "{DataCenter}, {World}, {Zone}, {Location}";

    /// <summary>Tokens and what they become, for the settings tooltip.</summary>
    public static readonly IReadOnlyList<(string Token, string Description)> Tokens =
    [
        ("{World}", "Current world, e.g. Gilgamesh"),
        ("{DataCenter}", "Data center of the current world, e.g. Aether"),
        ("{HomeWorld}", "Your home world"),
        ("{Zone}", "Map / zone name, e.g. Mist or Limsa Lominsa Lower Decks"),
        ("{Region}", "Region of the zone, e.g. La Noscea"),
        ("{Instance}", "Instance number (empty when the zone has no instances)"),
        ("{X} {Y}", "Map coordinates, e.g. 9.5 and 11.2"),
        ("{Coords}", "X 9.5, Y 11.2 (empty indoors)"),
        ("{Ward} {Plot} {Room}", "Housing numbers (empty when not in housing)"),
        ("{Housing}", "Ward 5, Plot 12 / Ward 5, Subdivision, Apartment 34 (empty outside housing)"),
        ("{Location}", "{Housing} when in housing, otherwise {Coords}"),
    ];

    public string Coords => X is { } x && Y is { } y
        ? $"X {FormatCoord(x)}, Y {FormatCoord(y)}"
        : string.Empty;

    public string Housing
    {
        get
        {
            if (Ward is not { } ward)
                return string.Empty;

            var parts = new List<string> { $"Ward {ward}" };
            if (IsSubdivision)
                parts.Add("Subdivision");
            if (IsApartment)
            {
                parts.Add(Room is { } apartment ? $"Apartment {apartment}" : "Apartments");
            }
            else if (Plot is { } plot)
            {
                parts.Add($"Plot {plot}");
                if (Room is { } room)
                    parts.Add($"Room {room}");
            }
            return string.Join(", ", parts);
        }
    }

    public string Location => Housing is { Length: > 0 } housing ? housing : Coords;

    /// <summary>
    /// Replaces the {Token} placeholders (case-insensitive), then tidies what empty tokens leave behind:
    /// empty parentheses, doubled separators and separators at either end.
    /// </summary>
    public string Format(string? template)
    {
        if (string.IsNullOrWhiteSpace(template))
            template = DefaultTemplate;

        var values = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
        {
            ["World"] = World,
            ["DataCenter"] = DataCenter,
            ["HomeWorld"] = HomeWorld,
            ["Zone"] = Zone,
            ["Region"] = Region,
            ["Instance"] = Instance?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["X"] = X is { } x ? FormatCoord(x) : string.Empty,
            ["Y"] = Y is { } y ? FormatCoord(y) : string.Empty,
            ["Coords"] = Coords,
            ["Ward"] = Ward?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["Plot"] = Plot?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["Room"] = Room?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["Housing"] = Housing,
            ["Location"] = Location,
        };

        // Unknown tokens are left as typed, so a typo stays visible in the preview.
        var text = TokenPattern.Replace(template, m =>
            values.TryGetValue(m.Groups[1].Value, out var value) ? value : m.Value);

        return Tidy(text);
    }

    private static readonly Regex TokenPattern = new(@"\{(\w+)\}", RegexOptions.Compiled);
    private static readonly Regex EmptyParens = new(@"\(\s*\)|\[\s*\]", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s{2,}", RegexOptions.Compiled);
    private static readonly Regex SpaceBeforeComma = new(@"\s+,", RegexOptions.Compiled);
    private static readonly Regex RepeatedSeparator = new(@"([·•|,/–-])(\s*\1)+", RegexOptions.Compiled);
    private const string EdgeChars = " ·•|,/–-";

    private static string Tidy(string text)
    {
        text = EmptyParens.Replace(text, string.Empty);
        text = Spaces.Replace(text, " ");
        text = SpaceBeforeComma.Replace(text, ",");
        text = RepeatedSeparator.Replace(text, "$1");
        return text.Trim(EdgeChars.ToCharArray());
    }

    private static string FormatCoord(float value) => value.ToString("0.0", CultureInfo.InvariantCulture);
}
