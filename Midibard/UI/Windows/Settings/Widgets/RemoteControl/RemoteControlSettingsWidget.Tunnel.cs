using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using MidiBard.Resources;

namespace MidiBard;

public sealed partial class RemoteControlSettingsWidget
{
    // Tunnel on/off lives in the Server section, next to the server toggle it depends on.
    private void DrawTunnelToggle(Configuration cfg)
    {
        var plugin = _plugin;

        using (ImRaii.Disabled(!cfg.RemoteControlEnabled))
        {
            var tunnelEnabled = cfg.TunnelEnabled;
            if (ImGui.Checkbox(Language.setting_tunnel_enable_on_client + "##TunnelEnabled", ref tunnelEnabled))
            {
                cfg.TunnelEnabled = tunnelEnabled;
                plugin.RemoteControl.RefreshTunnel();
            }
        }
        ImUi.HelpMarker(Language.setting_tunnel_enable_tooltip);

        if (!cfg.RemoteControlEnabled)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(EnableServerFirstHint);
        }
        else if (cfg.TunnelEnabled)
        {
            ImGui.SameLine();
            DrawStatusIcon(plugin.RemoteControl.TunnelStatusText, TunnelState);
            ImGui.SameLine();
            ImGui.TextDisabled(plugin.RemoteControl.TunnelStatusText);
        }
    }

    // Tunnel command: set once, so it sits in its own collapsed section.
    private void DrawTunnelSection(Configuration cfg)
    {
        using var card = ImUi.CollapsibleCard(Language.setting_tunnel_title + " settings##RemoteTunnelHeader", FontAwesomeIcon.NetworkWired, defaultOpen: false);
        if (!card.Open) return;

        ImGui.Text(Language.setting_tunnel_command_label);
        ImUi.HelpMarker(Language.setting_tunnel_command_tooltip);

        var tunnelCmd = cfg.TunnelCommand ?? string.Empty;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        if (ImGui.InputText("##TunnelCommand", ref tunnelCmd, 512))
            cfg.TunnelCommand = tunnelCmd;
        if (ImGui.IsItemDeactivatedAfterEdit())
            ApplyTunnelCommand(cfg);

        if (ImGui.Button(Language.setting_tunnel_preset_cloudflare + "##TunnelPresetCF"))
        {
            // 127.0.0.1, not localhost: the server listens on IPv4 loopback only.
            cfg.TunnelCommand = "cloudflared tunnel --url http://127.0.0.1:{port}";
            ApplyTunnelCommand(cfg);
        }
        ImGui.SameLine();
        if (ImGui.Button(Language.setting_tunnel_preset_ngrok + "##TunnelPresetNgrok"))
        {
            cfg.TunnelCommand = "ngrok http 127.0.0.1:{port}";
            ApplyTunnelCommand(cfg);
        }

        ImGui.Spacing();
    }

    private void ApplyTunnelCommand(Configuration cfg)
    {
        _plugin.IpcProvider.SyncAllSettings();
        if (cfg.TunnelEnabled && cfg.RemoteControlEnabled)
            _plugin.RemoteControl.RefreshTunnel();
    }
}
