using System.Collections.Generic;
using System.Numerics;

using Dalamud.Bindings.ImGui;

namespace MidiBard;

/// <summary>
/// MidiBard's own look (the former <c>ThemeVariant.Default</c>), registered as a plugin built-in theme
/// and used as the default and fallback theme.
/// </summary>
internal static class MidiBardTheme
{
    public const string Id = UiTheme.BuiltInPrefix + "midibard";

    public static readonly UiTheme Theme = new()
    {
        Id = Id,
        Name = "MidiBard",
        IsBuiltIn = true,
        Colors = new Dictionary<ImGuiCol, Vector4>
        {
            [ImGuiCol.Text] = new(1f, 1f, 1f, 1f),
            [ImGuiCol.TextDisabled] = new(0.5f, 0.5f, 0.5f, 1f),
            [ImGuiCol.TextSelectedBg] = new(0.26f, 0.59f, 0.98f, 0.35f),
            [ImGuiCol.WindowBg] = new(0.06f, 0.06f, 0.06f, 0.93f),
            [ImGuiCol.MenuBarBg] = new(0.14f, 0.14f, 0.14f, 1f),
            [ImGuiCol.ChildBg] = new(0f, 0f, 0f, 0f),
            [ImGuiCol.PopupBg] = new(0.08f, 0.08f, 0.08f, 0.94f),
            [ImGuiCol.Border] = new(0.43f, 0.43f, 0.5f, 0.5f),
            [ImGuiCol.BorderShadow] = new(0f, 0f, 0f, 0f),
            [ImGuiCol.FrameBg] = new(0.29f, 0.29f, 0.29f, 0.54f),
            [ImGuiCol.FrameBgHovered] = new(0.54f, 0.54f, 0.54f, 0.4f),
            [ImGuiCol.FrameBgActive] = new(0.64f, 0.64f, 0.64f, 0.67f),
            [ImGuiCol.TitleBg] = new(0.022624433f, 0.022624206f, 0.022624206f, 0.85067874f),
            [ImGuiCol.TitleBgActive] = new(0.38914025f, 0.10917056f, 0.10917056f, 0.8280543f),
            [ImGuiCol.TitleBgCollapsed] = new(0f, 0f, 0f, 0.51f),
            [ImGuiCol.ScrollbarBg] = new(0f, 0f, 0f, 0f),
            [ImGuiCol.ScrollbarGrab] = new(0.31f, 0.31f, 0.31f, 1f),
            [ImGuiCol.ScrollbarGrabHovered] = new(0.41f, 0.41f, 0.41f, 1f),
            [ImGuiCol.ScrollbarGrabActive] = new(0.51f, 0.51f, 0.51f, 1f),
            [ImGuiCol.CheckMark] = new(0.86f, 0.86f, 0.86f, 1f),
            [ImGuiCol.SliderGrab] = new(0.54f, 0.54f, 0.54f, 1f),
            [ImGuiCol.SliderGrabActive] = new(0.67f, 0.67f, 0.67f, 1f),
            [ImGuiCol.Button] = new(0.71f, 0.71f, 0.71f, 0.4f),
            [ImGuiCol.ButtonHovered] = new(0.3647059f, 0.078431375f, 0.078431375f, 0.94509804f),
            [ImGuiCol.ButtonActive] = new(0.48416287f, 0.10077597f, 0.10077597f, 0.94509804f),
            [ImGuiCol.Header] = new(0.59f, 0.59f, 0.59f, 0.31f),
            [ImGuiCol.HeaderHovered] = new(0.5f, 0.5f, 0.5f, 0.8f),
            [ImGuiCol.HeaderActive] = new(0.6f, 0.6f, 0.6f, 1f),
            [ImGuiCol.Separator] = new(0.43f, 0.43f, 0.5f, 0.5f),
            [ImGuiCol.SeparatorHovered] = new(0.3647059f, 0.078431375f, 0.078431375f, 0.78280544f),
            [ImGuiCol.SeparatorActive] = new(0.3647059f, 0.078431375f, 0.078431375f, 0.94509804f),
            [ImGuiCol.ResizeGrip] = new(0.79f, 0.79f, 0.79f, 0.25f),
            [ImGuiCol.ResizeGripHovered] = new(0.78f, 0.78f, 0.78f, 0.67f),
            [ImGuiCol.ResizeGripActive] = new(0.3647059f, 0.078431375f, 0.078431375f, 0.94509804f),
            [ImGuiCol.Tab] = new(0.23f, 0.23f, 0.23f, 0.86f),
            [ImGuiCol.TabHovered] = new(0.58371043f, 0.30374074f, 0.30374074f, 0.7647059f),
            [ImGuiCol.TabActive] = new(0.47963798f, 0.15843244f, 0.15843244f, 0.7647059f),
            [ImGuiCol.TabUnfocused] = new(0.068f, 0.10199998f, 0.14800003f, 0.9724f),
            [ImGuiCol.TabUnfocusedActive] = new(0.13599998f, 0.26199996f, 0.424f, 1f),
            [ImGuiCol.DockingPreview] = new(0.26f, 0.59f, 0.98f, 0.7f),
            [ImGuiCol.DockingEmptyBg] = new(0.2f, 0.2f, 0.2f, 1f),
            [ImGuiCol.PlotLines] = new(0.61f, 0.61f, 0.61f, 1f),
            [ImGuiCol.PlotLinesHovered] = new(1f, 0.43f, 0.35f, 1f),
            [ImGuiCol.PlotHistogram] = new(0.9f, 0.7f, 0f, 1f),
            [ImGuiCol.PlotHistogramHovered] = new(1f, 0.6f, 0f, 1f),
            [ImGuiCol.TableHeaderBg] = new(0.19f, 0.19f, 0.2f, 1f),
            [ImGuiCol.TableBorderStrong] = new(0.31f, 0.31f, 0.35f, 1f),
            [ImGuiCol.TableBorderLight] = new(0.23f, 0.23f, 0.25f, 1f),
            [ImGuiCol.TableRowBg] = new(0f, 0f, 0f, 0f),
            [ImGuiCol.TableRowBgAlt] = new(1f, 1f, 1f, 0.06f),
            [ImGuiCol.NavHighlight] = new(0.26f, 0.59f, 0.98f, 1f),
            [ImGuiCol.NavWindowingHighlight] = new(1f, 1f, 1f, 0.7f),
            [ImGuiCol.NavWindowingDimBg] = new(0.8f, 0.8f, 0.8f, 0.2f),
            [ImGuiCol.DragDropTarget] = new(1f, 1f, 0f, 0.9f),
            [ImGuiCol.ModalWindowDimBg] = new(0.8f, 0.8f, 0.8f, 0.35f),
        },
    };

