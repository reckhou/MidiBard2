using System;
using System.Collections.Generic;

using MidiBard.RemoteControl;
using MidiBard.Resources;

namespace MidiBard;

internal sealed partial class RemoteControlSettingsWidget
{
    // Every page of the server in one table: controller, API docs and song request pages.
    private void DrawEndpointsTable(Configuration cfg) =>
        RemoteControlUi.EndpointsTable("##RemoteEndpointsTable", BuildEndpoints(cfg), UiText);

    private List<WebEndpoint> BuildEndpoints(Configuration cfg)
    {
        var options = cfg.SongRequests ?? new SongRequestOptions();
        var hasToken = !string.IsNullOrWhiteSpace(cfg.RemoteControlToken);
        var encodedToken = hasToken ? Uri.EscapeDataString(cfg.RemoteControlToken) : "";

        // Server
        var serverStatus = RemoteControl.StatusText;
        var serverState = ServerState;
        var localBase = $"http://localhost:{cfg.RemoteControlPort}";
        var controllerUrl = localBase + "/";
        var controllerAccessUrl = hasToken ? controllerUrl + "#token=" + encodedToken : null;

        // Tunnel
        var tunnelEnabled = cfg.TunnelEnabled;
        var tunnelUrl = RemoteControl.Tunnel?.PublicUrl;
        var tunnelBase = tunnelUrl?.TrimEnd('/');
        var tunnelAccessUrl = hasToken && tunnelUrl != null ? tunnelUrl + "?token=" + encodedToken : null;
        var tunnelState = TunnelState;

        var requests = GetSongRequestState(cfg);
        var requestsOff = !options.Enabled;

        var requestLocalUrl = localBase + SongRequestRoutes.PublicPage;
        var requestTunnelUrl = tunnelBase == null ? null : tunnelBase + SongRequestRoutes.PublicPage;
        var (manageUrl, manageAccessUrl) = GetManageUrls(cfg);

        var endpoints = new List<WebEndpoint>
        {
            new("Controller", false, controllerUrl, controllerAccessUrl ?? controllerUrl, controllerAccessUrl,
                serverStatus, serverState),
        };

        if (tunnelEnabled)
            endpoints.Add(new("Controller", true, tunnelUrl, tunnelAccessUrl ?? tunnelUrl, tunnelAccessUrl,
                RemoteControl.TunnelStatusText, tunnelState));

        endpoints.Add(new(Language.setting_remote_api_docs_label, false, localBase + "/docs/", localBase + "/docs/", null,
            serverStatus, serverState));

        endpoints.Add(new("Request page", false, requestLocalUrl, requestLocalUrl, null,
            requests.Tooltip, requests.State, requestsOff));

        if (tunnelEnabled)
            endpoints.Add(new("Request page", true, requestTunnelUrl, requestTunnelUrl, null,
                // Through the tunnel the page is only as available as the tunnel itself.
                tunnelState == ServiceState.Ok ? requests.Tooltip : RemoteControl.TunnelStatusText,
                tunnelState == ServiceState.Ok ? requests.State : tunnelState,
                requestsOff));

        endpoints.Add(new("Manage requests", false, manageUrl, manageAccessUrl ?? manageUrl, manageAccessUrl,
            serverStatus, serverState, requestsOff));

        return endpoints;
    }

    /// <summary>Song request page state: open = Ok, paused = Paused, off / server down = Off.</summary>
    private readonly record struct SongRequestState(string Tooltip, ServiceState State);

    private SongRequestState GetSongRequestState(Configuration cfg)
    {
        var options = cfg.SongRequests ?? new SongRequestOptions();
        var serverOk = RemoteControl.Server?.IsListening == true;

        var tooltip = !serverOk
            ? RemoteControl.StatusText
            : !options.Enabled
                ? "Requests are off"
                : options.AcceptingRequests ? "Accepting requests" : "Requests paused";

        var state = !serverOk || !options.Enabled
            ? ServiceState.Off
            : options.AcceptingRequests ? ServiceState.Ok : ServiceState.Paused;

        return new SongRequestState(tooltip, state);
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
}
