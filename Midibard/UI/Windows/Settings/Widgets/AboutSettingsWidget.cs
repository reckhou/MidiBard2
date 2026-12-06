using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace MidiBard;

/// <summary>About the plugin: version and link.</summary>
internal sealed class AboutSettingsWidget : Widget
{
    private readonly WindowManager _windows;

    public AboutSettingsWidget(WindowManager windows)
    {
        _windows = windows;
    }

    public override void Draw()
    {
        using (ImUi.Card(Plugin.Name, FontAwesomeIcon.InfoCircle))
        {
            ImGui.TextUnformatted($"Version {Plugin.Version}");
            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.Bullhorn, "##ShowChangelogBtn", $"What's new ({PluginCommandManager.Root} changelog)"))
                _windows.Toggle<ChangelogWindow>();
            ImGui.Spacing();
            DrawLinks();
        }
    }

    private static void DrawLinks()
    {
        using (ImRaii.PushColor(ImGuiCol.Button, Style.Components.ButtonDiscordNormal)
        .Push(ImGuiCol.ButtonActive, Style.Components.ButtonDiscordActive)
        .Push(ImGuiCol.ButtonHovered, Style.Components.ButtonDiscordHovered))
        {
            if (ImGui.Button(" Join Discord "))
                WindowsApi.OpenUrl("https://discord.gg/ejGt2mXHJM");
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Button, Style.Components.ButtonKofiNormal)
        .Push(ImGuiCol.ButtonActive, Style.Components.ButtonKofiActive)
        .Push(ImGuiCol.ButtonHovered, Style.Components.ButtonKofiHovered))
        {
            if (ImGui.Button(" Support us on Ko-fi! "))
                WindowsApi.OpenUrl("https://ko-fi.com/midibard");
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Button, Style.Components.ButtonWebsiteNormal)
        .Push(ImGuiCol.ButtonActive, Style.Components.ButtonWebsiteActive)
        .Push(ImGuiCol.ButtonHovered, Style.Components.ButtonWebsiteHovered))
        {
            if (ImGui.Button(" MidiBard.org "))
                WindowsApi.OpenUrl("https://midibard.org/");
        }
    }
}
