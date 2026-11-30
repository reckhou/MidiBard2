using System;
using System.Collections.Generic;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.RemoteControl;
using MidiBard.Resources;
using MidiBard.Util;

namespace MidiBard;

public sealed partial class RemoteControlSettingsWidget
{
    /// <summary>One page served by the remote control server, reached locally or through the tunnel.</summary>
    /// <param name="Url">Shown and copied; null while the tunnel has no public URL yet.</param>
    /// <param name="OpenUrl">Opened in the browser (carries the token when the page needs it).</param>
    /// <param name="AccessUrl">Copy-with-token link; null hides the button.</param>
    /// <param name="Dimmed">Feature behind the page is off - row is shown greyed out.</param>
    private readonly record struct Endpoint(
        string Name,
        bool IsPublic,
        string? Url,
        string? OpenUrl,
        string? AccessUrl,
        string StatusTooltip,
        bool Green,
        bool Yellow,
        bool Dimmed = false);

    // Every page of the server in one table: controller, API docs and song request pages.
    private void DrawEndpointsTable(Configuration cfg)
    {
        var endpoints = BuildEndpoints(cfg);

        using var table = ImRaii.Table("##RemoteEndpointsTable", 5,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit);
        if (!table) return;

        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 40);
        ImGui.TableSetupColumn("Page", ImGuiTableColumnFlags.WidthFixed, 110);
        ImGui.TableSetupColumn("##via", ImGuiTableColumnFlags.WidthFixed, 20);
        ImGui.TableSetupColumn("URL", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, 110);
        ImGui.TableHeadersRow();

