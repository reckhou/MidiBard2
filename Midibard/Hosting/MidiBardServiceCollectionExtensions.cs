using Dalamud.Plugin.Services;

using Microsoft.Extensions.DependencyInjection;

using MidiBard.Control;
using MidiBard.Control.CharacterControl;
using MidiBard.Control.MidiControl;
using MidiBard.Control.MidiControl.PlaybackInstance;
using MidiBard.Control.MidiControl.Preview;
using MidiBard.Control.SongFlow;
using MidiBard.Ipc;
using MidiBard.Managers;
using MidiBard.OnlineLibrary;
using MidiBard.RemoteControl;
using MidiBard.Util.Lyrics;

namespace MidiBard.Hosting;

internal static class MidiBardServiceCollectionExtensions
{
    /// <summary>
    /// Registers the plugin's services.
    /// <para>
    /// Two services that call each other take one side as <see cref="System.Lazy{T}"/>
    /// (see <see cref="ZuneCommon.Hosting.ServiceCollectionExtensions.AddLazyResolution"/>); neither may use it
    /// from its constructor.
    /// </para>
    /// <para>
    /// <see cref="Plugin.LoadAsync"/> still resolves the services in a fixed order after the database opens:
    /// some subscribe to game events or start hooks in their constructors.
    /// The container disposes them in reverse order of creation.
    /// </para>
    /// </summary>
    public static IServiceCollection AddMidiBard(this IServiceCollection services, Configuration config)
    {
        services.AddLazyResolution();
        services.AddSingleton(config);
        services.AddSingleton<DatabaseAccessor>();
        services.AddSingleton<EnsembleTiming>();
        services.AddSingleton<BardPlaybackFactory>();
        services.AddSingleton<PlaybackSession>();
        services.AddSingleton<TransitionWaits>();
        services.AddSingleton<PlaylistNavigator>();

        // UI infrastructure
        services.AddSingleton<OnlineLibraryService>();
        services.AddSingleton(sp => new FileDialogService(sp.GetRequiredService<Configuration>().PinnedImportFolders));
        services.AddSingleton(sp => new WindowManager(Plugin.Name, sp.GetRequiredService<Configuration>()));
        services.AddSingleton<IUiNavigator, UiNavigator>();
        // Shared by the main window and TrackListWindow (only one of them draws it at a time)
        services.AddSingleton<TrackListPanel>();
        services.AddSingleton<PluginCommandManager>();
        // One per window that imports songs (holds that window's import progress)
        services.AddTransient<SongImportHelper>();
        // "/midibard help" lists the groups in this order
        services.AddSubcommandGroup<WindowCommands>();
        services.AddSubcommandGroup<PerformanceCommands>();
        services.AddSubcommandGroup<PlaylistCommands>();
        services.AddSubcommandGroup<PlaybackCommands>();

        // IPC and listeners
        services.AddSingleton(sp => new IpcProvider(
            sp.GetRequiredService<Configuration>(),
            IpcTransportFactory.CreateForHost("MidiBard.IPC", sp.GetRequiredService<IPluginLog>())));
        services.AddIpcHandler<PlaybackIpcHandler>();
        services.AddIpcHandler<PlaylistIpcHandler>();
        services.AddIpcHandler<SettingsIpcHandler>();
        services.AddIpcHandler<DatabaseIpcHandler>();
        services.AddIpcHandler<LyricsIpcHandler>();
        services.AddSingleton<PartyWatcher>();
        services.AddSingleton<ChatWatcher>();
        services.AddSingleton<InputDeviceManager>();
        services.AddSingleton<PerformanceEvents>();

        // Playlist, playback and ensemble
        services.AddSingleton<PlaylistManager>();
        services.AddSingleton<RemotePlaybackLifecycle>();
        services.AddSingleton(sp => new RemoteControlStatusMonitor(sp.GetRequiredService<RemotePlaybackLifecycle>().Events));
        services.AddSingleton<RemoteControlStatusTicker>();
        services.AddSingleton<SongRequestService>();
        services.AddSingleton<TunnelHost>();
        services.AddSingleton<RemoteControlService>();
        services.AddHostedSingleton<RemoteControlHost>();
        services.AddSingleton<InstrumentSwitcher>();
        services.AddSingleton<EnsembleManager>();
        services.AddSingleton<EnsembleController>();
        services.AddSingleton<BardPlayDevice>();
        services.AddSingleton<SongPlayer>();
        services.AddSingleton<ISongFlowHost, PluginSongFlowHost>();
        services.AddSingleton<SongFlowCoordinator>();
        services.AddSingleton<SongLoader>();
        services.AddSingleton<LyricsPlayer>();
        services.AddSingleton<MidiFileConfigManager>();
        services.AddSingleton<PerformanceSampleProbe>();
        services.AddSingleton<ServerBarProvider>();

        // Framework tick, in the order the old Plugin.OnFrameworkUpdate ran them
        // Event subscriptions between services, while the host runs
        services.AddSingleton<IHostedService, PluginEventWiring>();

        services.AddSingleton<IFrameworkTickable>(sp => sp.GetRequiredService<PerformanceEvents>());
        services.AddSingleton<IFrameworkTickable>(sp => sp.GetRequiredService<RemoteControlStatusTicker>());
        services.AddSingleton<IFrameworkTickable>(sp => sp.GetRequiredService<EnsembleManager>());

        return services;
    }
}
