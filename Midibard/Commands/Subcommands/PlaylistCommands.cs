using MidiBard.Control.MidiControl;

namespace MidiBard;

/// <summary>/midibard subcommands: playlist.</summary>
[AutoConstruct]
internal sealed partial class PlaylistCommands : ISubcommandGroup
{
    private const string Root = PluginCommandManager.Root;

    private readonly PlaylistNavigator _navigator;
    private readonly PlaylistManager _playlistManager;
    private readonly SongPlayer _songPlayer;

    public void Register(SubcommandRegistry r)
    {
        r.Add("switchto", ctx => SwitchTo(ctx)).Requires(1).WithUsage($"{Root} switchto <song number>")
            .Describe("Load a song by its playlist number");
        r.Add("loadsong", ctx => LoadSong(ctx)).Requires(1).WithUsage($"{Root} loadsong <song name>")
            .Describe("Load a song by name");
        r.Add("reloadplaylist", _ => _playlistManager.LoadLastPlaylist()).Describe("Reload the current playlist");
    }

    private void SwitchTo(CommandContext ctx)
    {
        if (!ctx.TryInt(1, out var songNumber))
        {
            ctx.Fail($"\"{ctx[1]}\" is not a song number");
            return;
        }

        if (!_navigator.IsValidSongIndex(songNumber))
        {
            ctx.Error($"There is no song #{songNumber} in the current playlist.");
            return;
        }

        _songPlayer.StopLrc();
        _playlistManager.LoadPlayback(songNumber - 1);
    }

    private void LoadSong(CommandContext ctx)
    {
        var songIndex = _playlistManager.FindSongIndex(ctx[1]);
        if (songIndex < 0)
        {
            ctx.Error($"Song \"{ctx[1]}\" not found in the current playlist.");
            return;
        }

        _songPlayer.StopLrc();
        _playlistManager.LoadPlayback(songIndex);
    }
}
