using System.Numerics;

namespace MidiBard;

/// <summary>/midibard subcommands: windows.</summary>
[AutoConstruct]
internal sealed partial class WindowCommands : ISubcommandGroup
{
    private readonly WindowManager _windows;

    public void Register(SubcommandRegistry r)
    {
        r.Add("editor", _ => _windows.Toggle<MidiEditorWindow>()).Describe("Toggle the MIDI editor");
        r.Add("visual", _ => _windows.Toggle<PianoRollWindow>()).Describe("Toggle the piano roll");
        r.Add("debug", _ => _windows.Toggle<DebugWindow>()).Describe("Toggle the debug window");
        r.Add("changelog", _ => _windows.Toggle<ChangelogWindow>()).Describe("Toggle the What's new window (changelog)");
        r.Add("resetwindow", _ => ResetWindowPositions()).Describe("Move the main, playlist and songs windows back on screen");
    }

    private void ResetWindowPositions()
    {
        _windows.Get<MainWindow>().Position = new Vector2(10, 10);
        _windows.Get<PlaylistWindow>().Position = new Vector2(10, 10);
        _windows.Get<SongsWindow>().Position = new Vector2(10, 10);
        DalamudApi.Framework.RunOnTick(() =>
        {
            _windows.Get<MainWindow>().Position = null;
            _windows.Get<PlaylistWindow>().Position = null;
            _windows.Get<SongsWindow>().Position = null;
        }, delayTicks: 3);
    }
}
