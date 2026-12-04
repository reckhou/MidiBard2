using System;
using System.Numerics;

using MidiBard.Control.CharacterControl;
using MidiBard.Util;

namespace MidiBard;

/// <summary>"/midibard" (alias "/mbard"): no arguments toggles the main window, otherwise runs a subcommand.</summary>
public class PluginCommandManager : IDisposable
{
    private const string Root = "/midibard";

    private Plugin Plugin { get; }
    private readonly SlashCommands _slashCommands = new(DalamudApi.CommandManager, DalamudApi.PluginLog);

    /// <summary>"/midibard &lt;subcommand&gt;" handlers; "/midibard help" lists them.</summary>
    public SubcommandRegistry Subcommands { get; }

    public PluginCommandManager(Plugin plugin)
    {
        Plugin = plugin;
        Subcommands = BuildSubcommands();

        _slashCommands.Add(Root, OnMainCommand, "Toggle MidiBard window. Subcommands: /midibard help");
        _slashCommands.Add("/mbard", OnMainCommand, "Toggle MidiBard window");
    }

    public void Dispose()
    {
        _slashCommands.Dispose();
    }

    private void OnMainCommand(string command, string args)
    {
        // [subcommand, rest]: the rest stays one argument (song names have spaces)
        var parsedArgs = ArgumentParser.ParseChatArgs(args);
        if (parsedArgs.Count == 0)
        {
            Plugin.Windows.Toggle<MainWindow>();
            return;
        }

        Subcommands.Execute(parsedArgs);
    }

    private SubcommandRegistry BuildSubcommands()
    {
        var r = new SubcommandRegistry(Root);

        // windows
        r.Add("editor", _ => Plugin.Windows.Toggle<MidiEditorWindow>()).Describe("Toggle the MIDI editor");
        r.Add("visual", _ => Plugin.Windows.Toggle<PianoRollWindow>()).Describe("Toggle the piano roll");
        r.Add("debug", _ => Plugin.Windows.Toggle<DebugWindow>()).Describe("Toggle the debug window");
        r.Add("resetwindow", _ => ResetWindowPositions()).Describe("Move the main, playlist and songs windows back on screen");

        // performance
        r.Add("cancel", _ => PerformActions.DoPerformActionOnTick(0)).Describe("Leave performance mode");
        r.Add("perform", Perform).Requires(1).WithUsage($"{Root} perform <instrument name|id|cancel>")
            .Describe("Equip an instrument");
        r.Add("startensemble", _ => Plugin.EnsembleManager.BeginEnsembleReadyCheck()).Describe("Start the ensemble ready check");
        r.Add("stopensemble", _ => Plugin.IpcProvider.UpdateInstrument(false)).Describe("Stop the ensemble on every client");
        r.Add("updateinstrument", _ =>
        {
            if (Plugin.CurrentBardPlayback?.MidiFileConfig is { } midiFileConfig)
                Plugin.IpcProvider.UpdateMidiFileConfig(midiFileConfig);
        }).Describe("Send the current song's track setup to every client");

        // playlist
        r.Add("switchto", SwitchTo).Requires(1).WithUsage($"{Root} switchto <song number>").Describe("Load a song by its playlist number");
        r.Add("loadsong", LoadSong).Requires(1).WithUsage($"{Root} loadsong <song name>").Describe("Load a song by name");
        r.Add("reloadplaylist", _ => Plugin.PlaylistManager.LoadLastPlaylist()).Describe("Reload the current playlist");

        // playback
        r.Add("playpause", _ => Plugin.MidiPlayerControl.PlayPause()).Describe("Play or pause");
        r.Add("play", _ => Plugin.MidiPlayerControl.Play()).Describe("Play");
        r.Add("pause", _ => Plugin.MidiPlayerControl.Pause()).Describe("Pause");
        r.Add("stop", _ => Plugin.MidiPlayerControl.Stop()).Describe("Stop");
        r.Add("next", _ => Plugin.MidiPlayerControl.Next()).Describe("Next song");
        r.Add("prev", _ => Plugin.MidiPlayerControl.Prev()).Describe("Previous song");
        r.Add("rewind", ctx => Plugin.MidiPlayerControl.MoveTime(-(ctx.TryDouble(1, out var seconds) ? seconds : 5)))
            .WithUsage($"{Root} rewind [seconds]").Describe("Rewind (default 5 seconds)");
        r.Add("fastforward", ctx => Plugin.MidiPlayerControl.MoveTime(ctx.TryDouble(1, out var seconds) ? seconds : 5))
            .WithUsage($"{Root} fastforward [seconds]").Describe("Fast forward (default 5 seconds)");
        r.Add("transpose", Transpose).Requires(1).WithUsage($"{Root} transpose <+/-semitones | set <semitones>>")
            .Describe("Change or set the global transpose");

        r.Build();
        return r;
    }

    private void Perform(CommandContext ctx)
    {
        var instrumentInput = ctx[1];
        if (instrumentInput == "cancel")
            PerformActions.DoPerformActionOnTick(0);
        else if (uint.TryParse(instrumentInput, out var id) && id < InstrumentHelper.InstrumentStrings.Length)
            Plugin.InstrumentSwitcher.SwitchToContinue(id);
        else if (Plugin.InstrumentSwitcher.TryParseInstrumentName(instrumentInput, out var byName))
            Plugin.InstrumentSwitcher.SwitchToContinue(byName);
        else
            ctx.Fail($"unknown instrument \"{instrumentInput}\"");
    }

    private void SwitchTo(CommandContext ctx)
    {
        if (ctx.TryInt(1, out var songNumber) && Plugin.PlaylistManager.IsValidSongIndex(songNumber))
        {
            Plugin.MidiPlayerControl.StopLrc();
            Plugin.PlaylistManager.LoadPlayback(songNumber - 1);
        }
    }

    private void LoadSong(CommandContext ctx)
    {
        var songIndex = Plugin.PlaylistManager.FindSongIndex(ctx[1]);
        if (songIndex >= 0)
        {
            Plugin.MidiPlayerControl.StopLrc();
            Plugin.PlaylistManager.LoadPlayback(songIndex);
        }
    }

    private void Transpose(CommandContext ctx)
    {
        // the parser keeps "set 3" as one argument
        var parts = ctx.Rest(1).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["set", var value] && int.TryParse(value, out var absolute))
            Plugin.Config.TransposeGlobal = absolute;
        else if (parts is [var delta] && int.TryParse(delta, out var relative))
            Plugin.Config.TransposeGlobal += relative;
        else
            ctx.Fail();
    }

    private void ResetWindowPositions()
    {
        Plugin.Windows.Get<MainWindow>().Position = new Vector2(10, 10);
        Plugin.Windows.Get<PlaylistWindow>().Position = new Vector2(10, 10);
        Plugin.Windows.Get<SongsWindow>().Position = new Vector2(10, 10);
        DalamudApi.Framework.RunOnTick(() =>
        {
            Plugin.Windows.Get<MainWindow>().Position = null;
            Plugin.Windows.Get<PlaylistWindow>().Position = null;
            Plugin.Windows.Get<SongsWindow>().Position = null;
        }, delayTicks: 3);
    }
}
