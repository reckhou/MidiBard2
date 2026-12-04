using System;
using System.IO;

using Dalamud.Plugin;
using Dalamud.Plugin.Services;

using MidiBard.Playlist;
using MidiBard.Playlist.Helpers;
using MidiBard.Playlist.Services;

namespace MidiBard;

/// <summary>
/// Owns the playlist database: opens it, closes it (e.g. while a backup is restored) and reopens it,
/// and exposes the repositories and playlist services built on it.
/// </summary>
/// <remarks>
/// The repositories and services are replaced on every open, so read them when they are used
/// instead of keeping them in a field. They are null while the database is closed.
/// </remarks>
public sealed class DatabaseAccessor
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

    // Repositories
    public ISongRepository SongRepository { get; private set; } = null!;
    public IPlaylistRepository PlaylistRepository { get; private set; } = null!;
    public ITagRepository TagRepository { get; private set; } = null!;

    // Services
    public ISongService SongService { get; private set; } = null!;
    public IPlaylistService PlaylistService { get; private set; } = null!;
    public IPlaylistSongService PlaylistSongService { get; private set; } = null!;
    public IMidiFileService MidiFileService { get; private set; } = null!;
    public ITagService TagService { get; private set; } = null!;
    public IPlaylistExportService PlaylistExportService { get; private set; } = null!;

    /// <summary>Raised after <see cref="Reopen"/>, so views reload their data.</summary>
    public event Action? Reopened;

    /// <summary>
    /// Opens the database and builds the playlist services. On failure the playlist features stay
    /// unavailable and the error is logged; the plugin keeps running.
    /// </summary>
    public void Open()
    {
        var dbPath = Path.Combine(_config.defaultPlaylistFolder ?? _pluginInterface.GetPluginConfigDirectory(), "midibard.db");
        var useWineLock = Dalamud.Utility.Util.IsWine();
        ClearServices();

        LiteDbContext? database = null;
        try
        {
            database = DatabaseInitializationRetryPolicy.Execute(
                () => new LiteDbContext(dbPath, useWineLock),
                retryEnabled: useWineLock,
                timeout: TimeSpan.FromSeconds(30),
                onRetry: (exception, attempt, delay) =>
                    _log.Warning(
                        exception,
                        $"[Database] Initialization attempt {attempt} failed; retrying in {delay.TotalMilliseconds:0} ms"));

            // Services first: IsAvailable turns true only once they exist
            BuildServices(database);
            Current = database;
            _log.Information("Database services initialized successfully");
        }
        catch (Exception ex)
        {
            database?.Dispose();
            Current = null;
            ClearServices();
            _log.Error(ex, "Failed to initialize database - playlist features unavailable");
        }
    }

    public void Close()
    {
        Current?.Dispose();
        Current = null;
        ClearServices();
        _log.Information("[Database] Connection closed.");
    }

    public void Reopen()
    {
        Close();
        Open();
        Reopened?.Invoke();
        _log.Information("[Database] Connection reopened.");
    }

    private void BuildServices(LiteDbContext database)
    {
        SongRepository = database.SongRepository;
        PlaylistRepository = database.PlaylistRepository;
        TagRepository = database.TagRepository;

        MidiFileService = new MidiFileService(_config);
        SongService = new SongService(SongRepository, PlaylistRepository, MidiFileService);
        TagService = new TagService(TagRepository, SongRepository);
        PlaylistService = new PlaylistService(PlaylistRepository);
        PlaylistSongService = new PlaylistSongService(PlaylistRepository, SongRepository);
        PlaylistExportService = new PlaylistExportService();
    }

    private void ClearServices()
    {
        SongRepository = null!;
        PlaylistRepository = null!;
        TagRepository = null!;
        SongService = null!;
        PlaylistService = null!;
        PlaylistSongService = null!;
        MidiFileService = null!;
        TagService = null!;
        PlaylistExportService = null!;
    }
}
