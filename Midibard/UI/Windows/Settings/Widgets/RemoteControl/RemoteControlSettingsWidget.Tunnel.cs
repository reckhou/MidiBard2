using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

using MidiBard.RemoteControl;
using MidiBard.Resources;

namespace MidiBard;

public sealed partial class RemoteControlSettingsWidget
{
    // Tunnel on/off lives in the Server section, next to the server toggle it depends on.
    private void DrawTunnelToggle(Configuration cfg)
    {
        var plugin = Context.Plugin;

        using (ImRaii.Disabled(!cfg.RemoteControlEnabled))
        {
            var tunnelEnabled = cfg.TunnelEnabled;
            if (ImGui.Checkbox(Language.setting_tunnel_enable_on_client + "##TunnelEnabled", ref tunnelEnabled))
            {
                cfg.TunnelEnabled = tunnelEnabled;
                plugin.RefreshTunnelService();
            }
        }
        ImGuiUtil.HelpMarker(Language.setting_tunnel_enable_tooltip);

        if (!cfg.RemoteControlEnabled)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(EnableServerFirstHint);
        }
        else if (cfg.TunnelEnabled)
        {
            ImGui.SameLine();
            DrawStatusIcon(plugin.TunnelStatus,
                plugin.TunnelService?.Status == TunnelStatus.Running,
                plugin.TunnelService?.Status == TunnelStatus.Starting);
            ImGui.SameLine();
            ImGui.TextDisabled(plugin.TunnelStatus);
        }
    }

    // Tunnel command: set once, so it sits in its own collapsed section.
    private void DrawTunnelSection(Configuration cfg)
    {
        if (!ImGui.CollapsingHeader(Language.setting_tunnel_title + " settings##RemoteTunnelHeader"))
            return;

        ImGui.Text(Language.setting_tunnel_command_label);
        ImGuiUtil.HelpMarker(Language.setting_tunnel_command_tooltip);

        var tunnelCmd = cfg.TunnelCommand ?? string.Empty;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        if (ImGui.InputText("##TunnelCommand", ref tunnelCmd, 512))
            cfg.TunnelCommand = tunnelCmd;
        if (ImGui.IsItemDeactivatedAfterEdit())
            ApplyTunnelCommand(cfg);

        if (ImGui.Button(Language.setting_tunnel_preset_cloudflare + "##TunnelPresetCF"))
        {
            cfg.TunnelCommand = "cloudflared tunnel --url http://localhost:{port}";
            ApplyTunnelCommand(cfg);
        }
        ImGui.SameLine();
        if (ImGui.Button(Language.setting_tunnel_preset_ngrok + "##TunnelPresetNgrok"))
        {
            cfg.TunnelCommand = "ngrok http {port}";
            ApplyTunnelCommand(cfg);
        }

        ImGui.Spacing();
    }

    private void ApplyTunnelCommand(Configuration cfg)
    {
        Context.Plugin.IpcProvider.SyncAllSettings();
        if (cfg.TunnelEnabled && cfg.RemoteControlEnabled)
            Context.Plugin.RefreshTunnelService();
    }
}
