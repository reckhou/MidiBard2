using System;
using System.Threading;
using System.Threading.Tasks;

namespace MidiBard.Control.SongFlow;

/// <summary>How a <see cref="TransitionWait"/> ended.</summary>
internal enum TransitionWaitResult
{
    /// <summary>The whole duration went by.</summary>
    Completed,

    /// <summary>Ended early by <see cref="TransitionWait.Skip"/>: the caller goes on as if it had completed.</summary>
    Skipped,

    /// <summary>Ended by <see cref="TransitionWait.Cancel"/>, the caller's token or a newer wait: the caller stops.</summary>
    Canceled,
}

/// <summary>
/// One timed wait between songs (the gap between solo songs, the ensemble's audio tail, the gap
/// between ensemble songs). The flow awaits <see cref="WaitAsync"/>; the UI, chat commands and
/// user actions read <see cref="IsWaiting"/> and <see cref="Progress"/> and end it with
/// <see cref="Skip"/> or <see cref="Cancel"/>.
/// <para>
/// Thread-safe. Only one wait runs at a time: starting another cancels the one in progress.
/// <see cref="Skip"/> and <see cref="Cancel"/> only affect a wait in progress; they are not
/// remembered for the next one.
/// </para>
/// </summary>
internal sealed class TransitionWait
{
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private TaskCompletionSource<TransitionWaitResult>? _pending;
    private long _startTimestamp;
    private TimeSpan _duration;

    public TransitionWait(string name, TimeProvider? time = null)
    {
        Name = name;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Name for logs.</summary>
    public string Name { get; }

    public bool IsWaiting => Volatile.Read(ref _pending) != null;

    /// <summary>Duration of the wait in progress, or zero.</summary>
    public TimeSpan Duration
    {
        get
        {
            lock (_gate)
                return _pending == null ? TimeSpan.Zero : _duration;
        }
    }

    /// <summary>From 0 to 1 while waiting; 0 when not waiting.</summary>
    public float Progress
    {
        get
        {
            lock (_gate)
            {
                if (_pending == null || _duration <= TimeSpan.Zero)
                    return 0;

                var elapsed = _time.GetElapsedTime(_startTimestamp);
                return (float)Math.Clamp(elapsed / _duration, 0, 1);
            }
        }
    }

    /// <summary>Time left in the wait in progress, or zero.</summary>
    public TimeSpan Remaining
    {
        get
        {
            lock (_gate)
            {
                if (_pending == null)
                    return TimeSpan.Zero;

                var remaining = _duration - _time.GetElapsedTime(_startTimestamp);
                return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
            }
        }
    }

    /// <summary>
    /// Waits <paramref name="duration"/>, or less when skipped or canceled. A zero or negative
    /// duration completes at once without showing as waiting.
    /// </summary>
    public async Task<TransitionWaitResult> WaitAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return TransitionWaitResult.Canceled;
        if (duration <= TimeSpan.Zero)
            return TransitionWaitResult.Completed;

        var pending = new TaskCompletionSource<TransitionWaitResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<TransitionWaitResult>? previous;
        lock (_gate)
        {
            previous = _pending;
            _startTimestamp = _time.GetTimestamp();
            _duration = duration;
            Volatile.Write(ref _pending, pending);
        }

        previous?.TrySetResult(TransitionWaitResult.Canceled);

        using var timer = _time.CreateTimer(
            static state => ((TaskCompletionSource<TransitionWaitResult>)state!).TrySetResult(TransitionWaitResult.Completed),
            pending,
            duration,
            Timeout.InfiniteTimeSpan);
        using var registration = cancellationToken.Register(
            static state => ((TaskCompletionSource<TransitionWaitResult>)state!).TrySetResult(TransitionWaitResult.Canceled),
            pending);

        try
        {
            return await pending.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                if (_pending == pending)
                    Volatile.Write(ref _pending, null);
            }
        }
    }

    /// <summary>Ends the wait in progress now; the flow goes on as if it had completed.</summary>
    public void Skip() => End(TransitionWaitResult.Skipped);

    /// <summary>Ends the wait in progress now; the flow stops.</summary>
    public void Cancel() => End(TransitionWaitResult.Canceled);

    private void End(TransitionWaitResult result)
    {
        TaskCompletionSource<TransitionWaitResult>? pending;
        lock (_gate)
        {
            pending = _pending;
            // Cleared here, not only when WaitAsync resumes, so IsWaiting is false as soon as this returns.
            if (pending != null)
                Volatile.Write(ref _pending, null);
        }

        pending?.TrySetResult(result);
    }
}

/// <summary>The waits of the song flow, one per kind (refactor phase 3b).</summary>
internal sealed class TransitionWaits
{
    public TransitionWaits() : this(TimeProvider.System)
    {
    }

    public TransitionWaits(TimeProvider time)
    {
        SongGap = new TransitionWait(nameof(SongGap), time);
        EnsembleTail = new TransitionWait(nameof(EnsembleTail), time);
        EnsembleGap = new TransitionWait(nameof(EnsembleGap), time);
    }

    /// <summary>Solo: <c>SecondsBetweenTracks</c> after a song finishes, before the next one loads.</summary>
    public TransitionWait SongGap { get; }

    /// <summary>
    /// Ensemble leader: from the MIDI's end until the audio ends (indicator delay + stop delay),
    /// before stopping the ensemble.
    /// </summary>
    public TransitionWait EnsembleTail { get; }

    /// <summary>Ensemble leader: after the ensemble ended, before the next song loads and the ready check starts.</summary>
    public TransitionWait EnsembleGap { get; }

    /// <summary>True while either ensemble wait runs.</summary>
    public bool IsEnsembleWaiting => EnsembleTail.IsWaiting || EnsembleGap.IsWaiting;

    public bool IsAnyWaiting => SongGap.IsWaiting || IsEnsembleWaiting;

    /// <summary>Cancels both ensemble waits.</summary>
    public void CancelEnsemble()
    {
        EnsembleTail.Cancel();
        EnsembleGap.Cancel();
    }
}
