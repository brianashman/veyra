using System;
using System.Buffers.Binary;
using System.Numerics;

namespace Veyra.Core.Randomness;

/// <summary>
/// Deterministic <c>xoshiro256**</c> pseudorandom number generator whose state is derived from a <see cref="RandomStreamKey"/>.
/// </summary>
public sealed class DeterministicRandom
{
    // Exact 2^-53 scale factor for converting a 53-bit unsigned integer to [0, 1).
    private const double DoubleScale = 1.0 / (1UL << 53);

    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    private DeterministicRandom(RandomStreamKey key, ulong s0, ulong s1, ulong s2, ulong s3)
    {
        Key = key;
        if ((s0 | s1 | s2 | s3) == 0UL)
        {
            ulong seed = s0;
            _s0 = SplitMix64(ref seed);
            _s1 = SplitMix64(ref seed);
            _s2 = SplitMix64(ref seed);
            _s3 = SplitMix64(ref seed);
        }
        else
        {
            _s0 = s0;
            _s1 = s1;
            _s2 = s2;
            _s3 = s3;
        }
    }

    /// <summary>Gets the key this stream was opened with.</summary>
    public RandomStreamKey Key { get; }

    /// <summary>Opens the stream for <paramref name="key"/>. Equal keys always yield equal sequences.</summary>
    /// <param name="key">The stream key identifying this sequence.</param>
    /// <returns>A freshly initialized deterministic generator.</returns>
    public static DeterministicRandom Open(RandomStreamKey key)
    {
        (ulong s0, ulong s1, ulong s2, ulong s3) = key.ToStateWords();
        return new DeterministicRandom(key, s0, s1, s2, s3);
    }

    /// <summary>Returns the next 64 uniformly distributed pseudorandom bits.</summary>
    public ulong NextUInt64()
    {
        ulong result = BitOperations.RotateLeft(_s1 * 5UL, 7) * 9UL;
        ulong t = _s1 << 17;

        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;

        _s2 ^= t;
        _s3 = BitOperations.RotateLeft(_s3, 45);

        return result;
    }

    /// <summary>Returns a uniform <see cref="double"/> in <c>[0, 1)</c> built from the top 53 bits.</summary>
    public double NextDouble()
    {
        return (NextUInt64() >> 11) * DoubleScale;
    }

    /// <summary>
    /// Returns an unbiased integer in <c>[minInclusive, maxExclusive)</c> using Lemire's method.
    /// </summary>
    /// <param name="minInclusive">The inclusive lower bound.</param>
    /// <param name="maxExclusive">The exclusive upper bound; must be strictly greater than <paramref name="minInclusive"/>.</param>
    /// <returns>A uniformly distributed integer in the requested interval.</returns>
    public int NextInt32(int minInclusive, int maxExclusive)
    {
        if (minInclusive >= maxExclusive)
        {
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), maxExclusive, "maxExclusive must be greater than minInclusive.");
        }

        uint range = unchecked((uint)(maxExclusive - minInclusive));
        ulong product = (ulong)(uint)(NextUInt64() >> 32) * range;
        uint low = (uint)product;
        if (low < range)
        {
            uint threshold = unchecked(0u - range) % range;
            while (low < threshold)
            {
                product = (ulong)(uint)(NextUInt64() >> 32) * range;
                low = (uint)product;
            }
        }

        return unchecked(minInclusive + (int)(product >> 32));
    }

    /// <summary>
    /// Returns an unbiased 64-bit integer in <c>[minInclusive, maxExclusive)</c> using Lemire's method.
    /// </summary>
    /// <param name="minInclusive">The inclusive lower bound.</param>
    /// <param name="maxExclusive">The exclusive upper bound; must be strictly greater than <paramref name="minInclusive"/>.</param>
    /// <returns>A uniformly distributed integer in the requested interval.</returns>
    public long NextInt64(long minInclusive, long maxExclusive)
    {
        if (minInclusive >= maxExclusive)
        {
            throw new ArgumentOutOfRangeException(nameof(maxExclusive), maxExclusive, "maxExclusive must be greater than minInclusive.");
        }

        ulong range = unchecked((ulong)(maxExclusive - minInclusive));
        ulong high = Math.BigMul(NextUInt64(), range, out ulong low);
        if (low < range)
        {
            ulong threshold = unchecked(0UL - range) % range;
            while (low < threshold)
            {
                high = Math.BigMul(NextUInt64(), range, out low);
            }
        }

        return unchecked(minInclusive + (long)high);
    }

    /// <summary>Returns <see langword="true"/> with probability <paramref name="probabilityTrue"/>.</summary>
    /// <param name="probabilityTrue">Probability in the closed interval <c>[0, 1]</c>.</param>
    public bool NextBoolean(double probabilityTrue)
    {
        if (double.IsNaN(probabilityTrue) || probabilityTrue < 0.0 || probabilityTrue > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(probabilityTrue), probabilityTrue, "Probability must be in [0, 1].");
        }

        return NextDouble() < probabilityTrue;
    }

    /// <summary>Fills <paramref name="destination"/> with pseudorandom bytes in little-endian word order.</summary>
    /// <param name="destination">The span to fill.</param>
    public void NextBytes(Span<byte> destination)
    {
        int offset = 0;
        while (destination.Length - offset >= sizeof(ulong))
        {
            BinaryPrimitives.WriteUInt64LittleEndian(destination.Slice(offset, sizeof(ulong)), NextUInt64());
            offset += sizeof(ulong);
        }

        int remaining = destination.Length - offset;
        if (remaining > 0)
        {
            Span<byte> tail = stackalloc byte[sizeof(ulong)];
            BinaryPrimitives.WriteUInt64LittleEndian(tail, NextUInt64());
            tail[..remaining].CopyTo(destination[offset..]);
        }
    }

    /// <summary>Returns a GUID with RFC 9562 version 4 and variant bits.</summary>
    public Guid NextGuidV4()
    {
        Span<byte> bytes = stackalloc byte[16];
        NextBytes(bytes);

        // RFC 9562 §5.4: set version (0100) in octet 6 and variant (10xx) in octet 8.
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>Opens a child stream keyed by <paramref name="segment"/>; does not advance this stream.</summary>
    /// <param name="segment">The child stream segment name.</param>
    public DeterministicRandom Fork(string segment) => Open(Key.Child(segment));

    /// <summary>Opens a child stream keyed by <paramref name="ordinal"/>; does not advance this stream.</summary>
    /// <param name="ordinal">The child stream ordinal.</param>
    public DeterministicRandom Fork(long ordinal) => Open(Key.Child(ordinal));

    internal static DeterministicRandom FromState(ulong s0, ulong s1, ulong s2, ulong s3, RandomStreamKey key = default)
    {
        return new DeterministicRandom(key, s0, s1, s2, s3);
    }

    private static ulong SplitMix64(ref ulong state)
    {
        state += 0x9E3779B97F4A7C15UL;
        ulong z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
