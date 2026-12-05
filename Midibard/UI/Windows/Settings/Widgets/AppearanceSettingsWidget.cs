using System;
using System.Collections.Generic;
using System.Globalization;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

using MidiBard.Ipc;
using MidiBard.Resources;

namespace MidiBard;

internal sealed class AppearanceSettingsWidget : Widget
{
    // translated names of the built-in themes, by theme id
    private static CultureInfo? _labelsCulture;
    private static readonly Dictionary<string, string> BuiltInLabels = new();

    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }
    private WindowManager Windows { get; }
    private readonly ThemeEditor _themeEditor;

    public AppearanceSettingsWidget(Configuration config, IpcProvider ipcProvider, WindowManager windows)
    {
        Config = config;
        IpcProvider = ipcProvider;
        Windows = windows;
        _themeEditor = new ThemeEditor(Config, Config.Save)
        {
            DisplayName = theme => BuiltInLabels.GetValueOrDefault(theme.Id, theme.Name),
        };
    }

    // Entry point
    public override void Draw()
    {
        EnsureLabelsValid();
        var cfg = Config;

        using (ImUi.Card(Language.setting_appearance_ui_color, FontAwesomeIcon.Palette))
            DrawAccentColors(cfg);

        ImGui.Spacing();

        using (ImUi.Card("Window", FontAwesomeIcon.WindowMaximize))
            DrawWindowOptions(cfg);

        ImGui.Spacing();

        using (ImUi.Card(Language.setting_appearance_theme, FontAwesomeIcon.PaintBrush))
        {
            _themeEditor.DrawSelector();
            ImGui.Spacing();
            _themeEditor.DrawEditor();
        }
    }

    // Accent / UI colours
    private void DrawAccentColors(Configuration cfg)
    {
        ImGui.ColorEdit4("##ThemeColor", ref cfg.themeColor,
            ImGuiColorEditFlags.AlphaPreview | ImGuiColorEditFlags.AlphaBar);
        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.Undo, "##BtnResetUIColor", Language.common_action_reset))
        {
            cfg.themeColor = Style.Colors.Lavender;
            IpcProvider.SyncAllSettings();
        }

        ImGui.Spacing();
        ImGui.Text(Language.setting_appearance_played_song_color);
        ImGui.Spacing();
        ImGui.ColorEdit4("##PlayedSongColor", ref cfg.playedSongColor,
            ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.NoLabel);
        ImGui.SameLine();
        if (ImUi.IconButton(FontAwesomeIcon.Undo, "##BtnResetHighlightColor", Language.common_action_reset))
        {
            cfg.playedSongColor = Style.Colors.Cyan;
            IpcProvider.SyncAllSettings();
        }
    }

    private void DrawWindowOptions(Configuration cfg)
    {
        bool allowMovement = cfg.AllowMovement;
        if (ImGui.Checkbox(Language.setting_appearance_window_movement, ref allowMovement))
        {
            cfg.AllowMovement = allowMovement;
            Windows.Get<MainWindow>().UpdateWindowConfig();
        }

        bool allowResize = cfg.AllowResize;
        if (ImGui.Checkbox(Language.setting_appearance_window_resize, ref allowResize))
        {
            cfg.AllowResize = allowResize;
            Windows.Get<MainWindow>().UpdateWindowConfig();
        }
    }

    // Label cache init
    private static void EnsureLabelsValid()
    {
        if (_labelsCulture == Language.Culture) return;
        _labelsCulture = Language.Culture;

        string[] labels =
        [
            Language.theme_default, Language.theme_dark, Language.theme_modern_dark,
            Language.theme_light, Language.theme_ocean_fishing, Language.theme_deepblue,
            Language.theme_catnip, Language.theme_chocobo, Language.theme_dracula,
            Language.theme_neon, Language.theme_purple, Language.theme_wine,
            Language.theme_barbie_pink, Language.theme_cotton_candy, Language.theme_tropical,
            Language.theme_sunset, Language.theme_orange,
        ];

        BuiltInLabels.Clear();
        foreach (var variant in Enum.GetValues<ThemeVariant>())
            BuiltInLabels[MidiBardTheme.FromLegacyVariant(variant)] = labels[(int)variant];
    }
}
