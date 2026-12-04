using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MidiBard.RemoteControl;

internal enum TunnelStatus
{
    Stopped,
    Starting,
    Running,
    Error,
}

/// <summary>
/// Manages a tunnel process (e.g. Cloudflare Tunnel or ngrok) that exposes
/// the local remote-control HTTP server via a public URL.
///
/// Single-instance is not enforced here: the caller only starts a tunnel on the
/// client that owns the remote-control TCP port. A port bind is exclusive across
/// processes and across Wine prefixes, unlike named mutexes, which are scoped to
/// one wineserver (one prefix).
/// </summary>
internal sealed class TunnelService : IDisposable
{
    // Matches common tunnel public URLs:
    //  https://xxxx.trycloudflare.com       (Cloudflare Quick Tunnels)
    //  https://xxxx.cloudflareaccess.com
    //  https://xxxx.ngrok-free.app
    //  https://xxxx.ngrok.io  /  https://xxxx.ngrok.dev
    private static readonly Regex PublicUrlRegex = new(
        @"https://[a-zA-Z0-9\-]+\.(?:trycloudflare\.com|cloudflareaccess\.com|ngrok(?:-free)?\.(?:app|io|dev))[^\s]*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly Process _process;
    private readonly CancellationTokenSource _cts = new();
    private volatile bool _disposed;
    private volatile bool _exited;
    private volatile TunnelStatus _status = TunnelStatus.Starting;
    private volatile string? _publicUrl;
    private volatile string? _lastError;

    public TunnelStatus Status => _status;
    public string? PublicUrl => _publicUrl;
    public string? LastError => _lastError;

    private TunnelService(Process process)
    {
        _process = process;
    }

    /// <summary>
    /// Starts a tunnel for the given port.
    /// <paramref name="command"/> is the full command string, e.g.
    /// <c>cloudflared tunnel --url http://127.0.0.1:38471</c> or
    /// <c>ngrok http 127.0.0.1:38471</c>. <c>{port}</c> in the command is
    /// replaced with the actual port value. The executable may be quoted to
    /// allow spaces in its path: <c>"C:\Program Files\cloudflared.exe" tunnel ...</c>.
    /// Returns <c>null</c> if the command is empty.
    /// </summary>
    public static TunnelService? TryStart(string command, int port)
    {
        if (string.IsNullOrWhiteSpace(command))
            return null;

        var resolvedCommand = command.Replace("{port}", port.ToString());
        var (binary, arguments) = SplitCommand(resolvedCommand);
        if (string.IsNullOrEmpty(binary))
            return null;

        var psi = new ProcessStartInfo
        {
            FileName = binary,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        Process process;
        try
        {
            process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            process.Start();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to start tunnel process '{binary}': {ex.Message}", ex);
        }

        var service = new TunnelService(process);
        _ = service.MonitorOutputAsync();
        return service;
    }

    /// <summary>
    /// Splits a command line into executable and argument string.
    /// The executable may be wrapped in double quotes; the argument string is
    /// passed through unchanged (Windows parses it in the child process).
    /// </summary>
    internal static (string Binary, string Arguments) SplitCommand(string command)
    {
        var trimmed = command.Trim();
        if (trimmed.Length == 0)
            return (string.Empty, string.Empty);

        if (trimmed[0] == '"')
        {
            var closing = trimmed.IndexOf('"', 1);
            if (closing < 0)
                return (trimmed[1..], string.Empty);

            return (trimmed[1..closing], trimmed[(closing + 1)..].TrimStart());
        }

        var firstSpace = trimmed.IndexOf(' ');
        return firstSpace < 0
            ? (trimmed, string.Empty)
            : (trimmed[..firstSpace], trimmed[(firstSpace + 1)..].TrimStart());
    }

    private async Task MonitorOutputAsync()
    {
        var token = _cts.Token;

        // Read stdout and stderr concurrently, looking for the public URL
        var stdoutTask = ReadStreamAsync(_process.StandardOutput, token);
        var stderrTask = ReadStreamAsync(_process.StandardError, token);

        // Watch for process exit at any time, including after the URL was detected:
        // otherwise the UI keeps showing a dead URL (Cloudflare error 1033 for visitors).
        _ = Task.Run(async () =>
        {
            try { await _process.WaitForExitAsync(token); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                if (!_disposed)
                    DalamudApi.PluginLog.Warning(ex, "[Tunnel] Error waiting for process exit.");
                return;
            }

            if (_disposed)
                return;

            string exitCode;
            try { exitCode = _process.ExitCode.ToString(); }
            catch { exitCode = "unknown"; }

            var wasRunning = _status == TunnelStatus.Running;
            _exited = true;
            _publicUrl = null;
            _lastError = $"Tunnel process exited (code {exitCode})";
            _status = TunnelStatus.Error;

            DalamudApi.PluginLog.Warning(wasRunning
                ? $"[Tunnel] Process exited with code {exitCode} after the tunnel was up; public URL is no longer valid."
                : $"[Tunnel] Process exited with code {exitCode} before a public URL was detected.");
        });

        await Task.WhenAll(stdoutTask, stderrTask);
    }

    private async Task ReadStreamAsync(
        System.IO.StreamReader reader,
        CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(token);
                if (line == null) break;

                DalamudApi.PluginLog.Debug($"[Tunnel] {line}");

                if (_publicUrl == null && !_exited && !_disposed)
                {
                    var match = PublicUrlRegex.Match(line);
                    if (match.Success)
                    {
                        _publicUrl = match.Value;
                        _status = TunnelStatus.Running;
                        DalamudApi.PluginLog.Information(
                            $"[Tunnel] Public URL detected: {_publicUrl}");
                    }
                }
            }
        }
        catch (OperationCanceledException) { /* normal shutdown */ }
        catch (Exception ex)
        {
            if (!_disposed)
                DalamudApi.PluginLog.Warning(ex, "[Tunnel] Error reading process output.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _status = TunnelStatus.Stopped;
        _publicUrl = null;

        _cts.Cancel();

        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            DalamudApi.PluginLog.Warning(ex, "[Tunnel] Error killing tunnel process.");
        }
        finally
        {
            _process.Dispose();
            _cts.Dispose();
        }
    }
}
