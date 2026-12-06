using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace MidiBard;

/// <summary>What's new: opens on login after an update (see <see cref="Changelog"/>), and with /midibard changelog or from Settings > About.</summary>
internal class ChangelogWindow : ThemedWindow
{
    private readonly Configuration _config;

    public ChangelogWindow(Configuration config) : base($"{Plugin.Name} - What's new###MidiBardChangelogWindow")
    {
        _config = config;

        Size = ImGuiHelpers.ScaledVector2(560, 460);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 2;

        using (var child = ImRaii.Child("##ChangelogEntries", new Vector2(0, -footerHeight), false))
        {
            if (child)
            {
                for (var i = 0; i < Changelog.Entries.Length; i++)
                {
                    var entry = Changelog.Entries[i];
                    var flags = i == 0 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
                    if (ImGui.CollapsingHeader($"Version {entry.Version}  ({entry.Date})##Changelog{entry.Version}", flags))
                    {
                        DrawSection("Added", entry.Added, Style.Colors.Green);
                        DrawSection("Changed", entry.Changed, Style.Colors.Yellow);
                        DrawSection("Removed", entry.Removed, Style.Colors.Red);
                        ImGui.Spacing();
                    }
                }
            }
        }

        ImGui.Separator();
        ImGui.Spacing();

        var dontShow = !Changelog.HasUnseen(_config);
        if (ImGui.Checkbox("Don't show again until the next update", ref dontShow))
        {
            _config.LastSeenChangelogVersion = dontShow ? Changelog.Latest.Version : string.Empty;
            _config.Save();
        }
        ImUi.ToolTip($"Open it again at any time with {PluginCommandManager.Root} changelog or from Settings > About");

        ImGui.SameLine(ImGui.GetContentRegionMax().X - 80 * ImGuiHelpers.GlobalScale);
        if (ImGui.Button("Close##ChangelogClose", new Vector2(80 * ImGuiHelpers.GlobalScale, 0)))
            IsOpen = false;
    }

    private static void DrawSection(string title, string[] items, Vector4 color)
    {
        if (items.Length == 0)
            return;

        ImGui.Spacing();
        ImGui.TextColored(color, title);
        using var indent = ImRaii.PushIndent();
        foreach (var item in items)
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextWrapped(item);
        }
    }
}
