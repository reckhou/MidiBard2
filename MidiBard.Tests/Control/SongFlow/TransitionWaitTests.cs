using Microsoft.Extensions.Time.Testing;

using MidiBard.Control.SongFlow;

namespace MidiBard.Tests.Control.SongFlow;

public class TransitionWaitTests
{
    private static readonly TimeSpan Ten = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _time = new();
    private readonly TransitionWait _wait;

    public TransitionWaitTests()
    {
        _wait = new TransitionWait("test", _time);
    }

    [Fact]
    public async Task Completes_AfterTheDuration()
    {
        var task = _wait.WaitAsync(Ten);

        _time.Advance(TimeSpan.FromSeconds(9));
        task.IsCompleted.ShouldBeFalse();

        _time.Advance(TimeSpan.FromSeconds(1));
        (await task).ShouldBe(TransitionWaitResult.Completed);
        _wait.IsWaiting.ShouldBeFalse();
    }

    [Fact]
    public async Task Progress_FollowsTheElapsedTime()
    {
        _wait.Progress.ShouldBe(0);

        var task = _wait.WaitAsync(Ten);
        _wait.IsWaiting.ShouldBeTrue();
        _wait.Duration.ShouldBe(Ten);
        _wait.Progress.ShouldBe(0);

        _time.Advance(TimeSpan.FromSeconds(2.5));
        _wait.Progress.ShouldBe(0.25f, 0.0001f);
        _wait.Remaining.ShouldBe(TimeSpan.FromSeconds(7.5));

        _time.Advance(TimeSpan.FromSeconds(7.5));
        await task;
        _wait.Progress.ShouldBe(0);
        _wait.Remaining.ShouldBe(TimeSpan.Zero);
        _wait.Duration.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public async Task Skip_EndsTheWaitAsSkipped()
    {
        var task = _wait.WaitAsync(Ten);

        _wait.Skip();

        _wait.IsWaiting.ShouldBeFalse();
        (await task).ShouldBe(TransitionWaitResult.Skipped);
    }

    [Fact]
    public async Task Cancel_EndsTheWaitAsCanceled()
    {
        var task = _wait.WaitAsync(Ten);

        _wait.Cancel();

        _wait.IsWaiting.ShouldBeFalse();
        (await task).ShouldBe(TransitionWaitResult.Canceled);
    }

    [Fact]
    public async Task CancellationToken_EndsTheWaitAsCanceled()
    {
        using var cts = new CancellationTokenSource();
        var task = _wait.WaitAsync(Ten, cts.Token);

        cts.Cancel();

        (await task).ShouldBe(TransitionWaitResult.Canceled);
        _wait.IsWaiting.ShouldBeFalse();
    }

    [Fact]
    public async Task AlreadyCanceledToken_ReturnsCanceledWithoutWaiting()
    {
        (await _wait.WaitAsync(Ten, new CancellationToken(true))).ShouldBe(TransitionWaitResult.Canceled);
        _wait.IsWaiting.ShouldBeFalse();
    }

    [Fact]
    public async Task ZeroDuration_CompletesAtOnce()
    {
        (await _wait.WaitAsync(TimeSpan.Zero)).ShouldBe(TransitionWaitResult.Completed);
        _wait.IsWaiting.ShouldBeFalse();
    }

    [Fact]
    public async Task SkipOrCancel_WhenNotWaiting_DoesNotAffectTheNextWait()
    {
        _wait.Cancel();
        _wait.Skip();

        var task = _wait.WaitAsync(Ten);
        _wait.IsWaiting.ShouldBeTrue();

        _time.Advance(Ten);
        (await task).ShouldBe(TransitionWaitResult.Completed);
    }

    [Fact]
    public async Task NewWait_CancelsTheOneInProgress()
    {
        var first = _wait.WaitAsync(Ten);
        var second = _wait.WaitAsync(Ten);

        (await first).ShouldBe(TransitionWaitResult.Canceled);
        _wait.IsWaiting.ShouldBeTrue();

        _time.Advance(Ten);
        (await second).ShouldBe(TransitionWaitResult.Completed);
        _wait.IsWaiting.ShouldBeFalse();
    }

    [Fact]
    public async Task Waits_AreIndependent()
    {
        var waits = new TransitionWaits(_time);
        var tail = waits.EnsembleTail.WaitAsync(Ten);
        var gap = waits.EnsembleGap.WaitAsync(Ten);
        waits.IsEnsembleWaiting.ShouldBeTrue();
        waits.IsAnyWaiting.ShouldBeTrue();
        waits.SongGap.IsWaiting.ShouldBeFalse();

        waits.EnsembleGap.Skip();
        (await gap).ShouldBe(TransitionWaitResult.Skipped);
        waits.EnsembleTail.IsWaiting.ShouldBeTrue();

        waits.CancelEnsemble();
        (await tail).ShouldBe(TransitionWaitResult.Canceled);
        waits.IsAnyWaiting.ShouldBeFalse();
    }
}
