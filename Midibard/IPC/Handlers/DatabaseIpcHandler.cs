namespace MidiBard.Ipc;

/// <summary>Applies the database messages: every client lets go of the shared database file, then reopens it.</summary>
[AutoConstruct]
internal sealed partial class DatabaseIpcHandler : IIpcHandler
{
    private readonly DatabaseAccessor _database;

    [IpcHandle(IpcMessageType.DisconnectDatabase)]
    private void HandleDisconnectDatabase(IpcMessage message)
    {
        _database.Close();
    }

    [IpcHandle(IpcMessageType.ReconnectDatabase)]
    private void HandleReconnectDatabase(IpcMessage message)
    {
        _database.Reopen();
    }
}
