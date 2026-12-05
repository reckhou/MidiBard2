using MidiBard.Control.SongFlow;

namespace MidiBard.Tests.Control.SongFlow;

public class PluginSongFlowHostTests
{
    [Theory]
    [InlineData(false, 8, false)]
    [InlineData(true, 1, false)]
    [InlineData(true, 2, true)]
    [InlineData(true, 8, true)]
    public void ChatPlaylistSyncMatchesUiSelectionBehavior(
        bool playOnMultipleDevices,
        int partyMemberCount,
        bool expected)
    {
        PluginSongFlowHost.UseChatPlaylistSync(
                playOnMultipleDevices,
                partyMemberCount)
            .ShouldBe(expected);
    }
}
