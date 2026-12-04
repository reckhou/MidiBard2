using System.Numerics;

namespace MidiBard;

/// <summary>/midibard subcommands: windows.</summary>
internal static class WindowCommands
{
    public static void Register(SubcommandRegistry r, Plugin plugin)
    {
        r.Add("editor", _ => plugin.Windows.Toggle<MidiEditorWindow>()).Describe("Toggle the MIDI editor");
        r.Add("visual", _ => plugin.Windows.Toggle<PianoRollWindow>()).Describe("Toggle the piano roll");
        r.Add("debug", _ => plugin.Windows.Toggle<DebugWindow>()).Describe("Toggle the debug window");
        r.Add("resetwindow", _ => ResetWindowPositions(plugin)).Describe("Move the main, playlist and songs windows back on screen");
    }

    private static void ResetWindowPositions(Plugin plugin)
    {
        plugin.Windows.Get<MainWindow>().Position = new Vector2(10, 10);
        plugin.Windows.Get<PlaylistWindow>().Position = new Vector2(10, 10);
        plugin.Windows.Get<SongsWindow>().Position = new Vector2(10, 10);
        DalamudApi.Framework.RunOnTick(() =>
        {
            plugin.Windows.Get<MainWindow>().Position = null;
            plugin.Windows.Get<PlaylistWindow>().Position = null;
            plugin.Windows.Get<SongsWindow>().Position = null;
        }, delayTicks: 3);
    }
}
