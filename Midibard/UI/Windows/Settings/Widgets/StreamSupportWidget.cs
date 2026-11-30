using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.RemoteControl;
using MidiBard.Resources;
using MidiBard.Util;

namespace MidiBard;

public sealed class StreamSupportWidget : Widget
{
    public override string Title => Language.setting_stream_title;
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Stream;

    // Cached snapshot of active sessions
    private List<RemoteControlServer.ActiveSession> _cachedSessions = [];
    private RemoteControlServer? _subscribedServer;

    public StreamSupportWidget(WidgetContext ctx) : base(ctx) { }

    public override void Draw()
    {
        var cfg = Context.Plugin.Config;

        // Now Playing
        if (ImGui.Checkbox(Language.setting_pref_stream_wite_song_name_to_file, ref cfg.EnableNowPlayingFileOutput))
            Context.Plugin.IpcProvider.SyncAllSettings();

        ImGui.Text(Language.common_output_folder_label);
        var folder = Path.GetDirectoryName(cfg.NowPlayingFilePath) ?? "";
        using (ImRaii.Disabled())
            ImGui.InputText("##NowPlayingFolderPath", ref folder, 512, ImGuiInputTextFlags.ReadOnly);

        ImGui.SameLine();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.Folder, "##BtnPickNowPlayingFolder", Language.common_action_change_folder))
            _ = PickFolderAsync();

        ImGui.SameLine();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.FolderOpen, "##BtnOpenNowPlayingFolder", Language.common_action_open_folder))
            WindowsApi.OpenFolder(Path.GetDirectoryName(cfg.NowPlayingFilePath));

        ImGui.Text(Language.common_file_name_label);
        var fileName = Path.GetFileName(cfg.NowPlayingFilePath);
        ImGui.InputText("##NowPlayingFileName", ref fileName, 256);
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            var valid = string.IsNullOrWhiteSpace(fileName)
                ? "midibard-now-playing.txt"
                : !fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                    ? fileName.TrimEnd('.') + ".txt"
                    : fileName;
            cfg.NowPlayingFilePath = Path.Combine(folder, valid);
            Context.Plugin.IpcProvider.SyncAllSettings();
        }

        ImGui.SameLine();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.File, "##BtnOpenNowPlayingFile", Language.common_action_open_file))
            WindowsApi.OpenFile(cfg.NowPlayingFilePath);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Remote Control
        ImGui.Text(Language.setting_remote_title);
        ImGuiUtil.HelpMarker(Language.setting_remote_enable_tooltip);

        var remoteEnabled = cfg.RemoteControlEnabled;
        if (ImGui.Checkbox(Language.setting_remote_enable_on_client + "##RemoteControlEnabled", ref remoteEnabled))
        {
            cfg.RemoteControlEnabled = remoteEnabled;
            Context.Plugin.RefreshRemoteControlServer();
            // If server was just disabled, also stop the tunnel
            if (!remoteEnabled)
                Context.Plugin.RefreshTunnelService();
        }

        ImGui.Text(Language.setting_remote_port_label);
        ImGui.SetNextItemWidth(120);
        var remotePort = cfg.RemoteControlPort;
        if (ImGui.InputInt("##RemoteControlPort", ref remotePort))
        {
            // live clamping while typing
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            cfg.RemoteControlPort = Math.Clamp(remotePort, 1, 65535);
            Context.Plugin.IpcProvider.SyncAllSettings();
            Context.Plugin.RefreshRemoteControlServer();
            Context.Plugin.RefreshTunnelService();
        }

        ImGui.Spacing();

        // Token row
        ImGui.Text(Language.setting_remote_token_label);
        var token = cfg.RemoteControlToken;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 170);
        using (ImRaii.Disabled())
            ImGui.InputText("##RemoteControlToken", ref token, 256, ImGuiInputTextFlags.Password | ImGuiInputTextFlags.ReadOnly);

        ImGui.SameLine();
        using (ImRaii.Disabled(string.IsNullOrWhiteSpace(cfg.RemoteControlToken)))
        {
            if (ImGui.Button(Language.setting_remote_copy_token + "##RCTokenCopy"))
                ImGui.SetClipboardText(cfg.RemoteControlToken);
        }

        ImGui.SameLine();
        if (ImGui.Button(Language.setting_remote_regenerate_token + "##RCTokenRegen"))
        {
            Context.Plugin.RegenerateRemoteControlToken();
            Context.Plugin.IpcProvider.SyncAllSettings();
        }

        ImGui.Spacing();

        // Services table
        if (cfg.RemoteControlEnabled)
        {
            SyncServerSubscription();
            DrawServicesTable(cfg);
            ImGui.Spacing();
            DrawSongRequests(cfg);
            ImGui.Spacing();
            DrawConnectedUsersTable();
        }
        else
        {
            SyncServerSubscription();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Tunnel
        ImGui.Text(Language.setting_tunnel_title);
        ImGuiUtil.HelpMarker(Language.setting_tunnel_enable_tooltip);

        using (ImRaii.Disabled(!cfg.RemoteControlEnabled))
        {
            var tunnelEnabled = cfg.TunnelEnabled;
            if (ImGui.Checkbox(Language.setting_tunnel_enable_on_client + "##TunnelEnabled", ref tunnelEnabled))
            {
                cfg.TunnelEnabled = tunnelEnabled;
                Context.Plugin.RefreshTunnelService();
            }
        }

        if (!cfg.RemoteControlEnabled)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("(enable Remote Control first)");
        }

        // Command input + preset buttons
        ImGui.Text(Language.setting_tunnel_command_label);
        ImGuiUtil.HelpMarker(Language.setting_tunnel_command_tooltip);

        var tunnelCmd = cfg.TunnelCommand ?? string.Empty;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        if (ImGui.InputText("##TunnelCommand", ref tunnelCmd, 512))
            cfg.TunnelCommand = tunnelCmd;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            Context.Plugin.IpcProvider.SyncAllSettings();
            if (cfg.TunnelEnabled && cfg.RemoteControlEnabled)
                Context.Plugin.RefreshTunnelService();
        }

        // Preset buttons
        if (ImGui.Button(Language.setting_tunnel_preset_cloudflare + "##TunnelPresetCF"))
        {
            cfg.TunnelCommand = "cloudflared tunnel --url http://localhost:{port}";
            Context.Plugin.IpcProvider.SyncAllSettings();
            if (cfg.TunnelEnabled && cfg.RemoteControlEnabled)
                Context.Plugin.RefreshTunnelService();
        }
        ImGui.SameLine();
        if (ImGui.Button(Language.setting_tunnel_preset_ngrok + "##TunnelPresetNgrok"))
        {
            cfg.TunnelCommand = "ngrok http {port}";
            Context.Plugin.IpcProvider.SyncAllSettings();
            if (cfg.TunnelEnabled && cfg.RemoteControlEnabled)
                Context.Plugin.RefreshTunnelService();
        }
    }

    // Keep the SessionsChanged subscription in sync with the current server instance.
    private void SyncServerSubscription()
    {
        var current = Context.Plugin.RemoteControlServer;
        if (current == _subscribedServer) return;

        if (_subscribedServer != null)
            _subscribedServer.SessionsChanged -= OnSessionsChanged;

        _subscribedServer = current;

        if (_subscribedServer != null)
        {
            _subscribedServer.SessionsChanged += OnSessionsChanged;
            // Populate cache immediately with the current snapshot.
            _cachedSessions = _subscribedServer.SnapshotActiveSessions();
        }
        else
        {
            _cachedSessions = [];
        }
    }

    private void OnSessionsChanged()
    {
        // Called on a thread-pool thread - snapshot is thread-safe (ConcurrentDictionary read).
        _cachedSessions = _subscribedServer?.SnapshotActiveSessions() ?? [];
    }

    // Services table
    private void DrawServicesTable(Configuration cfg)
    {
        var plugin = Context.Plugin;

        // Compute URLs
        var serverUrl = $"http://localhost:{cfg.RemoteControlPort}/";
        var accessUrl = string.IsNullOrWhiteSpace(cfg.RemoteControlToken)
            ? serverUrl
            : serverUrl + "#token=" + Uri.EscapeDataString(cfg.RemoteControlToken);
        var docsUrl = serverUrl + "docs/";
        var tunnelUrl = plugin.TunnelService?.PublicUrl;
        var tunnelAccessUrl = string.IsNullOrWhiteSpace(cfg.RemoteControlToken) || tunnelUrl == null
            ? tunnelUrl
            : tunnelUrl + "?token=" + Uri.EscapeDataString(cfg.RemoteControlToken);

        // Server status colour
        var serverStatus = plugin.RemoteControlStatus;
        var serverOk = plugin.RemoteControlServer?.IsListening == true;

        // Tunnel status
        var tunnelStatus = plugin.TunnelStatus;
        var tunnelRunning = plugin.TunnelService?.Status == TunnelStatus.Running;
        var tunnelStarting = plugin.TunnelService?.Status == TunnelStatus.Starting;
        var tunnelEnabled = cfg.TunnelEnabled;

        using var table = ImRaii.Table("##ServicesTable", 4,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit);
        if (!table) return;

        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 40);
        ImGui.TableSetupColumn("Service", ImGuiTableColumnFlags.WidthFixed, 75);
        ImGui.TableSetupColumn("URL", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, 110);
        ImGui.TableHeadersRow();

        // Server row
        ImGui.TableNextRow();
        ImGui.TableNextColumn(); DrawStatusIcon(serverStatus, serverOk, false);
        ImGui.TableNextColumn(); ImGui.TextUnformatted(Language.setting_remote_server_url_label);
        ImGui.TableNextColumn(); ImGui.TextUnformatted(serverUrl);
        ImGui.TableNextColumn();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.Copy, "##SrvCopyUrl", Language.setting_remote_copy_url))
            ImGui.SetClipboardText(serverUrl);
        ImGui.SameLine();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.ExternalLinkAlt, "##SrvOpen", Language.setting_remote_open))
            WindowsApi.OpenUrl(accessUrl);
        ImGui.SameLine();
        using (ImRaii.Disabled(string.IsNullOrWhiteSpace(cfg.RemoteControlToken)))
        {
            if (ImGuiUtil.IconButton(FontAwesomeIcon.Link, "##SrvCopyAccess", Language.setting_remote_copy_access_url))
                ImGui.SetClipboardText(accessUrl);
        }

        // API Docs row
        ImGui.TableNextRow();
        ImGui.TableNextColumn(); DrawStatusIcon(serverStatus, serverOk, false);
        ImGui.TableNextColumn(); ImGui.TextUnformatted(Language.setting_remote_api_docs_label);
        ImGui.TableNextColumn(); ImGui.TextUnformatted(docsUrl);
        ImGui.TableNextColumn();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.Copy, "##DocsCopyUrl", Language.setting_remote_copy_url))
            ImGui.SetClipboardText(docsUrl);
        ImGui.SameLine();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.ExternalLinkAlt, "##DocsOpen", Language.setting_remote_open))
            WindowsApi.OpenUrl(docsUrl);

        // Tunnel row (only when tunnel enabled)
        if (tunnelEnabled)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); DrawStatusIcon(tunnelStatus, tunnelRunning, tunnelStarting);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(Language.setting_tunnel_public_url_label);
            ImGui.TableNextColumn();
            if (tunnelUrl != null)
                ImGui.TextUnformatted(tunnelUrl);
            else
                ImGui.TextDisabled("-");
            ImGui.TableNextColumn();
            using (ImRaii.Disabled(tunnelUrl == null))
            {
                if (ImGuiUtil.IconButton(FontAwesomeIcon.Copy, "##TunCopyUrl", Language.setting_tunnel_copy_url))
                    ImGui.SetClipboardText(tunnelUrl!);
                ImGui.SameLine();
                if (ImGuiUtil.IconButton(FontAwesomeIcon.ExternalLinkAlt, "##TunOpen", Language.setting_tunnel_open_url))
                    WindowsApi.OpenUrl(tunnelAccessUrl ?? tunnelUrl!);
                ImGui.SameLine();
                using (ImRaii.Disabled(string.IsNullOrWhiteSpace(cfg.RemoteControlToken)))
                {
                    if (ImGuiUtil.IconButton(FontAwesomeIcon.Link, "##TunCopyAccess", Language.setting_tunnel_copy_access_url))
                        ImGui.SetClipboardText(tunnelAccessUrl!);
                }
            }
        }
    }

    // Public song requests (/request) - detailed rules live on the admin page
    private void DrawSongRequests(Configuration cfg)
    {
        var plugin = Context.Plugin;
        var options = cfg.SongRequests ??= new SongRequestOptions();

        ImGui.Text("Song Requests");
        ImGuiUtil.HelpMarker(
            "A public page (no token) where viewers browse the active playlist and request songs. " +
            "Requests play before the play-mode order, then the playlist resumes. " +
            "Limits and cooldowns are set on the admin page.");

        var enabled = options.Enabled;
        if (ImGui.Checkbox("Accept song requests##SongRequestsEnabled", ref enabled))
            UpdateSongRequestOptions(cfg, o => o.Enabled = enabled);

        if (options.Enabled)
        {
            ImGui.SameLine();
            var paused = !options.AcceptingRequests;
            if (ImGui.Checkbox("Paused##SongRequestsPaused", ref paused))
                UpdateSongRequestOptions(cfg, o => o.AcceptingRequests = !paused);
        }

        var pending = plugin.SongRequests.Queue.Count;
        ImGui.SameLine();
        ImGui.TextDisabled($"{pending} in queue");
        if (pending > 0)
        {
            ImGui.SameLine();
            if (ImGuiUtil.IconButton(FontAwesomeIcon.TrashAlt, "##SongRequestsClear", "Clear the request queue"))
                plugin.SongRequests.Queue.Clear();
        }

        if (options.Enabled)
        {
            var requestsOnly = options.RequestsOnly;
            if (ImGui.Checkbox("Play only requests##SongRequestsOnly", ref requestsOnly))
                UpdateSongRequestOptions(cfg, o => o.RequestsOnly = requestsOnly);
            ImGuiUtil.ToolTip("When the request queue is empty, stop instead of continuing the playlist.");

            ImGui.SameLine();
            var autoPlay = options.AutoPlayRequests;
            if (ImGui.Checkbox("Auto-play requests##SongRequestsAutoPlay", ref autoPlay))
                UpdateSongRequestOptions(cfg, o => o.AutoPlayRequests = autoPlay);
            ImGuiUtil.ToolTip(
                "When a request arrives and nothing is playing, load and start it on its own.\n" +
                "Starts an ensemble ready check when you lead a synchronized party, otherwise plays solo.");
        }

        DrawSongRequestEmbedOrigins(cfg);
        DrawSongRequestsTable(cfg, options);
    }

    // Sites allowed to show the public /request page inside an iframe (CSP frame-ancestors).
    private void DrawSongRequestEmbedOrigins(Configuration cfg)
    {
        ImGui.Text("Allow embedding the request page on");
        ImGuiUtil.HelpMarker(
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
            Context.Plugin.SaveConfig();

        if (string.IsNullOrWhiteSpace(cfg.SongRequestEmbedOrigins))
            return;

        // Show what is actually sent, so typos and rejected entries are visible.
        var policy = FrameAncestorsPolicy.Build(cfg.SongRequestEmbedOrigins);
        if (policy == FrameAncestorsPolicy.None)
            ImGui.TextColored(Style.Colors.Red, "No valid site - iframes stay blocked.");
        else
            ImGui.TextDisabled("frame-ancestors " + policy);
    }

    // Song request services table - same layout as the remote-control services table
    private void DrawSongRequestsTable(Configuration cfg, SongRequestOptions options)
    {
        var plugin = Context.Plugin;
        var serverOk = plugin.RemoteControlServer?.IsListening == true;
        var localBase = $"http://localhost:{cfg.RemoteControlPort}";
        var tunnelBase = plugin.TunnelService?.PublicUrl?.TrimEnd('/');
        var hasToken = !string.IsNullOrWhiteSpace(cfg.RemoteControlToken);

        var publicLocalUrl = localBase + SongRequestRoutes.PublicPage;
        var publicTunnelUrl = tunnelBase == null ? null : tunnelBase + SongRequestRoutes.PublicPage;
        // Request management lives in the controller's "Song requests" tab.
        var manageUrl = localBase + "/#" + SongRequestRoutes.ManageTabFragment;
        var manageAccessUrl = hasToken
            ? localBase + "/#token=" + Uri.EscapeDataString(cfg.RemoteControlToken) + "&" + SongRequestRoutes.ManageTabFragment
            : manageUrl;

        // Public page status: green = open, yellow = paused, red = off / server down
        var requestsStatus = !serverOk
            ? plugin.RemoteControlStatus
            : !options.Enabled
                ? "Requests are off"
                : options.AcceptingRequests ? "Accepting requests" : "Requests paused";
        var requestsOpen = serverOk && options.Enabled && options.AcceptingRequests;
        var requestsPaused = serverOk && options.Enabled && !options.AcceptingRequests;

        using var table = ImRaii.Table("##SongRequestsTable", 4,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit);
        if (!table) return;

        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 40);
        ImGui.TableSetupColumn("Service", ImGuiTableColumnFlags.WidthFixed, 110);
        ImGui.TableSetupColumn("URL", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, 110);
        ImGui.TableHeadersRow();

        // Public page through the tunnel (only when the tunnel is enabled)
        if (cfg.TunnelEnabled)
        {
            var tunnelRunning = plugin.TunnelService?.Status == TunnelStatus.Running;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            DrawStatusIcon(
                tunnelRunning ? requestsStatus : plugin.TunnelStatus,
                tunnelRunning && requestsOpen,
                tunnelRunning ? requestsPaused : plugin.TunnelService?.Status == TunnelStatus.Starting);
            ImGui.TableNextColumn(); ImGui.TextUnformatted("Public page");
            ImGui.TableNextColumn();
            if (publicTunnelUrl != null) ImGui.TextUnformatted(publicTunnelUrl);
            else ImGui.TextDisabled("-");
            ImGui.TableNextColumn();
            DrawUrlActions("##SRTunnel", publicTunnelUrl, publicTunnelUrl, null);
        }

        // Public page on this computer
        ImGui.TableNextRow();
        ImGui.TableNextColumn(); DrawStatusIcon(requestsStatus, requestsOpen, requestsPaused);
        ImGui.TableNextColumn(); ImGui.TextUnformatted("Local page");
        ImGui.TableNextColumn(); ImGui.TextUnformatted(publicLocalUrl);
        ImGui.TableNextColumn();
        DrawUrlActions("##SRLocal", publicLocalUrl, publicLocalUrl, null);

        // Admin page (token protected)
        ImGui.TableNextRow();
        ImGui.TableNextColumn(); DrawStatusIcon(plugin.RemoteControlStatus, serverOk, false);
        ImGui.TableNextColumn(); ImGui.TextUnformatted("Manage");
        ImGui.TableNextColumn(); ImGui.TextUnformatted(manageUrl);
        ImGui.TableNextColumn();
        DrawUrlActions("##SRManage", manageUrl, manageAccessUrl, hasToken ? manageAccessUrl : null);
    }

    /// <summary>Copy URL, open (with token when given), copy access link - same buttons as the services table.</summary>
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

    private void UpdateSongRequestOptions(Configuration cfg, Action<SongRequestOptions> change)
    {
        var options = (cfg.SongRequests ?? new SongRequestOptions()).Normalized();
        change(options);
        cfg.SongRequests = options;
        Context.Plugin.SaveConfig();
        Context.Plugin.SongRequests.Queue.NotifyChanged();
        Context.Plugin.SongRequests.TryAutoStart();
    }

    private void DrawConnectedUsersTable()
    {
        var sessions = _cachedSessions;

        ImGui.Text("Connected Clients");

        using var table = ImRaii.Table("##ConnectedClientsTable", 3,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp);
        if (!table) return;

        ImGui.TableSetupColumn("IP Address", ImGuiTableColumnFlags.WidthFixed, 200);
        ImGui.TableSetupColumn("User Agent");
        ImGui.TableSetupColumn("Last Active", ImGuiTableColumnFlags.WidthFixed, 80);
        ImGui.TableHeadersRow();

        if (sessions.Count == 0)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("-");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("No active sessions");
            ImGui.TableNextColumn();
            ImGui.TextDisabled("-");
        }
        else
        {
            foreach (var session in sessions)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(session.IpAddress);

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(session.UserAgent);

                ImGui.TableNextColumn();
                var idleTime = DateTime.Now - session.LastActive;
                string idleStr = idleTime.TotalSeconds < 60
                    ? $"{(int)idleTime.TotalSeconds}s ago"
                    : $"{(int)idleTime.TotalMinutes}m ago";
                ImGui.TextUnformatted(idleStr);
            }
        }
    }

    private static void DrawStatusIcon(string tooltip, bool green, bool yellow)
    {
        var (icon, color) = green
            ? (FontAwesomeIcon.Check, Style.Colors.Green)
            : yellow
                ? (FontAwesomeIcon.Sync, Style.Colors.Yellow)
                : (FontAwesomeIcon.Times, Style.Colors.Red);

        using (ImRaii.PushColor(ImGuiCol.Text, color))
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.Text(icon.ToIconString());
            }
        }

        if (ImGui.IsItemHovered())
            ImGuiUtil.ToolTip(tooltip);
    }

    private async Task PickFolderAsync()
    {
        var tcs = new TaskCompletionSource<string?>();
        var currentFolder = Path.GetDirectoryName(Context.Plugin.Config.NowPlayingFilePath) ?? "";

        Context.Plugin.Ui.FileDialogService.FileDialogManager.OpenFolderDialog(
            "Select Now Playing Output Folder",
            (result, path) => tcs.TrySetResult(result && Directory.Exists(path) ? path : null),
            currentFolder);

        var selected = await tcs.Task;
        if (selected == null) return;

        var currentFileName = Path.GetFileName(Context.Plugin.Config.NowPlayingFilePath);
        Context.Plugin.Config.NowPlayingFilePath = Path.Combine(selected, currentFileName);
        Context.Plugin.IpcProvider.SyncAllSettings();
    }
}
