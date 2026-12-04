namespace MidiBard.Control.SongFlow;

/// <summary>What to do once a song has finished and the gap between songs is over.</summary>
internal enum NextSongAction
{
    /// <summary>Nothing more to play: playback ends.</summary>
    Stop,

    /// <summary>Play the same song again (<see cref="PlayMode.SingleRepeat"/>).</summary>
    Replay,

    /// <summary>Play the song request at <see cref="NextSongDecision.Index"/>.</summary>
    PlayRequest,

    /// <summary>Move to the next song in play-mode order, counting from <see cref="NextSongDecision.Index"/>.</summary>
    Advance,
}

/// <param name="Action">What to do.</param>
/// <param name="Index">
/// For <see cref="NextSongAction.PlayRequest"/>, the playlist index of the request.
/// For <see cref="NextSongAction.Advance"/>, the index navigation continues from (see <see cref="NextSongResolver.Resolve"/>).
/// Otherwise -1.
/// </param>
internal readonly record struct NextSongDecision(NextSongAction Action, int Index = -1)
{
    public static NextSongDecision Stop => new(NextSongAction.Stop);
    public static NextSongDecision Replay => new(NextSongAction.Replay);
    public static NextSongDecision PlayRequest(int index) => new(NextSongAction.PlayRequest, index);
    public static NextSongDecision Advance(int fromIndex) => new(NextSongAction.Advance, fromIndex);
}

/// <summary>
/// Decides what plays after a song ends. Pure: no I/O and no state, so the solo and the ensemble
/// paths share one rule set.
/// </summary>
internal static class NextSongResolver
{
    /// <summary>
    /// Rules, in order:
    /// <list type="number">
    /// <item>A pending song request wins over every play mode (even <see cref="PlayMode.Single"/>).</item>
    /// <item>Requests-only with an empty queue ends playback instead of continuing the playlist.</item>
    /// <item>Otherwise the play mode decides; <see cref="PlayMode.ListOrdered"/> stops after the last song.</item>
    /// </list>
    /// </summary>
    /// <param name="playMode">The configured play mode.</param>
    /// <param name="navigationIndex">
    /// The index play-mode navigation continues from: the current song, or the playlist position from
    /// before the song requests while a requested song is current (-1 = start from the top).
    /// </param>
    /// <param name="playlistCount">Number of songs in the current playlist.</param>
    /// <param name="requestIndex">The playlist index of the request taken from the queue, if any.</param>
    /// <param name="requestsOnly">Song requests are on in requests-only mode.</param>
    public static NextSongDecision Resolve(
        PlayMode playMode,
        int navigationIndex,
        int playlistCount,
        int? requestIndex,
        bool requestsOnly)
    {
        if (requestIndex is int request)
            return NextSongDecision.PlayRequest(request);

        if (requestsOnly)
            return NextSongDecision.Stop;

        return playMode switch
        {
            PlayMode.Single => NextSongDecision.Stop,
            PlayMode.SingleRepeat => NextSongDecision.Replay,
            PlayMode.ListOrdered when navigationIndex >= playlistCount - 1 => NextSongDecision.Stop,
            PlayMode.ListOrdered or PlayMode.ListRepeat or PlayMode.Random => NextSongDecision.Advance(navigationIndex),
            _ => NextSongDecision.Stop,
        };
    }

    /// <summary>
    /// The index one step from <paramref name="index"/> for the ordered play modes
    /// (<see cref="PlayMode.Random"/> is handled by the shuffle session and an unknown mode keeps the index).
    /// <see cref="PlayMode.ListRepeat"/> wraps around both ends; the other modes do not wrap,
    /// so the result can fall outside the playlist (the loader then refuses it).
    /// </summary>
    public static int StepIndex(PlayMode playMode, int index, int playlistCount, bool next)
    {
        if (playMode is not (PlayMode.Single or PlayMode.SingleRepeat or PlayMode.ListOrdered or PlayMode.ListRepeat))
            return index;

        var stepped = index + (next ? 1 : -1);
        return playMode == PlayMode.ListRepeat
            ? stepped.Cycle(0, playlistCount - 1)
            : stepped;
    }
}
