namespace MidiBard;

internal static class WindowManagerExtensions
{
    /// <summary>Reloads the data of the open song and playlist windows (e.g. after the database was reopened).</summary>
    public static void RefreshSongWindows(this WindowManager windows)
    {
        if (windows.IsOpen<SongsWindow>()) _ = windows.Get<SongsWindow>().LoadSongsAsync();
        if (windows.IsOpen<PlaylistWindow>()) _ = windows.Get<PlaylistWindow>().LoadPlaylistsAsync();
    }
}
