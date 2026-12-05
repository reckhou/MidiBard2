using System;
using System.Globalization;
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
using MidiBard.Control.SongFlow;
using MidiBard.Ipc;
using MidiBard.Hosting;
using MidiBard.Managers;
using MidiBard.OnlineLibrary;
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
    /// <summary>Transition: for the chat subcommands; inject <see cref="Managers.EnsembleController"/> elsewhere.</summary>
    internal EnsembleController EnsembleController { get; private set; }
    internal InputDeviceManager InputDeviceManager { get; private set; }
    internal PerformanceEvents PerformanceEvents { get; private set; }
    /// <summary>Transition: inject <see cref="Control.MidiControl.PlaybackSession"/> instead where the class is built.</summary>
    internal PlaybackSession PlaybackSession => _playbackSession;
    internal InstrumentSwitcher InstrumentSwitcher { get; private set; }
    internal ChatWatcher ChatWatcher { get; private set; }
    internal SongPlayer SongPlayer { get; private set; }
    /// <summary>Transition: for the chat subcommands and PlaylistManager; inject <see cref="SongFlowCoordinator"/> elsewhere.</summary>
    internal SongFlowCoordinator SongFlow => _songFlow;
    internal LyricsPlayer LyricsPlayer { get; private set; }
    internal MidiFileConfigManager MidiFileConfigManager { get; private set; }
    internal RemotePlaybackLifecycle RemotePlaybackLifecycle { get; private set; }
    /// <summary>Transition: for the remote control settings; inject <see cref="MidiBard.RemoteControl.RemoteControlHost"/> elsewhere.</summary>
    internal RemoteControlHost RemoteControl { get; private set; }
    internal SongRequestService SongRequests { get; private set; }
    internal PerformanceSampleProbe PerformanceSampleProbe { get; private set; }
    internal static PartyWatcher PartyWatcher;
    internal IpcProvider IpcProvider { get; private set; }
    internal ServerBarProvider ServerBarProvider { get; private set; }
    internal OnlineLibraryService OnlineLibrary { get; private set; }

    internal PlaylistManager PlaylistManager { get; private set; }
    /// <summary>Transition: for the chat subcommands; inject <see cref="MidiBard.PlaylistNavigator"/> elsewhere.</summary>
    internal PlaylistNavigator PlaylistNavigator { get; private set; }

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ServiceProvider _services;
    private readonly PluginHost _host;
    private DatabaseAccessor? _database;
    private PlaybackSession? _playbackSession;
    private SongFlowCoordinator? _songFlow;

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
        Config.Initialize(pluginInterface);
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
            _database = Resolve<DatabaseAccessor>();
            _database.Open();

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
        _playbackSession = Resolve<PlaybackSession>();
        ThemeManager.Initialize(Config, [MidiBardTheme.Theme], MidiBardTheme.Id);
        FileDialogService = Resolve<FileDialogService>();
        Windows = Resolve<WindowManager>();
        RegisterWindows();
        _database!.Reopened += RefreshOpenWindows;
        PluginCommandManager = Resolve<PluginCommandManager>();

        IpcProvider = Resolve<IpcProvider>();
        // Listeners
        PartyWatcher = Resolve<PartyWatcher>();
        InputDeviceManager = Resolve<InputDeviceManager>();
        PerformanceEvents = Resolve<PerformanceEvents>();
        PlaylistNavigator = Resolve<PlaylistNavigator>();
        PlaylistManager = Resolve<PlaylistManager>();
        RemotePlaybackLifecycle = Resolve<RemotePlaybackLifecycle>();
        Resolve<RemoteControlStatusTicker>();
        SongRequests = Resolve<SongRequestService>();
        RemotePlaybackLifecycle.Events.Published += SongRequests.OnPlaybackEvent;
        InstrumentSwitcher = Resolve<InstrumentSwitcher>();
        EnsembleManager = Resolve<EnsembleManager>();
        EnsembleManager.EnsembleStarted += RemotePlaybackLifecycle.OnEnsembleStarted;
        EnsembleController = Resolve<EnsembleController>();
        BardPlayDevice = Resolve<BardPlayDevice>();
        SongPlayer = Resolve<SongPlayer>();
        _songFlow = Resolve<SongFlowCoordinator>();
        EnsembleManager.EnsembleEnded += OnEnsembleEnded;
        Resolve<SongLoader>();
        LyricsPlayer = Resolve<LyricsPlayer>();
        MidiFileConfigManager = Resolve<MidiFileConfigManager>();
        PerformanceSampleProbe = Resolve<PerformanceSampleProbe>();
        // Lazy: no HTTP client until the browser or a chat download uses it
        OnlineLibrary = Resolve<OnlineLibraryService>();
        // load last
        ServerBarProvider = Resolve<ServerBarProvider>();
        // After every service: the handlers and the chat commands apply messages to them
        IpcProvider.RegisterHandlers(_services.GetServices<IIpcHandler>());
        ChatWatcher = Resolve<ChatWatcher>();
        RemoteControl = Resolve<RemoteControlHost>();

        //GuitarTonePatch.InitAndApply();
    }

    private T Resolve<T>() where T : notnull => _services.GetRequiredService<T>();

    private void OnEnsembleEnded() => _ = _songFlow?.OnEnsembleEnded();

    /// <summary>
    /// Windows are created on first use; register the ones other windows depend on before the eager ones.
    /// </summary>
    private void RegisterWindows()
    {
        Windows.Register(() => new SettingsWindow(this));
        Windows.Register(() => new PianoRollWindow(this, _playbackSession, Resolve<PlaylistNavigator>()));
        Windows.Register(() => new EnsembleWindow(this, _playbackSession, Resolve<EnsembleController>(), Resolve<SongFlowCoordinator>()));
        Windows.Register(() => new LyricsEditorWindow(this, _database, _playbackSession));
        Windows.Register(() => new PlaylistWindow(this, _database, _playbackSession, Resolve<EnsembleController>(), Resolve<PlaylistNavigator>()));
        Windows.Register(() => new SongsWindow(this, _database));
        Windows.Register(() => new TagsWindow(this, _database));
        Windows.Register(() => new PlaylistSongEditWindow(this, _database));
        Windows.Register(() => new SongEditWindow(this, _database));
        Windows.Register(() => new ExtractionRulesWindow(this));
        Windows.Register(() => new TrackAssignmentRulesWindow(this));
        Windows.Register(() => new BardMusicLibraryWindow(this));
        Windows.Register(() => new ExportWindow(this, _database));
        Windows.Register(() => new BackupWindow(this, _database));
        Windows.Register(() => new BulkReplaceWindow(this, _database));
        Windows.Register(() => new DebugWindow(this, _database));
        Windows.Register(() => new InstrumentCompensationWindow(this, _playbackSession, Resolve<EnsembleTiming>()));
        Windows.Register(() => new MidiEditorWindow(this, _database, Resolve<EnsembleTiming>()));

        // eager: the main window embeds the ensemble panel and is opened on startup
        Windows.Register(() => new MainWindow(
            this, _database, Resolve<TransitionWaits>(), _playbackSession, Resolve<EnsembleTiming>(), Resolve<PlaylistNavigator>(), Resolve<SongFlowCoordinator>()), eager: true);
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

    internal void SaveConfig() => Config.SaveInBackground();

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
                _playbackSession?.Shutdown();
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

        IpcProvider?.Dispose();
        if (EnsembleManager != null && RemotePlaybackLifecycle != null)
        {
            EnsembleManager.EnsembleStarted -= RemotePlaybackLifecycle.OnEnsembleStarted;
            EnsembleManager.EnsembleEnded -= OnEnsembleEnded;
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
        if (_database != null)
        {
            _database.Reopened -= RefreshOpenWindows;
            _database.Close();
        }
        GC.SuppressFinalize(this);
    }

    ~Plugin()
    {
        FreeUnmanagedResources();
        _database?.Current?.Dispose();
    }
}
