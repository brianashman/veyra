using System;

namespace Veyra.Core.Time;

/// <summary>Identifies a time zone by its canonical IANA identifier (for example <c>"America/Chicago"</c>).</summary>
/// <param name="Value">The non-empty IANA time zone identifier.</param>
public readonly record struct TimeZoneId(string Value) : IComparable<TimeZoneId>
{
    /// <summary>Gets the canonical UTC time zone identifier.</summary>
    public static TimeZoneId Utc => new("UTC");

    /// <inheritdoc />
    public int CompareTo(TimeZoneId other)
    {
        return string.CompareOrdinal(Value, other.Value);
    }

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> precedes <paramref name="right"/> ordinally.</summary>
    public static bool operator <(TimeZoneId left, TimeZoneId right) => left.CompareTo(right) < 0;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> precedes or equals <paramref name="right"/> ordinally.</summary>
    public static bool operator <=(TimeZoneId left, TimeZoneId right) => left.CompareTo(right) <= 0;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> follows <paramref name="right"/> ordinally.</summary>
    public static bool operator >(TimeZoneId left, TimeZoneId right) => left.CompareTo(right) > 0;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> follows or equals <paramref name="right"/> ordinally.</summary>
    public static bool operator >=(TimeZoneId left, TimeZoneId right) => left.CompareTo(right) >= 0;

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;
}
