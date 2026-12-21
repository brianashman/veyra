using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Veyra.Core.Randomness;

namespace Veyra.Tests.TestInfrastructure;

/// <summary>
/// A deterministic generator paired with a shrinker for property-based tests.
/// </summary>
public sealed class Gen<T>
{
    public Gen(Func<DeterministicRandom, T> sample, Func<T, IEnumerable<T>>? shrink = null)
    {
        ArgumentNullException.ThrowIfNull(sample);
        Sample = sample;
        Shrink = shrink ?? NoShrink;
    }

    public Func<DeterministicRandom, T> Sample { get; }

    public Func<T, IEnumerable<T>> Shrink { get; }

    public Gen<TResult> Select<TResult>(Func<T, TResult> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return new Gen<TResult>(random => selector(Sample(random)));
    }

    public Gen<TResult> Map<TResult>(Func<T, TResult> selector, Func<TResult, IEnumerable<TResult>>? shrink)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return new Gen<TResult>(random => selector(Sample(random)), shrink);
    }

    public Gen<T> WithShrinker(Func<T, IEnumerable<T>> shrink)
    {
        ArgumentNullException.ThrowIfNull(shrink);
        return new Gen<T>(Sample, shrink);
    }

    public Gen<T> Where(Func<T, bool> predicate, int maxAttempts = 100)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);

        return new Gen<T>(
            random =>
            {
                for (int attempt = 0; attempt < maxAttempts; attempt++)
                {
                    T candidate = Sample(random);
                    if (predicate(candidate))
                    {
                        return candidate;
                    }
                }

                throw new InvalidOperationException(
                    $"Generator could not produce a value matching predicate within {maxAttempts} attempts.");
            },
            value => Shrink(value).Where(predicate));
    }

    private static IEnumerable<T> NoShrink(T value) => [];
}

/// <summary>
/// Handwritten deterministic generators and shrinkers over <see cref="DeterministicRandom"/>.
/// </summary>
public static class Gen
{
    public const string PrintableAsciiAlphabet =
        " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~";

    public static Gen<T> Constant<T>(T value) => new(_ => value);

    public static Gen<bool> Bool() =>
        new(
            random => random.NextBoolean(0.5),
            value => value ? [false] : []);