        for (var i = 0; i < endpoints.Count; i++)
        {
            var e = endpoints[i];
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            DrawStatusIcon(e.StatusTooltip, e.Green, e.Yellow);

            using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled), e.Dimmed))
            {
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(e.Name);

                ImGui.TableNextColumn();
                using (ImRaii.PushFont(UiBuilder.IconFont))
                    ImGui.TextUnformatted((e.IsPublic ? FontAwesomeIcon.Globe : FontAwesomeIcon.Home).ToIconString());
                if (ImGui.IsItemHovered())
                    ImGuiUtil.ToolTip(e.IsPublic ? "Public, through the tunnel" : "Local, this computer only");

                ImGui.TableNextColumn();
                if (e.Url != null) ImGui.TextUnformatted(e.Url);
                else ImGui.TextDisabled("-");
            }

            ImGui.TableNextColumn();
            DrawUrlActions($"##Endpoint{i}", e.Url, e.OpenUrl, e.AccessUrl);
        }
    }

    private List<Endpoint> BuildEndpoints(Configuration cfg)
    {
        var plugin = Context.Plugin;
        var options = cfg.SongRequests ?? new SongRequestOptions();
        var hasToken = !string.IsNullOrWhiteSpace(cfg.RemoteControlToken);
        var encodedToken = hasToken ? Uri.EscapeDataString(cfg.RemoteControlToken) : "";

        // Server
        var serverStatus = plugin.RemoteControlStatus;
        var serverOk = plugin.RemoteControlServer?.IsListening == true;
        var localBase = $"http://localhost:{cfg.RemoteControlPort}";
        var controllerUrl = localBase + "/";
        var controllerAccessUrl = hasToken ? controllerUrl + "#token=" + encodedToken : null;

        // Tunnel
        var tunnelEnabled = cfg.TunnelEnabled;
        var tunnelUrl = plugin.TunnelService?.PublicUrl;
        var tunnelBase = tunnelUrl?.TrimEnd('/');
        var tunnelAccessUrl = hasToken && tunnelUrl != null ? tunnelUrl + "?token=" + encodedToken : null;
        var tunnelRunning = plugin.TunnelService?.Status == TunnelStatus.Running;
        var tunnelStarting = plugin.TunnelService?.Status == TunnelStatus.Starting;

        var requests = GetSongRequestState(cfg);
        var requestsOff = !options.Enabled;

        var requestLocalUrl = localBase + SongRequestRoutes.PublicPage;
        var requestTunnelUrl = tunnelBase == null ? null : tunnelBase + SongRequestRoutes.PublicPage;
        var (manageUrl, manageAccessUrl) = GetManageUrls(cfg);

        var endpoints = new List<Endpoint>
        {
            new("Controller", false, controllerUrl, controllerAccessUrl ?? controllerUrl, controllerAccessUrl,
                serverStatus, serverOk, false),
        };

        if (tunnelEnabled)
            endpoints.Add(new("Controller", true, tunnelUrl, tunnelAccessUrl ?? tunnelUrl, tunnelAccessUrl,
                plugin.TunnelStatus, tunnelRunning, tunnelStarting));

        endpoints.Add(new(Language.setting_remote_api_docs_label, false, localBase + "/docs/", localBase + "/docs/", null,
            serverStatus, serverOk, false));

        endpoints.Add(new("Request page", false, requestLocalUrl, requestLocalUrl, null,
            requests.Tooltip, requests.Open, requests.Paused, requestsOff));

        if (tunnelEnabled)
            endpoints.Add(new("Request page", true, requestTunnelUrl, requestTunnelUrl, null,
                tunnelRunning ? requests.Tooltip : plugin.TunnelStatus,
                tunnelRunning && requests.Open,
                tunnelRunning ? requests.Paused : tunnelStarting,
                requestsOff));

        endpoints.Add(new("Manage requests", false, manageUrl, manageAccessUrl ?? manageUrl, manageAccessUrl,
            serverStatus, serverOk, false, requestsOff));

        return endpoints;
    }

    /// <summary>Song request page state: green = open, yellow = paused, red = off / server down.</summary>
    private readonly record struct SongRequestState(string Tooltip, bool Open, bool Paused);

    private SongRequestState GetSongRequestState(Configuration cfg)
    {
        var plugin = Context.Plugin;
        var options = cfg.SongRequests ?? new SongRequestOptions();
        var serverOk = plugin.RemoteControlServer?.IsListening == true;

        var tooltip = !serverOk
            ? plugin.RemoteControlStatus
            : !options.Enabled
                ? "Requests are off"
                : options.AcceptingRequests ? "Accepting requests" : "Requests paused";

        return new SongRequestState(
            tooltip,
            serverOk && options.Enabled && options.AcceptingRequests,
            serverOk && options.Enabled && !options.AcceptingRequests);
    }

    /// <summary>Request management lives in the controller's "Song requests" tab; access URL carries the token.</summary>
    private static (string Url, string? AccessUrl) GetManageUrls(Configuration cfg)
    {
        var localBase = $"http://localhost:{cfg.RemoteControlPort}";
        var url = localBase + "/#" + SongRequestRoutes.ManageTabFragment;
        var accessUrl = string.IsNullOrWhiteSpace(cfg.RemoteControlToken)
            ? null
            : localBase + "/#token=" + Uri.EscapeDataString(cfg.RemoteControlToken) + "&" + SongRequestRoutes.ManageTabFragment;
        return (url, accessUrl);
    }

    /// <summary>Copy URL, open (with token when given), copy access link.</summary>
    private static void DrawUrlActions(string id, string? url, string? openUrl, string? accessUrl)
    {
        using (ImRaii.Disabled(url == null))
        {
            if (ImGuiUtil.IconButton(FontAwesomeIcon.Copy, id + "Copy", Language.setting_remote_copy_url))
                ImGui.SetClipboardText(url!);
            ImGui.SameLine();
            if (ImGuiUtil.IconButton(FontAwesomeIcon.ExternalLinkAlt, id + "Open", Language.setting_remote_open))
                WindowsApi.OpenUrl(openUrl ?? url!);
        }

        if (accessUrl == null)
            return;

        ImGui.SameLine();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.Link, id + "Access", Language.setting_remote_copy_access_url))
            ImGui.SetClipboardText(accessUrl);
    }
}
