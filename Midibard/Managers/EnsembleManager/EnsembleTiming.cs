using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MidiBard.Managers;

/// <summary>
/// The ensemble's clock and the per-instrument delay compensation applied while it runs.
/// <see cref="Control.BardPlayDevice"/> reads it to decide whether to buffer events and by how much;
/// <see cref="EnsembleManager"/> starts and resets it.
/// </summary>
/// <remarks>
/// Refactor phase 3d: split from EnsembleManager so the device no longer depends on it,
/// which breaks the BardPlayDevice ↔ EnsembleManager cycle.
/// </remarks>
[AutoConstruct]
internal sealed partial class EnsembleTiming
{
    private readonly Configuration _config;

    /// <summary>Runs from the ensemble's start until it stops; MIDI events are compensated while it runs.</summary>
    public Stopwatch Timer { get; } = new();

    /// <summary>True while an ensemble plays: events go through the compensation buffer.</summary>
    public bool IsRunning => Timer.IsRunning;

    /// <summary>Time since the ensemble started, or zero.</summary>
    public TimeSpan Elapsed => Timer.Elapsed;

    /// <summary>Debug: <see cref="Elapsed"/> at each ensemble packet received during the current ensemble.</summary>
    public List<TimeSpan> ReceivedPacketTimes { get; } = new();

    /// <summary>Called when the ensemble starts, right before playback starts.</summary>
    public void Start()
    {
        Timer.Restart();
    }

    /// <summary>Called when the ensemble ends: stops compensating.</summary>
    public void Reset()
    {
        Timer.Reset();
    }
}
