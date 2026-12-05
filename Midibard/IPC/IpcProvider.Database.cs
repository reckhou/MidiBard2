namespace MidiBard.Ipc;

internal partial class IpcProvider
{
    public void BroadcastDisconnectDatabase()
    {
        var message = IpcMessage.Create(IpcMessageType.DisconnectDatabase).Serialize();
        BroadCast(message, includeSelf: true);
    }

    public void BroadcastReconnectDatabase()
    {
        var message = IpcMessage.Create(IpcMessageType.ReconnectDatabase).Serialize();
        BroadCast(message, includeSelf: true);
    }
}
