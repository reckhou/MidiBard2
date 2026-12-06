using System.Linq;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

using MidiBard.Ipc;
using MidiBard.Resources;

namespace MidiBard;

internal sealed class GeneralSettingsWidget : Widget
{
    private static readonly (string Label, string Code)[] UiLanguages =
    [
        ("English",  "en"),
        ("简体中文",  "zh-Hans"),
        ("繁體中文",  "zh-Hant"),
        ("日本語",    "ja"),
        ("Deutsch",  "de"),
    ];

    private static readonly string[] UiLangLabels = UiLanguages.Select(l => l.Label).ToArray();

    private static int GetLangIndex(string code)
    {
        for (int i = 0; i < UiLanguages.Length; i++)
            if (UiLanguages[i].Code == code) return i;
        return 0;
    }

    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }

    public GeneralSettingsWidget(Configuration config, IpcProvider ipcProvider)
    {
        Config = config;
        IpcProvider = ipcProvider;
    }

    public override void Draw()
    {
        var cfg = Config;

        using (ImUi.Card(Language.setting_general_title, FontAwesomeIcon.Cog))
        {
            if (ImGui.Checkbox(Language.setting_general_w32_file_dialog, ref cfg.useLegacyFileDialog))
                IpcProvider.SyncAllSettings();
            ImUi.ToolTip(Language.setting_general_w32_file_dialog_tooltip);

            if (ImGui.Checkbox(Language.setting_general_save_config_after_sync, ref cfg.SaveConfigAfterSync))
                IpcProvider.SyncAllSettings();
            ImUi.HelpMarker(Language.setting_general_save_config_after_sync_tooltip);
        }

        ImGui.Spacing();

        using (ImUi.Card("Plugin Window", FontAwesomeIcon.WindowMaximize))
        {
            if (ImGui.Checkbox(Language.setting_general_auto_open_startup, ref cfg.OpenOnStartup))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_general_auto_open_performing, ref cfg.AutoOpenPlayerWhenPerforming))
                IpcProvider.SyncAllSettings();

            if (ImGui.Checkbox(Language.setting_general_auto_close_performing, ref cfg.AutoClosePlayerWhenPerforming))
                IpcProvider.SyncAllSettings();
        }

        ImGui.Spacing();

        using (ImUi.Card(Language.setting_general_language_label, FontAwesomeIcon.Language))
        {
            int uiLangIndex = GetLangIndex(cfg.UiLanguage);
            ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
            if (ImGui.Combo("##settingUiLang", ref uiLangIndex, UiLangLabels, UiLangLabels.Length))
            {
                cfg.UiLanguage = UiLanguages[uiLangIndex].Code;
                Plugin.OnLanguageChange(cfg.UiLanguage);
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.Button(Language.setting_general_open_plugin_folder))
            WindowsApi.OpenFolder(DalamudApi.PluginInterface.ConfigDirectory.FullName);

        ImGui.SameLine();
        if (ImGui.Button(Language.setting_general_open_plugin_config_file))
            WindowsApi.OpenFile(DalamudApi.PluginInterface.ConfigFile.FullName);
    }
}
