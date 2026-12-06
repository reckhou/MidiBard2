using System.Collections.Generic;

using MidiBard.Managers;

namespace MidiBard.Tests.Managers;

public class DefaultPerformerEditingTests
{
    [Theory]
    [InlineData(new int[0], "")]
    [InlineData(new[] { 0 }, "1")]
    [InlineData(new[] { 0, 2, 3, 4 }, "1, 3-5")]
    [InlineData(new[] { 4, 0, 1, 1 }, "1-2, 5")]
    public void FormatTracks_IsOneBasedWithRanges(int[] indices, string expected)
    {
        DefaultPerformerEditing.FormatTracks(indices).ShouldBe(expected);
    }

    [Theory]
    [InlineData("", new int[0])]
    [InlineData("1", new[] { 0 })]
    [InlineData("1, 3-5", new[] { 0, 2, 3, 4 })]
    [InlineData("5-3 1;1", new[] { 0, 2, 3, 4 })]
    [InlineData("0, x, 2-, 101, 7", new[] { 6 })]
    public void ParseTracks_ReadsNumbersAndRanges(string text, int[] expected)
    {
        DefaultPerformerEditing.ParseTracks(text).ShouldBe(expected);
    }

    [Fact]
    public void ParseTracks_RoundTripsFormat()
    {
        int[] indices = [1, 2, 3, 7, 9];
        DefaultPerformerEditing.ParseTracks(DefaultPerformerEditing.FormatTracks(indices)).ShouldBe(indices);
    }

    [Fact]
    public void AddPerformer_TakesTheFirstFreeTrack()
    {
        var mapping = new Dictionary<ulong, List<int>> { [1] = [0, 1], [2] = [3] };

        DefaultPerformerEditing.AddPerformer(mapping, 3).ShouldBeTrue();

        mapping[3].ShouldBe([2]);
    }

    [Fact]
    public void AddPerformer_RefusesDuplicatesAndZero()
    {
        var mapping = new Dictionary<ulong, List<int>> { [1] = [0] };

        DefaultPerformerEditing.AddPerformer(mapping, 1).ShouldBeFalse();
        DefaultPerformerEditing.AddPerformer(mapping, 0).ShouldBeFalse();
        mapping.Count.ShouldBe(1);
    }

    [Fact]
    public void SwapTracks_ExchangesTheTwoPerformersTracks()
    {
        var mapping = new Dictionary<ulong, List<int>> { [1] = [0], [2] = [1, 2] };

        DefaultPerformerEditing.SwapTracks(mapping, 1, 2);

        mapping[1].ShouldBe([1, 2]);
        mapping[2].ShouldBe([0]);
    }

    [Fact]
    public void OrderPerformers_FollowsTheMembersThenTheFirstTrack()
    {
        var mapping = new Dictionary<ulong, List<int>> { [10] = [5], [20] = [0], [30] = [2], [40] = [] };

        DefaultPerformerEditing.OrderPerformers(mapping, [30, 99, 10]).ShouldBe([30UL, 10UL, 20UL, 40UL]);
    }
}
