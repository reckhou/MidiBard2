using MidiBard.Playlist.Helpers;

namespace MidiBard.Tests.Playlist;

public class PlaybackCompletionPersistencePolicyTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ShouldPersist_NotInParty(bool actualEnsembleModeRunning, bool expected)
    {
        PlaybackCompletionPersistencePolicy.ShouldPersist(
                isInParty: false,
                isPartyLeader: false,
                actualEnsembleModeRunning)
            .ShouldBe(expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldPersist_PartyLeader_ReturnsTrue(bool actualEnsembleModeRunning)
    {
        PlaybackCompletionPersistencePolicy.ShouldPersist(
                isInParty: true,
                isPartyLeader: true,
                actualEnsembleModeRunning)
            .ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldPersist_PartyMember_ReturnsFalse(bool actualEnsembleModeRunning)
    {
        PlaybackCompletionPersistencePolicy.ShouldPersist(
                isInParty: true,
                isPartyLeader: false,
                actualEnsembleModeRunning)
            .ShouldBeFalse();
    }
}
