using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Plugin;

using Microsoft.Extensions.DependencyInjection;

using MidiBard.Control;
using MidiBard.Control.CharacterControl;
using MidiBard.Control.MidiControl;
using MidiBard.Control.MidiControl.PlaybackInstance;
using MidiBard.Control.MidiControl.Preview;
using MidiBard.Ipc;
using MidiBard.Hosting;
using MidiBard.Managers;
using MidiBard.OnlineLibrary;
using MidiBard.Playlist;
using MidiBard.Playlist.Helpers;
using MidiBard.RemoteControl;
using MidiBard.Util;
using MidiBard.Util.Lyrics;
using MidiBard.Resources;

namespace MidiBard;

public sealed class Plugin : IAsyncDalamudPlugin
{
    public static string Name => "MidiBard 2";
    internal static readonly Version Version = typeof(Plugin).Assembly.GetName().Version;

    internal Configuration Config { get; }
    internal WindowManager Windows { get; private set; }
    internal FileDialogService FileDialogService { get; private set; }
    internal PluginCommandManager PluginCommandManager { get; private set; }
    internal BardPlayDevice BardPlayDevice { get; private set; }
    internal EnsembleManager EnsembleManager { get; private set; }
    internal InputDeviceManager InputDeviceManager { get; private set; }
    internal PerformanceEvents PerformanceEvents { get; private set; }
    internal BardPlayback CurrentBardPlayback { get; set; }
    internal InstrumentSwitcher InstrumentSwitcher { get; private set; }
    internal ChatWatcher ChatWatcher { get; private set; }
    internal FilePlayback FilePlayback { get; private set; }
    internal MidiPlayerControl MidiPlayerControl { get; private set; }
    internal PlaybackUserActions PlaybackUserActions { get; private set; }
    internal LyricsPlayer LyricsPlayer { get; private set; }
    internal MidiFileConfigManager MidiFileConfigManager { get; private set; }
    internal RemotePlaybackLifecycle RemotePlaybackLifecycle { get; private set; }
    internal RemoteControlServer? RemoteControlServer { get; private set; }
    internal SongRequestService SongRequests { get; private set; }
    internal string? RemoteControlError { get; private set; }
    internal TunnelService? TunnelService { get; private set; }
    internal string? TunnelError { get; private set; }
    internal PerformanceSampleProbe PerformanceSampleProbe { get; private set; }
    internal static PartyWatcher PartyWatcher;
    internal IpcProvider IpcProvider { get; private set; }
    internal ServerBarProvider ServerBarProvider { get; private set; }
    internal OnlineLibraryService OnlineLibrary { get; private set; }

    // Database
    internal static LiteDbContext? Database { get; private set; }
    internal PlaylistManager PlaylistManager { get; private set; }

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ServiceProvider _services;
    private readonly PluginHost _host;

    /// <summary>
    /// Light setup only: loads the config and builds the service container without creating any service.
    /// The heavy work (backup, database, signatures, services) runs in <see cref="LoadAsync"/>.
    /// </summary>
    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        _pluginInterface = pluginInterface;
        pluginInterface.Create<DalamudApi>();
        ZuneCommonServices.Initialize(pluginInterface);
        Chat.PrintPrefix = "[MidiBard]";
        InstrumentHelper.Initialize();
        Config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Config.Initialize(this, pluginInterface);
        Config.Migrate();

        _services = new ServiceCollection()
            .AddDalamudServices(pluginInterface)
            .AddMidiBard(this)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        _host = new PluginHost(_services);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        // Disk and signature work stays off the framework thread
        await Task.Run(() =>
        {
            if (Config.BackupOnInit)
            {
                BackupService.TryCreateStartupBackup(Config);
            }

            cancellationToken.ThrowIfCancellationRequested();
            InitDatabase();

            DryWetMidiNativeResolver.Register();
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            Offsets.Setup();
        }, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        CreateServices();

        await _host.StartAsync(cancellationToken);

        OnLanguageChange(Config.UiLanguage ?? _pluginInterface.UiLanguage);
        _pluginInterface.LanguageChanged += OnLanguageChange;
        _pluginInterface.UiBuilder.Draw += DrawUi;
        _pluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        _pluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        if (Config.OpenOnStartup)
        {
            Windows.Open<MainWindow>(focus: false);
        }
    }

