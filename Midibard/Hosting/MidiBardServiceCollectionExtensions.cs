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
    /// Transition (refactor phase 1): most services still take <see cref="Plugin"/> and read their dependencies
    /// from it, so they are registered through factories and <see cref="Plugin.LoadAsync"/> resolves them in a
    /// fixed order. A service must not resolve another one from its factory unless that one was created earlier
    /// in that order. Later phases replace these factories with real constructor injection.
    /// </para>
    /// <para>
    /// Services migrated to constructor injection are registered by type (refactor phase 2). Their dependencies
    /// must not read other services from <see cref="Plugin"/> in their constructors, since the container may
    /// create them before their turn in that order.
    /// </para>
    /// <para>
    /// The container disposes the services in reverse order of creation.
    /// </para>
    /// </summary>
    public static IServiceCollection AddMidiBard(this IServiceCollection services, Plugin plugin)
    {
        services.AddSingleton(plugin.Config);
        services.AddSingleton<DatabaseAccessor>();
        services.AddSingleton<EnsembleTiming>();
        services.AddSingleton(sp => new BardPlaybackFactory(plugin, sp.GetRequiredService<EnsembleTiming>()));
        services.AddSingleton<PlaybackSession>();
        services.AddSingleton<TransitionWaits>();
        services.AddSingleton<PlaylistNavigator>();

        // UI infrastructure
        services.AddSingleton<OnlineLibraryService>();
        services.AddSingleton(_ => new FileDialogService(plugin.Config.PinnedImportFolders));
        services.AddSingleton(_ => new WindowManager(Plugin.Name, plugin.Config));
        services.AddSingleton(_ => new PluginCommandManager(plugin));

        // IPC and listeners
        services.AddSingleton(sp => new IpcProvider(
            plugin,
            IpcTransportFactory.CreateForHost("MidiBard.IPC", sp.GetRequiredService<IPluginLog>()),
            sp.GetRequiredService<DatabaseAccessor>(),
            sp.GetRequiredService<PlaybackSession>(),
            sp.GetRequiredService<EnsembleTiming>(),
            sp.GetRequiredService<PlaylistNavigator>()));
        services.AddSingleton<PartyWatcher>();
        services.AddSingleton(sp => new ChatWatcher(
            plugin, sp.GetRequiredService<TransitionWaits>(), sp.GetRequiredService<PlaybackSession>(), sp.GetRequiredService<EnsembleController>()));
        services.AddSingleton<InputDeviceManager>();
        services.AddSingleton<PerformanceEvents>();

        // Playlist, playback and ensemble
        services.AddSingleton(sp => new PlaylistManager(
            plugin, sp.GetRequiredService<DatabaseAccessor>(), sp.GetRequiredService<PlaybackSession>(), sp.GetRequiredService<PlaylistNavigator>()));
        services.AddSingleton<RemotePlaybackLifecycle>();
        services.AddSingleton(sp => new RemoteControlStatusMonitor(sp.GetRequiredService<RemotePlaybackLifecycle>().Events));
        services.AddSingleton(sp => new RemoteControlStatusTicker(
            plugin, sp.GetRequiredService<RemoteControlStatusMonitor>(), sp.GetRequiredService<PlaylistNavigator>()));
        services.AddSingleton(sp => new SongRequestService(
            plugin,
            sp.GetRequiredService<PlaybackSession>(),
            sp.GetRequiredService<PlaylistNavigator>(),
            sp.GetRequiredService<SongFlowCoordinator>()));
        services.AddSingleton(sp => new InstrumentSwitcher(plugin, sp.GetRequiredService<PlaybackSession>()));
        services.AddSingleton(sp => new EnsembleManager(
            plugin, sp.GetRequiredService<PlaybackSession>(), sp.GetRequiredService<EnsembleTiming>(), sp.GetRequiredService<EnsembleController>()));
        services.AddSingleton<EnsembleController>();
        services.AddSingleton(sp => new BardPlayDevice(plugin, sp.GetRequiredService<PlaybackSession>(), sp.GetRequiredService<EnsembleTiming>()));
        services.AddSingleton(sp => new MidiPlayerControl(
            plugin, sp.GetRequiredService<TransitionWaits>(), sp.GetRequiredService<PlaybackSession>(), sp.GetRequiredService<PlaylistNavigator>()));
        services.AddSingleton<ISongFlowHost>(sp => new PluginSongFlowHost(
            plugin,
            sp.GetRequiredService<PlaybackSession>(),
            sp.GetRequiredService<EnsembleTiming>(),
            sp.GetRequiredService<EnsembleController>(),
            sp.GetRequiredService<RemotePlaybackLifecycle>()));
        services.AddSingleton<SongFlowCoordinator>();
        services.AddSingleton(sp => new FilePlayback(
            plugin,
            sp.GetRequiredService<DatabaseAccessor>(),
            sp.GetRequiredService<PlaybackSession>(),
            sp.GetRequiredService<PlaylistNavigator>(),
            sp.GetRequiredService<SongFlowCoordinator>()));
        services.AddSingleton(sp => new LyricsPlayer(plugin, sp.GetRequiredService<PlaybackSession>()));
        services.AddSingleton<MidiFileConfigManager>();
        services.AddSingleton(sp => new PlaybackUserActions(
            plugin,
            sp.GetRequiredService<TransitionWaits>(),
            sp.GetRequiredService<PlaybackSession>(),
            sp.GetRequiredService<EnsembleController>(),
            sp.GetRequiredService<PlaylistNavigator>()));
        services.AddSingleton<PerformanceSampleProbe>();
        services.AddSingleton(_ => new ServerBarProvider(plugin));

        // Framework tick, in the order the old Plugin.OnFrameworkUpdate ran them
        services.AddSingleton<IFrameworkTickable>(sp => sp.GetRequiredService<PerformanceEvents>());
        services.AddSingleton<IFrameworkTickable>(sp => sp.GetRequiredService<RemoteControlStatusTicker>());
        services.AddSingleton<IFrameworkTickable>(sp => sp.GetRequiredService<EnsembleManager>());

        return services;
    }
}
