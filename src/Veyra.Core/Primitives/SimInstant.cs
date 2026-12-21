using System;
using System.Globalization;

namespace Veyra.Core.Primitives;

/// <summary>
/// A simulation instant represented as 100-nanosecond ticks since 0001-01-01T00:00:00Z (UTC).
/// </summary>
public readonly record struct SimInstant(long UtcTicks) : IComparable<SimInstant>, IFormattable, ISpanFormattable
{
    private const string RoundTripFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";
    private const long UnixEpochTicks = 621355968000000000L;
    private const long MinTicks = 0L;
    private const long MaxTicks = 3155378975999999999L;

    /// <summary>Gets the earliest representable simulation instant (0001-01-01T00:00:00.0000000Z).</summary>
    public static SimInstant MinValue => new(MinTicks);

    /// <summary>Gets the latest representable simulation instant (9999-12-31T23:59:59.9999999Z).</summary>
    public static SimInstant MaxValue => new(MaxTicks);

    /// <summary>Gets the Unix epoch instant (1970-01-01T00:00:00.0000000Z).</summary>
    public static SimInstant UnixEpoch => new(UnixEpochTicks);

    /// <summary>
    /// Creates a <see cref="SimInstant"/> from a UTC <see cref="DateTime"/>.
    /// </summary>
    /// <param name="value">A <see cref="DateTime"/> whose <see cref="DateTime.Kind"/> is <see cref="DateTimeKind.Utc"/>.</param>
    /// <returns>The corresponding simulation instant.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> is not UTC.</exception>
    public static SimInstant FromDateTimeUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("DateTime must have DateTimeKind.Utc.", nameof(value));
        }

        return new SimInstant(value.Ticks);
    }

    /// <summary>
    /// Creates a <see cref="SimInstant"/> from a <see cref="DateTimeOffset"/> by taking its UTC ticks.
    /// </summary>
    /// <param name="value">The date and time offset to convert.</param>
    /// <returns>The corresponding UTC simulation instant.</returns>
    public static SimInstant FromDateTimeOffset(DateTimeOffset value)
    {
        return new SimInstant(value.UtcTicks);
    }

    /// <summary>
    /// Creates a <see cref="SimInstant"/> from UTC calendar and clock components.
    /// </summary>
    /// <param name="year">The year (1 through 9999).</param>
    /// <param name="month">The month (1 through 12).</param>
    /// <param name="day">The day (1 through the number of days in <paramref name="month"/>).</param>
    /// <param name="hour">The hour (0 through 23).</param>
    /// <param name="minute">The minute (0 through 59).</param>
    /// <param name="second">The second (0 through 59).</param>
    /// <param name="millisecond">The millisecond (0 through 999).</param>
    /// <returns>The corresponding UTC simulation instant.</returns>
    public static SimInstant FromUtc(int year, int month, int day, int hour = 0, int minute = 0, int second = 0, int millisecond = 0)
    {
        DateTime dt = new(year, month, day, hour, minute, second, millisecond, DateTimeKind.Utc);
        return new SimInstant(dt.Ticks);
    }

    /// <summary>
    /// Creates a <see cref="SimInstant"/> from whole seconds since the Unix epoch.
    /// </summary>
    /// <param name="seconds">Seconds since 1970-01-01T00:00:00Z.</param>
    /// <returns>The corresponding simulation instant.</returns>
    public static SimInstant FromUnixTimeSeconds(long seconds)
    {
        long ticks = checked(UnixEpochTicks + checked(seconds * TimeSpan.TicksPerSecond));
        ValidateTicks(ticks, nameof(seconds));
        return new SimInstant(ticks);
    }

    /// <summary>
    /// Creates a <see cref="SimInstant"/> from milliseconds since the Unix epoch.
    /// </summary>
    /// <param name="milliseconds">Milliseconds since 1970-01-01T00:00:00Z.</param>
    /// <returns>The corresponding simulation instant.</returns>
    public static SimInstant FromUnixTimeMilliseconds(long milliseconds)
    {
        long ticks = checked(UnixEpochTicks + checked(milliseconds * TimeSpan.TicksPerMillisecond));
        ValidateTicks(ticks, nameof(milliseconds));
        return new SimInstant(ticks);
    }

    /// <summary>Converts this instant to a UTC <see cref="DateTime"/>.</summary>
    /// <returns>A <see cref="DateTime"/> with <see cref="DateTimeKind.Utc"/>.</returns>
    public DateTime ToDateTimeUtc()
    {
        ValidateTicks(UtcTicks, nameof(UtcTicks));
        return new DateTime(UtcTicks, DateTimeKind.Utc);
    }

    /// <summary>Converts this instant to a UTC <see cref="DateTimeOffset"/>.</summary>
    /// <returns>A <see cref="DateTimeOffset"/> with zero offset.</returns>
    public DateTimeOffset ToDateTimeOffset()
    {
        ValidateTicks(UtcTicks, nameof(UtcTicks));
        return new DateTimeOffset(UtcTicks, TimeSpan.Zero);
    }

    /// <summary>Converts this instant to whole seconds since the Unix epoch, flooring toward negative infinity.</summary>
    /// <returns>Whole seconds since 1970-01-01T00:00:00Z.</returns>
    public long ToUnixTimeSeconds()
    {
        long delta = UtcTicks - UnixEpochTicks;
        return FloorDiv(delta, TimeSpan.TicksPerSecond);
    }

    /// <summary>Converts this instant to whole milliseconds since the Unix epoch, flooring toward negative infinity.</summary>
    /// <returns>Whole milliseconds since 1970-01-01T00:00:00Z.</returns>
    public long ToUnixTimeMilliseconds()
    {
        long delta = UtcTicks - UnixEpochTicks;
        return FloorDiv(delta, TimeSpan.TicksPerMillisecond);
    }

    /// <summary>Returns a new instant offset by <paramref name="duration"/>.</summary>
    /// <param name="duration">The duration to add.</param>
    /// <returns>The shifted instant.</returns>
    public SimInstant Add(TimeSpan duration)
    {
        long ticks = checked(UtcTicks + duration.Ticks);
        ValidateTicks(ticks, nameof(duration));
        return new SimInstant(ticks);
    }

    /// <summary>Returns a new instant shifted earlier by <paramref name="duration"/>.</summary>
    /// <param name="duration">The duration to subtract.</param>
    /// <returns>The shifted instant.</returns>
    public SimInstant Subtract(TimeSpan duration)
    {
        long ticks = checked(UtcTicks - duration.Ticks);
        ValidateTicks(ticks, nameof(duration));
        return new SimInstant(ticks);
    }

    /// <summary>Returns the elapsed duration from <paramref name="other"/> to this instant.</summary>
    /// <param name="other">The instant to subtract.</param>
    /// <returns>The signed duration <c>this - other</c>.</returns>
    public TimeSpan Subtract(SimInstant other)
    {
        return TimeSpan.FromTicks(checked(UtcTicks - other.UtcTicks));
    }

    /// <summary>Adds a duration to an instant.</summary>
    /// <param name="instant">The base instant.</param>
    /// <param name="duration">The duration to add.</param>
    /// <returns>The resulting instant.</returns>
    public static SimInstant operator +(SimInstant instant, TimeSpan duration)
    {
        return instant.Add(duration);
    }

    /// <summary>Subtracts a duration from an instant.</summary>
    /// <param name="instant">The base instant.</param>
    /// <param name="duration">The duration to subtract.</param>
    /// <returns>The resulting instant.</returns>
    public static SimInstant operator -(SimInstant instant, TimeSpan duration)
    {
        return instant.Subtract(duration);
    }

    /// <summary>Computes the signed duration between two instants.</summary>
    /// <param name="left">The later or minuend instant.</param>
    /// <param name="right">The earlier or subtrahend instant.</param>
    /// <returns>The duration <c>left - right</c>.</returns>
    public static TimeSpan operator -(SimInstant left, SimInstant right)
    {
        return left.Subtract(right);
    }

    /// <summary>Determines whether <paramref name="left"/> is earlier than <paramref name="right"/>.</summary>
    public static bool operator <(SimInstant left, SimInstant right)
    {
        return left.UtcTicks < right.UtcTicks;
    }

    /// <summary>Determines whether <paramref name="left"/> is earlier than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(SimInstant left, SimInstant right)
    {
        return left.UtcTicks <= right.UtcTicks;
    }

    /// <summary>Determines whether <paramref name="left"/> is later than <paramref name="right"/>.</summary>
    public static bool operator >(SimInstant left, SimInstant right)
    {
        return left.UtcTicks > right.UtcTicks;
    }

    /// <summary>Determines whether <paramref name="left"/> is later than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(SimInstant left, SimInstant right)
    {
        return left.UtcTicks >= right.UtcTicks;
    }

    /// <inheritdoc />
    public int CompareTo(SimInstant other)
    {
        return UtcTicks.CompareTo(other.UtcTicks);
    }

    /// <summary>
    /// Parses an ISO-8601 UTC timestamp string using invariant culture.
    /// </summary>
    /// <param name="text">The text to parse.</param>
    /// <returns>The parsed instant.</returns>
    /// <exception cref="FormatException">Thrown when <paramref name="text"/> is not a valid UTC timestamp.</exception>
    public static SimInstant Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!TryParse(text.AsSpan(), out SimInstant result))
        {
            throw new FormatException($"Invalid SimInstant value: '{text}'.");
        }

        return result;
    }

    /// <summary>
    /// Parses an ISO-8601 UTC timestamp span using invariant culture.
    /// </summary>
    /// <param name="text">The character span to parse.</param>
    /// <returns>The parsed instant.</returns>
    /// <exception cref="FormatException">Thrown when <paramref name="text"/> is not a valid UTC timestamp.</exception>
    public static SimInstant Parse(ReadOnlySpan<char> text)
    {
        if (!TryParse(text, out SimInstant result))
        {
            throw new FormatException($"Invalid SimInstant value: '{text.ToString()}'.");
        }

        return result;
    }

    /// <summary>
    /// Attempts to parse an ISO-8601 timestamp with an explicit offset or trailing <c>Z</c> using invariant culture.
    /// </summary>
    /// <param name="text">The text to parse.</param>
    /// <param name="result">When this method returns <see langword="true"/>, contains the parsed UTC instant.</param>
    /// <returns><see langword="true"/> if parsing succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(string? text, out SimInstant result)
    {
        if (text is null)
        {
            result = default;
            return false;
        }

        return TryParse(text.AsSpan(), out result);
    }

    /// <summary>
    /// Attempts to parse an ISO-8601 timestamp with an explicit offset or trailing <c>Z</c> using invariant culture.
    /// </summary>
    /// <param name="text">The character span to parse.</param>
    /// <param name="result">When this method returns <see langword="true"/>, contains the parsed UTC instant.</param>
    /// <returns><see langword="true"/> if parsing succeeded; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<char> text, out SimInstant result)
    {
        ReadOnlySpan<char> trimmed = text.Trim();
        if (trimmed.IsEmpty)
        {
            result = default;
            return false;
        }

        // Require an explicit UTC indicator ('Z'/'z') or numeric offset so parsing never depends on local time zone.
        bool hasExplicitOffset = trimmed[^1] is 'Z' or 'z' || HasTrailingNumericOffset(trimmed);
        if (!hasExplicitOffset)
        {
            result = default;
            return false;
        }

        if (DateTimeOffset.TryParse(
                trimmed,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal | DateTimeStyles.RoundtripKind,
                out DateTimeOffset dto))
        {
            result = new SimInstant(dto.UtcTicks);
            return true;
        }

        result = default;
        return false;
    }

    /// <summary>Formats this instant as an invariant ISO-8601 UTC string with 100-nanosecond precision.</summary>
    /// <returns>A string in the form <c>yyyy-MM-ddTHH:mm:ss.fffffffZ</c>.</returns>
    public override string ToString()
    {
        return ToDateTimeUtc().ToString(RoundTripFormat, CultureInfo.InvariantCulture);
    }

    /// <summary>Formats this instant using the specified format string and invariant culture.</summary>
    /// <param name="format">A standard or custom date/time format string, or <see langword="null"/> for the default round-trip UTC format.</param>
    /// <param name="formatProvider">Ignored; formatting is always invariant for determinism.</param>
    /// <returns>The formatted UTC timestamp.</returns>
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        string effectiveFormat = string.IsNullOrEmpty(format) ? RoundTripFormat : format;
        return ToDateTimeUtc().ToString(effectiveFormat, CultureInfo.InvariantCulture);
    }

    /// <summary>Tries to format this instant into the provided character buffer using invariant culture.</summary>
    /// <param name="destination">The target buffer.</param>
    /// <param name="charsWritten">When this method returns, contains the number of characters written.</param>
    /// <param name="format">A standard or custom date/time format span, or empty for the default round-trip UTC format.</param>
    /// <param name="provider">Ignored; formatting is always invariant for determinism.</param>
    /// <returns><see langword="true"/> if the formatted value fit in <paramref name="destination"/>; otherwise <see langword="false"/>.</returns>
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        ReadOnlySpan<char> effectiveFormat = format.IsEmpty ? RoundTripFormat.AsSpan() : format;
        return ToDateTimeUtc().TryFormat(destination, out charsWritten, effectiveFormat, CultureInfo.InvariantCulture);
    }

    private static void ValidateTicks(long ticks, string paramName)
    {
        if (ticks < MinTicks || ticks > MaxTicks)
        {
            throw new ArgumentOutOfRangeException(paramName, ticks, "SimInstant ticks must be between DateTime.MinValue and DateTime.MaxValue.");
        }
    }

    private static long FloorDiv(long value, long divisor)
    {
        long quotient = value / divisor;
        long remainder = value % divisor;
        if (remainder != 0 && value < 0)
        {
            quotient--;
        }

        return quotient;
    }

    private static bool HasTrailingNumericOffset(ReadOnlySpan<char> text)
    {
        // Match +HH:MM, -HH:MM, +HHMM, -HHMM, +HH, -HH after a 'T' or space separator.
        int len = text.Length;
        if (len >= 6 && text[len - 3] == ':' && (text[len - 6] is '+' or '-'))
        {
            return IsAsciiDigit(text[len - 5]) && IsAsciiDigit(text[len - 4])
                && IsAsciiDigit(text[len - 2]) && IsAsciiDigit(text[len - 1]);
        }

        if (len >= 5 && (text[len - 5] is '+' or '-'))
        {
            return IsAsciiDigit(text[len - 4]) && IsAsciiDigit(text[len - 3])
                && IsAsciiDigit(text[len - 2]) && IsAsciiDigit(text[len - 1]);
        }

        return false;
    }

    private static bool IsAsciiDigit(char c)
    {
        return c >= '0' && c <= '9';
    }
}
