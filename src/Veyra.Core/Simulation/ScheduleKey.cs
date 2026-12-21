using System;
using Veyra.Core.Primitives;

namespace Veyra.Core.Simulation;

/// <summary>
/// Total order of scheduled work: time first, then the global scheduling sequence, so work scheduled
/// earlier runs first at equal timestamps.
/// </summary>
/// <param name="Time">The instant at which the work runs.</param>
/// <param name="Sequence">The global counter value assigned when the work was scheduled.</param>
public readonly record struct ScheduleKey(SimInstant Time, long Sequence) : IComparable<ScheduleKey>
{
    /// <inheritdoc />
    public int CompareTo(ScheduleKey other)
    {
        int byTime = Time.CompareTo(other.Time);
        return byTime != 0 ? byTime : Sequence.CompareTo(other.Sequence);
    }

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> runs before <paramref name="right"/>.</summary>
    public static bool operator <(ScheduleKey left, ScheduleKey right) => left.CompareTo(right) < 0;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> runs before or with <paramref name="right"/>.</summary>
    public static bool operator <=(ScheduleKey left, ScheduleKey right) => left.CompareTo(right) <= 0;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> runs after <paramref name="right"/>.</summary>
    public static bool operator >(ScheduleKey left, ScheduleKey right) => left.CompareTo(right) > 0;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> runs after or with <paramref name="right"/>.</summary>
    public static bool operator >=(ScheduleKey left, ScheduleKey right) => left.CompareTo(right) >= 0;
}
