using System;
using System.Collections.Generic;

namespace MidiBard.Ipc;

/// <summary>
/// Sends the IPC messages to the other clients (the partials, one per domain). Transport-agnostic - depends only on
/// <see cref="IpcBus{TMessage, TType}"/> which accepts any <see cref="IIpcTransport"/> implementation.
/// Receiving is the <see cref="IIpcHandler"/>s' (refactor phase 4).
/// </summary>
internal partial class IpcProvider : IDisposable
{
    private readonly IpcBus<IpcMessage, IpcMessageType> _bus;
    private readonly Configuration _config;

    internal IpcProvider(Configuration config, IIpcTransport transport)
    {
        _config = config;
        _bus = new IpcBus<IpcMessage, IpcMessageType>(transport, DalamudApi.PluginLog);
    }

    /// <summary>
    /// Registers the handlers' <see cref="IpcHandleAttribute"/> methods. Called once, after the services are built:
    /// a message received before then finds no handler and is dropped (logged).
    /// </summary>
    public void RegisterHandlers(IEnumerable<IIpcHandler> handlers) => _bus.RegisterHandlers(handlers);

    /// <summary>
    /// Enqueues a serialized <see cref="IpcMessage"/> for broadcast.
    /// No-ops when sync is disabled or the transport is unavailable.
    /// </summary>
    public void BroadCast(byte[] serialized, bool includeSelf = false)
    {
        if (!_config.SyncClients) return;
        _bus.Broadcast(serialized, includeSelf);
    }

    /// <summary>
    /// Stops the IPC bus. Safe to call more than once (the bus guards it): the plugin stops IPC early
    /// on unload, before the service container disposes everything.
    /// </summary>
    public void Dispose() => _bus.Dispose();
}
