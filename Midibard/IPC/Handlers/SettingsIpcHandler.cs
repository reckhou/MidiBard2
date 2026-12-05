using MidiBard.Control.MidiControl;
using MidiBard.Managers;

namespace MidiBard.Ipc;

/// <summary>Applies the settings messages: the synced config, the default performer, game options and the window.</summary>
[AutoConstruct]
internal sealed partial class SettingsIpcHandler : IIpcHandler
{
    private readonly Configuration _config;
    private readonly PlaylistNavigator _navigator;
    private readonly EnsembleTiming _timing;
    private readonly MidiFileConfigManager _midiFileConfigManager;
    private readonly PlaybackSession _session;
    private readonly WindowManager _windows;

    [IpcHandle(IpcMessageType.SyncAllSettings)]
    private void HandleSyncAllSettings(IpcMessage message)
    {
        var previousPlayMode = (PlayMode)_config.PlayMode;
        _config.UpdateFromJson(message.StringData[0]);
        _navigator.OnPlayModeChanged(previousPlayMode, (PlayMode)_config.PlayMode);
        if (bool.TryParse(message.StringData[1], out var save) && save)
            _config.Save();

        // Invalidate the compensation cache so new InstrumentCompensationOverrides take effect immediately.
        _timing.InvalidateCompensationCache();
    }

    [IpcHandle(IpcMessageType.UpdateDefaultPerformer)]
    private void HandleUpdateDefaultPerformer(IpcMessage message)
    {
        _midiFileConfigManager.defaultPerformer = message.StringData[0].JsonDeserialize<DefaultPerformer>();
        if (_session.IsLoaded)
            _session.Current.MidiFileConfig = _session.Current.ReloadMidiFileConfig(_session.Current.MidiFileConfig);
    }

    [IpcHandle(IpcMessageType.SetOption)]
    private void HandleSetOption(IpcMessage message)
    {
        DalamudApi.GameConfig.System.Set(message.StringData[0], uint.Parse(message.StringData[1]));
    }

    [IpcHandle(IpcMessageType.ShowWindow)]
    private void HandleShowWindow(IpcMessage message)
    {
        var nCmdShow = message.DataStruct<WindowsApi.ShowWindowCommand>();
        var hWnd = DalamudApi.PluginInterface.UiBuilder.WindowHandlePtr;
        var isIconic = WindowsApi.IsIconic(hWnd);
        switch (nCmdShow)
        {
            case WindowsApi.ShowWindowCommand.SW_RESTORE when isIconic:
                _windows.Open<MainWindow>(focus: false);
                WindowsApi.ShowWindow(hWnd, nCmdShow);
                break;
            case WindowsApi.ShowWindowCommand.SW_MINIMIZE when !isIconic:
                _windows.Close<MainWindow>();
                WindowsApi.ShowWindow(hWnd, nCmdShow);
                break;
        }
    }
}
