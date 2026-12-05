using MidiBard.Control.CharacterControl;
using MidiBard.Util;

namespace MidiBard;

/// <summary>/midibard subcommands: instruments and ensemble.</summary>
internal static class PerformanceCommands
{
    private const string Root = PluginCommandManager.Root;

    public static void Register(SubcommandRegistry r, Plugin plugin)
    {
        r.Add("cancel", _ => PerformActions.DoPerformActionOnTick(0)).Describe("Leave performance mode");
        r.Add("perform", ctx => Perform(plugin, ctx)).Requires(1).WithUsage($"{Root} perform <instrument name|id|cancel>")
            .Describe("Equip an instrument");
        r.Add("startensemble", _ => plugin.EnsembleManager.BeginEnsembleReadyCheck()).Describe("Start the ensemble ready check");
        r.Add("stopensemble", _ => plugin.IpcProvider.UpdateInstrument(false)).Describe("Stop the ensemble on every client");
        r.Add("updateinstrument", ctx =>
        {
            if (plugin.PlaybackSession.Current?.MidiFileConfig is { } midiFileConfig)
                plugin.IpcProvider.UpdateMidiFileConfig(midiFileConfig);
            else
                ctx.Error("No song is loaded.");
        }).Describe("Send the current song's track setup to every client");
    }

    private static void Perform(Plugin plugin, CommandContext ctx)
    {
        var instrumentInput = ctx[1];
        if (instrumentInput == "cancel")
            PerformActions.DoPerformActionOnTick(0);
        else if (uint.TryParse(instrumentInput, out var id) && id < InstrumentHelper.InstrumentStrings.Length)
            plugin.InstrumentSwitcher.SwitchToContinue(id);
        else if (plugin.InstrumentSwitcher.TryParseInstrumentName(instrumentInput, out var byName))
            plugin.InstrumentSwitcher.SwitchToContinue(byName);
        else
            ctx.Fail($"unknown instrument \"{instrumentInput}\"");
    }
}
