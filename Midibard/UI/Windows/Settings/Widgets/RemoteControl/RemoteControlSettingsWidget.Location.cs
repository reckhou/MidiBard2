using System.Linq;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.RemoteControl;
using MidiBard.Util;

namespace MidiBard;

public sealed partial class RemoteControlSettingsWidget
{
    private static readonly string LocationTokensHelp =
        "Build the location text from where your character is.\n" +
        "Tokens are replaced when you press the location button:\n\n" +
        string.Join("\n", GameLocation.Tokens.Select(t => $"{t.Token,-22} {t.Description}")) +
        "\n\nEmpty tokens are dropped together with leftover separators and empty ( ).\n" +
        "Default: " + GameLocation.DefaultTemplate;

    // Where the performance happens: free text shown on the public page, filled on demand from the game.
    private void DrawPerformanceLocation(Configuration cfg)
    {
        var options = cfg.SongRequests ??= new SongRequestOptions();
        var loggedIn = DalamudApi.ObjectTable.LocalPlayer != null;

        ImGui.Text("Performance location");
        ImGuiUtil.HelpMarker("Tells viewers where to come and watch.");

        var buttonWidth = ImGui.GetFrameHeight();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var location = options.PerformanceLocation ?? string.Empty;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - buttonWidth - spacing);
        if (ImGui.InputTextWithHint("##SongRequestLocation", "e.g. Gilgamesh · Mist, Ward 5, Plot 12",
                ref location, SongRequestOptions.MaxLocationLength))
            options.PerformanceLocation = location;
        if (ImGui.IsItemDeactivatedAfterEdit())
            CommitLocationOptions(cfg);

        ImGui.SameLine();
        using (ImRaii.Disabled(!loggedIn))
        {
            if (ImGuiUtil.IconButton(FontAwesomeIcon.MapMarkerAlt, "##SongRequestLocationFill",
                    loggedIn ? "Fill with your current location (uses the format below)" : "Log in to read your location"))
            {
                var current = GameLocationReader.GetCurrent();
                if (current != null)
                {
                    options.PerformanceLocation = current.Format(options.LocationTemplate);
                    CommitLocationOptions(cfg);
                }
            }
        }

        var show = options.ShowLocationOnPage;
        if (ImGui.Checkbox("Show on the request page##SongRequestLocationShow", ref show))
        {
            options.ShowLocationOnPage = show;
            CommitLocationOptions(cfg);
        }
        ImGuiUtil.HelpMarker("Hide it between performances without losing the text.");

        if (ImGui.TreeNode("Location format##SongRequestLocationFormat"))
        {
            DrawLocationTemplate(cfg, loggedIn);
            ImGui.TreePop();
        }
    }

    private void DrawLocationTemplate(Configuration cfg, bool loggedIn)
    {
        var options = cfg.SongRequests!;
        var template = options.LocationTemplate;
        var buttonWidth = ImGui.GetFrameHeight();
        var spacing = ImGui.GetStyle().ItemSpacing.X;

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - buttonWidth * 2 - spacing * 2);
        if (ImGui.InputTextWithHint("##SongRequestLocationTemplate", GameLocation.DefaultTemplate,
                ref template, SongRequestOptions.MaxLocationTemplateLength))
            options.LocationTemplate = template;
        if (ImGui.IsItemDeactivatedAfterEdit())
            CommitLocationOptions(cfg);

        ImGui.SameLine();
        using (ImRaii.Disabled(options.LocationTemplate == GameLocation.DefaultTemplate))
        {
            if (ImGuiUtil.IconButton(FontAwesomeIcon.Undo, "##SongRequestLocationTemplateReset", "Reset to the default format"))
            {
                options.LocationTemplate = GameLocation.DefaultTemplate;
                CommitLocationOptions(cfg);
            }
        }

        ImGuiUtil.HelpMarker(LocationTokensHelp);

        // Live preview with the current location, so the format can be tuned before filling the field.
        var preview = loggedIn ? GameLocationReader.GetCurrent()?.Format(options.LocationTemplate) : null;
        ImGui.TextDisabled("Preview:");
        ImGui.SameLine();
        if (preview != null)
            ImGui.TextWrapped(preview);
        else
            ImGui.TextDisabled("log in to preview");
    }

    // Location edits only change text shown on the page: normalize, save and refresh the page, no auto-start.
    private void CommitLocationOptions(Configuration cfg)
    {
        cfg.SongRequests = (cfg.SongRequests ?? new SongRequestOptions()).Normalized();
        _plugin.SaveConfig();
        _plugin.SongRequests.Queue.NotifyChanged();
    }
}
