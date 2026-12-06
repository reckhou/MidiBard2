namespace MidiBard.Playlist.Helpers;

internal static class PlaybackCompletionPersistencePolicy
{
    public static bool ShouldPersist(
        bool isInParty,
        bool isPartyLeader,
        bool actualEnsembleModeRunning)
    {
        if (actualEnsembleModeRunning)
            return isInParty && isPartyLeader;

        // In a party the leader owns the playlist (ensemble play is the default there)
        return !isInParty || isPartyLeader;
    }
}
