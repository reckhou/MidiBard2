namespace MidiBard;

/// <summary>
/// What's new, newest first. Add an entry at the top for each update that users should hear about: the window opens
/// once per entry (on login), until the user ticks "don't show again" (<see cref="Configuration.LastSeenChangelogVersion"/>).
/// Keep it to the new features a player notices; refactors and internal changes stay out.
/// </summary>
internal static class Changelog
{
    internal sealed record Entry(string Version, string Date, string[] Added, string[] Changed, string[] Removed);

    public static readonly Entry[] Entries =
    [
        new("1.15.0.175", "2026-12-06",
            Added:
            [
                "Playlist song names from a template of the song's fields, e.g. {SongName} - {Artist} (Settings > Interface > Lists). The search finds songs by file name and by the shown name.",
                "Import rules: export and import them through the clipboard, also between plugin builds; match a rule against the file name, its folder or the full path; search the rules list.",
                "Tag mappings: turn values found by Tags rules into your existing tags, and choose what happens to values with no mapping.",
                "Tags window: song count per tag, sorting, merge tags (renaming onto an existing tag merges them), delete unused tags.",
                "Temp playlist mode: switch to the temp playlist and back.",
                "Instrument names reference as a table: number, icon, default name, accepted names and copy buttons.",
                "Music controls: song delay and default instrument.",
                "One track list for solo and ensemble; the party leader can switch it to solo.",
                "Rebuilt lyrics editor.",
                "The song resumes after switching instrument.",
                "Play on multiple devices: its own settings card with a party command panel; arm heartbeat sync through chat.",
                "Default performer: search the performer to add.",
                "Slash Commands settings page listing every command.",
                "Improved backups.",
                "This What's new window. Open it again with /midibard changelog or from Settings > About.",
            ],
            Changed: [],
            Removed: []),
    ];

    public static Entry Latest => Entries[0];

    public static bool HasUnseen(Configuration config) => config.LastSeenChangelogVersion != Latest.Version;
}