    /// <summary>Id of the theme that replaces a former <see cref="ThemeVariant"/>.</summary>
    public static string FromLegacyVariant(ThemeVariant variant) => variant switch
    {
        ThemeVariant.Dark => UiTheme.BuiltInPrefix + "dark",
        ThemeVariant.ModernDark => UiTheme.BuiltInPrefix + "modern-dark",
        ThemeVariant.Light => UiTheme.BuiltInPrefix + "light",
        ThemeVariant.OceanFishing => UiTheme.BuiltInPrefix + "ocean-fishing",
        ThemeVariant.DeepBlue => UiTheme.BuiltInPrefix + "deep-blue",
        ThemeVariant.Catnip => UiTheme.BuiltInPrefix + "catnip",
        ThemeVariant.Chocobo => UiTheme.BuiltInPrefix + "chocobo",
        ThemeVariant.Dracula => UiTheme.BuiltInPrefix + "dracula",
        ThemeVariant.Neon => UiTheme.BuiltInPrefix + "neon",
        ThemeVariant.Purple => UiTheme.BuiltInPrefix + "purple",
        ThemeVariant.Wine => UiTheme.BuiltInPrefix + "wine",
        ThemeVariant.BarbiePink => UiTheme.BuiltInPrefix + "barbie-pink",
        ThemeVariant.CottonCandy => UiTheme.BuiltInPrefix + "cotton-candy",
        ThemeVariant.Tropical => UiTheme.BuiltInPrefix + "tropical",
        ThemeVariant.Sunset => UiTheme.BuiltInPrefix + "sunset",
        ThemeVariant.Orange => UiTheme.BuiltInPrefix + "orange",
        _ => Id,
    };
}
