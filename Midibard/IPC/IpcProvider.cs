using System;

using MidiBard.Control.MidiControl;
using MidiBard.Managers;

namespace MidiBard.Ipc;

/// <summary>
/// Coordinates all IPC handler partials. Transport-agnostic - depends only on
/// <see cref="IpcBus{TMessage, TType}"/> which accepts any <see cref="IIpcTransport"/> implementation.
/// </summary>
internal partial class IpcProvider : IDisposable
{
    private readonly IpcBus<IpcMessage, IpcMessageType> _bus;

    private Plugin Plugin { get; }
    private readonly DatabaseAccessor _database;

    private readonly PlaybackSession _session;
    private readonly EnsembleTiming _timing;

    private readonly PlaylistNavigator _navigator;

    internal IpcProvider(Plugin plugin, IIpcTransport transport, DatabaseAccessor database, PlaybackSession session, EnsembleTiming timing, PlaylistNavigator navigator)
    {
        Plugin = plugin;
        _navigator = navigator;
        _session = session;
        _timing = timing;
        _database = database;
        _bus = new IpcBus<IpcMessage, IpcMessageType>(transport, DalamudApi.PluginLog);
        _bus.RegisterHandlers(this);
    }

    /// <summary>
    /// Enqueues a serialized <see cref="IpcMessage"/> for broadcast.
    /// No-ops when sync is disabled or the transport is unavailable.
    /// </summary>
    public void BroadCast(byte[] serialized, bool includeSelf = false)
    {
        if (!Plugin.Config.SyncClients) return;
        _bus.Broadcast(serialized, includeSelf);
    }

    /// <summary>
    /// Stops the IPC bus. Safe to call more than once (the bus guards it): the plugin stops IPC early
    /// on unload, before the service container disposes everything.
    /// </summary>
    public void Dispose() => _bus.Dispose();
}
