using MidiBard.RemoteControl;

using Shouldly;

namespace MidiBard.Tests.RemoteControl;

public class SongRequestQueueTests
{
    private const string Alice = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Bob = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private static readonly DateTime Now = new(2026, 11, 27, 20, 0, 0, DateTimeKind.Utc);

    private static SongRequestOptions Options(Action<SongRequestOptions>? change = null)
    {
        var options = new SongRequestOptions
        {
            Enabled = true,
            MaxPendingPerRequester = 2,
            MaxPendingPerAddress = 0,
            MaxQueueSize = 10,
            RequestCooldownSeconds = 0,
            SongCooldownMinutes = 0,
        };
        change?.Invoke(options);
        return options;
    }

    private static SongRequestSong Song(int id, long durationMs = 180_000)
        => new(id, "Song " + id, "Artist", durationMs);

    private static SongRequestAddResult Add(
        SongRequestQueue queue,
        int songId,
        string requester = Alice,
        SongRequestOptions? options = null,
        DateTime? now = null,
        string address = "10.0.0.1",
        int? currentSongId = null,
        long durationMs = 180_000)
        => queue.TryAdd(Song(songId, durationMs), requester, "Name", address, currentSongId, options ?? Options(), now ?? Now);

    [Fact]
    public void AcceptedRequestsQueueInOrderAndDequeueFirst()
    {
        var queue = new SongRequestQueue();
        Add(queue, 1).Accepted.ShouldBeTrue();
        Add(queue, 2, Bob).Accepted.ShouldBeTrue();

        queue.Snapshot().Select(entry => entry.Song.SongId).ShouldBe(new[] { 1, 2 });
        queue.TryDequeue(_ => true)!.Song.SongId.ShouldBe(1);
        queue.CurrentRequest!.Song.SongId.ShouldBe(1);
        queue.Count.ShouldBe(1);
    }

    [Fact]
    public void ClosedOrPausedRequestsAreRejected()
    {
        var queue = new SongRequestQueue();
        Add(queue, 1, options: Options(o => o.Enabled = false)).Rejection.ShouldBe(SongRequestRejection.Disabled);
        Add(queue, 1, options: Options(o => o.AcceptingRequests = false)).Rejection.ShouldBe(SongRequestRejection.Paused);
    }

    [Fact]
    public void PerRequesterLimitAppliesOnlyToPendingRequests()
    {
        var queue = new SongRequestQueue();
        Add(queue, 1).Accepted.ShouldBeTrue();
        Add(queue, 2).Accepted.ShouldBeTrue();
        Add(queue, 3).Rejection.ShouldBe(SongRequestRejection.RequesterLimit);
        Add(queue, 3, Bob).Accepted.ShouldBeTrue();

        queue.TryDequeue(_ => true);
        Add(queue, 4).Accepted.ShouldBeTrue();
    }

    [Fact]
    public void PerAddressLimitCatchesManyBrowsersOnOneNetwork()
    {
        var queue = new SongRequestQueue();
        var options = Options(o => o.MaxPendingPerAddress = 2);
        Add(queue, 1, Alice, options).Accepted.ShouldBeTrue();
        Add(queue, 2, Bob, options).Accepted.ShouldBeTrue();
        Add(queue, 3, "cccccccccccccccccccccccccccccccc", options).Rejection.ShouldBe(SongRequestRejection.AddressLimit);
        Add(queue, 3, "cccccccccccccccccccccccccccccccc", options, address: "10.0.0.2").Accepted.ShouldBeTrue();
    }

    [Fact]
    public void QueueSizeDuplicatesCurrentSongAndLengthAreEnforced()
    {
        var queue = new SongRequestQueue();
        var options = Options(o =>
        {
            o.MaxQueueSize = 1;
            o.MaxSongDurationSeconds = 300;
        });

        Add(queue, 1, options: options).Accepted.ShouldBeTrue();
        Add(queue, 1, Bob, options).Rejection.ShouldBe(SongRequestRejection.AlreadyQueued);
        Add(queue, 2, Bob, options).Rejection.ShouldBe(SongRequestRejection.QueueFull);

        var empty = new SongRequestQueue();
        Add(empty, 5, options: options, currentSongId: 5).Rejection.ShouldBe(SongRequestRejection.CurrentlyPlaying);
        Add(empty, 6, options: options, durationMs: 301_000).Rejection.ShouldBe(SongRequestRejection.SongTooLong);
    }