    public static Gen<int> Int32Range(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxExclusive),
                maxExclusive,
                "maxExclusive must be greater than minInclusive.");
        }

        int target = 0 >= minInclusive && 0 < maxExclusive ? 0 : minInclusive;
        return new Gen<int>(
            random => random.NextInt32(minInclusive, maxExclusive),
            value => ShrinkInt32(value, target)
                .Where(candidate => candidate >= minInclusive && candidate < maxExclusive));
    }

    public static Gen<long> Int64Range(long minInclusive, long maxExclusive)
    {
        if (maxExclusive <= minInclusive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxExclusive),
                maxExclusive,
                "maxExclusive must be greater than minInclusive.");
        }

        long target = 0L >= minInclusive && 0L < maxExclusive ? 0L : minInclusive;
        return new Gen<long>(
            random => random.NextInt64(minInclusive, maxExclusive),
            value => ShrinkInt64(value, target)
                .Where(candidate => candidate >= minInclusive && candidate < maxExclusive));
    }

    public static Gen<ulong> UInt64Range(ulong minInclusive = 0, ulong maxInclusive = ulong.MaxValue)
    {
        if (maxInclusive < minInclusive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxInclusive),
                maxInclusive,
                "maxInclusive must be greater than or equal to minInclusive.");
        }

        return new Gen<ulong>(
            random =>
            {
                if (minInclusive == maxInclusive)
                {
                    return minInclusive;
                }

                ulong span = maxInclusive - minInclusive;
                if (span == ulong.MaxValue)
                {
                    return random.NextUInt64();
                }

                ulong limit = span + 1UL;
                ulong threshold = (0UL - limit) % limit;
                while (true)
                {
                    ulong draw = random.NextUInt64();
                    UInt128 product = (UInt128)draw * limit;
                    if ((ulong)product >= threshold)
                    {
                        return minInclusive + (ulong)(product >> 64);
                    }
                }
            },
            value => ShrinkUInt64(value, minInclusive)
                .Where(candidate => candidate >= minInclusive && candidate <= maxInclusive));
    }

    public static Gen<double> DoubleRange(double minInclusive, double maxExclusive)
    {
        if (!double.IsFinite(minInclusive))
        {
            throw new ArgumentOutOfRangeException(nameof(minInclusive), minInclusive, "minInclusive must be finite.");
        }

        if (!double.IsFinite(maxExclusive))
        {
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), maxExclusive, "maxExclusive must be finite.");
        }

        if (maxExclusive <= minInclusive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxExclusive),
                maxExclusive,
                "maxExclusive must be greater than minInclusive.");
        }

        double target = 0.0 >= minInclusive && 0.0 < maxExclusive ? 0.0 : minInclusive;
        double range = maxExclusive - minInclusive;
        return new Gen<double>(
            random =>
            {
                double u = random.NextDouble();
                double value = double.IsFinite(range)
                    ? minInclusive + (u * range)
                    : (minInclusive * (1.0 - u)) + (maxExclusive * u);
                return value >= maxExclusive ? Math.BitDecrement(maxExclusive) : value;
            },
            value => ShrinkDouble(value, target)
                .Where(candidate => candidate >= minInclusive && candidate < maxExclusive));
    }

    public static Gen<string> AsciiString(
        int minLength = 0,
        int maxLength = 32,
        string? alphabet = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minLength);
        if (maxLength < minLength)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLength), maxLength, "maxLength must be >= minLength.");
        }

        string chars = string.IsNullOrEmpty(alphabet) ? PrintableAsciiAlphabet : alphabet;
        char preferred = chars.Contains('a', StringComparison.Ordinal)
            ? 'a'
            : chars[0];

        return new Gen<string>(
            random =>
            {
                int length = random.NextInt32(minLength, maxLength + 1);
                if (length == 0)
                {
                    return string.Empty;
                }

                return string.Create(
                    length,
                    (random, chars),
                    static (span, state) =>
                    {
                        for (int i = 0; i < span.Length; i++)
                        {
                            span[i] = state.chars[state.random.NextInt32(0, state.chars.Length)];
                        }
                    });
            },
            value => ShrinkString(value, minLength, preferred));
    }

    public static Gen<byte[]> ByteArray(int minLength = 0, int maxLength = 64)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minLength);
        if (maxLength < minLength)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLength), maxLength, "maxLength must be >= minLength.");
        }

        return new Gen<byte[]>(
            random =>
            {
                int length = random.NextInt32(minLength, maxLength + 1);
                byte[] buffer = new byte[length];
                random.NextBytes(buffer);
                return buffer;
            },
            value => ShrinkByteArray(value, minLength));
    }

    public static Gen<T[]> Array<T>(Gen<T> element, int minLength = 0, int maxLength = 32)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentOutOfRangeException.ThrowIfNegative(minLength);
        if (maxLength < minLength)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLength), maxLength, "maxLength must be >= minLength.");
        }

        return new Gen<T[]>(
            random =>
            {
                int length = random.NextInt32(minLength, maxLength + 1);
                var items = new T[length];
                for (int i = 0; i < length; i++)
                {
                    items[i] = element.Sample(random);
                }

                return items;
            },
            value => ShrinkArray(value, element.Shrink, minLength));
    }

    public static Gen<List<T>> List<T>(Gen<T> element, int minLength = 0, int maxLength = 32)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentOutOfRangeException.ThrowIfNegative(minLength);
        if (maxLength < minLength)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLength), maxLength, "maxLength must be >= minLength.");
        }

        return new Gen<List<T>>(
            random =>
            {
                int length = random.NextInt32(minLength, maxLength + 1);
                List<T> items = new(length);
                for (int i = 0; i < length; i++)
                {
                    items.Add(element.Sample(random));
                }

                return items;
            },
            value => ShrinkList(value, element.Shrink, minLength).Select(static s => new List<T>(s)));
    }

    public static Gen<T> ElementOf<T>(IReadOnlyList<T> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        if (choices.Count == 0)
        {
            throw new ArgumentException("choices must not be empty.", nameof(choices));
        }

        return new Gen<T>(
            random => choices[random.NextInt32(0, choices.Count)],
            value =>
            {
                List<T> shrinks = [];
                EqualityComparer<T> comparer = EqualityComparer<T>.Default;
                int index = -1;
                for (int i = 0; i < choices.Count; i++)
                {
                    if (comparer.Equals(choices[i], value))
                    {
                        index = i;
                        break;
                    }
                }

                if (index > 0)
                {
                    shrinks.Add(choices[0]);
                    int half = index / 2;
                    if (half > 0 && half < index)
                    {
                        shrinks.Add(choices[half]);
                    }
                }

                return shrinks;
            });
    }

    public static Gen<(T1 First, T2 Second)> Combine<T1, T2>(Gen<T1> first, Gen<T2> second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        return new Gen<(T1 First, T2 Second)>(
            random => (first.Sample(random), second.Sample(random)),
            value => ShrinkPair(value, first.Shrink, second.Shrink));
    }

    public static Gen<(T1 First, T2 Second, T3 Third)> Combine<T1, T2, T3>(
        Gen<T1> first,
        Gen<T2> second,
        Gen<T3> third)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(third);

        return new Gen<(T1 First, T2 Second, T3 Third)>(
            random => (first.Sample(random), second.Sample(random), third.Sample(random)),
            value => ShrinkTriple(value, first.Shrink, second.Shrink, third.Shrink));
    }

    public static IEnumerable<int> ShrinkInt32(int value, int target = 0)
    {
        if (value == target)
        {
            yield break;
        }

        yield return target;

        long diff = (long)value - target;
        bool descending = diff > 0;
        ulong magnitude = descending ? (ulong)diff : (ulong)(-diff);
        for (int shift = BitOperations.Log2(magnitude); shift >= 0; shift--)
        {
            ulong delta = 1UL << shift;
            if (delta >= magnitude)
            {
                continue;
            }

            int candidate = descending
                ? unchecked((int)((long)value - (long)delta))
                : unchecked((int)((long)value + (long)delta));
            if (candidate != value && candidate != target)
            {
                yield return candidate;
            }
        }
    }

    public static IEnumerable<long> ShrinkInt64(long value, long target = 0)
    {
        if (value == target)
        {
            yield break;
        }

        yield return target;

        bool descending = value > target;
        ulong magnitude = descending ? unchecked((ulong)(value - target)) : unchecked((ulong)(target - value));
        for (int shift = BitOperations.Log2(magnitude); shift >= 0; shift--)
        {
            ulong delta = 1UL << shift;
            if (delta >= magnitude)
            {
                continue;
            }

            long candidate = descending
                ? unchecked(value - (long)delta)
                : unchecked(value + (long)delta);
            if (candidate != value && candidate != target)
            {
                yield return candidate;
            }
        }
    }

    public static IEnumerable<ulong> ShrinkUInt64(ulong value, ulong target = 0)
    {
        if (value == target)
        {
            yield break;
        }

        yield return target;

        bool descending = value > target;
        ulong magnitude = descending ? value - target : target - value;
        for (int shift = BitOperations.Log2(magnitude); shift >= 0; shift--)
        {
            ulong delta = 1UL << shift;
            if (delta >= magnitude)
            {
                continue;
            }

            ulong candidate = descending ? value - delta : value + delta;
            if (candidate != value && candidate != target)
            {
                yield return candidate;
            }
        }
    }

    public static IEnumerable<double> ShrinkDouble(double value, double target = 0.0)
    {
        if (double.IsNaN(value) || value == target)
        {
            yield break;
        }

        yield return target;

        if (!double.IsFinite(value) || !double.IsFinite(target))
        {
            yield break;
        }

        double truncated = Math.Truncate(value);
        if (truncated != value && truncated != target)
        {
            yield return truncated;
        }

        double current = value;
        for (int i = 0; i < 16; i++)
        {
            double midpoint = (current * 0.5) + (target * 0.5);
            if (midpoint == current || midpoint == target || !double.IsFinite(midpoint))
            {
                break;
            }

            yield return midpoint;
            double roundedMid = Math.Truncate(midpoint);
            if (roundedMid != midpoint && roundedMid != current && roundedMid != target)
            {
                yield return roundedMid;
            }

            current = midpoint;
        }
    }

    public static IEnumerable<string> ShrinkString(string value, int minLength = 0, char? preferredChar = null)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Length <= minLength)
        {
            yield break;
        }

        if (minLength == 0)
        {
            yield return string.Empty;
        }

        int half = value.Length / 2;
        if (half >= minLength && half < value.Length)
        {
            yield return value[..half];
            yield return value[half..];
        }

        for (int chunkSize = value.Length / 2; chunkSize >= 1; chunkSize /= 2)
        {
            if (value.Length - chunkSize < minLength)
            {
                continue;
            }

            for (int start = 0; start + chunkSize <= value.Length; start += chunkSize)
            {
                yield return string.Concat(value.AsSpan(0, start), value.AsSpan(start + chunkSize));
            }
        }

        if (preferredChar.HasValue)
        {
            char targetChar = preferredChar.Value;
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] != targetChar)
                {
                    char[] chars = value.ToCharArray();
                    chars[i] = targetChar;
                    yield return new string(chars);
                }
            }
        }
    }

    public static IEnumerable<byte[]> ShrinkByteArray(byte[] value, int minLength = 0)
    {
        ArgumentNullException.ThrowIfNull(value);

        foreach (byte[] shrunk in ShrinkArray(value, ShrinkByte, minLength))
        {
            yield return shrunk;
        }
    }

    public static IEnumerable<T[]> ShrinkArray<T>(
        IReadOnlyList<T> value,
        Func<T, IEnumerable<T>>? elementShrinker = null,
        int minLength = 0)
    {
        ArgumentNullException.ThrowIfNull(value);

        foreach (IReadOnlyList<T> shrunk in ShrinkList(value, elementShrinker, minLength))
        {
            yield return shrunk is T[] arr ? arr : shrunk.ToArray();
        }
    }

    public static IEnumerable<IReadOnlyList<T>> ShrinkList<T>(
        IReadOnlyList<T> value,
        Func<T, IEnumerable<T>>? elementShrinker = null,
        int minLength = 0)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Count > minLength)
        {
            if (minLength == 0)
            {
                yield return [];
            }

            int half = value.Count / 2;
            if (half >= minLength && half < value.Count)
            {
                List<T> left = new(half);
                for (int i = 0; i < half; i++)
                {
                    left.Add(value[i]);
                }

                yield return left;

                int rightLen = value.Count - half;
                if (rightLen >= minLength && rightLen < value.Count)
                {
                    List<T> right = new(rightLen);
                    for (int i = half; i < value.Count; i++)
                    {
                        right.Add(value[i]);
                    }

                    yield return right;
                }
            }

            for (int chunkSize = value.Count / 2; chunkSize >= 1; chunkSize /= 2)
            {
                if (value.Count - chunkSize < minLength)
                {
                    continue;
                }

                for (int start = 0; start + chunkSize <= value.Count; start += chunkSize)
                {
                    List<T> shortened = new(value.Count - chunkSize);
                    for (int i = 0; i < start; i++)
                    {
                        shortened.Add(value[i]);
                    }

                    for (int i = start + chunkSize; i < value.Count; i++)
                    {
                        shortened.Add(value[i]);
                    }

                    yield return shortened;
                }
            }
        }

        if (elementShrinker is not null)
        {
            for (int i = 0; i < value.Count; i++)
            {
                foreach (T shrunkElement in elementShrinker(value[i]))
                {
                    List<T> modified = new(value.Count);
                    for (int j = 0; j < value.Count; j++)
                    {
                        modified.Add(j == i ? shrunkElement : value[j]);
                    }

                    yield return modified;
                }
            }
        }
    }

    private static IEnumerable<byte> ShrinkByte(byte value)
    {
        if (value == 0)
        {
            yield break;
        }

        yield return 0;

        byte half = (byte)(value / 2);
        if (half > 0 && half < value)
        {
            yield return half;
        }
    }

    private static IEnumerable<(T1 First, T2 Second)> ShrinkPair<T1, T2>(
        (T1 First, T2 Second) value,
        Func<T1, IEnumerable<T1>> shrinkFirst,
        Func<T2, IEnumerable<T2>> shrinkSecond)
    {
        foreach (T1 firstCandidate in shrinkFirst(value.First))
        {
            yield return (firstCandidate, value.Second);
        }

        foreach (T2 secondCandidate in shrinkSecond(value.Second))
        {
            yield return (value.First, secondCandidate);
        }
    }

    private static IEnumerable<(T1 First, T2 Second, T3 Third)> ShrinkTriple<T1, T2, T3>(
        (T1 First, T2 Second, T3 Third) value,
        Func<T1, IEnumerable<T1>> shrinkFirst,
        Func<T2, IEnumerable<T2>> shrinkSecond,
        Func<T3, IEnumerable<T3>> shrinkThird)
    {
        foreach (T1 firstCandidate in shrinkFirst(value.First))
        {
            yield return (firstCandidate, value.Second, value.Third);
        }

        foreach (T2 secondCandidate in shrinkSecond(value.Second))
        {
            yield return (value.First, secondCandidate, value.Third);
        }

        foreach (T3 thirdCandidate in shrinkThird(value.Third))
        {
            yield return (value.First, value.Second, thirdCandidate);
        }
    }
}
