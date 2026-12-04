using Dalamud.Plugin.Services;

using MidiBard.Structs;

namespace MidiBard.Control.CharacterControl;

[AutoConstruct]
internal partial class PerformanceEvents : IFrameworkTickable
{
    private readonly Configuration _config;
    private readonly InstrumentSwitcher _instrumentSwitcher;
    private readonly WindowManager _windows;
    private bool inPerformanceMode { get; set; }

    private uint? savedFps;
    private uint? savedFpsInactive;
    private SettingsDisplayObjectLimit? savedDisplayObjectLimit;

    private void EnteringPerformance()
    {
        if (_config.AutoOpenPlayerWhenPerforming)
            if (!_instrumentSwitcher.SwitchingInstrument)
                _windows.Open<MainWindow>(focus: false);

        if (_config.AutoSetOffAFKSwitchingTime)
        {
            GameSettingsManager.SetAutoAfkSwitchingTime(0);
        }

        if (_config.AutoSetFps)
        {
            savedFps = GameSettingsManager.GetFps();
            GameSettingsManager.SetFps(SettingsFps.Fps60);
        }

        if (_config.AutoSetLimitFpsWhenInactive)
        {
            savedFpsInactive = GameSettingsManager.GetFpsInactive();
            GameSettingsManager.SetFpsInactive(0);
        }

        if (_config.AutoSetDisplayObjectLimit)
        {
            savedDisplayObjectLimit = GameSettingsManager.GetDisplayObjectLimit();
            GameSettingsManager.SetDisplayObjectLimit(SettingsDisplayObjectLimit.Minimum);
        }
    }

    private void ExitingPerformance()
    {
        if (_config.AutoClosePlayerWhenPerforming)
            if (!_instrumentSwitcher.SwitchingInstrument)
                _windows.Close<MainWindow>();

        if (_config.AutoSetFps && savedFps.HasValue)
        {
            GameSettingsManager.SetFps((SettingsFps)savedFps.Value);
            savedFps = null;
        }

        if (_config.AutoSetLimitFpsWhenInactive && savedFpsInactive.HasValue)
        {
            GameSettingsManager.SetFpsInactive(savedFpsInactive.Value);
            savedFpsInactive = null;
        }

        if (_config.AutoSetDisplayObjectLimit && savedDisplayObjectLimit.HasValue)
        {
            GameSettingsManager.SetDisplayObjectLimit(savedDisplayObjectLimit.Value);
            savedDisplayObjectLimit = null;
        }
    }

    public bool InPerformanceMode
    {
        set
        {
            if (value && !inPerformanceMode)
            {
                EnteringPerformance();
            }

            if (!value && inPerformanceMode)
            {
                ExitingPerformance();
            }

            inPerformanceMode = value;
        }
    }

    /// <summary>Tracks entering/leaving performance mode once per framework tick.</summary>
    public void Tick(IFramework framework)
    {
        InPerformanceMode = AgentPerformanceMode.IsInPerformanceMode;
    }
}
