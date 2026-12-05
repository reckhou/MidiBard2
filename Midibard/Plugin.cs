using System;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Interface.Windowing;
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

    internal static PartyWatcher PartyWatcher;

    private readonly Configuration _config;

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ServiceProvider _services;
    private readonly PluginHost _host;
    private DatabaseAccessor? _database;
    private PlaybackSession? _playbackSession;
    private SongFlowCoordinator? _songFlow;
    private RemotePlaybackLifecycle? _lifecycle;
    private EnsembleManager? _ensembleManager;
    private SongRequestService? _songRequests;
    private IpcProvider? _ipcProvider;
    private FileDialogService? _fileDialogService;
    private WindowManager? _windows;
    private int _disposed;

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
        _config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        _config.Initialize(pluginInterface);
        _config.Migrate();

        _services = new ServiceCollection()
            .AddDalamudServices(pluginInterface)
            .AddMidiBard(_config)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        _host = new PluginHost(_services);
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await LoadCoreAsync(cancellationToken);
        }
        catch
        {
            // Dalamud does not dispose a plugin whose load failed: release what was already created
            // (hooks, the IPC transport), or it keeps running in the unloaded assembly context.
            try
            {
                await DisposeAsync();
            }
            catch (Exception e)
            {
                DalamudApi.PluginLog.Error(e, "error when cleaning up after a failed load");
            }

            throw;
        }
    }

    private async Task LoadCoreAsync(CancellationToken cancellationToken)
    {
        // Disk and signature work stays off the framework thread
        await Task.Run(() =>
        {
            if (_config.BackupOnInit)
            {
                BackupService.TryCreateStartupBackup(_config);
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

        OnLanguageChange(_config.UiLanguage ?? _pluginInterface.UiLanguage);
        _pluginInterface.LanguageChanged += OnLanguageChange;
        _pluginInterface.UiBuilder.Draw += DrawUi;
        _pluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        _pluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        if (_config.OpenOnStartup)
        {
            _windows!.Open<MainWindow>(focus: false);
        }
    }

    /// <summary>
    /// Creates the services after the database opened, in a fixed order: some start hooks or subscribe to
    /// game events in their constructors (see <see cref="MidiBardServiceCollectionExtensions.AddMidiBard"/>).
    /// </summary>
    private void CreateServices()
    {
        _playbackSession = Resolve<PlaybackSession>();
        ThemeManager.Initialize(_config, [MidiBardTheme.Theme], MidiBardTheme.Id);
        _fileDialogService = Resolve<FileDialogService>();
        _windows = Resolve<WindowManager>();
        _database!.Reopened += RefreshSongWindows;

        _ipcProvider = Resolve<IpcProvider>();
        // Listeners
        PartyWatcher = Resolve<PartyWatcher>();
        Resolve<InputDeviceManager>();
        Resolve<PerformanceEvents>();
        Resolve<PlaylistNavigator>();
        Resolve<PlaylistManager>();
        _lifecycle = Resolve<RemotePlaybackLifecycle>();
        Resolve<RemoteControlStatusTicker>();
        _songRequests = Resolve<SongRequestService>();
        _lifecycle.Events.Published += _songRequests.OnPlaybackEvent;
        Resolve<InstrumentSwitcher>();
        _ensembleManager = Resolve<EnsembleManager>();
        _ensembleManager.EnsembleStarted += _lifecycle.OnEnsembleStarted;
        Resolve<EnsembleController>();
        Resolve<BardPlayDevice>();
        Resolve<SongPlayer>();
        _songFlow = Resolve<SongFlowCoordinator>();
        _ensembleManager.EnsembleEnded += OnEnsembleEnded;
        Resolve<SongLoader>();
        Resolve<LyricsPlayer>();
        Resolve<MidiFileConfigManager>();
        Resolve<PerformanceSampleProbe>();
        // Lazy: no HTTP client until the browser or a chat download uses it
        Resolve<OnlineLibraryService>();
        // load last
        Resolve<ServerBarProvider>();
        // After every service: the handlers and the chat commands apply messages to them
        _ipcProvider.RegisterHandlers(_services.GetServices<IIpcHandler>());
        Resolve<ChatWatcher>();
        Resolve<PluginCommandManager>();
        Resolve<RemoteControlHost>();

        // Last: windows take services by constructor, and the eager ones are created here
        RegisterWindows();
    }

    private T Resolve<T>() where T : notnull => _services.GetRequiredService<T>();

    private void OnEnsembleEnded() => _ = _songFlow?.OnEnsembleEnded();

    /// <summary>
    /// Windows are created on first use, with their services from the container; the window manager owns them.
    /// MidiBardServiceCollectionTests checks that every constructor parameter is a registered service.
    /// </summary>
    private void RegisterWindows()
    {
        RegisterWindow<SettingsWindow>();
        RegisterWindow<PianoRollWindow>();
        RegisterWindow<EnsembleWindow>();
        RegisterWindow<LyricsEditorWindow>();
        RegisterWindow<PlaylistWindow>();
        RegisterWindow<SongsWindow>();
        RegisterWindow<TagsWindow>();
        RegisterWindow<PlaylistSongEditWindow>();
        RegisterWindow<SongEditWindow>();
        RegisterWindow<ExtractionRulesWindow>();
        RegisterWindow<TrackAssignmentRulesWindow>();
        RegisterWindow<BardMusicLibraryWindow>();
        RegisterWindow<ExportWindow>();
        RegisterWindow<BackupWindow>();
        RegisterWindow<BulkReplaceWindow>();
        RegisterWindow<DebugWindow>();
        RegisterWindow<InstrumentCompensationWindow>();
        RegisterWindow<MidiEditorWindow>();

        // eager: the main window embeds the ensemble panel and is opened on startup
        RegisterWindow<MainWindow>(eager: true);
    }

    private void RegisterWindow<T>(bool eager = false) where T : Window =>
        _windows!.Register(() => ActivatorUtilities.CreateInstance<T>(_services), eager);

    private void DrawUi()
    {
        _fileDialogService?.Draw();
        _windows?.Draw();
    }

    private void ToggleMainUi() => _windows?.Toggle<MainWindow>();

    private void ToggleConfigUi() => _windows?.Toggle<SettingsWindow>();

    private void RefreshSongWindows() => _windows?.RefreshSongWindows();

    public static void OnLanguageChange(string langCode)
    {
        Language.Culture = new CultureInfo(langCode);
    }

    void FreeUnmanagedResources()
    {
        try
        {
            _playbackSession?.Shutdown();
        }
        catch (Exception e)
        {
            DalamudApi.PluginLog.Error(e, "error when disposing playback");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        // Stop drawing and ticking first, then the inbound sources (remote control, IPC),
        // so nothing calls into a service while the container disposes it.
        _pluginInterface.LanguageChanged -= OnLanguageChange;
        _pluginInterface.UiBuilder.Draw -= DrawUi;
        _pluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        _pluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        await _host.StopAsync();
        ChatLinks.RemoveAll();

        _ipcProvider?.Dispose();
        if (_ensembleManager != null && _lifecycle != null)
        {
            _ensembleManager.EnsembleStarted -= _lifecycle.OnEnsembleStarted;
            _ensembleManager.EnsembleEnded -= OnEnsembleEnded;
        }
        if (_lifecycle != null && _songRequests != null)
        {
            _lifecycle.Events.Published -= _songRequests.OnPlaybackEvent;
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

        DryWetMidiNativeResolver.Unregister();

        _config.SaveInBackground();

        FreeUnmanagedResources();
        if (_database != null)
        {
            _database.Reopened -= RefreshSongWindows;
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
