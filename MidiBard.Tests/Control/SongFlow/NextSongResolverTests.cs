using MidiBard.Control.SongFlow;

namespace MidiBard.Tests.Control.SongFlow;

public class NextSongResolverTests
{
    private const int PlaylistCount = 5;

    // Play modes

    [Fact]
    public void Single_Stops()
    {
        Resolve(PlayMode.Single, navigationIndex: 2).ShouldBe(NextSongDecision.Stop);
    }

    [Fact]
    public void SingleRepeat_ReplaysTheSameSong()
    {
        Resolve(PlayMode.SingleRepeat, navigationIndex: 2).ShouldBe(NextSongDecision.Replay);
    }

    [Fact]
    public void SingleRepeat_ReplaysEvenOnTheLastSong()
    {
        Resolve(PlayMode.SingleRepeat, navigationIndex: PlaylistCount - 1).ShouldBe(NextSongDecision.Replay);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void ListOrdered_AdvancesBeforeTheLastSong(int navigationIndex)
    {
        Resolve(PlayMode.ListOrdered, navigationIndex).ShouldBe(NextSongDecision.Advance(navigationIndex));
    }

    [Theory]
    [InlineData(PlaylistCount - 1)]
    [InlineData(PlaylistCount + 3)]
    public void ListOrdered_StopsAfterTheLastSong(int navigationIndex)
    {
        Resolve(PlayMode.ListOrdered, navigationIndex).ShouldBe(NextSongDecision.Stop);
    }

    [Fact]
    public void ListOrdered_FromTheTop_AdvancesToTheFirstSong()
    {
        // -1: a request played while nothing was playing before, so the playlist starts from the top
        Resolve(PlayMode.ListOrdered, navigationIndex: -1).ShouldBe(NextSongDecision.Advance(-1));
    }

    [Fact]
    public void ListOrdered_EmptyPlaylist_Stops()
    {
        NextSongResolver.Resolve(PlayMode.ListOrdered, -1, playlistCount: 0, requestIndex: null, requestsOnly: false)
            .ShouldBe(NextSongDecision.Stop);
    }

    [Theory]
    [InlineData(PlayMode.ListRepeat)]
    [InlineData(PlayMode.Random)]
    public void ListRepeatAndRandom_AdvanceEvenOnTheLastSong(PlayMode playMode)
    {
        Resolve(playMode, navigationIndex: PlaylistCount - 1)
            .ShouldBe(NextSongDecision.Advance(PlaylistCount - 1));
    }

    [Fact]
    public void UnknownPlayMode_Stops()
    {
        Resolve((PlayMode)99, navigationIndex: 1).ShouldBe(NextSongDecision.Stop);
    }

    // Song requests

    [Theory]
    [InlineData(PlayMode.Single)]
    [InlineData(PlayMode.SingleRepeat)]
    [InlineData(PlayMode.ListOrdered)]
    [InlineData(PlayMode.ListRepeat)]
    [InlineData(PlayMode.Random)]
    public void PendingRequest_WinsOverEveryPlayMode(PlayMode playMode)
    {
        Resolve(playMode, navigationIndex: 1, requestIndex: 3).ShouldBe(NextSongDecision.PlayRequest(3));
    }

    [Fact]
    public void PendingRequest_PlaysEvenAfterTheLastSongOfAnOrderedList()
    {
        Resolve(PlayMode.ListOrdered, navigationIndex: PlaylistCount - 1, requestIndex: 0)
            .ShouldBe(NextSongDecision.PlayRequest(0));
    }

    [Fact]
    public void RequestsOnly_WithARequest_PlaysIt()
    {
        Resolve(PlayMode.ListRepeat, navigationIndex: 1, requestIndex: 4, requestsOnly: true)
            .ShouldBe(NextSongDecision.PlayRequest(4));
    }

    [Theory]
    [InlineData(PlayMode.SingleRepeat)]
    [InlineData(PlayMode.ListOrdered)]
    [InlineData(PlayMode.ListRepeat)]
    [InlineData(PlayMode.Random)]
    public void RequestsOnly_WithAnEmptyQueue_StopsInsteadOfContinuingThePlaylist(PlayMode playMode)
    {
        Resolve(playMode, navigationIndex: 1, requestsOnly: true).ShouldBe(NextSongDecision.Stop);
    }

    // StepIndex

    [Theory]
    [InlineData(PlayMode.Single)]
    [InlineData(PlayMode.SingleRepeat)]
    [InlineData(PlayMode.ListOrdered)]
    [InlineData(PlayMode.ListRepeat)]
    public void StepIndex_MovesOneSongForwardAndBack(PlayMode playMode)
    {
        NextSongResolver.StepIndex(playMode, 2, PlaylistCount, next: true).ShouldBe(3);
        NextSongResolver.StepIndex(playMode, 2, PlaylistCount, next: false).ShouldBe(1);
    }

    [Fact]
    public void StepIndex_ListRepeat_WrapsAroundBothEnds()
    {
        NextSongResolver.StepIndex(PlayMode.ListRepeat, PlaylistCount - 1, PlaylistCount, next: true).ShouldBe(0);
        NextSongResolver.StepIndex(PlayMode.ListRepeat, 0, PlaylistCount, next: false).ShouldBe(PlaylistCount - 1);
    }

    [Fact]
    public void StepIndex_ListRepeat_FromTheTop_StartsAtTheFirstSong()
    {
        NextSongResolver.StepIndex(PlayMode.ListRepeat, -1, PlaylistCount, next: true).ShouldBe(0);
    }

    [Theory]
    [InlineData(PlayMode.Single)]
    [InlineData(PlayMode.ListOrdered)]
    public void StepIndex_NonRepeatingModes_DoNotWrap(PlayMode playMode)
    {
        NextSongResolver.StepIndex(playMode, PlaylistCount - 1, PlaylistCount, next: true).ShouldBe(PlaylistCount);
        NextSongResolver.StepIndex(playMode, 0, PlaylistCount, next: false).ShouldBe(-1);
    }

    [Theory]
    [InlineData(PlayMode.Random)]
    [InlineData((PlayMode)99)]
    public void StepIndex_RandomOrUnknownMode_KeepsTheIndex(PlayMode playMode)
    {
        NextSongResolver.StepIndex(playMode, 2, PlaylistCount, next: true).ShouldBe(2);
    }

    private static NextSongDecision Resolve(
        PlayMode playMode,
        int navigationIndex,
        int? requestIndex = null,
        bool requestsOnly = false)
        => NextSongResolver.Resolve(playMode, navigationIndex, PlaylistCount, requestIndex, requestsOnly);
}
