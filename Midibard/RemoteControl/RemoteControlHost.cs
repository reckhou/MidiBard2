using System;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using MidiBard.Resources;

namespace MidiBard.RemoteControl;

/// <summary>
/// Runs the remote control HTTP server and, through <see cref="TunnelHost"/>, its tunnel. Started with the plugin
/// (<see cref="IHostedService"/>); the settings call <see cref="RefreshServer"/> and <see cref="RefreshTunnel"/>
/// after changing their config.
/// </summary>
/// <remarks>Refactor phase 4: replaces the server and tunnel members of <see cref="Plugin"/>.</remarks>
internal sealed class RemoteControlHost : IHostedService, IDisposable
{
    private readonly Configuration _config;
    private readonly RemoteControlService _api;
    private readonly SongRequestService _songRequests;
    private readonly TunnelHost _tunnel;

    public RemoteControlHost(Configuration config, RemoteControlService api, SongRequestService songRequests, TunnelHost tunnel)
    {
        _config = config;
        _api = api;
        _songRequests = songRequests;
        _tunnel = tunnel;
    }

    /// <summary>The listening server, or null.</summary>
    public RemoteControlServer? Server { get; private set; }

    /// <summary>Why the server is not listening, when it should be.</summary>
    public string? Error { get; private set; }

    public bool IsListening => Server?.IsListening == true;

    public string StatusText =>
        !_config.RemoteControlEnabled
            ? "Disabled"
            : IsListening
                ? $"Listening on localhost:{_config.RemoteControlPort}"
                : Error ?? "Unavailable";

    public TunnelService? Tunnel => _tunnel.Service;

    public string TunnelStatusText => _tunnel.StatusText;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        RefreshServer();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopServer();
        _tunnel.Stop();
        return Task.CompletedTask;
    }

    /// <summary>Stops the server, then starts it again when the config enables remote control.</summary>
    public void RefreshServer()
    {
        StopServer();

        if (!_config.RemoteControlEnabled)
            return;

        if (string.IsNullOrWhiteSpace(_config.RemoteControlToken))
        {
            _config.RemoteControlToken = GenerateToken();
            _config.SaveInBackground();
        }

        RemoteControlServer? server = null;
        try
        {
            server = new RemoteControlServer(
                _api,
                _config.RemoteControlPort,
                _config.RemoteControlToken,
                _songRequests,
                () => _config.SongRequestEmbedOrigins);
            server.Start();
            Server = server;
            DalamudApi.PluginLog.Information(
                $"[RemoteControl] Listening on localhost:{_config.RemoteControlPort}");
        }
        catch (SocketException socketEx) when (
            socketEx.SocketErrorCode == SocketError.AddressAlreadyInUse ||
            socketEx.SocketErrorCode == SocketError.AccessDenied)
        {
            Error = Language.setting_remote_port_in_use;
            server?.Dispose();
            DalamudApi.PluginLog.Warning(
                socketEx,
                $"[RemoteControl] Port {_config.RemoteControlPort} is already in use.");
        }
        catch (Exception exception)
        {
            Error = exception.Message;
            server?.Dispose();
            DalamudApi.PluginLog.Warning(
                exception,
                "[RemoteControl] Failed to start listener; MidiBard will continue without remote control.");
        }
    }

    /// <summary>Restarts the tunnel; it runs only while this client's server is listening.</summary>
    public void RefreshTunnel() =>
        _tunnel.Refresh(IsListening ? null : Error ?? "Remote control server is not running on this client");

    /// <summary>Replaces the access token and restarts the server, so the old links stop working.</summary>
    public void RegenerateToken()
    {
        _config.RemoteControlToken = GenerateToken();
        _config.SaveInBackground();
        RefreshServer();
    }

    private void StopServer()
    {
        Server?.Dispose();
        Server = null;
        Error = null;
    }

    private static string GenerateToken()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public void Dispose()
    {
        StopServer();
    }
}
