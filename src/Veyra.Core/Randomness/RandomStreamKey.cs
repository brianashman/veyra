using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Veyra.Core.Randomness;

/// <summary>
/// A 256-bit hierarchical key that uniquely and deterministically identifies a random stream.
/// </summary>
/// <remarks>
/// Derivation follows the Veyra specification:
/// <list type="bullet">
/// <item><description><c>key(root) = SHA-256("veyra/rng/v1" || 0x00 || seed UInt64 LE)</c></description></item>
/// <item><description><c>key(parent / s) = SHA-256(key(parent) || 0x01 || UTF-8(s))</c></description></item>
/// <item><description><c>key(parent / n) = SHA-256(key(parent) || 0x02 || n Int64 LE)</c></description></item>
/// </list>
/// </remarks>
public readonly struct RandomStreamKey : IEquatable<RandomStreamKey>
{
    /// <summary>Length of a stream key digest in bytes (SHA-256 = 32).</summary>
    public const int ByteLength = 32;

    private const byte TagRoot = 0x00;
    private const byte TagStringSegment = 0x01;
    private const byte TagOrdinalSegment = 0x02;

    private readonly ulong _w0;
    private readonly ulong _w1;
    private readonly ulong _w2;
    private readonly ulong _w3;

    private RandomStreamKey(ulong w0, ulong w1, ulong w2, ulong w3)
    {
        _w0 = w0;
        _w1 = w1;
        _w2 = w2;
        _w3 = w3;
    }

    /// <summary>Derives the root stream key for <paramref name="seed"/>.</summary>
    /// <param name="seed">The 64-bit run seed.</param>
    /// <returns>The derived 256-bit root key.</returns>
    public static RandomStreamKey Root(ulong seed)
    {
        ReadOnlySpan<byte> domain = "veyra/rng/v1"u8;
        Span<byte> buffer = stackalloc byte[domain.Length + 1 + sizeof(ulong)];
        domain.CopyTo(buffer);
        buffer[domain.Length] = TagRoot;
        BinaryPrimitives.WriteUInt64LittleEndian(buffer[(domain.Length + 1)..], seed);

        Span<byte> digest = stackalloc byte[ByteLength];
        SHA256.HashData(buffer, digest);
        return FromDigest(digest);
    }

    /// <summary>Derives a child stream key from a string segment.</summary>
    /// <param name="segment">The UTF-8 string segment to append.</param>
    /// <returns>The derived 256-bit child key.</returns>
    public RandomStreamKey Child(string segment)
    {
        ArgumentNullException.ThrowIfNull(segment);

        int maxUtf8Bytes = Encoding.UTF8.GetMaxByteCount(segment.Length);
        int maxTotal = ByteLength + 1 + maxUtf8Bytes;
        byte[]? rented = null;
        Span<byte> buffer = maxTotal <= 256
            ? stackalloc byte[maxTotal]
            : (rented = new byte[maxTotal]);

        try
        {
            WriteWordsLittleEndian(buffer[..ByteLength]);
            buffer[ByteLength] = TagStringSegment;
            int written = Encoding.UTF8.GetBytes(segment.AsSpan(), buffer[(ByteLength + 1)..]);

            Span<byte> digest = stackalloc byte[ByteLength];
            SHA256.HashData(buffer[..(ByteLength + 1 + written)], digest);
            return FromDigest(digest);
        }
        finally
        {
            _ = rented;
        }
    }

    /// <summary>Derives a child stream key from a 64-bit signed ordinal segment.</summary>
    /// <param name="ordinal">The ordinal segment to append.</param>
    /// <returns>The derived 256-bit child key.</returns>
    public RandomStreamKey Child(long ordinal)
    {
        Span<byte> buffer = stackalloc byte[ByteLength + 1 + sizeof(long)];
        WriteWordsLittleEndian(buffer[..ByteLength]);
        buffer[ByteLength] = TagOrdinalSegment;
        BinaryPrimitives.WriteInt64LittleEndian(buffer[(ByteLength + 1)..], ordinal);

        Span<byte> digest = stackalloc byte[ByteLength];
        SHA256.HashData(buffer, digest);
        return FromDigest(digest);
    }

    /// <summary>Derives a child stream key using path division syntax.</summary>
    public static RandomStreamKey operator /(RandomStreamKey parent, string segment) => parent.Child(segment);

    /// <summary>Derives a child stream key using path division syntax.</summary>
    public static RandomStreamKey operator /(RandomStreamKey parent, long ordinal) => parent.Child(ordinal);

    /// <summary>Copies the 32 digest bytes in canonical little-endian word order into <paramref name="destination"/>.</summary>
    /// <param name="destination">A span of at least 32 bytes.</param>
    public void CopyBytesTo(Span<byte> destination)
    {
        if (destination.Length < ByteLength)
        {
            throw new ArgumentException($"Destination span must be at least {ByteLength} bytes.", nameof(destination));
        }

        WriteWordsLittleEndian(destination[..ByteLength]);
    }

    /// <summary>Returns a new 32-byte array containing the key digest.</summary>
    public byte[] ToByteArray()
    {
        byte[] bytes = new byte[ByteLength];
        WriteWordsLittleEndian(bytes);
        return bytes;
    }

    /// <summary>Formats the 32 digest bytes as a 64-character lowercase hexadecimal string.</summary>
    public string ToHexString()
    {
        Span<byte> bytes = stackalloc byte[ByteLength];
        WriteWordsLittleEndian(bytes);
        return Convert.ToHexStringLower(bytes);
    }

    /// <inheritdoc />
    public override string ToString() => ToHexString();

    /// <inheritdoc />
    public bool Equals(RandomStreamKey other)
    {
        return _w0 == other._w0 && _w1 == other._w1 && _w2 == other._w2 && _w3 == other._w3;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RandomStreamKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_w0, _w1, _w2, _w3);

    /// <summary>Returns <see langword="true"/> if two keys have identical digests.</summary>
    public static bool operator ==(RandomStreamKey left, RandomStreamKey right) => left.Equals(right);

    /// <summary>Returns <see langword="true"/> if two keys have different digests.</summary>
    public static bool operator !=(RandomStreamKey left, RandomStreamKey right) => !left.Equals(right);

    internal (ulong S0, ulong S1, ulong S2, ulong S3) ToStateWords()
    {
        return (_w0, _w1, _w2, _w3);
    }

    private static RandomStreamKey FromDigest(ReadOnlySpan<byte> digest)
    {
        ulong w0 = BinaryPrimitives.ReadUInt64LittleEndian(digest[0..8]);
        ulong w1 = BinaryPrimitives.ReadUInt64LittleEndian(digest[8..16]);
        ulong w2 = BinaryPrimitives.ReadUInt64LittleEndian(digest[16..24]);
        ulong w3 = BinaryPrimitives.ReadUInt64LittleEndian(digest[24..32]);
        return new RandomStreamKey(w0, w1, w2, w3);
    }

    private void WriteWordsLittleEndian(Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(destination[0..8], _w0);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..16], _w1);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[16..24], _w2);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[24..32], _w3);
    }
}
