using System;
using System.Numerics;

using Dalamud.Bindings.ImGui;

namespace MidiBard;

/// <summary>Built-in theme choice of configurations before <see cref="UiTheme"/> (kept to migrate them).</summary>
public enum ThemeVariant
{
    Default = 0,
    Dark = 1,
    ModernDark = 2,
    Light = 3,
    OceanFishing = 4,
    DeepBlue = 5,
    Catnip = 6,
    Chocobo = 7,
    Dracula = 8,
    Neon = 9,
    Purple = 10,
    Wine = 11,
    BarbiePink = 12,
    CottonCandy = 13,
    Tropical = 14,
    Sunset = 15,
    Orange = 16,
}

/// <summary>
/// Custom theme format of configurations before <see cref="UiTheme"/>. Only read, to migrate them
/// (see <c>Configuration.MigrateThemes</c>); property names match <see cref="ImGuiCol"/> names.
/// </summary>
public class CustomThemeData
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "Custom Theme";

    public Vector4 Text { get; set; }
    public Vector4 TextDisabled { get; set; }
    public Vector4 TextSelectedBg { get; set; }
    public Vector4 WindowBg { get; set; }
    public Vector4 MenuBarBg { get; set; }
    public Vector4 ChildBg { get; set; }
    public Vector4 PopupBg { get; set; }
    public Vector4 Border { get; set; }
    public Vector4 BorderShadow { get; set; }
    public Vector4 FrameBg { get; set; }
    public Vector4 FrameBgHovered { get; set; }
    public Vector4 FrameBgActive { get; set; }
    public Vector4 TitleBg { get; set; }
    public Vector4 TitleBgActive { get; set; }
    public Vector4 TitleBgCollapsed { get; set; }
    public Vector4 ScrollbarBg { get; set; }
    public Vector4 ScrollbarGrab { get; set; }
    public Vector4 ScrollbarGrabHovered { get; set; }
    public Vector4 ScrollbarGrabActive { get; set; }
    public Vector4 CheckMark { get; set; }
    public Vector4 SliderGrab { get; set; }
    public Vector4 SliderGrabActive { get; set; }
    public Vector4 Button { get; set; }
    public Vector4 ButtonHovered { get; set; }
    public Vector4 ButtonActive { get; set; }
    public Vector4 Header { get; set; }
    public Vector4 HeaderHovered { get; set; }
    public Vector4 HeaderActive { get; set; }
    public Vector4 Separator { get; set; }
    public Vector4 SeparatorHovered { get; set; }
    public Vector4 SeparatorActive { get; set; }
    public Vector4 ResizeGrip { get; set; }
    public Vector4 ResizeGripHovered { get; set; }
    public Vector4 ResizeGripActive { get; set; }
    public Vector4 Tab { get; set; }
    public Vector4 TabHovered { get; set; }
    public Vector4 TabActive { get; set; }
    public Vector4 TabUnfocused { get; set; }
    public Vector4 TabUnfocusedActive { get; set; }
    public Vector4 DockingPreview { get; set; }
    public Vector4 DockingEmptyBg { get; set; }
    public Vector4 PlotLines { get; set; }
    public Vector4 PlotLinesHovered { get; set; }
    public Vector4 PlotHistogram { get; set; }
    public Vector4 PlotHistogramHovered { get; set; }
    public Vector4 TableHeaderBg { get; set; }
    public Vector4 TableBorderStrong { get; set; }
    public Vector4 TableBorderLight { get; set; }
    public Vector4 TableRowBg { get; set; }
    public Vector4 TableRowBgAlt { get; set; }
    public Vector4 NavHighlight { get; set; }
    public Vector4 NavWindowingHighlight { get; set; }
    public Vector4 NavWindowingDimBg { get; set; }
    public Vector4 DragDropTarget { get; set; }
    public Vector4 ModalWindowDimBg { get; set; }

    public float? WindowRounding;
    public float? FrameRounding;
    public float? ScrollbarRounding;

    /// <summary>
    /// Reads a theme exported by older MidiBard versions (the JSON inside the export string); null when it is not one.
    /// Used as <see cref="ThemeEditor.LegacyImport"/>.
    /// </summary>
    public static UiTheme? FromLegacyJson(string json)
    {
        var legacy = Newtonsoft.Json.JsonConvert.DeserializeObject<CustomThemeData>(json);
        if (legacy == null || legacy.Text == default && legacy.WindowBg == default && legacy.Button == default)
            return null;

        return legacy.ToUiTheme();
    }

    /// <summary>Converts to a <see cref="UiTheme"/> with the same id, overriding every color.</summary>
    public UiTheme ToUiTheme()
    {
        var theme = new UiTheme { Id = Id, Name = Name };
        foreach (var property in typeof(CustomThemeData).GetProperties())
        {
            if (property.PropertyType == typeof(Vector4) && Enum.TryParse<ImGuiCol>(property.Name, out var col))
                theme.Colors[col] = (Vector4)property.GetValue(this)!;
        }

        if (WindowRounding is { } window) theme.StyleVars[ImGuiStyleVar.WindowRounding] = window;
        if (FrameRounding is { } frame) theme.StyleVars[ImGuiStyleVar.FrameRounding] = frame;
        if (ScrollbarRounding is { } scrollbar) theme.StyleVars[ImGuiStyleVar.ScrollbarRounding] = scrollbar;
        return theme;
    }
}
