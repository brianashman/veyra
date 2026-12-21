using System;
using System.Globalization;

namespace Veyra.Core.Primitives;

/// <summary>Run-scoped 64-bit identifier of a scheduled activity.</summary>
public readonly record struct ActivityId(ulong Value) : IComparable<ActivityId>
{
    /// <summary>Gets the stable lowercase prefix used in diagnostics (<c>"act"</c>).</summary>
    public static string Prefix => "act";

    /// <inheritdoc />
    public int CompareTo(ActivityId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(ActivityId left, ActivityId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(ActivityId left, ActivityId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(ActivityId left, ActivityId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(ActivityId left, ActivityId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>act-00000001a2f3</c>.</summary>
    public static ActivityId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out ActivityId result)
            ? result
            : throw new FormatException($"Invalid ActivityId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>act-00000001a2f3</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out ActivityId result)
    {
        if (EntityIdParsing.TryParseUInt64Hex(text, Prefix, out ulong value))
        {
            result = new ActivityId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"act-{Value:x12}");
}

/// <summary>Run-scoped 64-bit identifier of an executed action.</summary>
public readonly record struct ActionId(ulong Value) : IComparable<ActionId>
{
    /// <summary>Gets the stable lowercase prefix used in diagnostics (<c>"acn"</c>).</summary>
    public static string Prefix => "acn";

    /// <inheritdoc />
    public int CompareTo(ActionId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(ActionId left, ActionId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(ActionId left, ActionId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(ActionId left, ActionId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(ActionId left, ActionId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>acn-0000004c19be</c>.</summary>
    public static ActionId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out ActionId result)
            ? result
            : throw new FormatException($"Invalid ActionId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>acn-0000004c19be</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out ActionId result)
    {
        if (EntityIdParsing.TryParseUInt64Hex(text, Prefix, out ulong value))
        {
            result = new ActionId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"acn-{Value:x12}");
}

/// <summary>Run-scoped 64-bit identifier of an emitted observation.</summary>
public readonly record struct ObservationId(ulong Value) : IComparable<ObservationId>
{
    /// <summary>Gets the stable lowercase prefix used in diagnostics (<c>"obs"</c>).</summary>
    public static string Prefix => "obs";

    /// <inheritdoc />
    public int CompareTo(ObservationId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(ObservationId left, ObservationId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(ObservationId left, ObservationId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(ObservationId left, ObservationId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(ObservationId left, ObservationId right) => left.Value >= right.Value;

    /// <summary>Parses a diagnostic identifier in the form <c>obs-0000009a7d10</c>.</summary>
    public static ObservationId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out ObservationId result)
            ? result
            : throw new FormatException($"Invalid ObservationId value: '{text}'.");
    }

    /// <summary>Attempts to parse a diagnostic identifier in the form <c>obs-0000009a7d10</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out ObservationId result)
    {
        if (EntityIdParsing.TryParseUInt64Hex(text, Prefix, out ulong value))
        {
            result = new ObservationId(value);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"obs-{Value:x12}");
}

/// <summary>
/// Run-scoped 64-bit identifier of a telemetry record: <c>(SinkId.Value &lt;&lt; 40) | SinkSequence</c>.
/// </summary>
public readonly record struct RecordId(ulong Value) : IComparable<RecordId>
{
    /// <summary>Maximum sink ordinal supported in the 24-bit sink field.</summary>
    public const uint MaxSinkValue = 0x00FF_FFFFu;

    /// <summary>Maximum sequence number supported in the 40-bit sequence field.</summary>
    public const long MaxSequenceValue = 0x00FF_FFFF_FFFFL;

    private const int SequenceBits = 40;
    private const ulong SequenceMask = (1UL << SequenceBits) - 1UL;

    /// <summary>Gets the sink ordinal component extracted from the upper 24 bits.</summary>
    public SinkId Sink => new((uint)(Value >> SequenceBits));

    /// <summary>Gets the per-sink write sequence extracted from the lower 40 bits.</summary>
    public long Sequence => (long)(Value & SequenceMask);

    /// <summary>
    /// Creates a <see cref="RecordId"/> from a sink identifier and per-sink sequence number.
    /// </summary>
    /// <param name="sink">The sink identifier (24-bit ordinal).</param>
    /// <param name="sequence">The zero-based per-sink write sequence (40-bit).</param>
    /// <returns>The composed record identifier.</returns>
    public static RecordId Create(SinkId sink, long sequence)
    {
        if (sink.Value > MaxSinkValue)
        {
            throw new ArgumentOutOfRangeException(nameof(sink), sink.Value, "Sink ordinal exceeds 24 bits.");
        }

        if (sequence < 0 || sequence > MaxSequenceValue)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "Sink sequence must fit in 40 unsigned bits.");
        }

        return new RecordId(((ulong)sink.Value << SequenceBits) | (ulong)sequence);
    }

    /// <inheritdoc />
    public int CompareTo(RecordId other) => Value.CompareTo(other.Value);

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than <paramref name="right"/>.</summary>
    public static bool operator <(RecordId left, RecordId right) => left.Value < right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is less than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(RecordId left, RecordId right) => left.Value <= right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than <paramref name="right"/>.</summary>
    public static bool operator >(RecordId left, RecordId right) => left.Value > right.Value;

    /// <summary>Returns <see langword="true"/> if <paramref name="left"/> is greater than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(RecordId left, RecordId right) => left.Value >= right.Value;

    /// <summary>Parses a record identifier in the form <c>r-000039-00000a41f2</c>.</summary>
    public static RecordId Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text.AsSpan(), out RecordId result)
            ? result
            : throw new FormatException($"Invalid RecordId value: '{text}'.");
    }

    /// <summary>Attempts to parse a record identifier in the form <c>r-000039-00000a41f2</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out RecordId result)
    {
        // Expected length: "r-" (2) + 6 hex + "-" (1) + 10 hex = 19.
        if (text.Length != 19 || text[0] != 'r' || text[1] != '-' || text[8] != '-')
        {
            result = default;
            return false;
        }

        ReadOnlySpan<char> sinkHex = text.Slice(2, 6);
        ReadOnlySpan<char> seqHex = text.Slice(9, 10);
        if (!IsHex(sinkHex) || !IsHex(seqHex))
        {
            result = default;
            return false;
        }

        if (uint.TryParse(sinkHex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint sink)
            && long.TryParse(seqHex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long seq))
        {
            result = Create(new SinkId(sink), seq);
            return true;
        }

        result = default;
        return false;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return string.Create(CultureInfo.InvariantCulture, $"r-{Sink.Value:x6}-{Sequence:x10}");
    }

    private static bool IsHex(ReadOnlySpan<char> span)
    {
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
            {
                return false;
            }
        }

        return true;
    }
}
