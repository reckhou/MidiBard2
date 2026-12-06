using System;
using System.Collections.Generic;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Ipc;
using MidiBard.RemoteControl;
using MidiBard.Resources;

namespace MidiBard;

/// <summary>
/// Remote control server settings: server + tunnel toggles, one endpoints table for every page the
/// server exposes (controller, docs, song requests), tunnel command, song request options and sessions.
/// </summary>
internal sealed partial class RemoteControlSettingsWidget : Widget
{
    private const string EnableServerFirstHint = "(enable Remote Control first)";

    // Cached snapshot of active sessions
    private List<ActiveClient> _cachedSessions = [];
    private RemoteControlServer? _subscribedServer;

    private Configuration Config { get; }
    private IpcProvider IpcProvider { get; }
    private RemoteControlHost RemoteControl { get; }
    private SongRequestService SongRequests { get; }

    public RemoteControlSettingsWidget(Configuration config, IpcProvider ipcProvider, RemoteControlHost remoteControl, SongRequestService songRequests)
    {
        Config = config;
        IpcProvider = ipcProvider;
        RemoteControl = remoteControl;
        SongRequests = songRequests;
    }

    // Subscribed only while the page is visible: Draw (re)subscribes, OnHide drops it.
    public override void OnHide()
    {
        if (_subscribedServer != null)
            _subscribedServer.SessionsChanged -= OnSessionsChanged;
        _subscribedServer = null;
        _cachedSessions = [];
    }

    public override void Draw()
    {
        var cfg = Config;
        SyncServerSubscription();

        DrawServerSection(cfg);
        ImGui.Spacing();
        DrawTunnelSection(cfg);
        ImGui.Spacing();
        DrawSongRequestsSection(cfg);
        ImGui.Spacing();
        DrawConnectedClientsSection(cfg);
    }

    // Server: toggles, port, token and every URL the server exposes
    private void DrawServerSection(Configuration cfg)
    {
        using var card = ImUi.CollapsibleCard("Server##RemoteServerHeader", FontAwesomeIcon.Server, defaultOpen: true);
        if (!card.Open) return;


        var remoteEnabled = cfg.RemoteControlEnabled;
        if (ImGui.Checkbox(Language.setting_remote_enable_on_client + "##RemoteControlEnabled", ref remoteEnabled))
        {
            cfg.RemoteControlEnabled = remoteEnabled;
            RemoteControl.RefreshServer();
            // If server was just disabled, also stop the tunnel
            if (!remoteEnabled)
                RemoteControl.RefreshTunnel();
        }
        ImUi.HelpMarker(Language.setting_remote_enable_tooltip);

        if (cfg.RemoteControlEnabled)
        {
            ImGui.SameLine();
            DrawStatusIcon(RemoteControl.StatusText, ServerState);
        }

        ImGui.AlignTextToFramePadding();
        ImGui.Text(Language.setting_remote_port_label);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(120);
        var remotePort = cfg.RemoteControlPort;
        ImGui.InputInt("##RemoteControlPort", ref remotePort);
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            cfg.RemoteControlPort = Math.Clamp(remotePort, 1, 65535);
            IpcProvider.SyncAllSettings();
            RemoteControl.RefreshServer();
            RemoteControl.RefreshTunnel();
        }

        if (RemoteControlUi.TokenField(Language.setting_remote_token_label, cfg.RemoteControlToken, text: UiText))
        {
            RemoteControl.RegenerateToken();
            IpcProvider.SyncAllSettings();
        }

        DrawTunnelToggle(cfg);

        if (!cfg.RemoteControlEnabled)
            return;

        ImGui.Spacing();
        DrawEndpointsTable(cfg);
        ImGui.Spacing();
    }

    private void DrawConnectedClientsSection(Configuration cfg)
    {
        var sessions = _cachedSessions;
        using var card = ImUi.CollapsibleCard($"Connected Clients ({sessions.Count})###RemoteClientsHeader", FontAwesomeIcon.Users, defaultOpen: false);
        if (!card.Open) return;

        if (!cfg.RemoteControlEnabled)
        {
            ImGui.TextDisabled(EnableServerFirstHint);
            return;
        }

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
            return;
        }

        foreach (var session in sessions)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(session.Address);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(session.UserAgent);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(RemoteControlUi.FormatIdle(session.LastActive));
        }
    }

    // Keep the SessionsChanged subscription in sync with the current server instance.
    private void SyncServerSubscription()
    {
        var current = RemoteControl.Server;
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

    /// <summary>Labels of the shared remote control components, in the plugin language.</summary>
    private static RemoteControlUiText UiText => new()
    {
        CopyUrl = Language.setting_remote_copy_url,
        Open = Language.setting_remote_open,
        CopyAccessUrl = Language.setting_remote_copy_access_url,
        CopyToken = Language.setting_remote_copy_token,
        RegenerateToken = Language.setting_remote_regenerate_token,
        TunnelCommand = Language.setting_tunnel_command_label,
        TunnelCommandTooltip = Language.setting_tunnel_command_tooltip,
        CloudflarePreset = Language.setting_tunnel_preset_cloudflare,
        NgrokPreset = Language.setting_tunnel_preset_ngrok,
    };

    private ServiceState ServerState =>
        RemoteControl.Server?.IsListening == true ? ServiceState.Ok : ServiceState.Off;

    private ServiceState TunnelState => RemoteControlUi.StateOf(RemoteControl.Tunnel);

    private static void DrawStatusIcon(string tooltip, ServiceState state) => RemoteControlUi.StatusIcon(state, tooltip);
}