    /// <summary>
    /// Creates the services in the order their constructors expect: during the transition most of them
    /// still read other services from this class (see <see cref="MidiBardServiceCollectionExtensions.AddMidiBard"/>).
    /// </summary>
    private void CreateServices()
    {
        OnlineLibrary = Resolve<OnlineLibraryService>(); // Lazy: no HTTP client until the browser or a chat download uses it
        ThemeManager.Initialize(Config, [MidiBardTheme.Theme], MidiBardTheme.Id);
        FileDialogService = Resolve<FileDialogService>();
        Windows = Resolve<WindowManager>();
        RegisterWindows();
        PluginCommandManager = Resolve<PluginCommandManager>();

        IpcProvider = Resolve<IpcProvider>();
        // Listeners
        PartyWatcher = Resolve<PartyWatcher>();
        ChatWatcher = Resolve<ChatWatcher>();
        InputDeviceManager = Resolve<InputDeviceManager>();
        PerformanceEvents = Resolve<PerformanceEvents>();
        PlaylistManager = Resolve<PlaylistManager>();
        CurrentBardPlayback = new BardPlayback(this);
        RemotePlaybackLifecycle = Resolve<RemotePlaybackLifecycle>();
        Resolve<RemoteControlStatusTicker>();
        SongRequests = Resolve<SongRequestService>();
        RemotePlaybackLifecycle.Events.Published += SongRequests.OnPlaybackEvent;
        InstrumentSwitcher = Resolve<InstrumentSwitcher>();
        EnsembleManager = Resolve<EnsembleManager>();
        EnsembleManager.EnsembleStart += RemotePlaybackLifecycle.OnEnsembleStarted;
        EnsembleManager.EnsembleStopped += RemotePlaybackLifecycle.OnEnsembleStopped;
        BardPlayDevice = Resolve<BardPlayDevice>();
        MidiPlayerControl = Resolve<MidiPlayerControl>();
        FilePlayback = Resolve<FilePlayback>();
        LyricsPlayer = Resolve<LyricsPlayer>();
        MidiFileConfigManager = Resolve<MidiFileConfigManager>();
        PlaybackUserActions = Resolve<PlaybackUserActions>();
        PerformanceSampleProbe = Resolve<PerformanceSampleProbe>();
        // load last
        ServerBarProvider = Resolve<ServerBarProvider>();
        RefreshRemoteControlServer();

        //GuitarTonePatch.InitAndApply();
    }

    private T Resolve<T>() where T : notnull => _services.GetRequiredService<T>();

    /// <summary>
    /// Windows are created on first use; register the ones other windows depend on before the eager ones.
    /// </summary>
    private void RegisterWindows()
    {
        Windows.Register(() => new SettingsWindow(this));
        Windows.Register(() => new PianoRollWindow(this));
        Windows.Register(() => new EnsembleWindow(this));
        Windows.Register(() => new LyricsEditorWindow(this));
        Windows.Register(() => new PlaylistWindow(this));
        Windows.Register(() => new SongsWindow(this));
        Windows.Register(() => new TagsWindow(this));
        Windows.Register(() => new PlaylistSongEditWindow(this));
        Windows.Register(() => new SongEditWindow(this));
        Windows.Register(() => new ExtractionRulesWindow(this));
        Windows.Register(() => new TrackAssignmentRulesWindow(this));
        Windows.Register(() => new BardMusicLibraryWindow(this));
        Windows.Register(() => new ExportWindow(this));
        Windows.Register(() => new BackupWindow(this));
        Windows.Register(() => new BulkReplaceWindow(this));
        Windows.Register(() => new DebugWindow(this));
        Windows.Register(() => new InstrumentCompensationWindow(this));
        Windows.Register(() => new MidiEditorWindow(this));

        // eager: the main window embeds the ensemble panel and is opened on startup
        Windows.Register(() => new MainWindow(this), eager: true);
    }

    private void DrawUi()
    {
        FileDialogService.Draw();
        Windows.Draw();
    }

    private void ToggleMainUi() => Windows.Toggle<MainWindow>();

    private void ToggleConfigUi() => Windows.Toggle<SettingsWindow>();

