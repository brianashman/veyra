using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Veyra.Content.Locking;

/// <summary>
/// Precomputed SHA-256 digest for a single file inside a content pack.
/// </summary>
/// <param name="RelativePath">Normalized pack-relative path using forward slashes (<c>/</c>).</param>
/// <param name="Sha256">The raw 32-byte SHA-256 hash of the file contents.</param>
public sealed record ContentFileDigest(string RelativePath, ReadOnlyMemory<byte> Sha256);

/// <summary>
/// Computes deterministic content pack digests according to content-packs.md §4.3:
/// <c>fileHash(f) = SHA-256(bytes)</c>,
/// <c>entry(f) = UTF-8(relative path with '/') || 0x00 || fileHash(f)</c>,
/// <c>packDigest = SHA-256(concat sorted by ordinal path)</c>.
/// </summary>
public static class PackDigestCalculator
{
    /// <summary>Prefix applied to formatted SHA-256 pack digests.</summary>
    public const string Sha256Prefix = "sha256:";

    private const int Sha256ByteLength = 32;

    /// <summary>
    /// Computes the pack digest for all files exposed by <paramref name="source"/>.
    /// The result is identical for a folder and its <c>.veyrapack</c> archive.
    /// </summary>
    /// <param name="source">The content source to hash.</param>
    /// <returns>The digest formatted as <c>sha256:&lt;lowercase hex&gt;</c>.</returns>
    public static string ComputeDigest(IContentSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        IReadOnlyList<ContentFileInfo> files = source.ListFiles();
        List<ContentFileDigest> digests = new(files.Count);

        for (int i = 0; i < files.Count; i++)
        {
            string relativePath = files[i].RelativePath;
            using Stream stream = source.OpenRead(relativePath);
            byte[] fileHash = ComputeSha256Bytes(stream);
            digests.Add(new ContentFileDigest(relativePath, fileHash));
        }

        return ComputeDigest(digests);
    }

    /// <summary>
    /// Computes the pack digest from precomputed per-file SHA-256 digests.
    /// </summary>
    /// <param name="fileDigests">The per-file SHA-256 digests.</param>
    /// <returns>The digest formatted as <c>sha256:&lt;lowercase hex&gt;</c>.</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when a hash is not 32 bytes or duplicate relative paths exist.
    /// </exception>
    public static string ComputeDigest(IReadOnlyList<ContentFileDigest> fileDigests)
    {
        ArgumentNullException.ThrowIfNull(fileDigests);

        var sorted = new ContentFileDigest[fileDigests.Count];
        for (int i = 0; i < fileDigests.Count; i++)
        {
            ContentFileDigest entry = fileDigests[i];
            ArgumentNullException.ThrowIfNull(entry);
            if (entry.Sha256.Length != Sha256ByteLength)
            {
                throw new ArgumentException(
                    $"File digest for '{entry.RelativePath}' must be {Sha256ByteLength} bytes, got {entry.Sha256.Length}.",
                    nameof(fileDigests));
            }

            sorted[i] = entry;
        }

        Array.Sort(sorted, static (a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));

        for (int i = 1; i < sorted.Length; i++)
        {
            if (string.Equals(sorted[i - 1].RelativePath, sorted[i].RelativePath, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Duplicate relative path '{sorted[i].RelativePath}' in pack digest inputs.",
                    nameof(fileDigests));
            }
        }

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] separator = [0x00];

        for (int i = 0; i < sorted.Length; i++)
        {
            byte[] pathBytes = Encoding.UTF8.GetBytes(sorted[i].RelativePath);
            hasher.AppendData(pathBytes);
            hasher.AppendData(separator);
            hasher.AppendData(sorted[i].Sha256.Span);
        }

        byte[] packHash = hasher.GetHashAndReset();
        return Sha256Prefix + Convert.ToHexStringLower(packHash);
    }

    /// <summary>
    /// Computes the raw 32-byte SHA-256 digest of <paramref name="stream"/>.
    /// </summary>
    /// <param name="stream">The readable input stream.</param>
    /// <returns>The 32-byte SHA-256 hash.</returns>
    public static byte[] ComputeSha256Bytes(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        while (true)
        {
            int read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            hasher.AppendData(buffer, 0, read);
        }

        return hasher.GetHashAndReset();
    }

    /// <summary>
    /// Computes the SHA-256 digest of <paramref name="stream"/> formatted as lowercase hex with the
    /// <c>sha256:</c> prefix.
    /// </summary>
    /// <param name="stream">The readable input stream.</param>
    /// <returns>The formatted digest string.</returns>
    public static string ComputeFileDigest(Stream stream)
    {
        return Sha256Prefix + Convert.ToHexStringLower(ComputeSha256Bytes(stream));
    }
}
