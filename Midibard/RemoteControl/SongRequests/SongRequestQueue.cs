using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MidiBard.RemoteControl;

internal sealed record SongRequestSong(
    int SongId,
    string Name,
    string Artist,
    long DurationMs);

internal sealed record SongRequestEntry(
    long RequestId,
    SongRequestSong Song,
    string RequesterId,
    string RequesterName,
    string ClientAddress,
    DateTime RequestedAtUtc);

internal enum SongRequestRejection
{
    None,
    Disabled,
    Paused,
    QueueFull,
    RequesterLimit,
    AddressLimit,
    RequesterCooldown,
    RateLimited,
    AlreadyQueued,
    CurrentlyPlaying,
    SongCooldown,
    SongTooLong,
}

internal sealed record SongRequestAddResult(
    SongRequestEntry? Entry,
    SongRequestRejection Rejection,
    int RetryAfterSeconds = 0)
{
    public bool Accepted => Entry != null;
}

/// <summary>
/// In-memory queue of song requests made from the public request page.
/// Thread-safe; holds no game state, so it can be unit tested on its own.
/// </summary>
internal sealed class SongRequestQueue
{
    // Protects the public endpoints from scripted flooding, independent of the
    // owner-configurable limits.
    internal const int MaxActionsPerAddressPerMinute = 20;

    private readonly object _sync = new();
    private readonly List<SongRequestEntry> _entries = new();
    private readonly Dictionary<string, DateTime> _lastRequestByRequester = new(StringComparer.Ordinal);
    private readonly Dictionary<int, DateTime> _lastPlayedBySong = new();
    private readonly Dictionary<string, Queue<DateTime>> _actionsByAddress = new(StringComparer.Ordinal);

    private long _nextRequestId = 1;
    private long _version = 1;
    private TaskCompletionSource _changed = NewSignal();

    /// <summary>The request that was most recently taken from the queue for playback.</summary>
    public SongRequestEntry? CurrentRequest
    {
        get
        {
            lock (_sync)
                return _currentRequest;
        }
    }

    private SongRequestEntry? _currentRequest;

    public long Version
    {
        get
        {
            lock (_sync)
                return _version;
        }
    }

    public int Count
    {
        get
        {
            lock (_sync)
                return _entries.Count;
        }
    }

    public IReadOnlyList<SongRequestEntry> Snapshot()
    {
        lock (_sync)
            return _entries.ToArray();
    }

    /// <summary>Signals waiting long-polls that something visible changed.</summary>
    public void NotifyChanged()
    {
        lock (_sync)
            BumpVersion();
    }