    [Fact]
    public void RequesterCooldownReportsRetryAfter()
    {
        var queue = new SongRequestQueue();
        var options = Options(o => o.RequestCooldownSeconds = 30);

        Add(queue, 1, options: options).Accepted.ShouldBeTrue();
        var rejected = Add(queue, 2, options: options, now: Now.AddSeconds(10));
        rejected.Rejection.ShouldBe(SongRequestRejection.RequesterCooldown);
        rejected.RetryAfterSeconds.ShouldBe(20);

        Add(queue, 2, options: options, now: Now.AddSeconds(30)).Accepted.ShouldBeTrue();
    }

    [Fact]
    public void RecentlyPlayedSongsWaitForTheSongCooldown()
    {
        var queue = new SongRequestQueue();
        var options = Options(o => o.SongCooldownMinutes = 30);
        queue.MarkPlayed(7, Now);

        var rejected = Add(queue, 7, options: options, now: Now.AddMinutes(10));
        rejected.Rejection.ShouldBe(SongRequestRejection.SongCooldown);
        rejected.RetryAfterSeconds.ShouldBe(20 * 60);
        queue.SongCooldowns(options, Now.AddMinutes(10)).Single().SongId.ShouldBe(7);

        Add(queue, 7, options: options, now: Now.AddMinutes(30)).Accepted.ShouldBeTrue();
    }

    [Fact]
    public void PeopleCanOnlyCancelTheirOwnRequestsAndCancellingResetsTheirCooldown()
    {
        var queue = new SongRequestQueue();
        var options = Options(o => o.RequestCooldownSeconds = 60);
        var entry = Add(queue, 1, options: options).Entry!;

        queue.RemoveOwn(entry.RequestId, Bob).ShouldBeFalse();
        queue.RemoveOwn(entry.RequestId, Alice).ShouldBeTrue();
        queue.Count.ShouldBe(0);
        Add(queue, 2, options: options, now: Now.AddSeconds(1)).Accepted.ShouldBeTrue();
    }

    [Fact]
    public void AdminCanMoveRemoveAndClear()
    {
        var queue = new SongRequestQueue();
        var options = Options(o => o.MaxPendingPerRequester = 5);
        var first = Add(queue, 1, options: options).Entry!;
        Add(queue, 2, options: options);
        var third = Add(queue, 3, options: options).Entry!;

        queue.Move(third.RequestId, 0).ShouldBeTrue();
        queue.Snapshot().Select(entry => entry.Song.SongId).ShouldBe(new[] { 3, 1, 2 });

        queue.Remove(first.RequestId).ShouldBeTrue();
        queue.Remove(first.RequestId).ShouldBeFalse();
        queue.Clear().ShouldBe(2);
    }

    [Fact]
    public void PerformerCanTakeAnyRequestOutOfOrder()
    {
        var queue = new SongRequestQueue();
        Add(queue, 1);
        var second = Add(queue, 2, Bob).Entry!;

        queue.TryTake(second.RequestId, songId => songId != 2).ShouldBeNull();
        queue.Count.ShouldBe(2);

        queue.TryTake(second.RequestId, _ => true)!.Song.SongId.ShouldBe(2);
        queue.CurrentRequest!.RequestId.ShouldBe(second.RequestId);
        queue.Snapshot().Select(entry => entry.Song.SongId).ShouldBe(new[] { 1 });
        queue.TryTake(second.RequestId, _ => true).ShouldBeNull();
    }