    /// <summary>Reloads the data of the open song/playlist windows (e.g. after the database was reopened).</summary>
    internal void RefreshOpenWindows()
    {
        if (Windows.IsOpen<SongsWindow>()) _ = Windows.Get<SongsWindow>().LoadSongsAsync();
        if (Windows.IsOpen<PlaylistWindow>()) _ = Windows.Get<PlaylistWindow>().LoadPlaylistsAsync();
    }

    private void InitDatabase()
    {
        var dbPath = Path.Combine(Config.defaultPlaylistFolder ?? DalamudApi.PluginInterface.GetPluginConfigDirectory(), "midibard.db");
        var useWineLock = Dalamud.Utility.Util.IsWine();
        ServiceContainer.Clear();

        try
        {
            Database = DatabaseInitializationRetryPolicy.Execute(
                () => new LiteDbContext(dbPath, useWineLock),
                retryEnabled: useWineLock,
                timeout: TimeSpan.FromSeconds(30),
                onRetry: (exception, attempt, delay) =>
                    DalamudApi.PluginLog.Warning(
                        exception,
                        $"[Database] Initialization attempt {attempt} failed; retrying in {delay.TotalMilliseconds:0} ms"));

            ServiceContainer.Initialize(
                Config,
                Database,
                Database.PlaylistRepository,
                Database.SongRepository,
                Database.TagRepository);
            DalamudApi.PluginLog.Information("Database services initialized successfully");
        }
        catch (Exception ex)
        {
            Database?.Dispose();
            Database = null;
            ServiceContainer.Clear();
            DalamudApi.PluginLog.Error(ex, "Failed to initialize database - playlist features unavailable");
        }
    }

    internal void CloseDatabase()
    {
        Database?.Dispose();
        Database = null;
        ServiceContainer.Clear();
        DalamudApi.PluginLog.Information("[Database] Connection closed.");
    }

    internal void ReopenDatabase()
    {
        CloseDatabase();
        InitDatabase();
        RefreshOpenWindows();
        DalamudApi.PluginLog.Information("[Database] Connection reopened.");
    }

    internal string RemoteControlStatus =>
        !Config.RemoteControlEnabled
            ? "Disabled"
            : RemoteControlServer?.IsListening == true
                ? $"Listening on localhost:{Config.RemoteControlPort}"
                : RemoteControlError ?? "Unavailable";

    internal string TunnelStatus =>
        !Config.TunnelEnabled
            ? Language.setting_tunnel_status_stopped
            : TunnelService?.Status switch
            {
                ZuneCommon.RemoteControl.TunnelStatus.Starting => Language.setting_tunnel_status_starting,
                ZuneCommon.RemoteControl.TunnelStatus.Running => Language.setting_tunnel_status_running,
                ZuneCommon.RemoteControl.TunnelStatus.Error => TunnelError ?? TunnelService?.LastError ?? Language.setting_tunnel_status_error,
                _ => TunnelError ?? Language.setting_tunnel_status_error,
            };

    internal void RefreshRemoteControlServer()
    {
        RemoteControlServer?.Dispose();
        RemoteControlServer = null;
        RemoteControlError = null;

        if (!Config.RemoteControlEnabled)
            return;

        if (string.IsNullOrWhiteSpace(Config.RemoteControlToken))
        {
            Config.RemoteControlToken = GenerateRemoteControlToken();
            SaveConfig();
        }

        RemoteControlServer? server = null;
        try
        {
            server = new RemoteControlServer(
                new RemoteControlService(this),
                Config.RemoteControlPort,
                Config.RemoteControlToken,
                SongRequests,
                () => Config.SongRequestEmbedOrigins);
            server.Start();
            RemoteControlServer = server;
            DalamudApi.PluginLog.Information(
                $"[RemoteControl] Listening on localhost:{Config.RemoteControlPort}");
        }
        catch (SocketException socketEx) when (
            socketEx.SocketErrorCode == SocketError.AddressAlreadyInUse ||
            socketEx.SocketErrorCode == SocketError.AccessDenied)
        {
            RemoteControlError = Language.setting_remote_port_in_use;
            server?.Dispose();
            RemoteControlServer = null;
            DalamudApi.PluginLog.Warning(
                socketEx,
                $"[RemoteControl] Port {Config.RemoteControlPort} is already in use.");
        }
        catch (Exception exception)
        {
            RemoteControlError = exception.Message;
            server?.Dispose();
            RemoteControlServer = null;
            DalamudApi.PluginLog.Warning(
                exception,
                "[RemoteControl] Failed to start listener; MidiBard will continue without remote control.");
        }
    }

