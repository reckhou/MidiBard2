using System;

namespace MidiBard;

/// <summary>/midibard subcommands: playback and transpose.</summary>
internal static class PlaybackCommands
{
    private const string Root = PluginCommandManager.Root;

    public static void Register(SubcommandRegistry r, Plugin plugin)
    {
        r.Add("playpause", _ => plugin.MidiPlayerControl.PlayPause()).Describe("Play or pause");
        r.Add("play", _ => plugin.MidiPlayerControl.Play()).Describe("Play");
        r.Add("pause", _ => plugin.MidiPlayerControl.Pause()).Describe("Pause");
        r.Add("stop", _ => plugin.MidiPlayerControl.Stop()).Describe("Stop");
        r.Add("next", _ => plugin.MidiPlayerControl.Next()).Describe("Next song");
        r.Add("prev", _ => plugin.MidiPlayerControl.Prev()).Describe("Previous song");
        r.Add("rewind", ctx => MoveTime(plugin, ctx, -1))
            .WithUsage($"{Root} rewind [seconds]").Describe("Rewind (default 5 seconds)");
        r.Add("fastforward", ctx => MoveTime(plugin, ctx, 1))
            .WithUsage($"{Root} fastforward [seconds]").Describe("Fast forward (default 5 seconds)");
        r.Add("transpose", ctx => Transpose(plugin, ctx)).Requires(1).WithUsage($"{Root} transpose <+/-semitones | set <semitones>>")
            .Describe("Change or set the global transpose");
    }

    // optional seconds argument, 5 by default
    private static void MoveTime(Plugin plugin, CommandContext ctx, int direction)
    {
        var seconds = 5d;
        if (ctx.Has(1) && !ctx.TryDouble(1, out seconds))
        {
            ctx.Fail($"\"{ctx[1]}\" is not a number of seconds");
            return;
        }

        plugin.MidiPlayerControl.MoveTime(direction * seconds);
    }

    private static void Transpose(Plugin plugin, CommandContext ctx)
    {
        // the parser keeps "set 3" as one argument
        var parts = ctx.Rest(1).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["set", var value] && int.TryParse(value, out var absolute))
            plugin.Config.TransposeGlobal = absolute;
        else if (parts is [var delta] && int.TryParse(delta, out var relative))
            plugin.Config.TransposeGlobal += relative;
        else
            ctx.Fail();
    }
}
