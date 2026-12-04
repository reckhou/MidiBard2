using System;

using MidiBard.Util;

namespace MidiBard;

/// <summary>"/midibard" (alias "/mbard"): no arguments toggles the main window, otherwise runs a subcommand.</summary>
public class PluginCommandManager : IDisposable
{
    public const string Root = "/midibard";

    private Plugin Plugin { get; }
    private readonly SlashCommands _slashCommands = new(DalamudApi.CommandManager, DalamudApi.PluginLog);

    /// <summary>"/midibard &lt;subcommand&gt;" handlers (Commands/Subcommands); "/midibard help" lists them.</summary>
    public SubcommandRegistry Subcommands { get; }

    public PluginCommandManager(Plugin plugin)
    {
        Plugin = plugin;
        Subcommands = BuildSubcommands(plugin);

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

    private static SubcommandRegistry BuildSubcommands(Plugin plugin)
    {
        var registry = new SubcommandRegistry(Root);
        WindowCommands.Register(registry, plugin);
        PerformanceCommands.Register(registry, plugin);
        PlaylistCommands.Register(registry, plugin);
        PlaybackCommands.Register(registry, plugin);
        registry.Build();
        return registry;
    }
}
