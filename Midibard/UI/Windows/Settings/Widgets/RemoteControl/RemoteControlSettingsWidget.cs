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
    private List<RemoteControlServer.ActiveSession> _cachedSessions = [];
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

        ImGui.AlignTextToFramePadding();
        ImGui.Text(Language.setting_remote_token_label);
        ImGui.SameLine();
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
            ImGui.TextUnformatted(session.IpAddress);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(session.UserAgent);

            ImGui.TableNextColumn();
            var idleTime = DateTime.Now - session.LastActive;
            ImGui.TextUnformatted(idleTime.TotalSeconds < 60
                ? $"{(int)idleTime.TotalSeconds}s ago"
                : $"{(int)idleTime.TotalMinutes}m ago");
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

    /// <summary>Status icon of a service or page.</summary>
    private enum ServiceState
    {
        /// <summary>Running / open - green check.</summary>
        Ok,
        /// <summary>Running but deliberately paused - yellow pause.</summary>
        Paused,
        /// <summary>Starting / connecting - yellow sync.</summary>
        Busy,
        /// <summary>Off, stopped or failed - red cross.</summary>
        Off,
    }

    private ServiceState ServerState =>
        RemoteControl.Server?.IsListening == true ? ServiceState.Ok : ServiceState.Off;

    private ServiceState TunnelState => RemoteControl.Tunnel?.Status switch
    {
        TunnelStatus.Running => ServiceState.Ok,
        TunnelStatus.Starting => ServiceState.Busy,
        _ => ServiceState.Off,
    };

    private static void DrawStatusIcon(string tooltip, ServiceState state)
    {
        var (icon, color) = state switch
        {
            ServiceState.Ok => (FontAwesomeIcon.Check, Style.Colors.Green),
            ServiceState.Paused => (FontAwesomeIcon.Pause, Style.Colors.Yellow),
            ServiceState.Busy => (FontAwesomeIcon.Sync, Style.Colors.Yellow),
            _ => (FontAwesomeIcon.Times, Style.Colors.Red),
        };

        using (ImRaii.PushColor(ImGuiCol.Text, color))
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.Text(icon.ToIconString());

        if (ImGui.IsItemHovered())
            ImUi.ToolTip(tooltip);
    }
}
