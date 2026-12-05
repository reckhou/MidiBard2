using System;

using MidiBard.Resources;

namespace MidiBard.RemoteControl;

/// <summary>
/// Owns the tunnel process that publishes the remote control port (song request links). Started and stopped by
/// <see cref="RemoteControlHost"/>, since only the client that owns the port may run it.
/// </summary>
internal sealed class TunnelHost : IDisposable
{
    private readonly Configuration _config;

    public TunnelHost(Configuration config)
    {
        _config = config;
    }

    /// <summary>The running tunnel, or null.</summary>
    public TunnelService? Service { get; private set; }

    /// <summary>Why the tunnel is not running, when it should be.</summary>
    public string? Error { get; private set; }

    /// <summary>The public URL of the running tunnel, without a trailing slash, or null.</summary>
    public string? PublicUrl => Service?.PublicUrl?.TrimEnd('/');

    public string StatusText =>
        !_config.TunnelEnabled
            ? Language.setting_tunnel_status_stopped
            : Service?.Status switch
            {
                TunnelStatus.Starting => Language.setting_tunnel_status_starting,
                TunnelStatus.Running => Language.setting_tunnel_status_running,
                TunnelStatus.Error => Error ?? Service?.LastError ?? Language.setting_tunnel_status_error,
                _ => Error ?? Language.setting_tunnel_status_error,
            };

    /// <summary>
    /// Stops the tunnel, then starts it again when the config asks for one. <paramref name="serverError"/> is null
    /// when this client's remote control server is listening; otherwise it says why it is not.
    /// </summary>
    public void Refresh(string? serverError)
    {
        Stop();

        if (!_config.TunnelEnabled || !_config.RemoteControlEnabled)
            return;

        if (string.IsNullOrWhiteSpace(_config.TunnelCommand))
            return;

        // Only the client that owns the remote-control port runs the tunnel
        if (serverError != null)
        {
            Error = serverError;
            DalamudApi.PluginLog.Information(
                $"[Tunnel] Skipped - remote control server is not listening on this client ({Error}).");
            return;
        }

        try
        {
            var service = TunnelService.TryStart(_config.TunnelCommand, _config.RemoteControlPort);
            if (service == null)
            {
                Error = Language.setting_tunnel_status_error;
                DalamudApi.PluginLog.Information("[Tunnel] Skipped - empty tunnel command.");
            }
            else
            {
                Service = service;
                DalamudApi.PluginLog.Information("[Tunnel] Started.");
            }
        }
        catch (Exception exception)
        {
            Error = exception.Message;
            DalamudApi.PluginLog.Warning(exception, "[Tunnel] Failed to start tunnel process.");
        }
    }

    public void Stop()
    {
        Service?.Dispose();
        Service = null;
        Error = null;
    }

    public void Dispose() => Stop();
}
