using System;
using System.IO;

using Dalamud.Plugin;
using Dalamud.Plugin.Services;

using MidiBard.Playlist;
using MidiBard.Playlist.Helpers;

namespace MidiBard;

/// <summary>
/// Owns the playlist database: opens it, closes it (e.g. while a backup is restored) and reopens it.
/// The repositories and playlist services are published through <see cref="ServiceContainer"/> while
/// the database is open.
/// </summary>
/// <remarks>
/// Transition (refactor phase 2): <see cref="ServiceContainer"/> stays as the static facade the
/// callers use today; they move to this class folder by folder.
/// </remarks>
internal sealed class DatabaseAccessor
{
    private readonly Configuration _config;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IPluginLog _log;

    public DatabaseAccessor(Configuration config, IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        _config = config;
        _pluginInterface = pluginInterface;
        _log = log;
    }

    /// <summary>The open database, or null when it is closed or failed to open.</summary>
    public LiteDbContext? Current { get; private set; }

    public bool IsAvailable => Current != null;

    /// <summary>Raised after <see cref="Reopen"/>, so views reload their data.</summary>
    public event Action? Reopened;

    /// <summary>
    /// Opens the database and publishes the playlist services. On failure the playlist features stay
    /// unavailable and the error is logged; the plugin keeps running.
    /// </summary>
    public void Open()
    {
        var dbPath = Path.Combine(_config.defaultPlaylistFolder ?? _pluginInterface.GetPluginConfigDirectory(), "midibard.db");
        var useWineLock = Dalamud.Utility.Util.IsWine();
        ServiceContainer.Clear();

        try
        {
            Current = DatabaseInitializationRetryPolicy.Execute(
                () => new LiteDbContext(dbPath, useWineLock),
                retryEnabled: useWineLock,
                timeout: TimeSpan.FromSeconds(30),
                onRetry: (exception, attempt, delay) =>
                    _log.Warning(
                        exception,
                        $"[Database] Initialization attempt {attempt} failed; retrying in {delay.TotalMilliseconds:0} ms"));

            ServiceContainer.Initialize(
                _config,
                Current,
                Current.PlaylistRepository,
                Current.SongRepository,
                Current.TagRepository);
            _log.Information("Database services initialized successfully");
        }
        catch (Exception ex)
        {
            Current?.Dispose();
            Current = null;
            ServiceContainer.Clear();
            _log.Error(ex, "Failed to initialize database - playlist features unavailable");
        }
    }

    public void Close()
    {
        Current?.Dispose();
        Current = null;
        ServiceContainer.Clear();
        _log.Information("[Database] Connection closed.");
    }

    public void Reopen()
    {
        Close();
        Open();
        Reopened?.Invoke();
        _log.Information("[Database] Connection reopened.");
    }
}
