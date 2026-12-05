using System;

using MidiBard.Control.MidiControl;
using MidiBard.Control.SongFlow;

namespace MidiBard;

/// <summary>/midibard subcommands: playback and transpose.</summary>
[AutoConstruct]
internal sealed partial class PlaybackCommands : ISubcommandGroup
{
    private const string Root = PluginCommandManager.Root;

    private readonly Configuration _config;
    private readonly SongFlowCoordinator _songFlow;
    private readonly PlaybackSession _session;

    public void Register(SubcommandRegistry r)
    {
        r.Add("playpause", _ => _songFlow.PlayPause()).Describe("Play or pause");
        r.Add("play", _ => _songFlow.Play()).Describe("Play");
        r.Add("pause", _ => _songFlow.Pause()).Describe("Pause");
        r.Add("stop", _ => _songFlow.Stop()).Describe("Stop");
        r.Add("next", ctx => { _ = _songFlow.Next(); }).Describe("Next song");
        r.Add("prev", ctx => { _ = _songFlow.Prev(); }).Describe("Previous song");
        r.Add("rewind", ctx => MoveTime(ctx, -1))
            .WithUsage($"{Root} rewind [seconds]").Describe("Rewind (default 5 seconds)");
        r.Add("fastforward", ctx => MoveTime(ctx, 1))
            .WithUsage($"{Root} fastforward [seconds]").Describe("Fast forward (default 5 seconds)");
        r.Add("transpose", ctx => Transpose(ctx)).Requires(1).WithUsage($"{Root} transpose <+/-semitones | set <semitones>>")
            .Describe("Change or set the global transpose");
    }

    // optional seconds argument, 5 by default
    private void MoveTime(CommandContext ctx, int direction)
    {
        var seconds = 5d;
        if (ctx.Has(1) && !ctx.TryDouble(1, out seconds))
        {
            ctx.Fail($"\"{ctx[1]}\" is not a number of seconds");
            return;
        }

        _session.MoveBy(direction * seconds);
    }

    private void Transpose(CommandContext ctx)
    {
        // the parser keeps "set 3" as one argument
        var parts = ctx.Rest(1).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["set", var value] && int.TryParse(value, out var absolute))
            _config.TransposeGlobal = absolute;
        else if (parts is [var delta] && int.TryParse(delta, out var relative))
            _config.TransposeGlobal += relative;
        else
            ctx.Fail();
    }
}
