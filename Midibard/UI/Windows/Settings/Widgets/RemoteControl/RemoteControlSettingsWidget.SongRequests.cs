using System;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.RemoteControl;

namespace MidiBard;

public sealed partial class RemoteControlSettingsWidget
{
    // Public song requests (/request) - behaviour and queue only; the URLs are in the endpoints table
    // and limits / cooldowns live on the admin page ("Manage requests" row).
    private void DrawSongRequestsSection(Configuration cfg)
    {
        var plugin = _plugin;
        var options = cfg.SongRequests ??= new SongRequestOptions();
        var pending = plugin.SongRequests.Queue.Count;

        var header = pending > 0 ? $"Song Requests ({pending} in queue)" : "Song Requests";
        using var card = ImUi.CollapsibleCard(header + "###RemoteSongRequestsHeader", FontAwesomeIcon.Inbox, defaultOpen: false);
        if (!card.Open) return;

        if (!cfg.RemoteControlEnabled)
            ImGui.TextDisabled(EnableServerFirstHint);

        using var disabled = ImRaii.Disabled(!cfg.RemoteControlEnabled);

        DrawSongRequestStatusLine(cfg);
        ImGui.Spacing();

        // Main switch, then its options indented under it (kept visible, greyed out while off)
        var enabled = options.Enabled;
        if (ImGui.Checkbox("Accept song requests##SongRequestsEnabled", ref enabled))
            UpdateSongRequestOptions(cfg, o => o.Enabled = enabled);
        ImUi.HelpMarker(
            "A public page (no token) where viewers browse the active playlist and request songs.\n" +
            "Requests play before the play-mode order, then the playlist resumes.");

        using (ImRaii.PushIndent())
        using (ImRaii.Disabled(!options.Enabled))
        {
            var paused = !options.AcceptingRequests;
            if (ImGui.Checkbox("Pause new requests##SongRequestsPaused", ref paused))
                UpdateSongRequestOptions(cfg, o => o.AcceptingRequests = !paused);
            ImUi.HelpMarker("The page stays online but viewers can't send new requests. The queue keeps playing.");

            var requestsOnly = options.RequestsOnly;
            if (ImGui.Checkbox("Play only requests##SongRequestsOnly", ref requestsOnly))
                UpdateSongRequestOptions(cfg, o => o.RequestsOnly = requestsOnly);
            ImUi.HelpMarker("When the request queue is empty, stop instead of continuing the playlist.");

            var autoPlay = options.AutoPlayRequests;
            if (ImGui.Checkbox("Auto-play requests##SongRequestsAutoPlay", ref autoPlay))
                UpdateSongRequestOptions(cfg, o => o.AutoPlayRequests = autoPlay);
            ImUi.HelpMarker(
                "When a request arrives and nothing is playing, load and start it on its own.\n" +
                "Starts an ensemble ready check when you lead a synchronized party, otherwise plays solo.");
        }

        ImGui.Spacing();

        // Queue
        ImGui.AlignTextToFramePadding();
        ImGui.Text("Queue:");
        ImGui.SameLine();
        if (pending == 0)
        {
            ImGui.TextDisabled("empty");
        }
        else
        {
            ImGui.TextUnformatted($"{pending} pending");
            ImGui.SameLine();
            if (ImUi.IconButton(FontAwesomeIcon.TrashAlt, "##SongRequestsClear", "Clear the request queue"))
                plugin.SongRequests.Queue.Clear();
        }

        ImGui.Spacing();
        DrawPerformanceLocation(cfg);
        ImGui.Spacing();

        if (ImGui.TreeNode("Embed on other sites##SongRequestEmbedNode"))
        {
            DrawSongRequestEmbedOrigins(cfg);
            ImGui.TreePop();
        }

        ImGui.Spacing();
    }

    // Status icon + text. The admin page (limits, cooldowns) is the "Manage requests" row of the endpoints table.
    private void DrawSongRequestStatusLine(Configuration cfg)
    {
        var (tooltip, state) = GetSongRequestState(cfg);
        DrawStatusIcon(tooltip, state);
        ImGui.SameLine();
        ImGui.TextUnformatted(tooltip);
    }

    // Sites allowed to show the public /request page inside an iframe (CSP frame-ancestors).
    private void DrawSongRequestEmbedOrigins(Configuration cfg)
    {
        ImGui.Text("Allow embedding the request page on");
        ImUi.HelpMarker(
            "Sites that may show the public /request page inside an iframe, e.g. https://example.com\n" +
            "Separate several sites with spaces or commas. Leave empty to block every iframe.\n" +
            "Only the /request page is affected: the controller and token pages can never be embedded.\n" +
            "https only (http is accepted for localhost). A wildcard such as https://*.example.com lets\n" +
            "every site under that domain embed the page - prefer the exact address.");

        var origins = cfg.SongRequestEmbedOrigins ?? string.Empty;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        if (ImGui.InputTextWithHint("##SongRequestEmbedOrigins", "https://example.com", ref origins, 1024))
            cfg.SongRequestEmbedOrigins = origins;
        if (ImGui.IsItemDeactivatedAfterEdit())
            _plugin.SaveConfig();

        if (string.IsNullOrWhiteSpace(cfg.SongRequestEmbedOrigins))
            return;

        // Show what is actually sent, so typos and rejected entries are visible.
        var policy = FrameAncestorsPolicy.Build(cfg.SongRequestEmbedOrigins);
        if (policy == FrameAncestorsPolicy.None)
            ImGui.TextColored(Style.Colors.Red, "No valid site - iframes stay blocked.");
        else
            ImGui.TextDisabled("frame-ancestors " + policy);
    }

    private void UpdateSongRequestOptions(Configuration cfg, Action<SongRequestOptions> change)
    {
        var options = (cfg.SongRequests ?? new SongRequestOptions()).Normalized();
        change(options);
        cfg.SongRequests = options;
        _plugin.SaveConfig();
        _plugin.SongRequests.Queue.NotifyChanged();
        _plugin.SongRequests.TryAutoStart();
    }
}
