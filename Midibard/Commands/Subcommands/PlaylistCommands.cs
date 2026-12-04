namespace MidiBard;

/// <summary>/midibard subcommands: playlist.</summary>
internal static class PlaylistCommands
{
    private const string Root = PluginCommandManager.Root;

    public static void Register(SubcommandRegistry r, Plugin plugin)
    {
        r.Add("switchto", ctx => SwitchTo(plugin, ctx)).Requires(1).WithUsage($"{Root} switchto <song number>")
            .Describe("Load a song by its playlist number");
        r.Add("loadsong", ctx => LoadSong(plugin, ctx)).Requires(1).WithUsage($"{Root} loadsong <song name>")
            .Describe("Load a song by name");
        r.Add("reloadplaylist", _ => plugin.PlaylistManager.LoadLastPlaylist()).Describe("Reload the current playlist");
    }

    private static void SwitchTo(Plugin plugin, CommandContext ctx)
    {
        if (ctx.TryInt(1, out var songNumber) && plugin.PlaylistManager.IsValidSongIndex(songNumber))
        {
            plugin.MidiPlayerControl.StopLrc();
            plugin.PlaylistManager.LoadPlayback(songNumber - 1);
        }
    }

    private static void LoadSong(Plugin plugin, CommandContext ctx)
    {
        var songIndex = plugin.PlaylistManager.FindSongIndex(ctx[1]);
        if (songIndex >= 0)
        {
            plugin.MidiPlayerControl.StopLrc();
            plugin.PlaylistManager.LoadPlayback(songIndex);
        }
    }
}
