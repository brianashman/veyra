using System;
using Veyra.Core.Primitives;

namespace Veyra.Core.Time;

/// <summary>
/// A host's system clock: true time plus a constant offset plus linear drift since an epoch.
/// A given clock never runs backwards, so the host's own records stay monotonic.
/// </summary>
public sealed class HostClock
{
    private readonly SimInstant _epoch;
    private readonly long _offsetTicks;
    private readonly double _driftTicksPerTick;

    /// <summary>Initializes a clock.</summary>
    /// <param name="epoch">The instant at which the drift is zero.</param>
    /// <param name="offset">The offset from true time at the epoch (positive means the clock runs ahead).</param>
    /// <param name="driftPartsPerMillion">Drift in parts per million; must be greater than -1,000,000.</param>
    public HostClock(SimInstant epoch, TimeSpan offset, double driftPartsPerMillion)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(driftPartsPerMillion, -1_000_000d);
        _epoch = epoch;
        _offsetTicks = offset.Ticks;
        _driftTicksPerTick = driftPartsPerMillion / 1_000_000d;
    }

    /// <summary>Reads the clock at true time <paramref name="trueTime"/>.</summary>
    /// <param name="trueTime">The simulation (true) time.</param>
    /// <returns>The time the host believes it is.</returns>
    public SimInstant Read(SimInstant trueTime)
    {
        long elapsed = trueTime.UtcTicks - _epoch.UtcTicks;
        long drift = (long)(elapsed * _driftTicksPerTick);
        return new SimInstant(trueTime.UtcTicks + _offsetTicks + drift);
    }
}
