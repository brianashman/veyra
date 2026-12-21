using System;
using System.Collections.Immutable;
using System.Globalization;
using Veyra.Core.Primitives;

namespace Veyra.Core.Time;

/// <summary>
/// Represents an instant at which a time zone's UTC offset or DST status changes.
/// </summary>
/// <param name="Instant">The UTC instant of the transition.</param>
/// <param name="OffsetBefore">The UTC offset immediately before <paramref name="Instant"/>.</param>
/// <param name="OffsetAfter">The UTC offset starting at <paramref name="Instant"/>.</param>
/// <param name="IsDaylightSavingTime">Whether daylight saving time is active starting at <paramref name="Instant"/>.</param>
/// <param name="Abbreviation">The time-zone abbreviation active starting at <paramref name="Instant"/>.</param>
public readonly record struct TimeZoneTransition(
    SimInstant Instant,
    TimeSpan OffsetBefore,
    TimeSpan OffsetAfter,
    bool IsDaylightSavingTime,
    string Abbreviation);

/// <summary>
/// Deterministic, OS-independent time-zone evaluator driven by dated POSIX.1-2017 §8.3 <c>TZ</c> strings.
/// </summary>
public sealed class TimeZoneRules
{
    private readonly CompiledSegment[] _segments;

    /// <summary>Gets the IANA identifier of this time zone.</summary>
    public TimeZoneId Id { get; }

    /// <summary>Gets the ordered rule segments backing this time zone.</summary>
    public ImmutableArray<TimeZoneRuleSegment> Segments { get; }

    /// <summary>Gets a canonical UTC <see cref="TimeZoneRules"/> instance.</summary>
    public static TimeZoneRules Utc { get; } = new(
        TimeZoneId.Utc,
        [new TimeZoneRuleSegment(DateOnly.MinValue, "UTC0")]);

    /// <summary>
    /// Creates a new <see cref="TimeZoneRules"/> from an identifier and one or more dated POSIX TZ segments.
    /// </summary>
    /// <param name="id">The time zone identifier.</param>
    /// <param name="segments">One or more POSIX TZ rule segments (sorted internally by <see cref="TimeZoneRuleSegment.ValidFrom"/>).</param>
    public TimeZoneRules(TimeZoneId id, ImmutableArray<TimeZoneRuleSegment> segments)
    {
        if (string.IsNullOrWhiteSpace(id.Value))
        {
            throw new ArgumentException("TimeZoneId cannot be empty.", nameof(id));
        }

        if (segments.IsDefaultOrEmpty)
        {
            throw new ArgumentException("At least one TimeZoneRuleSegment is required.", nameof(segments));
        }

        var sorted = new TimeZoneRuleSegment[segments.Length];
        segments.CopyTo(sorted);
        Array.Sort(sorted, static (a, b) => a.ValidFrom.CompareTo(b.ValidFrom));

        var compiled = new CompiledSegment[sorted.Length];
        for (int i = 0; i < sorted.Length; i++)
        {
            if (i > 0 && sorted[i].ValidFrom == sorted[i - 1].ValidFrom)
            {
                throw new ArgumentException(
                    $"Duplicate ValidFrom date '{sorted[i].ValidFrom:yyyy-MM-dd}' for zone '{id.Value}'.",
                    nameof(segments));
            }

            if (string.IsNullOrWhiteSpace(sorted[i].PosixTz))
            {
                throw new ArgumentException(
                    $"POSIX TZ string cannot be empty for zone '{id.Value}'.",
                    nameof(segments));
            }

            var rule = PosixRule.Parse(sorted[i].PosixTz);
            long validFromUtcTicks = sorted[i].ValidFrom.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).Ticks;
            compiled[i] = new CompiledSegment(sorted[i].ValidFrom, validFromUtcTicks, rule);
        }

