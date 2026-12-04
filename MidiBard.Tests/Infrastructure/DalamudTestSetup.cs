using System.Reflection;

using Dalamud.Plugin;
using Dalamud.Plugin.Services;

using MidiBard;

using Moq;

namespace MidiBard.Tests.Infrastructure;

/// <summary>
/// Injects a no-op IPluginLog and a plugin interface mock (config directory only) into DalamudApi before tests run.
/// DalamudApi.PluginLog has a private setter, so reflection is used to bypass it.
/// </summary>
public static class DalamudTestSetup
{
    private static bool _initialized;
    private static readonly object _lock = new();

    public static void Initialize()
    {
        if (_initialized) return;
        lock (_lock)
        {
            if (_initialized) return;

            var mock = new Mock<IPluginLog>();
            typeof(DalamudApi)
                .GetProperty("PluginLog", BindingFlags.Public | BindingFlags.Static)!
                .SetValue(null, mock.Object);

            // Configuration's field initializers read the config directory
            var pluginInterface = new Mock<IDalamudPluginInterface>();
            pluginInterface.Setup(p => p.ConfigDirectory)
                .Returns(new DirectoryInfo(Path.Combine(Path.GetTempPath(), "MidiBard.Tests")));
            typeof(DalamudApi)
                .GetProperty("PluginInterface", BindingFlags.Public | BindingFlags.Static)!
                .SetValue(null, pluginInterface.Object);

            _initialized = true;
        }
    }
}
