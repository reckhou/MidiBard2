using System;
using System.Collections.Generic;

using MidiBard.Util;

namespace MidiBard;

/// <summary>"/midibard" (alias "/mbard"): no arguments toggles the main window, otherwise runs a subcommand.</summary>
internal sealed class PluginCommandManager : IDisposable
{
    public const string Root = "/midibard";
    public const string RootAlias = "/mbard";

    private readonly WindowManager _windows;
    private readonly SlashCommands _slashCommands = new(DalamudApi.CommandManager, DalamudApi.PluginLog);

    /// <summary>"/midibard &lt;subcommand&gt;" handlers (Commands/Subcommands); "/midibard help" lists them.</summary>
    public SubcommandRegistry Subcommands { get; }

    /// <summary>The subcommands by group, in the order "help" lists them (for the settings' command list).</summary>
    public IReadOnlyList<SubcommandGroupInfo> Groups { get; }

    /// <param name="groups">The subcommand groups, in the order "help" lists them (their registration order).</param>
    public PluginCommandManager(WindowManager windows, IEnumerable<ISubcommandGroup> groups)
    {
        _windows = windows;
        (Subcommands, Groups) = BuildSubcommands(groups);

        _slashCommands.Add(Root, OnMainCommand, "Toggle MidiBard window. Subcommands: /midibard help");
        _slashCommands.Add(RootAlias, OnMainCommand, "Toggle MidiBard window");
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
            _windows.Toggle<MainWindow>();
            return;
        }

        Subcommands.Execute(parsedArgs);
    }

    private static (SubcommandRegistry, IReadOnlyList<SubcommandGroupInfo>) BuildSubcommands(IEnumerable<ISubcommandGroup> groups)
    {
        var registry = new SubcommandRegistry(Root);
        var infos = new List<SubcommandGroupInfo>();
        foreach (var group in groups)
        {
            var first = registry.Commands.Count;
            group.Register(registry);
            var commands = new List<Subcommand>();
            for (var i = first; i < registry.Commands.Count; i++)
                commands.Add(registry.Commands[i]);
            infos.Add(new SubcommandGroupInfo(GroupTitle(group), commands));
        }

        registry.Build();
        return (registry, infos);
    }

    // "PlaybackCommands" -> "Playback"
    private static string GroupTitle(ISubcommandGroup group)
    {
        var name = group.GetType().Name;
        return name.EndsWith("Commands", StringComparison.Ordinal) ? name[..^"Commands".Length] : name;
    }
}

/// <summary>A subcommand group and the subcommands it registered, in order.</summary>
internal sealed record SubcommandGroupInfo(string Title, IReadOnlyList<Subcommand> Commands);
