namespace Veyra.Core.Time;

/// <summary>
/// Policy for resolving ambiguous (overlap) or non-existent (gap) local wall-clock times.
/// </summary>
public enum LocalTimeResolution
{
    /// <summary>
    /// Shifts a non-existent local time (spring-forward gap) forward by the gap length.
    /// For overlaps, selects the earlier occurrence.
    /// </summary>
    ShiftForward,

    /// <summary>
    /// Selects the earlier (first) occurrence of an ambiguous local time.
    /// For gaps, shifts forward by the gap length.
    /// </summary>
    Earlier,

    /// <summary>
    /// Selects the later (second) occurrence of an ambiguous local time.
    /// For gaps, shifts forward by the gap length.
    /// </summary>
    Later,

    /// <summary>
    /// Returns both occurrences of an ambiguous local time in chronological order.
    /// For gaps, shifts forward by the gap length.
    /// </summary>
    Both,
}