    internal void RefreshTunnelService()
    {
        TunnelService?.Dispose();
        TunnelService = null;
        TunnelError = null;

        if (!Config.TunnelEnabled || !Config.RemoteControlEnabled)
            return;

        if (string.IsNullOrWhiteSpace(Config.TunnelCommand))
            return;

        // Only the client that owns the remote-control port runs the tunnel
        if (RemoteControlServer?.IsListening != true)
        {
            TunnelError = RemoteControlError ?? "Remote control server is not running on this client";
            DalamudApi.PluginLog.Information(
                $"[Tunnel] Skipped - remote control server is not listening on this client ({TunnelError}).");
            return;
        }

        try
        {
            var svc = ZuneCommon.RemoteControl.TunnelService.TryStart(Config.TunnelCommand, Config.RemoteControlPort);
            if (svc == null)
            {
                TunnelError = Language.setting_tunnel_status_error;
                DalamudApi.PluginLog.Information("[Tunnel] Skipped - empty tunnel command.");
            }
            else
            {
                TunnelService = svc;
                DalamudApi.PluginLog.Information("[Tunnel] Started.");
            }
        }
        catch (Exception exception)
        {
            TunnelError = exception.Message;
            DalamudApi.PluginLog.Warning(exception, "[Tunnel] Failed to start tunnel process.");
        }
    }

    internal void RegenerateRemoteControlToken()
    {
        Config.RemoteControlToken = GenerateRemoteControlToken();
        SaveConfig();
        RefreshRemoteControlServer();
    }

    private static string GenerateRemoteControlToken()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    internal void SaveConfig()
    {
        var startNew = Stopwatch.StartNew();
        Task.Run(() =>
        {
            try
            {
                Config.Save();
                DalamudApi.PluginLog.Verbose($"config saved in {startNew.Elapsed.TotalMilliseconds}ms");
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Warning($"error when saving config {e.Message}");
            }
        });
    }

    public static void OnLanguageChange(string langCode)
    {
        Language.Culture = new CultureInfo(langCode);
    }

    void FreeUnmanagedResources()
    {
        try
        {
            try
            {
                CurrentBardPlayback?.Stop();
                CurrentBardPlayback?.Dispose();
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Error(e, "error when disposing playback");
            }

#if DEBUG
            // Testhooks.Instance?.Dispose();
#endif
        }
        catch (Exception e2)
        {
            DalamudApi.PluginLog.Error(e2, "error when disposing midibard");
        }
    }

    public async ValueTask DisposeAsync()
    {
        // Stop drawing and ticking first, then the inbound sources (remote control, IPC),
        // so nothing calls into a service while the container disposes it.
        _pluginInterface.LanguageChanged -= OnLanguageChange;
        _pluginInterface.UiBuilder.Draw -= DrawUi;
        _pluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        _pluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        await _host.StopAsync();
        ChatLinks.RemoveAll();

        RemoteControlServer?.Dispose();
        RemoteControlServer = null;
        TunnelService?.Dispose();
        TunnelService = null;

        IpcProvider?.Dispose();
        if (EnsembleManager != null && RemotePlaybackLifecycle != null)
        {
            EnsembleManager.EnsembleStart -= RemotePlaybackLifecycle.OnEnsembleStarted;
            EnsembleManager.EnsembleStopped -= RemotePlaybackLifecycle.OnEnsembleStopped;
        }
        if (RemotePlaybackLifecycle != null && SongRequests != null)
        {
            RemotePlaybackLifecycle.Events.Published -= SongRequests.OnPlaybackEvent;
        }

        // Disposes every service it created, in reverse order of creation
        try
        {
            await _services.DisposeAsync();
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e, "error when disposing services");
        }

        // GuitarTonePatch.Dispose();
        DryWetMidiNativeResolver.Unregister();

        SaveConfig();

        FreeUnmanagedResources();
        CloseDatabase();
        GC.SuppressFinalize(this);
    }

    ~Plugin()
    {
        FreeUnmanagedResources();
        Database?.Dispose();
    }
}