        Id = id;
        Segments = ImmutableArray.Create(sorted);
        _segments = compiled;
    }

    /// <summary>Creates a <see cref="TimeZoneRules"/> backed by a single POSIX TZ rule active for all dates.</summary>
    /// <param name="id">The time zone identifier.</param>
    /// <param name="posixTz">The POSIX.1-2017 §8.3 <c>TZ</c> string.</param>
    /// <returns>The compiled time-zone rules.</returns>
    public static TimeZoneRules FromPosix(TimeZoneId id, string posixTz)
    {
        return new TimeZoneRules(id, [new TimeZoneRuleSegment(DateOnly.MinValue, posixTz)]);
    }

    /// <summary>Returns the UTC offset active at <paramref name="instant"/>.</summary>
    /// <param name="instant">The UTC instant to evaluate.</param>
    public TimeSpan GetUtcOffset(SimInstant instant)
    {
        return GetZoneState(instant).Offset;
    }

    /// <summary>Returns <see langword="true"/> if daylight saving time is active at <paramref name="instant"/>.</summary>
    /// <param name="instant">The UTC instant to evaluate.</param>
    public bool IsDaylightSavingTime(SimInstant instant)
    {
        return GetZoneState(instant).IsDst;
    }

    /// <summary>Returns the zone abbreviation active at <paramref name="instant"/>.</summary>
    /// <param name="instant">The UTC instant to evaluate.</param>
    public string GetAbbreviation(SimInstant instant)
    {
        return GetZoneState(instant).Abbreviation;
    }

    /// <summary>Converts a UTC instant to local calendar date, local wall-clock time, and UTC offset.</summary>
    /// <param name="instant">The UTC instant to convert.</param>
    /// <returns>A tuple containing the local date, local time, and UTC offset.</returns>
    public (DateOnly Date, TimeOnly Time, TimeSpan Offset) ToLocal(SimInstant instant)
    {
        ZoneState state = GetZoneState(instant);
        long localTicks = checked(instant.UtcTicks + state.Offset.Ticks);
        DateTime local = new(localTicks, DateTimeKind.Unspecified);
        return (DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local), state.Offset);
    }

    /// <summary>
    /// Converts a local wall-clock date and time to a single UTC instant.
    /// </summary>
    /// <param name="date">The local calendar date.</param>
    /// <param name="time">The local wall-clock time.</param>
    /// <param name="resolution">Gap/overlap resolution policy. Must not be <see cref="LocalTimeResolution.Both"/>.</param>
    /// <returns>The resolved UTC instant.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="resolution"/> is <see cref="LocalTimeResolution.Both"/>.</exception>
    public SimInstant ToUtc(DateOnly date, TimeOnly time, LocalTimeResolution resolution = LocalTimeResolution.ShiftForward)
    {
        if (resolution == LocalTimeResolution.Both)
        {
            throw new ArgumentException("Use ResolveLocal when LocalTimeResolution.Both is requested.", nameof(resolution));
        }

        ImmutableArray<SimInstant> resolved = ResolveLocal(date, time, resolution);
        return resolved[0];
    }

    /// <summary>
    /// Resolves a local wall-clock date and time to one or (for overlaps with <see cref="LocalTimeResolution.Both"/>) two UTC instants.
    /// </summary>
    /// <param name="date">The local calendar date.</param>
    /// <param name="time">The local wall-clock time.</param>
    /// <param name="resolution">The gap/overlap resolution policy.</param>
    /// <returns>One instant for unambiguous times, gaps, or single-choice overlaps; two instants in chronological order for overlaps with <see cref="LocalTimeResolution.Both"/>.</returns>
    public ImmutableArray<SimInstant> ResolveLocal(DateOnly date, TimeOnly time, LocalTimeResolution resolution = LocalTimeResolution.ShiftForward)
    {
        long localTicks = date.ToDateTime(time, DateTimeKind.Unspecified).Ticks;
        long searchStartTicks = Math.Max(0L, localTicks - (48L * TimeSpan.TicksPerHour));
        long searchEndTicks = Math.Min(SimInstant.MaxValue.UtcTicks, localTicks + (48L * TimeSpan.TicksPerHour));

        SimInstant windowStart = new(searchStartTicks);
        SimInstant windowEnd = new(searchEndTicks);
        ImmutableArray<TimeZoneTransition> transitions = GetTransitions(windowStart, windowEnd);

        // Walk each constant-offset interval [intervalStart, intervalEnd) inside the window.
        ImmutableArray<SimInstant>.Builder matches = ImmutableArray.CreateBuilder<SimInstant>(2);
        long intervalStart = searchStartTicks;
        ZoneState currentState = GetZoneState(windowStart);

        for (int i = 0; i <= transitions.Length; i++)
        {
            long intervalEnd = i < transitions.Length ? transitions[i].Instant.UtcTicks : searchEndTicks;
            long candidateUtc = localTicks - currentState.Offset.Ticks;
            if (candidateUtc >= intervalStart && candidateUtc < intervalEnd)
            {
                matches.Add(new SimInstant(candidateUtc));
            }

            if (i < transitions.Length)
            {
                TimeZoneTransition tr = transitions[i];
                currentState = new ZoneState(tr.OffsetAfter, tr.IsDaylightSavingTime, tr.Abbreviation);
                intervalStart = intervalEnd;
            }
        }

        if (matches.Count == 1)
        {
            return matches.ToImmutable();
        }

        if (matches.Count >= 2)
        {
            return resolution switch
            {
                LocalTimeResolution.Later => [matches[1]],
                LocalTimeResolution.Both => matches.ToImmutable(),
                _ => [matches[0]],
            };
        }

        // Gap: local time skipped by a forward offset transition. Shift forward by gap length:
        // shiftedLocal = localTicks + (offsetAfter - offsetBefore); utc = shiftedLocal - offsetAfter = localTicks - offsetBefore.
        for (int i = 0; i < transitions.Length; i++)
        {
            TimeZoneTransition tr = transitions[i];
            if (tr.OffsetAfter > tr.OffsetBefore)
            {
                long gapStartLocal = tr.Instant.UtcTicks + tr.OffsetBefore.Ticks;
                long gapEndLocal = tr.Instant.UtcTicks + tr.OffsetAfter.Ticks;
                if (localTicks >= gapStartLocal && localTicks < gapEndLocal)
                {
                    long shiftedUtc = localTicks - tr.OffsetBefore.Ticks;
                    return [new SimInstant(shiftedUtc)];
                }
            }
        }

        // Should never happen for valid POSIX rules within representable DateTime range.
        throw new InvalidOperationException(
            string.Create(CultureInfo.InvariantCulture, $"Failed to resolve local time {date:yyyy-MM-dd} {time:HH:mm:ss.fffffff} in zone '{Id.Value}'."));
    }

    /// <summary>
    /// Returns all effective offset or DST transitions in the half-open UTC interval
    /// <c>[startInclusive, endExclusive)</c>, in chronological order.
    /// </summary>
    /// <param name="startInclusive">The inclusive start instant.</param>
    /// <param name="endExclusive">The exclusive end instant.</param>
    public ImmutableArray<TimeZoneTransition> GetTransitions(SimInstant startInclusive, SimInstant endExclusive)
    {
        if (startInclusive >= endExclusive)
        {
            return [];
        }

        int startYear = Math.Max(1, startInclusive.ToDateTimeUtc().Year - 1);
        int endYear = Math.Min(9999, endExclusive.ToDateTimeUtc().Year + 1);

        ImmutableArray<RawTransition>.Builder candidates = ImmutableArray.CreateBuilder<RawTransition>();

        for (int s = 0; s < _segments.Length; s++)
        {
            CompiledSegment seg = _segments[s];
            long segStart = seg.ValidFromUtcTicks;
            long segEnd = s + 1 < _segments.Length ? _segments[s + 1].ValidFromUtcTicks : long.MaxValue;

            if (segEnd <= startInclusive.UtcTicks || segStart >= endExclusive.UtcTicks)
            {
                continue;
            }

            // Segment boundary transition (if inside the requested range).
            if (s > 0 && segStart >= startInclusive.UtcTicks && segStart < endExclusive.UtcTicks)
            {
                ZoneState segState = seg.Rule.EvaluateAtUtcTicks(segStart);
                candidates.Add(new RawTransition(segStart, segState));
            }

            if (!seg.Rule.HasDst)
            {
                continue;
            }

            int segMinYear = Math.Max(startYear, seg.ValidFrom.Year - 1);
            int segMaxYear = s + 1 < _segments.Length
                ? Math.Min(endYear, _segments[s + 1].ValidFrom.Year + 1)
                : endYear;

            for (int year = segMinYear; year <= segMaxYear; year++)
            {
                (long startUtc, long endUtc) = seg.Rule.GetYearlyTransitionsUtcTicks(year);
                if (startUtc >= segStart && startUtc < segEnd && startUtc >= startInclusive.UtcTicks && startUtc < endExclusive.UtcTicks)
                {
                    candidates.Add(new RawTransition(startUtc, seg.Rule.DstState));
                }

                if (endUtc >= segStart && endUtc < segEnd && endUtc >= startInclusive.UtcTicks && endUtc < endExclusive.UtcTicks)
                {
                    candidates.Add(new RawTransition(endUtc, seg.Rule.StdState));
                }
            }
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        candidates.Sort(static (a, b) => a.UtcTicks.CompareTo(b.UtcTicks));

        ImmutableArray<TimeZoneTransition>.Builder result = ImmutableArray.CreateBuilder<TimeZoneTransition>(candidates.Count);
        ZoneState previous = GetZoneState(new SimInstant(Math.Max(0L, startInclusive.UtcTicks - 1L)));

        // If startInclusive is 0, initial state is the state at 0 itself.
        if (startInclusive.UtcTicks == 0L)
        {
            previous = GetZoneState(startInclusive);
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            RawTransition cur = candidates[i];
            // If two raw events share the exact same UTC tick (e.g., segment boundary + rule transition), keep the last one.
            if (i + 1 < candidates.Count && candidates[i + 1].UtcTicks == cur.UtcTicks)
            {
                continue;
            }

            if (cur.State.Offset != previous.Offset || cur.State.IsDst != previous.IsDst)
            {
                // Skip fake transition at exact tick 0 when comparing with itself.
                if (cur.UtcTicks > startInclusive.UtcTicks || cur.UtcTicks > 0L)
                {
                    result.Add(new TimeZoneTransition(
                        new SimInstant(cur.UtcTicks),
                        previous.Offset,
                        cur.State.Offset,
                        cur.State.IsDst,
                        cur.State.Abbreviation));
                }

                previous = cur.State;
            }
        }

        return result.ToImmutable();
    }

    private ZoneState GetZoneState(SimInstant instant)
    {
        long utcTicks = instant.UtcTicks;
        CompiledSegment seg = _segments[0];
        for (int i = 1; i < _segments.Length; i++)
        {
            if (_segments[i].ValidFromUtcTicks <= utcTicks)
            {
                seg = _segments[i];
            }
            else
            {
                break;
            }
        }

        return seg.Rule.EvaluateAtUtcTicks(utcTicks);
    }

    private readonly record struct ZoneState(TimeSpan Offset, bool IsDst, string Abbreviation);

    private readonly record struct RawTransition(long UtcTicks, ZoneState State);

    private readonly record struct CompiledSegment(DateOnly ValidFrom, long ValidFromUtcTicks, PosixRule Rule);

    private sealed class PosixRule
    {
        private readonly TransitionRule? _startRule;
        private readonly TransitionRule? _endRule;

        public ZoneState StdState { get; }

        public ZoneState DstState { get; }

        public bool HasDst => _startRule.HasValue && _endRule.HasValue;

        private PosixRule(ZoneState stdState, ZoneState dstState, TransitionRule? startRule, TransitionRule? endRule)
        {
            StdState = stdState;
            DstState = dstState;
            _startRule = startRule;
            _endRule = endRule;
        }

        public ZoneState EvaluateAtUtcTicks(long utcTicks)
        {
            if (!_startRule.HasValue || !_endRule.HasValue)
            {
                return StdState;
            }

            // Use the UTC year to locate the transitions, checking adjacent years when
            // a transition crosses Dec 31 / Jan 1 in UTC due to offset.
            DateTime utcDt = new(utcTicks, DateTimeKind.Utc);
            int year = utcDt.Year;

            // Collect (ticks, isDst) from year-1, year, year+1 and pick the latest <= utcTicks.
            ZoneState state = StdState;
            long bestTick = long.MinValue;

            for (int y = Math.Max(1, year - 1); y <= Math.Min(9999, year + 1); y++)
            {
                (long startUtc, long endUtc) = GetYearlyTransitionsUtcTicks(y);
                if (startUtc <= utcTicks && startUtc >= bestTick)
                {
                    bestTick = startUtc;
                    state = DstState;
                }

                if (endUtc <= utcTicks && endUtc >= bestTick)
                {
                    bestTick = endUtc;
                    state = StdState;
                }
            }

            return state;
        }

        public (long StartUtcTicks, long EndUtcTicks) GetYearlyTransitionsUtcTicks(int year)
        {
            // Per POSIX.1-2017 §8.3: start time is in STD, end time is in DST.
            long startLocalTicks = _startRule!.Value.ComputeLocalTicks(year);
            long endLocalTicks = _endRule!.Value.ComputeLocalTicks(year);
            long startUtc = startLocalTicks - StdState.Offset.Ticks;
            long endUtc = endLocalTicks - DstState.Offset.Ticks;
            return (startUtc, endUtc);
        }

        public static PosixRule Parse(string posixTz)
        {
            ReadOnlySpan<char> span = posixTz.AsSpan();
            int pos = 0;

            string stdAbbr = ParseAbbreviation(span, ref pos, posixTz);
            TimeSpan stdPosixOffset = ParseOffset(span, ref pos, allowExtendedHours: false, posixTz);
            // POSIX sign convention: UTC = local + posixOffset => utcOffset = -posixOffset.
            TimeSpan stdUtcOffset = -stdPosixOffset;
            ZoneState stdState = new(stdUtcOffset, IsDst: false, stdAbbr);

            if (pos >= span.Length)
            {
                return new PosixRule(stdState, stdState, null, null);
            }

            string dstAbbr = ParseAbbreviation(span, ref pos, posixTz);
            TimeSpan dstUtcOffset;
            if (pos < span.Length && span[pos] != ',')
            {
                TimeSpan dstPosixOffset = ParseOffset(span, ref pos, allowExtendedHours: false, posixTz);
                dstUtcOffset = -dstPosixOffset;
            }
            else
            {
                // POSIX default DST offset is 1 hour ahead of standard time.
                dstUtcOffset = stdUtcOffset + TimeSpan.FromHours(1);
            }

            ZoneState dstState = new(dstUtcOffset, IsDst: true, dstAbbr);

            TransitionRule startRule;
            TransitionRule endRule;
            if (pos < span.Length)
            {
                if (span[pos] != ',')
                {
                    throw new FormatException($"Expected ',' before DST start rule in POSIX TZ '{posixTz}'.");
                }

                pos++;
                startRule = ParseTransitionRule(span, ref pos, posixTz);

                if (pos >= span.Length || span[pos] != ',')
                {
                    throw new FormatException($"Expected ',' before DST end rule in POSIX TZ '{posixTz}'.");
                }

                pos++;
                endRule = ParseTransitionRule(span, ref pos, posixTz);

                if (pos != span.Length)
                {
                    throw new FormatException($"Unexpected trailing characters in POSIX TZ '{posixTz}'.");
                }
            }
            else
            {
                // POSIX default US rule if DST name is given without explicit rules.
                startRule = new TransitionRule(TransitionKind.MonthWeekDay, 3, 2, 0, TimeSpan.FromHours(2));
                endRule = new TransitionRule(TransitionKind.MonthWeekDay, 11, 1, 0, TimeSpan.FromHours(2));
            }

            return new PosixRule(stdState, dstState, startRule, endRule);
        }

        private static string ParseAbbreviation(ReadOnlySpan<char> span, ref int pos, string full)
        {
            if (pos >= span.Length)
            {
                throw new FormatException($"Expected time zone abbreviation in POSIX TZ '{full}'.");
            }

            if (span[pos] == '<')
            {
                pos++;
                int start = pos;
                while (pos < span.Length && span[pos] != '>')
                {
                    char c = span[pos];
                    if (!IsAsciiLetterOrDigit(c) && c is not '+' and not '-')
                    {
                        throw new FormatException($"Invalid character '{c}' inside quoted abbreviation in POSIX TZ '{full}'.");
                    }

                    pos++;
                }

                if (pos >= span.Length || pos - start < 3)
                {
                    throw new FormatException($"Quoted abbreviation must be at least 3 characters and closed with '>' in POSIX TZ '{full}'.");
                }

                string abbr = span[start..pos].ToString();
                pos++; // consume '>'
                return abbr;
            }
            else
            {
                int start = pos;
                while (pos < span.Length && IsAsciiLetter(span[pos]))
                {
                    pos++;
                }

                if (pos - start < 3)
                {
                    throw new FormatException($"Time zone abbreviation must be at least 3 ASCII letters in POSIX TZ '{full}'.");
                }

                return span[start..pos].ToString();
            }
        }

        private static TimeSpan ParseOffset(ReadOnlySpan<char> span, ref int pos, bool allowExtendedHours, string full)
        {
            if (pos >= span.Length)
            {
                throw new FormatException($"Expected offset in POSIX TZ '{full}'.");
            }

            int sign = 1;
            if (span[pos] == '-')
            {
                sign = -1;
                pos++;
            }
            else if (span[pos] == '+')
            {
                pos++;
            }

            int maxHours = allowExtendedHours ? 167 : 24;
            int hours = ParseInt(span, ref pos, minDigits: 1, maxDigits: allowExtendedHours ? 3 : 2, full);
            if (hours > maxHours)
            {
                throw new FormatException($"Hour offset {hours} out of range in POSIX TZ '{full}'.");
            }

            int minutes = 0;
            int seconds = 0;
            if (pos < span.Length && span[pos] == ':')
            {
                pos++;
                minutes = ParseInt(span, ref pos, minDigits: 1, maxDigits: 2, full);
                if (minutes > 59)
                {
                    throw new FormatException($"Minute offset {minutes} out of range in POSIX TZ '{full}'.");
                }

                if (pos < span.Length && span[pos] == ':')
                {
                    pos++;
                    seconds = ParseInt(span, ref pos, minDigits: 1, maxDigits: 2, full);
                    if (seconds > 59)
                    {
                        throw new FormatException($"Second offset {seconds} out of range in POSIX TZ '{full}'.");
                    }
                }
            }

            long totalSeconds = sign * (((long)hours * 3600L) + ((long)minutes * 60L) + seconds);
            return TimeSpan.FromSeconds(totalSeconds);
        }

        private static TransitionRule ParseTransitionRule(ReadOnlySpan<char> span, ref int pos, string full)
        {
            if (pos >= span.Length)
            {
                throw new FormatException($"Expected DST transition rule in POSIX TZ '{full}'.");
            }

            TransitionKind kind;
            int p1;
            int p2 = 0;
            int p3 = 0;

            if (span[pos] == 'M')
            {
                kind = TransitionKind.MonthWeekDay;
                pos++;
                p1 = ParseInt(span, ref pos, 1, 2, full); // month 1..12
                ExpectChar(span, ref pos, '.', full);
                p2 = ParseInt(span, ref pos, 1, 1, full); // week 1..5
                ExpectChar(span, ref pos, '.', full);
                p3 = ParseInt(span, ref pos, 1, 1, full); // day of week 0..6

                if (p1 < 1 || p1 > 12 || p2 < 1 || p2 > 5 || p3 < 0 || p3 > 6)
                {
                    throw new FormatException($"Invalid Mm.w.d rule values in POSIX TZ '{full}'.");
                }
            }
            else if (span[pos] == 'J')
            {
                kind = TransitionKind.JulianNoLeap;
                pos++;
                p1 = ParseInt(span, ref pos, 1, 3, full); // 1..365
                if (p1 < 1 || p1 > 365)
                {
                    throw new FormatException($"Invalid Jn rule value {p1} in POSIX TZ '{full}'.");
                }
            }
            else if (IsAsciiDigit(span[pos]))
            {
                kind = TransitionKind.ZeroBasedDay;
                p1 = ParseInt(span, ref pos, 1, 3, full); // 0..365
                if (p1 < 0 || p1 > 365)
                {
                    throw new FormatException($"Invalid day-of-year rule value {p1} in POSIX TZ '{full}'.");
                }
            }
            else
            {
                throw new FormatException($"Unsupported DST transition rule syntax in POSIX TZ '{full}'.");
            }

            var time = TimeSpan.FromHours(2);
            if (pos < span.Length && span[pos] == '/')
            {
                pos++;
                time = ParseOffset(span, ref pos, allowExtendedHours: true, full);
            }

            return new TransitionRule(kind, p1, p2, p3, time);
        }

        private static int ParseInt(ReadOnlySpan<char> span, ref int pos, int minDigits, int maxDigits, string full)
        {
            int start = pos;
            int value = 0;
            while (pos < span.Length && pos - start < maxDigits && IsAsciiDigit(span[pos]))
            {
                value = (value * 10) + (span[pos] - '0');
                pos++;
            }

            if (pos - start < minDigits)
            {
                throw new FormatException($"Expected integer in POSIX TZ '{full}'.");
            }

            return value;
        }

        private static void ExpectChar(ReadOnlySpan<char> span, ref int pos, char expected, string full)
        {
            if (pos >= span.Length || span[pos] != expected)
            {
                throw new FormatException($"Expected '{expected}' in POSIX TZ '{full}'.");
            }

            pos++;
        }

        private static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

        private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

        private static bool IsAsciiLetterOrDigit(char c) => IsAsciiLetter(c) || IsAsciiDigit(c);
    }

    private enum TransitionKind
    {
        MonthWeekDay,
        JulianNoLeap,
        ZeroBasedDay,
    }

    private readonly record struct TransitionRule(TransitionKind Kind, int P1, int P2, int P3, TimeSpan TimeOfDay)
    {
        public long ComputeLocalTicks(int year)
        {
            DateTime baseDate;
            switch (Kind)
            {
                case TransitionKind.MonthWeekDay:
                {
                    int month = P1;
                    int week = P2;
                    int targetDow = P3; // 0 = Sunday .. 6 = Saturday
                    DateTime firstOfMonth = new(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);
                    int firstDow = (int)firstOfMonth.DayOfWeek;
                    int delta = (targetDow - firstDow + 7) % 7;
                    int day = 1 + delta + ((week - 1) * 7);
                    int daysInMonth = DateTime.DaysInMonth(year, month);
                    while (day > daysInMonth)
                    {
                        day -= 7;
                    }

                    baseDate = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
                    break;
                }

                case TransitionKind.JulianNoLeap:
                {
                    // J1..J365: Feb 29 is never counted.
                    int dayIndex = P1;
                    if (DateTime.IsLeapYear(year) && dayIndex >= 60)
                    {
                        dayIndex++;
                    }

                    baseDate = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Unspecified).AddDays(dayIndex - 1);
                    break;
                }

                default:
                {
                    // Zero-based day 0..365 (Feb 29 is counted in leap years).
                    baseDate = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Unspecified).AddDays(P1);
                    break;
                }
            }

            return checked(baseDate.Ticks + TimeOfDay.Ticks);
        }
    }
}