    /// <summary>
    /// Completes when <see cref="Version"/> moves past <paramref name="knownVersion"/>
    /// or the timeout elapses. Never blocks a thread while waiting.
    /// </summary>
    public async Task WaitForChangeAsync(long knownVersion, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Task signal;
        lock (_sync)
        {
            if (_version != knownVersion)
                return;
            signal = _changed.Task;
        }

        if (timeout <= TimeSpan.Zero)
            return;

        try
        {
            await signal.WaitAsync(timeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            // Nothing changed; caller returns the current state.
        }
    }

    /// <summary>
    /// Counts one public write action from <paramref name="clientAddress"/>.
    /// Returns false when the address exceeded <see cref="MaxActionsPerAddressPerMinute"/>.
    /// </summary>
    public bool TryRegisterAction(string clientAddress, DateTime nowUtc)
    {
        lock (_sync)
        {
            if (!_actionsByAddress.TryGetValue(clientAddress, out var hits))
            {
                hits = new Queue<DateTime>();
                _actionsByAddress[clientAddress] = hits;
            }

            var windowStart = nowUtc.AddMinutes(-1);
            while (hits.Count > 0 && hits.Peek() < windowStart)
                hits.Dequeue();

            if (hits.Count >= MaxActionsPerAddressPerMinute)
                return false;

            hits.Enqueue(nowUtc);
            PruneAddressHits(windowStart);
            return true;
        }
    }

    public SongRequestAddResult TryAdd(
        SongRequestSong song,
        string requesterId,
        string requesterName,
        string clientAddress,
        int? currentSongId,
        SongRequestOptions options,
        DateTime nowUtc)
    {
        lock (_sync)
        {
            if (!options.Enabled)
                return Reject(SongRequestRejection.Disabled);
            if (!options.AcceptingRequests)
                return Reject(SongRequestRejection.Paused);

            if (options.MaxSongDurationSeconds > 0 &&
                song.DurationMs > options.MaxSongDurationSeconds * 1000L)
            {
                return Reject(SongRequestRejection.SongTooLong);
            }

            if (_entries.Any(entry => entry.Song.SongId == song.SongId))
                return Reject(SongRequestRejection.AlreadyQueued);
            if (currentSongId == song.SongId)
                return Reject(SongRequestRejection.CurrentlyPlaying);

            var songCooldown = SongCooldownRemainingLocked(song.SongId, options, nowUtc);
            if (songCooldown > TimeSpan.Zero)
                return Reject(SongRequestRejection.SongCooldown, songCooldown);

            if (_entries.Count >= options.MaxQueueSize)
                return Reject(SongRequestRejection.QueueFull);

            if (_entries.Count(entry => entry.RequesterId == requesterId) >= options.MaxPendingPerRequester)
                return Reject(SongRequestRejection.RequesterLimit);

            if (options.MaxPendingPerAddress > 0 &&
                _entries.Count(entry => entry.ClientAddress == clientAddress) >= options.MaxPendingPerAddress)
            {
                return Reject(SongRequestRejection.AddressLimit);
            }

            var requesterCooldown = RequesterCooldownRemainingLocked(requesterId, options, nowUtc);
            if (requesterCooldown > TimeSpan.Zero)
                return Reject(SongRequestRejection.RequesterCooldown, requesterCooldown);

            var entry = new SongRequestEntry(
                _nextRequestId++,
                song,
                requesterId,
                requesterName,
                clientAddress,
                nowUtc);

            _entries.Add(entry);
            _lastRequestByRequester[requesterId] = nowUtc;
            BumpVersion();
            return new SongRequestAddResult(entry, SongRequestRejection.None);
        }
    }

    /// <summary>Removes a request only when it belongs to <paramref name="requesterId"/>.</summary>
    public bool RemoveOwn(long requestId, string requesterId)
    {
        lock (_sync)
        {
            var index = _entries.FindIndex(entry =>
                entry.RequestId == requestId && entry.RequesterId == requesterId);
            if (index < 0)
                return false;

            _entries.RemoveAt(index);
            // Cancelling should not also cost the person their request cooldown.
            _lastRequestByRequester.Remove(requesterId);
            BumpVersion();
            return true;
        }
    }

    public bool Remove(long requestId)
    {
        lock (_sync)
        {
            var index = _entries.FindIndex(entry => entry.RequestId == requestId);
            if (index < 0)
                return false;

            _entries.RemoveAt(index);
            BumpVersion();
            return true;
        }
    }

    public bool Move(long requestId, int toIndex)
    {
        lock (_sync)
        {
            var index = _entries.FindIndex(entry => entry.RequestId == requestId);
            if (index < 0)
                return false;

            toIndex = Math.Clamp(toIndex, 0, _entries.Count - 1);
            if (toIndex == index)
                return true;

            var entry = _entries[index];
            _entries.RemoveAt(index);
            _entries.Insert(toIndex, entry);
            BumpVersion();
            return true;
        }
    }

    public int Clear()
    {
        lock (_sync)
        {
            var removed = _entries.Count;
            if (removed == 0)
                return 0;

            _entries.Clear();
            BumpVersion();
            return removed;
        }
    }

    /// <summary>
    /// Takes the first request whose song is still available. Requests for songs that
    /// are no longer in the active playlist are dropped on the way.
    /// </summary>
    public SongRequestEntry? TryDequeue(Func<int, bool> songIsAvailable)
    {
        lock (_sync)
        {
            var changed = false;
            try
            {
                while (_entries.Count > 0)
                {
                    var entry = _entries[0];
                    _entries.RemoveAt(0);
                    changed = true;

                    if (!songIsAvailable(entry.Song.SongId))
                        continue;

                    _currentRequest = entry;
                    return entry;
                }

                return null;
            }
            finally
            {
                if (changed)
                    BumpVersion();
            }
        }
    }

    /// <summary>
    /// Takes one specific request (the performer chose it), regardless of its position.
    /// Returns null when it is gone or its song is no longer available.
    /// </summary>
    public SongRequestEntry? TryTake(long requestId, Func<int, bool> songIsAvailable)
    {
        lock (_sync)
        {
            var index = _entries.FindIndex(entry => entry.RequestId == requestId);
            if (index < 0)
                return null;

            var entry = _entries[index];
            if (!songIsAvailable(entry.Song.SongId))
                return null;

            _entries.RemoveAt(index);
            _currentRequest = entry;
            BumpVersion();
            return entry;
        }
    }

    /// <summary>Drops requests whose song is no longer in the active playlist.</summary>
    public int RemoveUnavailable(Func<int, bool> songIsAvailable)
    {
        lock (_sync)
        {
            var removed = _entries.RemoveAll(entry => !songIsAvailable(entry.Song.SongId));
            if (removed > 0)
                BumpVersion();
            return removed;
        }
    }

    public void ClearCurrentRequest()
    {
        lock (_sync)
        {
            if (_currentRequest == null)
                return;

            _currentRequest = null;
            BumpVersion();
        }
    }

    public void MarkPlayed(int songId, DateTime nowUtc)
    {
        lock (_sync)
        {
            _lastPlayedBySong[songId] = nowUtc;
            BumpVersion();
        }
    }

    public TimeSpan SongCooldownRemaining(int songId, SongRequestOptions options, DateTime nowUtc)
    {
        lock (_sync)
            return SongCooldownRemainingLocked(songId, options, nowUtc);
    }

    /// <summary>Songs that cannot be requested yet because they played recently.</summary>
    public IReadOnlyList<(int SongId, TimeSpan Remaining)> SongCooldowns(SongRequestOptions options, DateTime nowUtc)
    {
        lock (_sync)
        {
            return _lastPlayedBySong.Keys
                .Select(songId => (songId, SongCooldownRemainingLocked(songId, options, nowUtc)))
                .Where(item => item.Item2 > TimeSpan.Zero)
                .ToArray();
        }
    }

    public TimeSpan RequesterCooldownRemaining(string requesterId, SongRequestOptions options, DateTime nowUtc)
    {
        lock (_sync)
            return RequesterCooldownRemainingLocked(requesterId, options, nowUtc);
    }

    private TimeSpan SongCooldownRemainingLocked(int songId, SongRequestOptions options, DateTime nowUtc)
    {
        if (options.SongCooldownMinutes <= 0 ||
            !_lastPlayedBySong.TryGetValue(songId, out var playedAt))
        {
            return TimeSpan.Zero;
        }

        var remaining = playedAt.AddMinutes(options.SongCooldownMinutes) - nowUtc;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private TimeSpan RequesterCooldownRemainingLocked(string requesterId, SongRequestOptions options, DateTime nowUtc)
    {
        if (options.RequestCooldownSeconds <= 0 ||
            !_lastRequestByRequester.TryGetValue(requesterId, out var requestedAt))
        {
            return TimeSpan.Zero;
        }

        var remaining = requestedAt.AddSeconds(options.RequestCooldownSeconds) - nowUtc;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private void PruneAddressHits(DateTime windowStart)
    {
        if (_actionsByAddress.Count < 256)
            return;

        foreach (var key in _actionsByAddress
                     .Where(pair => pair.Value.Count == 0 || pair.Value.Last() < windowStart)
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            _actionsByAddress.Remove(key);
        }
    }

    private void BumpVersion()
    {
        _version++;
        var previous = _changed;
        _changed = NewSignal();
        previous.TrySetResult();
    }

    private static TaskCompletionSource NewSignal()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static SongRequestAddResult Reject(SongRequestRejection rejection, TimeSpan retryAfter = default)
        => new(null, rejection, (int)Math.Ceiling(Math.Max(0, retryAfter.TotalSeconds)));

    /// <summary>
    /// A requester ID is a random secret created by the browser. It must look like
    /// one so arbitrary text never ends up as a dictionary key.
    /// </summary>
    public static bool IsValidRequesterId(string? requesterId)
    {
        if (requesterId == null || requesterId.Length is < 16 or > 64)
            return false;

        foreach (var c in requesterId)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_'))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Cleans an optional nickname. Falls back to a stable "Guest-XXXX" name derived from
    /// the requester ID (a hash, so the secret ID itself is never shown to others).
    /// </summary>
    public static string ResolveRequesterName(string? nickname, string requesterId)
    {
        var cleaned = CleanNickname(nickname);
        return cleaned.Length > 0 ? cleaned : DefaultRequesterName(requesterId);
    }

    public static string DefaultRequesterName(string requesterId)
        => "Guest-" + RequesterTag(requesterId);

    /// <summary>Short public tag for a requester; does not reveal the requester ID.</summary>
    public static string RequesterTag(string requesterId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(requesterId));
        return Convert.ToHexString(hash, 0, 2);
    }

    public static string CleanNickname(string? nickname)
    {
        if (string.IsNullOrWhiteSpace(nickname))
            return string.Empty;

        var builder = new StringBuilder(SongRequestOptions.MaxNameLength);
        var lastWasSpace = false;
        foreach (var c in nickname.Trim())
        {
            if (!char.IsWhiteSpace(c) && (char.IsControl(c) || char.IsSurrogate(c) || c is '<' or '>'))
                continue;

            if (char.IsWhiteSpace(c))
            {
                if (lastWasSpace)
                    continue;
                builder.Append(' ');
                lastWasSpace = true;
            }
            else
            {
                builder.Append(c);
                lastWasSpace = false;
            }

            if (builder.Length >= SongRequestOptions.MaxNameLength)
                break;
        }

        return builder.ToString().Trim();
    }
}