    [Fact]
    public void DequeueSkipsSongsThatLeftThePlaylist()
    {
        var queue = new SongRequestQueue();
        Add(queue, 1);
        Add(queue, 2, Bob);

        queue.TryDequeue(songId => songId == 2)!.Song.SongId.ShouldBe(2);
        queue.Count.ShouldBe(0);
        queue.TryDequeue(_ => true).ShouldBeNull();
    }

    [Fact]
    public void PublicActionsAreRateLimitedPerAddress()
    {
        var queue = new SongRequestQueue();
        for (var i = 0; i < SongRequestQueue.MaxActionsPerAddressPerMinute; i++)
            queue.TryRegisterAction("10.0.0.1", Now.AddSeconds(i)).ShouldBeTrue();

        queue.TryRegisterAction("10.0.0.1", Now.AddSeconds(30)).ShouldBeFalse();
        queue.TryRegisterAction("10.0.0.2", Now.AddSeconds(30)).ShouldBeTrue();
        queue.TryRegisterAction("10.0.0.1", Now.AddSeconds(61)).ShouldBeTrue();
    }

    [Fact]
    public async Task LongPollReturnsWhenTheQueueChanges()
    {
        var queue = new SongRequestQueue();
        var version = queue.Version;

        var wait = queue.WaitForChangeAsync(version, TimeSpan.FromSeconds(5), CancellationToken.None);
        wait.IsCompleted.ShouldBeFalse();

        Add(queue, 1);
        await wait.WaitAsync(TimeSpan.FromSeconds(1));
        queue.Version.ShouldBeGreaterThan(version);

        // An already-stale version returns immediately; a timeout simply ends the wait.
        await queue.WaitForChangeAsync(version, TimeSpan.FromSeconds(5), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(1));
        await queue.WaitForChangeAsync(queue.Version, TimeSpan.FromMilliseconds(20), CancellationToken.None);
    }

    [Theory]
    [InlineData("0123456789abcdef", true)]
    [InlineData("0123456789abcdef0123456789abcdef", true)]
    [InlineData("short", false)]
    [InlineData("0123456789abcdef<script>", false)]
    [InlineData(null, false)]
    public void RequesterIdsMustLookRandom(string? id, bool valid)
        => SongRequestQueue.IsValidRequesterId(id).ShouldBe(valid);

    [Fact]
    public void NicknamesAreCleanedAndDefaultToAStableGuestName()
    {
        SongRequestQueue.ResolveRequesterName("  Momo   the\tBard <b> ", Alice).ShouldBe("Momo the Bard b");
        SongRequestQueue.ResolveRequesterName(new string('x', 60), Alice).Length.ShouldBe(SongRequestOptions.MaxNameLength);

        var guest = SongRequestQueue.ResolveRequesterName("   ", Alice);
        guest.ShouldStartWith("Guest-");
        guest.ShouldBe(SongRequestQueue.ResolveRequesterName(null, Alice));
        guest.ShouldNotContain(Alice);
        guest.ShouldNotBe(SongRequestQueue.ResolveRequesterName(null, Bob));
    }

    [Fact]
    public void SettingsAreClampedToSaneRanges()
    {
        var normalized = new SongRequestOptions
        {
            MaxPendingPerRequester = 0,
            MaxQueueSize = 10_000,
            RequestCooldownSeconds = -5,
        }.Normalized();

        normalized.MaxPendingPerRequester.ShouldBe(1);
        normalized.MaxQueueSize.ShouldBe(500);
        normalized.RequestCooldownSeconds.ShouldBe(0);
    }

    [Fact]
    public void NormalizedKeepsPlaybackToggles()
    {
        var defaults = new SongRequestOptions().Normalized();
        defaults.RequestsOnly.ShouldBeFalse();
        defaults.AutoPlayRequests.ShouldBeFalse();

        var normalized = new SongRequestOptions { RequestsOnly = true, AutoPlayRequests = true }.Normalized();
        normalized.RequestsOnly.ShouldBeTrue();
        normalized.AutoPlayRequests.ShouldBeTrue();
    }
}
